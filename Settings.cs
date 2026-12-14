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
/// <param name="Tabs">Which side of the window the tabs go on</param>
/// <param name="RestoreSession">Whether to reopen the last tabs at start, and keep them saved as they change</param>
/// <param name="Toolbar">Whether the toolbar's shown</param>
/// <param name="Language">The language for Lostek's text: auto for Windows', or a language's name, such as en-US</param>
/// <param name="SingleInstance">Whether starting Lostek again hands its files to the window that's already open</param>
internal sealed record SettingsValues(string Font, double FontSize, int LineSpacing, int TextOffset, int TabWidth, TabPosition Tabs, bool RestoreSession, bool Toolbar, string Language = "auto", bool SingleInstance = true)
{
    public static readonly SettingsValues Defaults = new("Consolas", 10, 0, 0, 4, TabPosition.Top, true, true);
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

        # Which side of the window the tabs go on: top, bottom, left or right.
        tabs = top

        # Whether to reopen the tabs that were open last time (on or off). Starting Lostek
        # with files to open skips this, and leaves the saved tabs as they were.
        restore-session = on

        # Whether starting Lostek again, as by opening a file with it from Explorer, puts
        # the file in a tab of the window that's already open, rather than another window
        # (on or off).
        single-instance = on

        # Whether to show the toolbar (on or off).
        toolbar = on

        # The language for Lostek's text: auto to follow Windows, or one such as en-GB or
        # en-US. A change takes effect when Lostek next starts.
        language = auto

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
    /// Takes the wrap setting out of the file, for when it's moved to state.txt: settings.txt used
    /// to hold it, as View > Wrap long lines' choice, and having it in two places would only confuse.
    /// The comment above it goes too, if it's the one Lostek wrote. A file that isn't settings at
    /// all is left alone.
    /// </summary>
    /// <returns>The value it had, or null if it had none (or none could be read)</returns>
    public bool? TakeOldWrap()
    {
        try
        {
            if (!File.Exists(Path) || ConfigText.Read(Path, out _) is not { } file) return null;

            var (text, wrap) = WithoutOldWrap(file.Text);
            if (wrap is null) return null;

            File.WriteAllText(Path, text, file.Encoding);
            Reload();
            return wrap;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Takes every wrap line out of settings text, with the comment Lostek wrote above it.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <returns>The text without them, and the value the last one gave; null if there were none that could be read</returns>
    public static (string Text, bool? Wrap) WithoutOldWrap(string text)
    {
        string[] oldComment =
        [
            "# Whether long lines wrap onto the next row (on or off). View > Wrap long lines",
            "# (Alt+Z) changes this for you.",
        ];

        var lines = text.Split('\n').ToList();
        bool? wrap = null;
        bool found = false;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            int equals = line.IndexOf('=');
            if (line.StartsWith('#') || equals < 0 || !line[..equals].Trim().Equals("wrap", StringComparison.OrdinalIgnoreCase)) continue;

            if (!found && TrySwitch(line[(equals + 1)..].Trim(), out bool value)) wrap = value;
            found = true;
            lines.RemoveAt(i);

            // Lostek's own comment above it, and the blank line that set them apart.
            if (i >= 2 && lines[i - 2].TrimEnd('\r') == oldComment[0] && lines[i - 1].TrimEnd('\r') == oldComment[1])
            {
                lines.RemoveRange(i - 2, 2);
                i -= 2;
                if (i >= 1 && lines[i - 1].Trim().Length == 0 && i < lines.Count && lines[i].Trim().Length == 0) lines.RemoveAt(i - 1);
            }
        }

        return (found ? string.Join('\n', lines) : text, wrap);
    }

    /// <summary>
    /// Writes settings to the file, changing just their lines so the rest (comments included)
    /// stays as it was, in the file's own encoding. A file that isn't settings at all, being too
    /// big or not text, is kept beside it as settings.txt.bak and started again from the defaults.
    /// </summary>
    /// <param name="values">Each setting's name and value, as they're written in the file</param>
    /// <returns>Why the file couldn't be written, in words; null if it was</returns>
    public string? SetValues(IReadOnlyList<(string Name, string Value)> values)
    {
        try
        {
            var read = File.Exists(Path) ? ConfigText.Read(Path, out _) : (DefaultContents, new System.Text.UTF8Encoding(false));
            if (read is null)
            {
                File.Copy(Path, Path + ".bak", overwrite: true);
                read = (DefaultContents, new System.Text.UTF8Encoding(false));
            }

            var (text, encoding) = read.Value;
            foreach (var (name, value) in values) text = WithValue(text, name, value);
            File.WriteAllText(Path, text, encoding);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Describe(e);
        }

        Reload();
        return null;
    }

    /// <summary>
    /// Lists the settings that differ between two sets of values, as they're written in the file.
    /// </summary>
    /// <param name="from">The values there are now</param>
    /// <param name="to">The values wanted</param>
    /// <returns>Each setting that changes, by name, with its new value</returns>
    public static List<(string Name, string Value)> Changes(SettingsValues from, SettingsValues to)
    {
        var changes = new List<(string, string)>();
        void Add(string name, string before, string after)
        {
            if (before != after) changes.Add((name, after));
        }

        Add("font", from.Font, to.Font);
        Add("font-size", Number(from.FontSize), Number(to.FontSize));
        Add("line-spacing", Whole(from.LineSpacing), Whole(to.LineSpacing));
        Add("text-offset", Whole(from.TextOffset), Whole(to.TextOffset));
        Add("tab-width", Whole(from.TabWidth), Whole(to.TabWidth));
        Add("tabs", from.Tabs.ToString().ToLowerInvariant(), to.Tabs.ToString().ToLowerInvariant());
        Add("restore-session", Switch(from.RestoreSession), Switch(to.RestoreSession));
        Add("single-instance", Switch(from.SingleInstance), Switch(to.SingleInstance));
        Add("toolbar", Switch(from.Toolbar), Switch(to.Toolbar));
        Add("language", from.Language, to.Language);
        return changes;

        static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
        static string Switch(bool value) => value ? "on" : "off";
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
        // It's moved to state.txt, but a file that still has it isn't wrong.
        "wrap" when TrySwitch(value, out _) => values,
        "tabs" when TryPosition(value, out var position) => values with { Tabs = position },
        "restore-session" when TrySwitch(value, out bool restore) => values with { RestoreSession = restore },
        "single-instance" when TrySwitch(value, out bool single) => values with { SingleInstance = single },
        "toolbar" when TrySwitch(value, out bool toolbar) => values with { Toolbar = toolbar },
        "language" when IsLanguage(value) => values with { Language = value },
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

    /// <summary>
    /// Says whether a value's auto or could be a language's name: letters and hyphens, such as
    /// en-GB or zh-Hant-TW. Whether Lostek has it is another matter, settled when it starts.
    /// </summary>
    private static bool IsLanguage(string text) =>
        text.Equals("auto", StringComparison.OrdinalIgnoreCase)
        || System.Text.RegularExpressions.Regex.IsMatch(text, "^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$");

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
