using System.Diagnostics;

namespace Lostek;

/// <summary>
/// The lines a filter has let through, oldest first. Past a limit only the latest are kept, so a
/// filter that lets through most of a huge file can't take memory to match.
/// </summary>
/// <param name="capacity">The most it keeps</param>
internal sealed class FilterResults(int capacity)
{
    private const int StartSize = 1024;

    private FilterHit[] _items = new FilterHit[Math.Min(capacity, StartSize)];
    private int _first;

    /// <summary>
    /// Gets how many lines it holds.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Gets how many lines have been added, including those dropped to make room.
    /// </summary>
    public long Total { get; private set; }

    /// <summary>
    /// Gets how many of the earliest lines have been dropped to make room.
    /// </summary>
    public long Dropped => Total - Count;

    public FilterHit this[int index] => _items[(_first + index) % _items.Length];

    public void Add(FilterHit hit)
    {
        Total++;
        if (Count == _items.Length && _items.Length < capacity) Grow();

        if (Count < _items.Length)
        {
            _items[(_first + Count) % _items.Length] = hit;
            Count++;
            return;
        }

        // Full: the new line takes the oldest one's place.
        _items[_first] = hit;
        _first = (_first + 1) % _items.Length;
    }

    /// <summary>
    /// Empties it, giving back the memory a long list took.
    /// </summary>
    public void Clear()
    {
        _items = new FilterHit[Math.Min(capacity, StartSize)];
        _first = 0;
        Count = 0;
        Total = 0;
    }

    private void Grow()
    {
        var bigger = new FilterHit[Math.Min(capacity, _items.Length * 2)];
        for (int i = 0; i < Count; i++) bigger[i] = this[i];
        _items = bigger;
        _first = 0;
    }
}

/// <summary>
/// What a filter has found so far, as of one moment.
/// </summary>
/// <param name="Rows">How many lines there are to show, counting a last line with no newline yet</param>
/// <param name="Dropped">How many of the earliest lines were dropped to make room</param>
/// <param name="Percent">How far through the file the first look has got</param>
/// <param name="CaughtUp">Whether it's looked at the whole file, and is now watching for more</param>
/// <param name="LastLine">The highest line number among them, to size the line number column by</param>
/// <param name="Partial">Whether the last of them has no newline yet</param>
internal readonly record struct FilterState(int Rows, long Dropped, int Percent, bool CaughtUp, long LastLine, bool Partial);

/// <summary>
/// A filter on one file, kept up to date as it grows: a thread of its own works through the file
/// with a file handle of its own, then waits to be woken to look for more.
/// </summary>
/// <remarks>
/// Lines found on the first look through are those that were already there. Lines found after that
/// are new arrivals, and get the time they were seen. If the file's replaced or gets shorter, it
/// starts again from the top.
/// </remarks>
internal sealed class Filter : IDisposable
{
    /// <summary>
    /// The most lines kept. At 24 bytes a line, that's under 2.5 MB, however many lines match.
    /// </summary>
    public const int MostKept = 100_000;

    private const int NoticeMilliseconds = 150;
    private const int IdleMilliseconds = 1000;

    private readonly object _lock = new();
    private readonly FilterResults _results;
    private readonly AutoResetEvent _wake = new(false);
    private readonly string _path;
    private readonly TextEncoding? _encoding;
    private readonly bool? _carriageReturnLines;
    private readonly Action _changed;
    private volatile bool _stopped;
    private int _noticePending;

    // Guarded by _lock.
    private FilterHit? _partial;
    private int _generation;
    private int _percent;
    private bool _caughtUp;

