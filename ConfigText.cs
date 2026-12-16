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
    /// <param name="problem">What's wrong with it as a whole, if it can't be used; null otherwise</param>
    /// <param name="maxBytes">The most it can be</param>
    /// <returns>Its text, and the encoding to write it back in; null if it's too big or isn't text</returns>
    /// <exception cref="IOException">The file can't be read</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be read</exception>
    public static (string Text, Encoding Encoding)? Read(string path, out ConfigProblem? problem, int maxBytes = MaxBytes)
    {
        problem = null;
        long length = new FileInfo(path).Length;
        if (length > maxBytes)
        {
            problem = new ConfigProblem(TooBig: true, length);
            return null;
        }

        var (text, encoding) = Decode(File.ReadAllBytes(path));
        if (text.Contains('\0'))
        {
            problem = new ConfigProblem(TooBig: false, length);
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

    /// <summary>
    /// Writes a file's text in one go: to a file beside it first, which then takes its place, so a
    /// crash or a full disk part way through leaves the old file as it was rather than cut short.
    /// </summary>
    /// <param name="path">The file</param>
    /// <param name="text">Its text</param>
    /// <param name="encoding">The encoding to write it in; null for UTF-8. ANSI that can't hold
    /// every character, such as a rule added in Chinese to a file saved in ANSI, is written as
    /// UTF-8 instead, rather than losing them to question marks</param>
    /// <exception cref="IOException">The file can't be written</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be written</exception>
    public static void Write(string path, string text, Encoding? encoding = null)
    {
        if (encoding?.CodePage == Encoding.Latin1.CodePage && text.AsSpan().ContainsAnyExceptInRange('\0', '\u00FF')) encoding = null;

        // One of this process's own, so another Lostek saving the same file can't write over it.
        string temporary = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            File.WriteAllText(temporary, text, encoding ?? new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What went wrong is what's reported, not anything that goes wrong tidying up after it.
            try
            {
                File.Delete(temporary);
            }
            catch (Exception tidying) when (tidying is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }
}

/// <summary>
/// Why a config file couldn't be used at all.
/// </summary>
/// <param name="TooBig">Whether it's too big; otherwise it isn't text</param>
/// <param name="Bytes">How big it is</param>
internal readonly record struct ConfigProblem(bool TooBig, long Bytes)
{
    /// <summary>
    /// Gets the file's size, to the nearest megabyte or kilobyte, for saying it's too big.
    /// </summary>
    public string Size => Bytes >= 1L << 20
        ? string.Format(Strings.SizeMegabytes, (Bytes / (double)(1L << 20)).ToString("0"))
        : string.Format(Strings.SizeKilobytes, (Bytes / 1024.0).ToString("0"));
}
