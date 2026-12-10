namespace Lostek;

/// <summary>
/// A match found by a search.
/// </summary>
/// <param name="Start">Where it starts</param>
/// <param name="End">Where it ends (exclusive), on the same line</param>
/// <param name="Wrapped">Whether the search went round past the end (or start) of the file to find it</param>
internal readonly record struct SearchHit(TextPos Start, TextPos End, bool Wrapped);

/// <summary>
/// Searches a file line by line, forwards or backwards from a position, going round once.
/// </summary>
/// <remarks>
/// It works on a <see cref="LogFile"/> of its own and buffers of its own, so it can run on a
/// background thread while the window carries on with the file it shows. It reads a chunk at a
/// time in either direction, so even searching backwards through a large file reads it in big
/// pieces rather than a line at a time.
/// </remarks>
internal sealed class TextSearch
{
    private const int ChunkBytes = 256 * 1024;

    private readonly LogFile _file;
    private readonly Matcher _matcher;
    private readonly Func<bool> _cancelled;
    private readonly Action<long>? _progress;
    private readonly byte[] _buffer = new byte[ChunkBytes];
    private readonly char[] _decoded = new char[LineDecoder.MaxLineBytes];
    private long _scanned;

    /// <param name="file">The file, opened for this search</param>
    /// <param name="matcher">What to look for</param>
    /// <param name="cancelled">Asked between chunks whether to give up</param>
    /// <param name="progress">Told how many bytes have been searched so far, now and then</param>
    public TextSearch(LogFile file, Matcher matcher, Func<bool>? cancelled = null, Action<long>? progress = null)
    {
        _file = file;
        _matcher = matcher;
        _cancelled = cancelled ?? (() => false);
        _progress = progress;
    }

    private delegate bool LineVisitor(long lineStart, ReadOnlySpan<char> text);

    /// <summary>
    /// Finds the first match at or after a position, going round to the start of the file if
    /// there's none before the end.
    /// </summary>
    /// <param name="from">Where to start</param>
    /// <returns>The match, or null if there's none, or the search was cancelled</returns>
    public SearchHit? Forward(TextPos from)
    {
        if (from.Line >= _file.Length) from = new TextPos(0, 0);

        SearchHit? hit = null;
        EachLineForward(from.Line, (lineStart, text) =>
        {
            int start = lineStart == from.Line ? Math.Min(from.Index, text.Length) : 0;
            if (!_matcher.Next(text, start, out int s, out int l)) return false;
            hit = new SearchHit(new TextPos(lineStart, s), new TextPos(lineStart, s + l), false);
            return true;
        });
        if (hit is not null || _cancelled()) return hit;

        // Round from the top, as far as the starting line, where only matches before the start count.
        EachLineForward(0, (lineStart, text) =>
        {
            if (lineStart > from.Line) return true;
            if (!_matcher.Next(text, 0, out int s, out int l)) return lineStart == from.Line;
            if (lineStart == from.Line && s >= from.Index) return true;
            hit = new SearchHit(new TextPos(lineStart, s), new TextPos(lineStart, s + l), true);
            return true;
        });
        return _cancelled() ? null : hit;
    }

    /// <summary>
    /// Finds the last match that starts before a position, going round to the end of the file if
    /// there's none after the start.
    /// </summary>
    /// <param name="from">Where to search back from</param>
    /// <returns>The match, or null if there's none, or the search was cancelled</returns>
    public SearchHit? Backward(TextPos from)
    {
        if (from.Line >= _file.Length) from = new TextPos(_file.TailStart(1), int.MaxValue);

        SearchHit? hit = null;
        EachLineBackward(EndOf(from.Line), (lineStart, text) =>
        {
            int before = lineStart == from.Line ? from.Index : int.MaxValue;
            if (!_matcher.Previous(text, before, out int s, out int l)) return false;
            hit = new SearchHit(new TextPos(lineStart, s), new TextPos(lineStart, s + l), false);
            return true;
        });
        if (hit is not null || _cancelled()) return hit;

        // Round from the bottom, as far as the starting line, where only matches after the start count.
        EachLineBackward(_file.Length, (lineStart, text) =>
        {
            if (lineStart < from.Line) return true;
            if (!_matcher.Previous(text, int.MaxValue, out int s, out int l)) return lineStart == from.Line;
            if (lineStart == from.Line && s < from.Index) return true;
            hit = new SearchHit(new TextPos(lineStart, s), new TextPos(lineStart, s + l), true);
            return true;
        });
        return _cancelled() ? null : hit;
    }

    /// <summary>
    /// Finds where a line ends: the next line's start, or the end of the file.
    /// </summary>
    private long EndOf(long lineStart)
    {
        long next = _file.LinesForward(lineStart, 1);
        return next < 0 ? _file.Length : next;
    }

