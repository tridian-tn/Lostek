using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// How a file's text is stored. UTF-8 also covers ASCII and ANSI: their newlines are the same
/// single byte, and the view decides how to show the other bytes.
/// </summary>
internal enum TextEncoding
{
    Utf8,
    Utf16LittleEndian,
    Utf16BigEndian,
}

/// <summary>
/// Names for encodings: short ones for files, and longer ones to show.
/// </summary>
internal static class TextEncodings
{
    /// <summary>
    /// Gets an encoding's name as it's written in a session file.
    /// </summary>
    public static string Name(TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf16LittleEndian => "utf-16le",
        TextEncoding.Utf16BigEndian => "utf-16be",
        _ => "utf-8",
    };

    /// <summary>
    /// Reads an encoding's name as written by <see cref="Name"/>.
    /// </summary>
    /// <returns>The encoding, or null for a name it doesn't know</returns>
    public static TextEncoding? Parse(string name) => name.Trim().ToLowerInvariant() switch
    {
        "utf-8" => TextEncoding.Utf8,
        "utf-16le" => TextEncoding.Utf16LittleEndian,
        "utf-16be" => TextEncoding.Utf16BigEndian,
        _ => null,
    };

    /// <summary>
    /// Gets an encoding's name as it's shown.
    /// </summary>
    public static string Label(TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf16LittleEndian => "UTF-16 LE",
        TextEncoding.Utf16BigEndian => "UTF-16 BE",
        _ => Strings.EncodingUtf8OrAnsi,
    };
}

/// <summary>
/// A log file read in place. Nothing is cached beyond one scan buffer: every question about
/// line positions is answered by reading the few kilobytes around the position asked about,
/// so memory use doesn't depend on the file's size.
/// </summary>
/// <remarks>
/// In UTF-16 files every offset this hands out is even, so a newline is always found as a
/// whole character and never as a stray 0x0A byte inside some other character.
/// <para>
/// A newline is a line feed, with or without a carriage return before it, unless the file's
/// lines end in a carriage return alone, as old Mac files' do: then it's the carriage return.
/// </para>
/// </remarks>
internal sealed unsafe class LogFile : IDisposable
{
    private const int ChunkSize = 64 * 1024;
    private const int SniffSize = 4096;

    /// <summary>
    /// The furthest a line search will read before giving up. It only matters for files with
    /// no newlines in them (binary files, or one enormous line), where it stops a single
    /// keypress turning into a scan of the whole file.
    /// </summary>
    private const long MaxScan = 16 * 1024 * 1024;

    private readonly byte[] _scan = new byte[ChunkSize];
    private SafeFileHandle _handle;
    private long _rawLength = -1;
    private bool _encodingKnown;
    private bool _lineEndKnown;

    // How another LogFile on the same file found its lines end, to go by until the file's
    // replaced or cut short, so the two split lines the same way.
    private bool? _givenLineEnd;

    // The start of the text, once there's this much of it, to tell when the file's been cut back
    // and written again between two looks, which its length alone can't always show.
    private const int HeadSize = 256;
    private byte[]? _head;

    /// <summary>
    /// Opens the file without locking it, so whoever's writing it can keep writing, rename it or delete it.
    /// </summary>
    /// <param name="path">The file to open</param>
    /// <param name="encoding">The encoding to read it in; null to work it out</param>
    /// <param name="carriageReturnLines">Whether its lines end in a carriage return alone, as another
    /// LogFile on it found; null to work it out</param>
    public LogFile(string path, TextEncoding? encoding = null, bool? carriageReturnLines = null)
    {
        Path = System.IO.Path.GetFullPath(path);
        ChosenEncoding = encoding;
        _givenLineEnd = carriageReturnLines;
        _handle = Open(Path);
        Refresh();
    }

    public string Path { get; }

    public TextEncoding Encoding { get; private set; }

    /// <summary>
    /// Gets the encoding chosen by hand, which is used whatever the file looks like; null when
    /// it's worked out from the file.
    /// </summary>
    public TextEncoding? ChosenEncoding { get; private set; }

