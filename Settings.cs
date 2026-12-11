using System.Globalization;

namespace Lostek;

/// <summary>
/// What the settings file says, with defaults for anything it doesn't.
/// </summary>
/// <param name="Font">The font's name</param>
/// <param name="FontSize">The font's size in points</param>
/// <param name="LineSpacing">Pixels added between lines, which can be negative</param>
/// <param name="TextOffset">Pixels the text is moved down within its line, which can be negative</param>
/// <param name="TabWidth">The tab stop interval, in columns</param>
/// <param name="Wrap">Whether long lines carry on onto the next row rather than being cut off</param>
/// <param name="Tabs">Which side of the window the tabs go on</param>
/// <param name="RestoreSession">Whether to reopen the last tabs at start, and keep them saved as they change</param>
/// <param name="Toolbar">Whether the toolbar's shown</param>
internal sealed record SettingsValues(string Font, double FontSize, int LineSpacing, int TextOffset, int TabWidth, bool Wrap, TabPosition Tabs, bool RestoreSession, bool Toolbar)
{
    public static readonly SettingsValues Defaults = new("Consolas", 10, 0, 0, 4, false, TabPosition.Top, true, true);
}

/// <summary>
/// The settings file.
/// </summary>
internal sealed class Settings : ConfigFile
{
    /// <summary>
    /// What a new settings file starts with. It's also used as-is when the file can't be read or written.
    /// </summary>
    public const string DefaultText =
        """
        # Lostek settings
        #
        # One setting per line, as name = value. A setting that's missing or can't be
        # read keeps its default, and the title bar says how many lines couldn't be read.
        #
        # Save this file and Lostek picks the change up straight away.

        # The font, by name, and its size in points (6 to 72; 10.5 is fine).
        font = Consolas
        font-size = 10

        # Pixels added between lines (-10 to 40). Negative fits more lines on screen.
        line-spacing = 0

        # Pixels to move the text down within its line (-10 to 40), to centre it again
        # after changing the spacing.
        text-offset = 0

        # Tab stops every this many columns (1 to 16).
        tab-width = 4

        # Whether long lines wrap onto the next row (on or off). View > Wrap long lines
        # (Alt+Z) changes this for you.
        wrap = off

        # Which side of the window the tabs go on: top, bottom, left or right.
        tabs = top

        # Whether to reopen the tabs that were open last time (on or off). Starting Lostek
        # with files to open skips this, and leaves the saved tabs as they were.
        restore-session = on

        # Whether to show the toolbar (on or off).
        toolbar = on

        """;

    /// <summary>
    /// The longest font name GDI takes, not counting the terminating null.
    /// </summary>
    private const int MaxFontName = 31;

    public Settings()
        : base("settings.txt", DefaultText)
    {
        Load();
    }

    public SettingsValues Values { get; private set; } = SettingsValues.Defaults;

    /// <summary>
    /// Reads settings text, starting from the defaults so anything missing or unreadable keeps its default.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">The number of lines that weren't comments but couldn't be read</param>
    /// <returns>The settings</returns>
    public static SettingsValues Parse(string text, out int badLines)
    {
        var bad = new List<int>();
        var values = Parse(text, bad);
        badLines = bad.Count;
        return values;
    }

    /// <summary>
    /// Reads settings text, starting from the defaults so anything missing or unreadable keeps its default.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">Given the number, from 1, of each line that wasn't a comment but couldn't be read</param>
    /// <returns>The settings</returns>
    public static SettingsValues Parse(string text, List<int> badLines)
    {
        var values = SettingsValues.Defaults;
        string[] lines = text.Split('\n');
        for (int number = 1; number <= lines.Length; number++)
        {
            string line = lines[number - 1].Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            int equals = line.IndexOf('=');
            var updated = equals < 0 ? null : Set(values, line[..equals].Trim().ToLowerInvariant(), line[(equals + 1)..].Trim());
            if (updated is null) badLines.Add(number);
            else values = updated;
        }

        return values;
    }

