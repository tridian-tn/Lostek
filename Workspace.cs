using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What every tab shares: the settings and highlight rules, the font and its measurements, the size
/// of the view, and the buffers a line is read and decoded into. Lostek draws one tab at a time on
/// one thread, so one set of buffers serves them all, and a tab costs little more than its file.
/// </summary>
internal sealed unsafe class Workspace
{
    public const int ViewBytes = 256 * 1024;
    public const int MaxLineBytes = LineDecoder.MaxLineBytes;
    public const int MaxLineChars = 4096;

    public Workspace()
    {
        Rules = new HighlightRules();
        Settings = new Settings();
        Searches = new SavedSearches();
        State = new ViewState(ConfigFile.Folder);

        // Wrapping used to be kept in settings.txt. It's taken out of there whatever, so it's never
        // in two places, and carried over to a state.txt that's only now being made.
        if (Settings.TakeOldWrap() is { } wrap && !State.Exists) State.SetWrap(wrap);
    }

    public HighlightRules Rules { get; }

    public Settings Settings { get; }

    public SavedSearches Searches { get; }

    /// <summary>
    /// Gets how the menus left things, such as wrapping, which Lostek keeps in state.txt.
    /// </summary>
    public ViewState State { get; }

    /// <summary>
    /// Gets the buffer a screenful of a file is read into, and a line measured from.
    /// </summary>
    public byte[] View { get; } = new byte[ViewBytes];

    public char[] Decoded { get; } = new char[MaxLineBytes];

    public char[] Expanded { get; } = new char[MaxLineChars];

    /// <summary>
    /// Gets each decoded character's drawn column, as worked out by expanding tabs, with one more
    /// entry for the line's end. It's how a click on the screen finds its character, and a
    /// selection finds where to draw.
    /// </summary>
    public int[] ColumnOf { get; } = new int[MaxLineBytes + 1];

    /// <summary>
    /// Gets or sets what the Find bar's looking for, so every tab can mark the matches it shows;
    /// null while the bar's closed or empty.
    /// </summary>
    public Matcher? Matcher { get; set; }

    public uint Dpi { get; set; } = 96;

    public nint Font { get; private set; }

    /// <summary>
    /// Gets a device context with the font selected, kept for the life of the window so measuring a
    /// row for wrapping costs no setup.
    /// </summary>
    public nint MeasureDc { get; private set; }

    public int LineHeight { get; private set; } = 16;

    public int AverageCharWidth { get; private set; } = 8;

    public int Width { get; set; }

    public int Height { get; set; }

    public int VisibleRows => Math.Max(1, Height / LineHeight);

    /// <summary>
    /// Makes the font from the settings and works out the line height.
    /// </summary>
    public void CreateFont()
    {
        var settings = Settings.Values;
        int height = -(int)Math.Round(settings.FontSize * Dpi / 72);
        nint font;
        fixed (char* face = settings.Font)
        {
            font = CreateFontW(height, 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, face);
        }

        // The new font goes into the DC before the old one's deleted: a font that's selected
        // somewhere can't be.
        if (MeasureDc == 0) MeasureDc = CreateCompatibleDC(0);
        SelectObject(MeasureDc, font);
        if (Font != 0) DeleteObject(Font);
        Font = font;

        TEXTMETRICW tm;
        GetTextMetricsW(MeasureDc, &tm);
        LineHeight = Math.Max(1, tm.tmHeight + settings.LineSpacing);
        AverageCharWidth = Math.Max(1, tm.tmAveCharWidth);
    }

    /// <summary>
    /// Says what's wrong with the config files, for the title bar: which lines can't be read, or
    /// which files couldn't be used at all.
    /// </summary>
    /// <returns>The description, or null when nothing is</returns>
    public string? Problems()
    {
        var problems = new ConfigFile[] { Settings, Rules, Searches }.Select(file => file.Describe()).OfType<string>().ToList();
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }
}