    /// <summary>
    /// Starts filtering a file.
    /// </summary>
    /// <param name="path">The file</param>
    /// <param name="lines">Which lines to let through</param>
    /// <param name="changed">Called, on the filter's thread, when there's something new to show; not again until <see cref="Noticed"/></param>
    /// <param name="mostKept">The most lines kept</param>
    /// <param name="encoding">The encoding chosen for the file, if it's not to be worked out</param>
    /// <param name="carriageReturnLines">Whether the file's lines end in a carriage return alone, as the
    /// tab found, so the filter splits them the same way; null to work it out</param>
    public Filter(string path, LineFilter lines, Action changed, int mostKept = MostKept, TextEncoding? encoding = null, bool? carriageReturnLines = null)
    {
        _path = path;
        _encoding = encoding;
        _carriageReturnLines = carriageReturnLines;
        Lines = lines;
        _changed = changed;
        _results = new FilterResults(mostKept);

        var thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Filter",
        };
        thread.Start();
    }

    /// <summary>
    /// Gets which lines it lets through.
    /// </summary>
    public LineFilter Lines { get; }

    /// <summary>
    /// Asks it to look for more lines now, rather than at its next idle check.
    /// </summary>
    public void Wake() => _wake.Set();

    /// <summary>
    /// Says the last change has been taken in, so the next one is passed on.
    /// </summary>
    public void Noticed() => Volatile.Write(ref _noticePending, 0);

    public FilterState State()
    {
        lock (_lock)
        {
            int rows = _results.Count + (_partial is null ? 0 : 1);
            long lastLine = _partial?.Line ?? (_results.Count > 0 ? _results[_results.Count - 1].Line : 0);
            return new FilterState(rows, _results.Dropped, _percent, _caughtUp, lastLine, _partial is not null);
        }
    }

    /// <summary>
    /// Copies some of the lines found, the last line with no newline yet included. They're
    /// counted from the first line ever found, so the same number means the same line even if
    /// earlier ones have been dropped since the caller last looked.
    /// </summary>
    /// <param name="first">The first to copy, counting from the first line ever found</param>
    /// <param name="into">Where to copy them</param>
    /// <param name="from">The first that was copied: the earliest kept, if the first asked for has been dropped</param>
    /// <returns>How many were copied</returns>
    public int CopyRows(long first, Span<FilterHit> into, out long from)
    {
        lock (_lock)
        {
            from = Math.Max(first, _results.Dropped);

            // Past the last, as asked for by a pane that hasn't yet seen the file cut short.
            if (from - _results.Dropped > _results.Count) return 0;

            int start = (int)(from - _results.Dropped);
            int copied = 0;
            for (int i = start; i < _results.Count && copied < into.Length; i++) into[copied++] = _results[i];
            if (_partial is { } partial && copied < into.Length && start + copied == _results.Count) into[copied++] = partial;
            return copied;
        }
    }

    /// <summary>
    /// Copies a run of lines, counted from the first line the filter ever found, so it's the same
    /// lines however many have been dropped since. Those dropped already, and the last line if it
    /// has no newline yet, are left out.
    /// </summary>
    /// <param name="first">The first, counting from the first line ever found</param>
    /// <param name="last">The last</param>
    /// <returns>The lines that are still kept</returns>
    public FilterHit[] Snapshot(long first, long last)
    {
        lock (_lock)
        {
            long from = Math.Max(first, _results.Dropped) - _results.Dropped;
            long to = Math.Min(last, _results.Total - 1) - _results.Dropped;
            if (to < from) return [];

            var hits = new FilterHit[to - from + 1];
            for (int i = 0; i < hits.Length; i++) hits[i] = _results[(int)from + i];
            return hits;
        }
    }

    /// <summary>
    /// Copies the lines found since an earlier look, for a view that keeps its own copy of them,
    /// with the earliest line still kept so it can let go of those dropped since. The last line,
    /// if it has no newline yet, is left out.
    /// </summary>
    /// <param name="from">Where the earlier look got to, counting from the first line ever found</param>
    /// <param name="generation">Which start the earlier look was of</param>
    /// <param name="next">Where this look gets to, for the next</param>
    /// <param name="earliestLine">The earliest line number still kept; long.MaxValue if none are</param>
    /// <returns>The lines; null if it's started again since, on a replaced or shorter file, so
    /// everything's to be taken afresh</returns>
    public FilterHit[]? Since(long from, int generation, out long next, out long earliestLine)
    {
        lock (_lock)
        {
            next = _results.Total;
            earliestLine = _results.Count > 0 ? _results[0].Line : long.MaxValue;
            return generation == _generation ? Snapshot(from, next - 1) : null;
        }
    }

    /// <summary>
    /// Copies every line kept, for a view that keeps its own copy of them, with what it needs to
    /// ask for those that come after with <see cref="Since"/>.
    /// </summary>
    /// <param name="next">Where this look gets to</param>
    /// <param name="generation">Which start this look is of</param>
    /// <returns>The lines, the last one left out if it has no newline yet</returns>
    public FilterHit[] All(out long next, out int generation)
    {
        lock (_lock)
        {
            next = _results.Total;
            generation = _generation;
            return Snapshot(0, next - 1);
        }
    }

    public void Dispose()
    {
        _stopped = true;
        _wake.Set();
    }

    private void Run()
    {
        LogFile? file = null;
        FilterScan? scan = null;
        var clock = Stopwatch.StartNew();
        try
        {
            while (!_stopped)
            {
                try
                {
                    if (file is null || scan is null)
                    {
                        file = new LogFile(_path, _encoding, _carriageReturnLines);
                        scan = new FilterScan(file, Lines, () => _stopped);
                    }
                    else if (file.ReopenIfReplaced() | file.Refresh() < scan.Offset)
                    {
                        // Another file, or a shorter one: the line numbers and offsets found so far are no use.
                        scan = new FilterScan(file, Lines, () => _stopped);
                        lock (_lock)
                        {
                            _results.Clear();
                            _partial = null;
                            _generation++;
                        }

                        Notify();
                    }

                    Look(file, scan, clock);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Gone, or can't be read just now: try again at the next look.
                }

                _wake.WaitOne(IdleMilliseconds);
            }
        }
        finally
        {
            file?.Dispose();
        }
    }

    /// <summary>
    /// Works through whatever's new in the file, passing on what it finds as it goes.
    /// </summary>
    private void Look(LogFile file, FilterScan scan, Stopwatch clock)
    {
        bool live;
        lock (_lock) live = _caughtUp;

        bool found = false;
        long length = Math.Max(1, file.Length);
        var partial = scan.Scan(
            (offset, line) =>
            {
                lock (_lock) _results.Add(new FilterHit(offset, line, live ? DateTime.Now.Ticks : 0));
                found = true;
            },
            offset =>
            {
                if (live || clock.ElapsedMilliseconds < NoticeMilliseconds) return;
                clock.Restart();
                lock (_lock) _percent = (int)Math.Min(99, offset * 100 / length);
                Notify();
            });
        if (_stopped) return;

        bool changed;
        lock (_lock)
        {
            // A last line that's still being written keeps the time it was first seen.
            if (partial is { } p) partial = p with { Arrived = _partial?.Offset == p.Offset ? _partial.Value.Arrived : live ? DateTime.Now.Ticks : 0 };
            changed = found || !live || partial != _partial;
            _partial = partial;
            _percent = 100;
            _caughtUp = true;
        }

        if (changed) Notify();
    }

    private void Notify()
    {
        if (Interlocked.Exchange(ref _noticePending, 1) == 0) _changed();
    }
}