    /// <summary>
    /// Turns wrapping on or off and saves it to the file, so the choice lasts. If the file can't be
    /// written, it still changes for as long as Lostek's open.
    /// </summary>
    /// <param name="wrap">Whether to wrap</param>
    public void SetWrap(bool wrap)
    {
        try
        {
            // A file that isn't settings at all is left alone, rather than having a line added to it.
            var read = File.Exists(Path) ? ConfigText.Read(Path, out _) : (DefaultContents, new System.Text.UTF8Encoding(false));
            if (read is { } file) File.WriteAllText(Path, WithValue(file.Text, "wrap", wrap ? "on" : "off"), file.Encoding);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Read-only, or held open by an editor; the in-memory change below still applies.
        }

        if (!ReloadIfChanged()) Values = Values with { Wrap = wrap };
    }

    /// <summary>
    /// Sets one setting in settings text, leaving everything else (comments included) as it was.
    /// The last line naming the setting is the one changed, because that's the one that counts;
    /// if there isn't one, a line's added at the end.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="name">The setting's name</param>
    /// <param name="value">The value to give it</param>
    /// <returns>The new contents</returns>
    public static string WithValue(string text, string name, string value)
    {
        string[] lines = text.Split('\n');
        // Windows line endings, unless the file's already using bare newlines.
        string newline = text.Contains('\n') && !text.Contains("\r\n") ? "\n" : "\r\n";
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            int equals = line.IndexOf('=');
            if (line.StartsWith('#') || equals < 0 || !line[..equals].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) continue;

            lines[i] = $"{name} = {value}" + (lines[i].EndsWith('\r') ? "\r" : "");
            return string.Join('\n', lines);
        }

        string separator = text.Length == 0 || text.EndsWith('\n') ? "" : newline;
        return $"{text}{separator}{name} = {value}{newline}";
    }

    protected override void Apply(string text)
    {
        var bad = new List<int>();
        Values = Parse(text, bad);
        BadLines = bad;
    }

    /// <summary>
    /// Applies one setting.
    /// </summary>
    /// <param name="values">The settings so far</param>
    /// <param name="name">The setting's name, in lower case</param>
    /// <param name="value">The setting's value</param>
    /// <returns>The settings with this one applied, or null if the name or value can't be read</returns>
    private static SettingsValues? Set(SettingsValues values, string name, string value) => name switch
    {
        "font" when value.Length is > 0 and <= MaxFontName => values with { Font = value },
        "font-size" when TryNumber(value, 6, 72, out double size) => values with { FontSize = size },
        "line-spacing" when TryWhole(value, -10, 40, out int spacing) => values with { LineSpacing = spacing },
        "text-offset" when TryWhole(value, -10, 40, out int offset) => values with { TextOffset = offset },
        "tab-width" when TryWhole(value, 1, 16, out int width) => values with { TabWidth = width },
        "wrap" when TrySwitch(value, out bool wrap) => values with { Wrap = wrap },
        "tabs" when TryPosition(value, out var position) => values with { Tabs = position },
        "restore-session" when TrySwitch(value, out bool restore) => values with { RestoreSession = restore },
        "toolbar" when TrySwitch(value, out bool toolbar) => values with { Toolbar = toolbar },
        _ => null,
    };

    private static bool TryPosition(string text, out TabPosition value)
    {
        // Names only: Enum.TryParse would also take "2", and the flags-style "top, left".
        TabPosition? position = text.ToLowerInvariant() switch
        {
            "top" => TabPosition.Top,
            "bottom" => TabPosition.Bottom,
            "left" => TabPosition.Left,
            "right" => TabPosition.Right,
            _ => null,
        };

        value = position ?? TabPosition.Top;
        return position is not null;
    }

    private static bool TrySwitch(string text, out bool value)
    {
        switch (text.ToLowerInvariant())
        {
            case "on" or "yes" or "true" or "1":
                value = true;
                return true;
            case "off" or "no" or "false" or "0":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }

    private static bool TryNumber(string text, double min, double max, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

    private static bool TryWhole(string text, int min, int max, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
}
