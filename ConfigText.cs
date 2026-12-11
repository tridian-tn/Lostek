using System.Text;

namespace Lostek;

/// <summary>
/// Reads the text of a config or session file, however it was saved, and refuses one that's too
/// big or isn't text, which is what a file looks like when something else has been saved over it.
/// </summary>
internal static class ConfigText
{
    /// <summary>
    /// The most a config file can be. Even a long list of rules or searches is a few kilobytes, so a
    /// file bigger than this is something else, like a log saved over it by mistake.
    /// </summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>
    /// Reads a file's text.
    /// </summary>
    /// <param name="path">The file</param>
    /// <param name="problem">What's wrong with it as a whole, in words, if it can't be used; null otherwise</param>
    /// <param name="maxBytes">The most it can be</param>
    /// <returns>Its text, and the encoding to write it back in; null if it's too big or isn't text</returns>
    /// <exception cref="IOException">The file can't be read</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be read</exception>
    public static (string Text, Encoding Encoding)? Read(string path, out string? problem, int maxBytes = MaxBytes)
    {
        problem = null;
        long length = new FileInfo(path).Length;
        if (length > maxBytes)
        {
            problem = $"too big to be one of Lostek's files ({Size(length)})";
            return null;
        }

        var (text, encoding) = Decode(File.ReadAllBytes(path));
        if (text.Contains('\0'))
        {
            problem = "not a text file";
            return null;
        }

        return (text, encoding);
    }

    /// <summary>
    /// Turns a file's bytes into text: by its byte-order mark if it has one; as UTF-16 if its zero
    /// bytes fall the way UTF-16 text's do; as UTF-8 if it's valid; and otherwise as ANSI, which is
    /// what an older editor saves "é" in, as one byte.
    /// </summary>
    /// <param name="bytes">The file's bytes</param>
    /// <returns>The text, and the encoding it was in</returns>
    public static (string Text, Encoding Encoding) Decode(byte[] bytes)
    {
        ReadOnlySpan<byte> data = bytes;
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return (Encoding.UTF8.GetString(data[3..]), new UTF8Encoding(true));
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return (Encoding.Unicode.GetString(data[2..]), new UnicodeEncoding(false, true));
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return (Encoding.BigEndianUnicode.GetString(data[2..]), new UnicodeEncoding(true, true));

        if (Utf16Order(data) is { } bigEndian)
        {
            var utf16 = new UnicodeEncoding(bigEndian, false);
            return (utf16.GetString(data), utf16);
        }

        var utf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
        try
        {
            return (utf8.GetString(data), new UTF8Encoding(false));
        }
        catch (DecoderFallbackException)
        {
            return (Encoding.Latin1.GetString(data), Encoding.Latin1);
        }
    }

    /// <summary>
    /// Says whether bytes look like UTF-16 without a byte-order mark: ASCII text in UTF-16 has a
    /// zero in every other byte, on the same side.
    /// </summary>
    /// <returns>True for big-endian, false for little-endian, and null if it doesn't look like UTF-16</returns>
    private static bool? Utf16Order(ReadOnlySpan<byte> data)
    {
        int pairs = 0, evenZeros = 0, oddZeros = 0;
        for (int i = 0; i + 1 < Math.Min(data.Length, 4096); i += 2)
        {
            if (data[i] == 0 && data[i + 1] == 0) continue;
            pairs++;
            if (data[i] == 0) evenZeros++;
            if (data[i + 1] == 0) oddZeros++;
        }

        if (pairs < 4) return null;
        if (oddZeros > pairs * 0.6 && evenZeros < pairs * 0.1) return false;
        if (evenZeros > pairs * 0.6 && oddZeros < pairs * 0.1) return true;
        return null;
    }

    private static string Size(long bytes) => bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : $"{bytes / 1024.0:0} KB";
}
