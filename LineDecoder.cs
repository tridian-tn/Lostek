using System.Text;
using System.Text.Unicode;

namespace Lostek;

/// <summary>
/// Turns one line's bytes into text. Shared by the view, which draws lines, and the search, which
/// runs on its own thread with its own buffer, so a character index means the same thing to both.
/// </summary>
internal static class LineDecoder
{
    /// <summary>
    /// The longest line decoded, in bytes. Anything past it isn't drawn, searched or copied.
    /// </summary>
    public const int MaxLineBytes = 16 * 1024;

    private const char ByteOrderMark = (char)0xFEFF;

    /// <summary>
    /// Decodes a line in the file's encoding. UTF-8 lines that aren't valid UTF-8 are taken as
    /// Latin-1, which suits old ANSI logs better than a row of replacement characters.
    /// </summary>
    /// <param name="bytes">The line's bytes, without its newline</param>
    /// <param name="encoding">The file's encoding</param>
    /// <param name="buffer">Where to decode to, at least <see cref="MaxLineBytes"/> long</param>
    /// <returns>The line's text, without a byte-order mark or carriage return</returns>
    public static ReadOnlySpan<char> Decode(ReadOnlySpan<byte> bytes, TextEncoding encoding, char[] buffer)
    {
        if (bytes.Length > MaxLineBytes)
        {
            // Cut on a character boundary so a long UTF-8 line doesn't stop being valid UTF-8.
            int cut = MaxLineBytes;
            if (encoding == TextEncoding.Utf8)
            {
                while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
            }

            bytes = bytes[..cut];
        }

        int count = encoding switch
        {
            TextEncoding.Utf16LittleEndian => Encoding.Unicode.GetChars(bytes, buffer),
            TextEncoding.Utf16BigEndian => Encoding.BigEndianUnicode.GetChars(bytes, buffer),
            _ when Utf8.IsValid(bytes) => Encoding.UTF8.GetChars(bytes, buffer),
            _ => Encoding.Latin1.GetChars(bytes, buffer),
        };

        var line = buffer.AsSpan(0, count);
        if (line.Length > 0 && line[0] == ByteOrderMark) line = line[1..];
        if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
        return line;
    }
}
