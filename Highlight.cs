using System.Globalization;
using System.Text;

namespace Lostek;

/// <summary>
/// Colours a whole line when it contains some text, ignoring ASCII case. Colours are Win32
/// COLORREFs (0x00BBGGRR); null means the view's normal colour.
/// </summary>
/// <param name="Needle">The text to look for, as UTF-8</param>
/// <param name="Fore">The text colour</param>
/// <param name="Back">The background colour</param>
internal readonly record struct HighlightRule(byte[] Needle, uint? Fore, uint? Back)
{
    public bool Matches(ReadOnlySpan<byte> line)
    {
        var needle = Needle.AsSpan();
        int first = needle[0] | 0x20;
        for (int i = 0; i <= line.Length - needle.Length; i++)
        {
            if ((line[i] | 0x20) == first && EqualsIgnoreAsciiCase(line.Slice(i, needle.Length), needle)) return true;
        }

        return false;
    }

    /// <summary>
    /// Compares bytes, treating ASCII letters as equal whatever their case. Anything else,
    /// including UTF-8 sequences, has to match exactly.
    /// </summary>
    private static bool EqualsIgnoreAsciiCase(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (int i = 0; i < a.Length; i++)
        {
            int x = a[i], y = b[i];
            if (x == y) continue;

            int lower = x | 0x20;
            if (lower != (y | 0x20) || lower < 'a' || lower > 'z') return false;
        }

        return true;
    }
}

/// <summary>
/// The highlight rules file: a plain text file the user edits, read again whenever it's saved.
/// </summary>
internal sealed class HighlightRules
{
    /// <summary>
    /// What a new rules file starts with. It's also used as-is when the file can't be read or written.
    /// </summary>
    public const string DefaultText =
        """
        # Lostek highlight rules
        #
        # One rule per line: background, foreground, then the text to look for.
        # Colours are RRGGBB hex (a leading # is fine), or - for the normal colour.
        # The text is matched anywhere in the line, ignoring case, and can contain spaces.
        # The first rule that matches a line wins.
        #
        # Save this file and Lostek picks the change up straight away.

        FFC8C8  -       error
        FFC8C8  -       exception
        C02020  FFFFFF  fatal
        FFF0AA  -       warn

        """;

    private DateTime _lastWrite;

    public HighlightRules(string path)
    {
        Path = path;
        Rules = Parse(DefaultText, out _);
        EnsureExists();
        Reload();
    }

    public string Path { get; }

    public HighlightRule[] Rules { get; private set; }

    /// <summary>
    /// Gets the number of lines in the file that couldn't be read as rules, so the window can say so.
    /// </summary>
    public int BadLines { get; private set; }

    /// <summary>
    /// The rules file in the user's roaming profile.
    /// </summary>
    public static string DefaultPath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lostek", "highlight.txt");

    /// <summary>
    /// Reads the file again if it's been saved since it was last read.
    /// </summary>
    /// <returns>True if the rules changed</returns>
    public bool ReloadIfChanged()
    {
        DateTime lastWrite;
        try
        {
            lastWrite = File.GetLastWriteTimeUtc(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return lastWrite != _lastWrite && Reload();
    }

    /// <summary>
    /// Turns rules text into rules, skipping blank lines and comments.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">The number of lines that weren't comments but couldn't be read</param>
    /// <returns>The rules, in file order</returns>
    public static HighlightRule[] Parse(string text, out int badLines)
    {
        var rules = new List<HighlightRule>();
        badLines = 0;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            string[] parts = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && TryParseColour(parts[0], out uint? back) && TryParseColour(parts[1], out uint? fore))
            {
                rules.Add(new HighlightRule(Encoding.UTF8.GetBytes(parts[2]), fore, back));
            }
            else
            {
                badLines++;
            }
        }

        return [.. rules];
    }

    private bool Reload()
    {
        try
        {
            _lastWrite = File.GetLastWriteTimeUtc(Path);
            Rules = Parse(File.ReadAllText(Path), out int badLines);
            BadLines = badLines;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The editor may still have the file open mid-save; the next poll tries again.
            _lastWrite = default;
            return false;
        }
    }

    private void EnsureExists()
    {
        try
        {
            if (File.Exists(Path)) return;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, DefaultText.ReplaceLineEndings("\r\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep the built-in defaults.
        }
    }

    /// <summary>
    /// Reads an RRGGBB colour into a COLORREF, or - for the normal colour.
    /// </summary>
    private static bool TryParseColour(string text, out uint? colour)
    {
        colour = null;
        if (text == "-") return true;

        var hex = text.AsSpan().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb)) return false;

        colour = ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | (rgb >> 16);
        return true;
    }
}
