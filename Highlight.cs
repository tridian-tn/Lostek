using System.Globalization;
using System.Text.RegularExpressions;

namespace Lostek;

/// <summary>
/// Colours a whole line when it contains some text or matches a regular expression (or, inverted,
/// when it doesn't), and can draw it bold, italic, underlined or struck through. Colours are Win32
/// COLORREFs (0x00BBGGRR); null means the view's normal colour.
/// </summary>
/// <param name="Needle">The text to look for, or the regular expression</param>
/// <param name="Fore">The text colour</param>
/// <param name="Back">The background colour</param>
/// <param name="MatchCase">Whether case has to match; otherwise it's ignored</param>
/// <param name="Invert">Whether the rule's for the lines that don't contain the text</param>
/// <param name="Bold">Whether to draw the line in bold</param>
/// <param name="Italic">Whether to draw the line in italic</param>
/// <param name="Underline">Whether to underline the line</param>
/// <param name="Strikeout">Whether to strike the line through</param>
/// <param name="IsRegex">Whether <paramref name="Needle"/> is a regular expression rather than plain text</param>
internal readonly record struct HighlightRule(string Needle, uint? Fore, uint? Back, bool MatchCase = false, bool Invert = false, bool Bold = false, bool Italic = false, bool Underline = false, bool Strikeout = false, bool IsRegex = false)
{
    /// <summary>
    /// How long a rule's regex gets on one line before it's taken as not matching. It's short, as
    /// every line on screen is matched each time the log's drawn: a pattern that backtracks
    /// without end slows drawing down rather than stopping it.
    /// </summary>
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(20);

    // Regexes already made, by pattern and whether case matters; null for a broken pattern.
    private static readonly Dictionary<(string Pattern, bool MatchCase), Regex?> Made = [];
    private static readonly Lock MadeLock = new();

    // Patterns that have run out of time on a line, by whether case matters and the pattern, kept
    // apart from those made so they stay out when that's cleared.
    private static readonly HashSet<string> TimedOut = [];

    /// <summary>
    /// Gets how the rule's lines are drawn, for picking the font.
    /// </summary>
    public TextStyle Style =>
        (Bold ? TextStyle.Bold : 0) | (Italic ? TextStyle.Italic : 0) | (Underline ? TextStyle.Underline : 0) | (Strikeout ? TextStyle.Strikeout : 0);

    /// <summary>
    /// Matches against decoded text rather than bytes, so a rule works the same whatever
    /// encoding the file's in.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <returns>True if the rule colours the line</returns>
    public bool Matches(ReadOnlySpan<char> line)
    {
        if (!IsRegex) return line.Contains(Needle, MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) != Invert;

        // A broken pattern, or one that takes too long, colours nothing, inverted or not.
        if (RegexFor(Needle, MatchCase) is not { } regex) return false;
        lock (MadeLock)
        {
            if (TimedOut.Count > 0 && TimedOut.Contains(TimedOutKey)) return false;
        }

        try
        {
            return regex.IsMatch(line) != Invert;
        }
        catch (RegexMatchTimeoutException)
        {
            // Every line on screen is matched at each redraw, so a pattern that's run out of time
            // once would hold up every one after: from now on, it colours nothing.
            lock (MadeLock) TimedOut.Add(TimedOutKey);
            return false;
        }
    }

    /// <summary>
    /// Gets what the rule's pattern is kept as once it's run out of time.
    /// </summary>
    private string TimedOutKey => (MatchCase ? "1" : "0") + Needle;

    /// <summary>
    /// Gets what's wrong with the rule's regular expression, in words; null if it's not one, or
    /// there's nothing wrong with it.
    /// </summary>
    public string? PatternError => IsRegex ? Make(Needle, MatchCase, out string? error) is null ? error : null : null;

    /// <summary>
    /// Gets a regex that's been made already, or makes it and keeps it.
    /// </summary>
    /// <returns>The regex; null if the pattern's broken</returns>
    private static Regex? RegexFor(string pattern, bool matchCase)
    {
        lock (MadeLock)
        {
            if (Made.TryGetValue((pattern, matchCase), out var regex)) return regex;

            // Typing a pattern in the Highlight rules window makes one for every character typed.
            if (Made.Count >= 256) Made.Clear();
            return Made[(pattern, matchCase)] = Make(pattern, matchCase, out _);
        }
    }

    /// <summary>
    /// Makes a rule's regex. An empty match counts, so ^$ can colour the blank lines.
    /// </summary>
    /// <param name="pattern">The regular expression</param>
    /// <param name="matchCase">Whether case has to match</param>
    /// <param name="error">What's wrong with the pattern, in words; null if nothing is</param>
    /// <returns>The regex; null if the pattern's broken</returns>
    private static Regex? Make(string pattern, bool matchCase, out string? error)
    {
        error = null;
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase), RegexTimeout);
        }
        catch (RegexParseException e)
        {
            error = Matcher.Describe(e);
            return null;
        }
    }

    /// <summary>
    /// Writes the rule as a line of the rules file.
    /// </summary>
    /// <returns>The line, without a line ending</returns>
    public string Format()
    {
        var options = new List<string>();
        if (IsRegex) options.Add("regex");
        if (MatchCase) options.Add("case");
        if (Invert) options.Add("invert");
        if (Bold) options.Add("bold");
        if (Italic) options.Add("italic");
        if (Underline) options.Add("underline");
        if (Strikeout) options.Add("strike");
        string flags = options.Count == 0 ? "" : "+" + string.Join("+", options) + " ";

        // Quoted when the quotes are needed to read it back as it is: spaces at either end would
        // be trimmed, and a + or " at the start would be taken for options or quotes.
        bool quote = Needle.Length > 0 && (char.IsWhiteSpace(Needle[0]) || char.IsWhiteSpace(Needle[^1]) || Needle[0] is '+' or '"');
        return $"{Colour(Back),-8}{Colour(Fore),-8}{flags}{(quote ? $"\"{Needle}\"" : Needle)}";
    }

    /// <summary>
    /// Reads a line of the rules file.
    /// </summary>
    /// <param name="line">The line, trimmed, that isn't blank or a comment</param>
    /// <param name="rule">The rule</param>
    /// <returns>Whether it could be read</returns>
    public static bool TryParse(string line, out HighlightRule rule)
    {
        rule = default;
        string[] parts = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !TryParseColour(parts[0], out uint? back) || !TryParseColour(parts[1], out uint? fore)) return false;

        string text = parts[2];
        bool matchCase = false, invert = false, bold = false, italic = false, underline = false, strikeout = false, regex = false;
        if (text.StartsWith('+'))
        {
            int end = text.IndexOfAny([' ', '\t']);
            if (end < 0) return false;

            foreach (string option in text[1..end].Split('+'))
            {
                switch (option.ToLowerInvariant())
                {
                    case "case": matchCase = true; break;
                    case "invert": invert = true; break;
                    case "bold": bold = true; break;
                    case "italic": italic = true; break;
                    case "underline": underline = true; break;
                    case "strike": strikeout = true; break;
                    case "regex": regex = true; break;
                    default: return false;
                }
            }

            text = text[end..].TrimStart();
        }

        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') text = text[1..^1];
        if (text.Length == 0) return false;

        rule = new HighlightRule(text, fore, back, matchCase, invert, bold, italic, underline, strikeout, regex);

        // A broken pattern is a line that can't be read, so the title bar says so.
        return rule.PatternError is null;
    }

    /// <summary>
    /// Writes a COLORREF as RRGGBB, or - for the normal colour.
    /// </summary>
    public static string Colour(uint? colour) =>
        colour is { } c ? $"{c & 0xFF:X2}{(c >> 8) & 0xFF:X2}{(c >> 16) & 0xFF:X2}" : "-";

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