    /// <summary>
    /// Hands each line from <paramref name="offset"/> onwards to <paramref name="visit"/>, until it
    /// says to stop or the file ends.
    /// </summary>
    private void EachLineForward(long offset, LineVisitor visit)
    {
        int unit = _file.UnitSize;
        while (!_cancelled())
        {
            int read = _file.Read(offset, _buffer);
            if (read == 0) return;

            var data = _buffer.AsSpan(0, read);

            // Nothing that could match: skip every whole line in the chunk without decoding it.
            if (!_matcher.MightMatch(data, _file.Encoding) && offset + read < _file.Length)
            {
                int lastNewline = LastNewline(data);
                if (lastNewline >= 0)
                {
                    int skip = lastNewline + unit;
                    Report(skip);
                    offset += skip;
                    continue;
                }
            }

            int position = 0;
            while (position < read)
            {
                int newline = _file.IndexOfNewline(data[position..]);
                bool cutOff = newline < 0 && offset + read < _file.Length;

                // A line running past the chunk is read again from its start next time round,
                // unless it's longer than the chunk, when it's taken as far as it goes.
                if (cutOff && position > 0) break;

                int lineEnd = newline < 0 ? read : position + newline;
                long lineStart = offset + position;
                if (visit(lineStart, LineDecoder.Decode(data[position..lineEnd], _file.Encoding, _decoded))) return;

                if (cutOff)
                {
                    long next = _file.LinesForward(lineStart, 1);
                    if (next < 0) return;
                    position = (int)(next - offset);
                    break;
                }

                position = newline < 0 ? read : lineEnd + unit;
            }

            if (position <= 0) return;
            Report(position);
            offset += position;
        }
    }

    /// <summary>
    /// Hands each line that ends at or before <paramref name="end"/> to <paramref name="visit"/>,
    /// last first, until it says to stop or the file's start is reached.
    /// </summary>
    /// <param name="end">A line start, or the file's length</param>
    /// <param name="visit">Called for each line</param>
    private void EachLineBackward(long end, LineVisitor visit)
    {
        int unit = _file.UnitSize;
        var starts = new List<int>();
        while (end > 0 && !_cancelled())
        {
            // A chunk ending at a line start, from the first line that starts inside it.
            long chunkStart = Math.Max(0, end - ChunkBytes);
            chunkStart -= chunkStart % unit;
            int read = _file.Read(chunkStart, _buffer.AsSpan(0, (int)(end - chunkStart)));
            var data = _buffer.AsSpan(0, read);

            int first = 0;
            if (chunkStart > 0)
            {
                int newline = _file.IndexOfNewline(data);
                if (newline < 0 || newline + unit >= read)
                {
                    // One line longer than the chunk: take it from its own start, as far as it goes.
                    long lineStart = _file.LineStartAt(end - unit);
                    int length = _file.Read(lineStart, _buffer.AsSpan(0, (int)Math.Min(ChunkBytes, end - lineStart)));
                    var line = _buffer.AsSpan(0, length);
                    int lineNewline = _file.IndexOfNewline(line);
                    if (lineNewline >= 0) line = line[..lineNewline];
                    if (visit(lineStart, LineDecoder.Decode(line, _file.Encoding, _decoded))) return;

                    Report(end - lineStart);
                    end = lineStart;
                    continue;
                }

                first = newline + unit;
            }

            // Nothing that could match: skip the chunk's whole lines without decoding them.
            if (!_matcher.MightMatch(data[first..], _file.Encoding))
            {
                Report(read - first);
                end = chunkStart + first;
                continue;
            }

            starts.Clear();
            for (int position = first; position < read;)
            {
                starts.Add(position);
                int newline = _file.IndexOfNewline(data[position..]);
                position = newline < 0 ? read : position + newline + unit;
            }

            for (int i = starts.Count - 1; i >= 0; i--)
            {
                int lineEnd = i + 1 < starts.Count ? starts[i + 1] - unit : read;
                if (i + 1 == starts.Count && _file.IndexOfNewline(data[starts[i]..]) is int last && last >= 0) lineEnd = starts[i] + last;
                if (visit(chunkStart + starts[i], LineDecoder.Decode(data[starts[i]..lineEnd], _file.Encoding, _decoded))) return;
            }

            Report(read - first);
            end = chunkStart + first;
        }
    }

    /// <summary>
    /// Finds the last newline in some bytes, or -1. Only asked of UTF-8 files: they're the only
    /// ones a matcher can rule chunks out of.
    /// </summary>
    private static int LastNewline(ReadOnlySpan<byte> bytes) => bytes.LastIndexOf((byte)'\n');

    private void Report(long bytes)
    {
        _scanned += bytes;
        _progress?.Invoke(_scanned);
    }
}
