using Microsoft.Win32.SafeHandles;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// A log file read in place. Nothing is cached beyond one scan buffer: every question about
/// line positions is answered by reading the few kilobytes around the position asked about,
/// so memory use doesn't depend on the file's size.
/// </summary>
internal sealed unsafe class LogFile : IDisposable
{
    private const int ChunkSize = 64 * 1024;

    /// <summary>
    /// The furthest a line search will read before giving up. It only matters for files with
    /// no newlines in them (binary files, or one enormous line), where it stops a single
    /// keypress turning into a scan of the whole file.
    /// </summary>
    private const long MaxScan = 16 * 1024 * 1024;

    private readonly byte[] _scan = new byte[ChunkSize];
    private SafeFileHandle _handle;

    /// <summary>
    /// Opens the file without locking it, so whoever's writing it can keep writing, rename it or delete it.
    /// </summary>
    /// <param name="path">The file to open</param>
    public LogFile(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        _handle = Open(Path);
        Length = RandomAccess.GetLength(_handle);
    }

    public string Path { get; }

    /// <summary>
    /// Gets the length as of the last <see cref="Refresh"/>. Everything else works to this
    /// length, so a half-written line at the end isn't shown until the next poll.
    /// </summary>
    public long Length { get; private set; }

    /// <summary>
    /// Re-reads the length from the open handle.
    /// </summary>
    /// <returns>The new length</returns>
    public long Refresh() => Length = RandomAccess.GetLength(_handle);

    /// <summary>
    /// Checks whether the path now names a different file from the one that's open, which is
    /// what log rotation looks like from here, and switches to the new one if so.
    /// </summary>
    /// <returns>True if it switched files</returns>
    public bool ReopenIfReplaced()
    {
        SafeFileHandle fresh;
        try
        {
            fresh = Open(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Mid-rotation the path can briefly not exist; keep showing the old file until it's back.
            return false;
        }

        if (SameFile(_handle, fresh))
        {
            fresh.Dispose();
            return false;
        }

        _handle.Dispose();
        _handle = fresh;
        Length = RandomAccess.GetLength(_handle);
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
    /// Finds the start of the line holding the byte just before <paramref name="position"/>,
    /// which turns any byte offset (a scroll bar position, say) into a line start.
    /// </summary>
    /// <param name="position">A byte offset</param>
    /// <returns>The start of that line</returns>
    public long LineStartAt(long position) => WalkBack(Math.Min(position, Length), 1);

    /// <summary>
    /// Finds the start of the line <paramref name="count"/> lines above a given line.
    /// </summary>
    /// <param name="lineStart">The start of a line</param>
    /// <param name="count">How many lines to go back</param>
    /// <returns>The start of the earlier line, or 0 if the file starts first</returns>
    public long LinesBack(long lineStart, int count) => lineStart == 0 ? 0 : WalkBack(lineStart - 1, count);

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
            int read = Read(position, _scan.AsSpan(0, (int)Math.Min(ChunkSize, limit - position)));
            if (read == 0) break;

            var span = _scan.AsSpan(0, read);
            int consumed = 0;
            int index;
            while ((index = span[consumed..].IndexOf((byte)'\n')) >= 0)
            {
                consumed += index + 1;
                if (++found == count)
                {
                    long next = position + consumed;
                    return next < Length ? next : -1;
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
        long end = Length;
        if (end == 0) return 0;

        // A trailing newline ends the last line; it doesn't start an empty one after it.
        Span<byte> last = stackalloc byte[1];
        if (Read(end - 1, last) == 1 && last[0] == (byte)'\n') end--;

        return WalkBack(end, count);
    }

    /// <summary>
    /// Finds the byte after the <paramref name="count"/>th last newline before <paramref name="end"/>.
    /// </summary>
    /// <param name="end">Where to start searching backwards from (exclusive)</param>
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
            var span = _scan.AsSpan(0, Read(start, _scan.AsSpan(0, size)));

            int index;
            while ((index = span.LastIndexOf((byte)'\n')) >= 0)
            {
                if (++found == count) return start + index + 1;
                span = span[..index];
            }

            end = start;
        }

        return limit;
    }

    private static SafeFileHandle Open(string path) =>
        File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static bool SameFile(SafeFileHandle a, SafeFileHandle b)
    {
        BY_HANDLE_FILE_INFORMATION x, y;
        if (GetFileInformationByHandle(a.DangerousGetHandle(), &x) == 0) return false;
        if (GetFileInformationByHandle(b.DangerousGetHandle(), &y) == 0) return false;

        return x.dwVolumeSerialNumber == y.dwVolumeSerialNumber
            && x.nFileIndexHigh == y.nFileIndexHigh
            && x.nFileIndexLow == y.nFileIndexLow;
    }

    public void Dispose() => _handle.Dispose();
}