/// <summary>
/// One rule in the rules file, with the lines above it that go with it: its comment, and any
/// blank lines or lines that couldn't be read.
/// </summary>
/// <param name="rule">The rule</param>
internal sealed class HighlightEntry(HighlightRule rule)
{
    public HighlightRule Rule { get; set; } = rule;

    public List<string> Before { get; } = [];

    /// <summary>
    /// Gets whether this is a copy of another rule, made by New rule, that hasn't been changed
    /// since: the same as the one it came from, so there's no point keeping it.
    /// </summary>
    public bool IsUneditedCopy { get; private set; }

    /// <summary>
    /// Gets whether the rule's worth writing to the file: it looks for something, and isn't a copy
    /// that was never changed.
    /// </summary>
    public bool IsWorthKeeping => Rule.Needle.Length > 0 && !IsUneditedCopy;

    /// <summary>
    /// Makes a new entry that's a copy of a rule, as New rule does.
    /// </summary>
    /// <param name="rule">The rule to copy</param>
    /// <returns>The copy, which isn't kept unless it's changed</returns>
    public static HighlightEntry CopyOf(HighlightRule rule) => new(rule) { IsUneditedCopy = true };

    /// <summary>
    /// Changes the rule. A copy that's changed is a rule of its own from then on.
    /// </summary>
    /// <param name="rule">The rule as it now is</param>
    public void Change(HighlightRule rule)
    {
        if (rule == Rule) return;
        Rule = rule;
        IsUneditedCopy = false;
    }
}

