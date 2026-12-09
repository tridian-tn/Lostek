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
internal sealed record SettingsValues(string Font, double FontSize, int LineSpacing, int TextOffset, int TabWidth)
{
    public static readonly SettingsValues Defaults = new("Consolas", 10, 0, 0, 4);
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
        var values = SettingsValues.Defaults;
        badLines = 0;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            int equals = line.IndexOf('=');
            var updated = equals < 0 ? null : Set(values, line[..equals].Trim().ToLowerInvariant(), line[(equals + 1)..].Trim());
            if (updated is null) badLines++;
            else values = updated;
        }

        return values;
    }

    protected override void Apply(string text)
    {
        Values = Parse(text, out int badLines);
        BadLines = badLines;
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
        _ => null,
    };

    private static bool TryNumber(string text, double min, double max, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

    private static bool TryWhole(string text, int min, int max, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
}
