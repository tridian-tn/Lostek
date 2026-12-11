using System.Globalization;

namespace Lostek;

/// <summary>
/// Colours a whole line when it contains some text, ignoring case. Colours are Win32
/// COLORREFs (0x00BBGGRR); null means the view's normal colour.
/// </summary>
/// <param name="Needle">The text to look for</param>
/// <param name="Fore">The text colour</param>
/// <param name="Back">The background colour</param>
internal readonly record struct HighlightRule(string Needle, uint? Fore, uint? Back)
{
    /// <summary>
    /// Matches against decoded text rather than bytes, so a rule works the same whatever
    /// encoding the file's in.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <returns>True if the line contains the rule's text</returns>
    public bool Matches(ReadOnlySpan<char> line) => line.Contains(Needle, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The highlight rules file.
/// </summary>
internal sealed class HighlightRules : ConfigFile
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

    public HighlightRules()
        : base("highlight.txt", DefaultText)
    {
        Load();
    }

    public HighlightRule[] Rules { get; private set; } = [];

    /// <summary>
    /// Turns rules text into rules, skipping blank lines and comments.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">The number of lines that weren't comments but couldn't be read</param>
    /// <returns>The rules, in file order</returns>
    public static HighlightRule[] Parse(string text, out int badLines)
    {
        var bad = new List<int>();
        var rules = Parse(text, bad);
        badLines = bad.Count;
        return rules;
    }

    /// <summary>
    /// Turns rules text into rules, skipping blank lines and comments.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">Given the number, from 1, of each line that wasn't a comment but couldn't be read</param>
    /// <returns>The rules, in file order</returns>
    public static HighlightRule[] Parse(string text, List<int> badLines)
    {
        var rules = new List<HighlightRule>();
        string[] lines = text.Split('\n');
        for (int number = 1; number <= lines.Length; number++)
        {
            string line = lines[number - 1].Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            string[] parts = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && TryParseColour(parts[0], out uint? back) && TryParseColour(parts[1], out uint? fore))
            {
                rules.Add(new HighlightRule(parts[2], fore, back));
            }
            else
            {
                badLines.Add(number);
            }
        }

        return [.. rules];
    }

    protected override void Apply(string text)
    {
        var bad = new List<int>();
        Rules = Parse(text, bad);
        BadLines = bad;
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