/// <summary>
/// The rules file as it's laid out, so its rules can be changed, reordered, added or taken away
/// without losing its comments: a header, each rule with the lines above it, and whatever's after
/// the last rule.
/// </summary>
internal sealed class HighlightDocument
{
    public List<string> Header { get; } = [];

    public List<HighlightEntry> Entries { get; } = [];

    public List<string> Trailer { get; } = [];

    /// <summary>
    /// Lays out rules text.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <returns>The layout</returns>
    public static HighlightDocument Parse(string text)
    {
        var document = new HighlightDocument();
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);

        var pending = new List<string>();
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#' || !HighlightRule.TryParse(trimmed, out var rule))
            {
                pending.Add(line);
                continue;
            }

            var entry = new HighlightEntry(rule);
            if (document.Entries.Count == 0)
            {
                // The file's own header ends at the last blank line before the first rule; a
                // comment straight above the rule is the rule's.
                int split = pending.FindLastIndex(before => before.Trim().Length == 0) + 1;
                document.Header.AddRange(pending.Take(split));
                entry.Before.AddRange(pending.Skip(split));
            }
            else
            {
                entry.Before.AddRange(pending);
            }

            pending.Clear();
            document.Entries.Add(entry);
        }

        (document.Entries.Count == 0 ? document.Header : document.Trailer).AddRange(pending);
        return document;
    }

    /// <summary>
    /// Writes the layout back out as text.
    /// </summary>
    /// <param name="newline">The line ending to use</param>
    /// <returns>The file's contents</returns>
    public string Format(string newline)
    {
        var text = new System.Text.StringBuilder();
        foreach (string line in Header) text.Append(line).Append(newline);
        foreach (var entry in Entries)
        {
            foreach (string line in entry.Before) text.Append(line).Append(newline);
            text.Append(entry.Rule.Format()).Append(newline);
        }

        foreach (string line in Trailer) text.Append(line).Append(newline);
        return text.ToString();
    }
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
        # One rule per line: background, foreground, any options, then the text to look for.
        # Colours are RRGGBB hex (a leading # is fine), or - for the normal colour.
        # Options start with + and run together, like +case+bold:
        #   +case    match case, which is otherwise ignored
        #   +regex   the text is a regular expression, such as took \d+ ms
        #   +invert  colour the lines that don't contain the text
        #   +bold, +italic, +underline, +strike  draw the line in that style
        # The text is found anywhere in the line and can contain spaces; put it in
        # "quotes" to keep spaces at its start or end. The first rule that matches wins.
        #
        # View > Highlighting (Ctrl+H) edits these for you. Save this file and Lostek picks
        # the change up straight away.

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

            if (HighlightRule.TryParse(line, out var rule)) rules.Add(rule);
            else badLines.Add(number);
        }

        return [.. rules];
    }

    /// <summary>
    /// Reads the file's layout, for changing its rules without losing its comments. A file that
    /// isn't rules at all, being too big or not text, comes back as the defaults.
    /// </summary>
    /// <returns>The layout</returns>
    public HighlightDocument ReadDocument() => HighlightDocument.Parse(CurrentText());

    /// <summary>
    /// Writes a layout to the file, in the file's own encoding and line endings. A file that
    /// isn't rules at all is kept beside it as highlight.txt.bak first.
    /// </summary>
    /// <param name="document">The layout, with the rules changed</param>
    /// <returns>Why the file couldn't be written, in words; null if it was</returns>
    public string? Save(HighlightDocument document)
    {
        try
        {
            var read = File.Exists(Path) ? ConfigText.Read(Path, out _) : ("", new System.Text.UTF8Encoding(false));
            if (read is null)
            {
                File.Copy(Path, Path + ".bak", overwrite: true);
                read = ("", new System.Text.UTF8Encoding(false));
            }

            var (text, encoding) = read.Value;
            string newline = text.Contains('\n') && !text.Contains("\r\n") ? "\n" : "\r\n";
            ConfigText.Write(Path, document.Format(newline), encoding);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Describe(e);
        }

        Reload();
        return null;
    }

    protected override void Apply(string text)
    {
        var bad = new List<int>();
        Rules = Parse(text, bad);
        BadLines = bad;
    }
}