    /// <summary>
    /// Reads the file in a given encoding from now on, or goes back to working it out. Offsets
    /// handed out before may not be line starts any more, or even whole characters.
    /// </summary>
    /// <param name="encoding">The encoding; null to work it out from the file</param>
    public void ChooseEncoding(TextEncoding? encoding)
    {
        ChosenEncoding = encoding;
        _encodingKnown = false;
        _givenLineEnd = null;
        _rawLength = -1;
        Refresh();
    }

    /// <summary>
    /// Gets whether the path found no file at the last check. What was last read stays on show.
    /// </summary>
    public bool IsMissing { get; private set; }

    /// <summary>
    /// Gets whether lines end in a carriage return alone, as old Mac files' do, rather than in a
    /// line feed.
    /// </summary>
    public bool CarriageReturnLines { get; private set; }

    /// <summary>
    /// Gets <see cref="CarriageReturnLines"/> once it's been settled, to hand to another LogFile
    /// on the same file; null while it's still waiting for a line end to go by.
    /// </summary>
    public bool? SettledCarriageReturnLines => _lineEndKnown ? CarriageReturnLines : null;

    /// <summary>
    /// Gets the number of bytes in one character unit: 1 for UTF-8, 2 for UTF-16.
    /// </summary>
    public int UnitSize => Encoding == TextEncoding.Utf8 ? 1 : 2;

    /// <summary>
    /// Gets the length of the text as of the last <see cref="Refresh"/>. A run of nulls at the
    /// end isn't counted: some loggers (IIS, for one) make the file bigger in advance and then
    /// write over the nulls, and until they do there's nothing there to show.
    /// </summary>
    public long Length { get; private set; }

    /// <summary>
    /// Re-reads the length from the open handle, and finds where the text ends.
    /// </summary>
    /// <returns>The new length</returns>
    public long Refresh()
    {
        long raw = RandomAccess.GetLength(_handle);
        if (raw < Length)
        {
            _givenLineEnd = null;
            _head = null;
        }

        if (!_encodingKnown || raw < Length) DetectEncoding(raw);

        if (raw != _rawLength)
        {
            // The file's size changed (or this is the first look), so work back from its new end.
            _rawLength = raw;
            Length = TextEndBefore(raw);
        }
        else if (Length < raw)
        {
            // Same size but there's padding: text may have been written over some of it.
            Length = TextEndAfter(Length, raw);
        }

        // From the text, now its end is known: not from any nulls after it.
        if (!_lineEndKnown) DetectLineEnd();
        if (_head is null && Length >= HeadSize) _head = _scan.AsSpan(0, RandomAccess.Read(_handle, _scan.AsSpan(0, HeadSize), 0)).ToArray();
        return Length;
    }

    /// <summary>
    /// Checks whether the path now names a different file from the one that's open, which is
    /// what log rotation looks like from here, and switches to the new one if so. A file that's
    /// been cut back and written again since the last look, as copytruncate rotation does, is
    /// read afresh too: under a busy writer it can be past its old length by the next look.
    /// </summary>
    /// <returns>True if it switched files, or the text starts again</returns>
    public bool ReopenIfReplaced()
    {
        SafeFileHandle fresh;
        try
        {
            fresh = Open(Path);
            IsMissing = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Mid-rotation the path can briefly not exist; keep showing the old file until it's back.
            IsMissing = e is FileNotFoundException or DirectoryNotFoundException;
            return false;
        }

        if (SameFile(_handle, fresh))
        {
            fresh.Dispose();
            if (!Rewritten()) return false;
        }
        else
        {
            _handle.Dispose();
            _handle = fresh;
        }

        _rawLength = -1;
        _encodingKnown = false;
        _givenLineEnd = null;
        _head = null;
        Length = 0;
        Refresh();
        return true;
    }

    /// <summary>
    /// Reads bytes from the file, never past <see cref="Length"/>.
    /// </summary>
    /// <param name="offset">Where to start reading</param>
    /// <param name="buffer">Where to put the bytes</param>
    /// <returns>The number of bytes read</returns>
    public int Read(long offset, Span<byte> buffer)
    {
        long available = Length - offset;
        if (available <= 0) return 0;
        if (buffer.Length > available) buffer = buffer[..(int)available];
        return RandomAccess.Read(_handle, buffer, offset);
    }

