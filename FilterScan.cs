namespace Lostek;

/// <summary>
/// A line the filter lets through.
/// </summary>
/// <param name="Offset">Where the line starts</param>
/// <param name="Line">Its line number, counting from 0</param>
/// <param name="Arrived">When it was seen arriving, in ticks of local time; 0 for a line that was already there</param>
internal readonly record struct FilterHit(long Offset, long Line, long Arrived);

/// <summary>
/// Works through a file line by line from where it last got to, counting lines as it goes and
/// passing on the ones a <see cref="LineFilter"/> lets through.
/// </summary>
/// <remarks>
/// Lines are counted by their newlines, which is quick even where nothing matches: a chunk the
/// matcher rules out is counted and skipped without being decoded. A last line with no newline yet
/// is looked at but not passed over, because more of it may still be on its way: it's handed back
/// as it stands, and looked at again next time.
/// </remarks>
internal sealed class FilterScan
{
    private const int ChunkBytes = 256 * 1024;

    private readonly LogFile _file;
    private readonly LineFilter _filter;
    private readonly Func<bool> _cancelled;
    private readonly LineDecode _decode;
    private readonly byte[] _buffer = new byte[ChunkBytes];
    private readonly char[] _decoded = new char[LineDecoder.MaxLineBytes];

    /// <param name="file">The file, opened for this scan</param>
    /// <param name="filter">Which lines to pass on</param>
    /// <param name="cancelled">Asked between chunks whether to give up</param>
    public FilterScan(LogFile file, LineFilter filter, Func<bool>? cancelled = null)
    {
        _file = file;
        _filter = filter;
        _cancelled = cancelled ?? (() => false);
        _decode = bytes => LineDecoder.Decode(bytes, _file.Encoding, _decoded);
    }

    /// <param name="file">The file, opened for this scan</param>
    /// <param name="matcher">What to look for</param>
    /// <param name="exclude">Pass on the lines that don't match, rather than the ones that do</param>
    /// <param name="cancelled">Asked between chunks whether to give up</param>
    public FilterScan(LogFile file, Matcher matcher, bool exclude, Func<bool>? cancelled = null)
        : this(file, LineFilter.For(matcher, exclude), cancelled)
    {
    }

    /// <summary>
    /// Gets where the next line to look at starts.
    /// </summary>
    public long Offset { get; private set; }

    /// <summary>
    /// Gets the number of the line at <see cref="Offset"/>, counting from 0.
    /// </summary>
    public long Line { get; private set; }

    /// <summary>
    /// Looks at every whole line from <see cref="Offset"/> to the end of the file.
    /// </summary>
    /// <param name="hit">Given the start and number of each line that passes</param>
    /// <param name="progress">Told how far it's got, after each chunk</param>
    /// <returns>The last line, if it has no newline yet and passes; null otherwise, or if cancelled</returns>
    public FilterHit? Scan(Action<long, long> hit, Action<long>? progress = null)
    {
        int unit = _file.UnitSize;
        while (!_cancelled())
        {
            int read = _file.Read(Offset, _buffer);
            if (read == 0) return null;

            var data = _buffer.AsSpan(0, read);
            bool reachesEnd = Offset + read >= _file.Length;

            // Nothing in the chunk can pass, so its whole lines can be counted and skipped without
            // decoding them.
            if (_filter.NoneCanPass(data, _file.Encoding))
            {
                int last = _file.LastIndexOfNewline(data);
                if (last >= 0)
                {
                    Line += _file.CountNewlines(data[..last]) + 1;
                    Offset += last + unit;
                    progress?.Invoke(Offset);
                    continue;
                }

                if (reachesEnd) return null;
            }

            int position = 0;
            while (position < read)
            {
                // Each line can take a regex a while, so stopping's checked for every line.
                if (_cancelled()) return null;

                int newline = _file.IndexOfNewline(data[position..]);
                if (newline >= 0)
                {
                    if (Passes(data.Slice(position, newline))) hit(Offset + position, Line);
                    Line++;
                    position += newline + unit;
                    continue;
                }

                // A line running past the chunk is read again from its start next time round.
                if (position > 0) break;

                bool passes = Passes(data);
                if (reachesEnd) return passes ? new FilterHit(Offset, Line, 0) : null;

                // A line longer than the chunk: it's judged on as much as fits, and the rest skipped.
                long next = _file.LinesForward(Offset, 1);
                if (next < 0) return passes ? new FilterHit(Offset, Line, 0) : null;

                if (passes) hit(Offset, Line);
                Line++;
                Offset = next;
                break;
            }

            Offset += position;
            progress?.Invoke(Offset);
        }

        return null;
    }

    /// <summary>
    /// Says whether a line passes, settling it from its bytes where it can, which is far quicker
    /// than decoding it.
    /// </summary>
    /// <param name="line">The line's bytes, without its newline</param>
    /// <returns>Whether it passes</returns>
    private bool Passes(ReadOnlySpan<byte> line) => _filter.Passes(line, _file.Encoding, _decode);
}