    /// <summary>
    /// Finds the first newline in bytes read from a line start (or any offset this class handed out).
    /// </summary>
    /// <param name="bytes">The bytes to search</param>
    /// <returns>The newline's byte offset within <paramref name="bytes"/>, or -1</returns>
    public int IndexOfNewline(ReadOnlySpan<byte> bytes)
    {
        if (Encoding == TextEncoding.Utf8) return bytes.IndexOf(NewlineByte);

        int index = MemoryMarshal.Cast<byte, char>(bytes).IndexOf(NewlineUnit);
        return index < 0 ? -1 : index * 2;
    }

    /// <summary>
    /// Counts the newlines in bytes that start at a line start (or any offset this class handed out).
    /// </summary>
    /// <param name="bytes">The bytes to count in</param>
    /// <returns>How many newlines there are</returns>
    public int CountNewlines(ReadOnlySpan<byte> bytes)
    {
        if (Encoding == TextEncoding.Utf8) return bytes.Count(NewlineByte);
        return MemoryMarshal.Cast<byte, char>(bytes).Count(NewlineUnit);
    }

    /// <summary>
    /// Finds the start of the line holding the character just before <paramref name="position"/>,
    /// which turns any byte offset (a scroll bar position, say) into a line start.
    /// </summary>
    /// <param name="position">A byte offset</param>
    /// <returns>The start of that line</returns>
    public long LineStartAt(long position) => WalkBack(AlignDown(Math.Min(position, Length)), 1);

    /// <summary>
    /// Finds the start of the line <paramref name="count"/> lines above a given line.
    /// </summary>
    /// <param name="lineStart">The start of a line</param>
    /// <param name="count">How many lines to go back</param>
    /// <returns>The start of the earlier line, or 0 if the file starts first</returns>
    public long LinesBack(long lineStart, int count) => lineStart == 0 ? 0 : WalkBack(lineStart - UnitSize, count);

    /// <summary>
    /// Finds the start of the line <paramref name="count"/> lines below a given line.
    /// </summary>
    /// <param name="lineStart">The start of a line</param>
    /// <param name="count">How many lines to go forward</param>
    /// <returns>The start of the later line, or -1 if the file ends first</returns>
    public long LinesForward(long lineStart, int count)
    {
        long position = lineStart;
        long limit = Math.Min(Length, lineStart + MaxScan * count);
        int found = 0;
        while (position < limit)
        {
            int read = ReadOrNothing(position, _scan.AsSpan(0, (int)Math.Min(ChunkSize, limit - position)));
            if (read == 0) break;

            var span = _scan.AsSpan(0, read);
            int consumed = 0;
            int index;
            while ((index = IndexOfNewline(span[consumed..])) >= 0)
            {
                consumed += index + UnitSize;
                if (++found == count)
                {
                    long next = position + consumed;
                    return next + UnitSize <= Length ? next : -1;
                }
            }

            position += read;
        }

        // A line longer than the scan limit: step into the middle of it rather than not moving.
        return limit < Length ? limit : -1;
    }

    /// <summary>
    /// Finds the start of the topmost line when the last <paramref name="count"/> lines are on screen.
    /// </summary>
    /// <param name="count">How many lines fit on screen</param>
    /// <returns>The start of that line</returns>
    public long TailStart(int count)
    {
        long end = AlignDown(Length);
        if (end == 0) return 0;

        // A trailing newline ends the last line; it doesn't start an empty one after it.
        Span<byte> last = stackalloc byte[2];
        int unit = UnitSize;
        if (ReadOrNothing(end - unit, last[..unit]) == unit && IndexOfNewline(last[..unit]) == 0) end -= unit;

        return WalkBack(end, count);
    }

    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// Reads bytes for finding lines, as scrolling does: if the file can't be read just now, as
    /// when a network share's gone, it's as if there was nothing there, and the view stays put
    /// rather than the error ending the app.
    /// </summary>
    /// <param name="offset">Where to start reading</param>
    /// <param name="buffer">Where to put the bytes</param>
    /// <returns>The number of bytes read; 0 if they couldn't be</returns>
    private int ReadOrNothing(long offset, Span<byte> buffer)
    {
        try
        {
            return Read(offset, buffer);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private byte NewlineByte => CarriageReturnLines ? (byte)'\r' : (byte)'\n';

    /// <summary>
    /// Gets the newline character as it sits in memory after a UTF-16 file's bytes are cast to
    /// chars.
    /// </summary>
    private char NewlineUnit => Unit(CarriageReturnLines ? '\r' : '\n');

    /// <summary>
    /// Gets a character as it sits in memory after a UTF-16 file's bytes are cast to chars.
    /// Windows is little-endian, so in a big-endian file it comes out byte-swapped.
    /// </summary>
    private char Unit(char c) => Encoding == TextEncoding.Utf16BigEndian ? (char)((c << 8) | (c >> 8)) : c;

    private long AlignDown(long position) => position & ~(long)(UnitSize - 1);

    /// <summary>
    /// Finds the character after the <paramref name="count"/>th last newline before <paramref name="end"/>.
    /// </summary>
    /// <param name="end">Where to start searching backwards from (exclusive, and aligned)</param>
    /// <param name="count">Which newline, counting back from the end, to stop at</param>
    /// <returns>The offset just after that newline, or 0 if there aren't that many</returns>
    private long WalkBack(long end, int count)
    {
        long limit = Math.Max(0, end - MaxScan * count);
        int found = 0;
        while (end > limit)
        {
            int size = (int)Math.Min(ChunkSize, end - limit);
            long start = end - size;
            var span = _scan.AsSpan(0, ReadOrNothing(start, _scan.AsSpan(0, size)));

            int index;
            while ((index = LastIndexOfNewline(span)) >= 0)
            {
                if (++found == count) return start + index + UnitSize;
                span = span[..index];
            }

            end = start;
        }

        return limit;
    }

    /// <summary>
    /// Finds the last newline in bytes that start at a line start (or any offset this class handed out).
    /// </summary>
    /// <param name="bytes">The bytes to search</param>
    /// <returns>The newline's byte offset within <paramref name="bytes"/>, or -1</returns>
    public int LastIndexOfNewline(ReadOnlySpan<byte> bytes)
    {
        if (Encoding == TextEncoding.Utf8) return bytes.LastIndexOf(NewlineByte);

        int index = MemoryMarshal.Cast<byte, char>(bytes).LastIndexOf(NewlineUnit);
        return index < 0 ? -1 : index * 2;
    }

    /// <summary>
    /// Finds where the text ends by skipping back over any nulls at the end of the file.
    /// </summary>
    /// <param name="raw">The file's size on disk</param>
    /// <returns>The offset just after the last character that isn't a null</returns>
    private long TextEndBefore(long raw)
    {
        long end = raw;
        while (end > 0)
        {
            int size = (int)Math.Min(ChunkSize, end);
            long start = end - size;
            int read = RandomAccess.Read(_handle, _scan.AsSpan(0, size), start);
            int index = _scan.AsSpan(0, read).LastIndexOfAnyExcept((byte)0);
            if (index >= 0) return AlignUp(start + index + 1, raw);
            end = start;
        }

        return 0;
    }

    /// <summary>
    /// Finds how far text has been written into the padding after <paramref name="from"/>,
    /// stopping at the first chunk that's still all nulls.
    /// </summary>
    /// <param name="from">The current end of the text</param>
    /// <param name="raw">The file's size on disk</param>
    /// <returns>The new end of the text</returns>
    private long TextEndAfter(long from, long raw)
    {
        long end = from;
        long position = from;
        while (position < raw)
        {
            int read = RandomAccess.Read(_handle, _scan.AsSpan(0, (int)Math.Min(ChunkSize, raw - position)), position);
            if (read == 0) break;

            int index = _scan.AsSpan(0, read).LastIndexOfAnyExcept((byte)0);
            if (index < 0) break;

            end = position + index + 1;
            position += read;
        }

        return AlignUp(end, raw);
    }

    /// <summary>
    /// Rounds a text end up to a whole character, so the last UTF-16 character isn't cut in half
    /// when its second byte happens to be a zero.
    /// </summary>
    private long AlignUp(long position, long raw) => Math.Min(raw, AlignDown(position + UnitSize - 1));

    /// <summary>
    /// Works out the encoding from a byte-order mark, or failing that from where the zero bytes
    /// fall: ASCII text in UTF-16 has a zero in every other byte.
    /// </summary>
    /// <param name="raw">The file's size on disk</param>
    private void DetectEncoding(long raw)
    {
        // A different encoding, or a different file, may end its lines differently too.
        _lineEndKnown = false;

        if (ChosenEncoding is { } chosen)
        {
            Encoding = chosen;
            _encodingKnown = true;
            return;
        }

        Encoding = TextEncoding.Utf8;
        int read = RandomAccess.Read(_handle, _scan.AsSpan(0, (int)Math.Min(SniffSize, raw)), 0);
        var sample = _scan.AsSpan(0, read);

        // Wait for some text before deciding, or an empty file would be stuck as UTF-8.
        _encodingKnown = sample.ContainsAnyExcept((byte)0);
        if (!_encodingKnown) return;

        if (sample.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            Encoding = TextEncoding.Utf16LittleEndian;
            return;
        }

        if (sample.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            Encoding = TextEncoding.Utf16BigEndian;
            return;
        }

        int pairs = 0, evenZeros = 0, oddZeros = 0;
        for (int i = 0; i + 1 < sample.Length; i += 2)
        {
            if (sample[i] == 0 && sample[i + 1] == 0) continue;
            pairs++;
            if (sample[i] == 0) evenZeros++;
            if (sample[i + 1] == 0) oddZeros++;
        }

        if (pairs < 4) return;
        if (oddZeros > pairs * 0.6 && evenZeros < pairs * 0.1) Encoding = TextEncoding.Utf16LittleEndian;
        else if (evenZeros > pairs * 0.6 && oddZeros < pairs * 0.1) Encoding = TextEncoding.Utf16BigEndian;
    }

    /// <summary>
    /// Works out how lines end from the start of the text: in a carriage return alone if there
    /// are carriage returns but no line feeds. It waits until there's a line end to go by, or
    /// more text than it looks at, and goes with line feeds then.
    /// </summary>
    private void DetectLineEnd()
    {
        if (_givenLineEnd is { } given)
        {
            CarriageReturnLines = given;
            _lineEndKnown = true;
            return;
        }

        CarriageReturnLines = false;
        int read = Read(0, _scan.AsSpan(0, ChunkSize));
        var sample = _scan.AsSpan(0, (int)AlignDown(read));

        // A carriage return at the end of the text may be half a Windows line end, with its line
        // feed still to be written, so it's not counted.
        int unit = UnitSize;
        var settled = sample.Length > 0 ? sample[..^unit] : sample;
        bool lineFeed, carriageReturn;
        if (Encoding == TextEncoding.Utf8)
        {
            lineFeed = sample.Contains((byte)'\n');
            carriageReturn = settled.Contains((byte)'\r');
        }
        else
        {
            lineFeed = MemoryMarshal.Cast<byte, char>(sample).Contains(Unit('\n'));
            carriageReturn = MemoryMarshal.Cast<byte, char>(settled).Contains(Unit('\r'));
        }

        CarriageReturnLines = carriageReturn && !lineFeed;
        _lineEndKnown = lineFeed || carriageReturn || Length > ChunkSize;
    }

    private static SafeFileHandle Open(string path) =>
        File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>
    /// Says whether the start of the text isn't what it was when there was first enough of it.
    /// </summary>
    private bool Rewritten()
    {
        if (_head is null) return false;

        Span<byte> now = stackalloc byte[HeadSize];
        try
        {
            return !now[..RandomAccess.Read(_handle, now, 0)].SequenceEqual(_head);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static bool SameFile(SafeFileHandle a, SafeFileHandle b)
    {
        // Some network drives can't say; then it's taken as the same file, rather than every look
        // seeming to find a new one and starting the view again.
        BY_HANDLE_FILE_INFORMATION x, y;
        if (GetFileInformationByHandle(a.DangerousGetHandle(), &x) == 0) return true;
        if (GetFileInformationByHandle(b.DangerousGetHandle(), &y) == 0) return true;

        return x.dwVolumeSerialNumber == y.dwVolumeSerialNumber
            && x.nFileIndexHigh == y.nFileIndexHigh
            && x.nFileIndexLow == y.nFileIndexLow;
    }
}
