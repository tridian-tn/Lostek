using System.Globalization;

namespace Lostek;

/// <summary>
/// Where the window was, and how the menus and toolbar left things, kept between runs in
/// state.txt: Lostek writes it as they change. It's kept apart from settings.txt, which holds
/// what's set up in the Settings window, so a toggle isn't in two places at once.
/// </summary>
/// <remarks>
/// It's a plain text file like the others, one <c>name = value</c> per line, but nobody needs to
/// edit it. A line it doesn't know, or a file that's been saved over, just leaves the defaults.
/// <para>
/// Every Lostek that's open shares the file, so a change is written over what's in it now,
/// leaving the rest as another may have left it, rather than over what was read at the start.
/// </para>
/// </remarks>
internal sealed class ViewState
{
    public const string FileName = "state.txt";

    /// <param name="folder">The config folder it lives in</param>
    public ViewState(string folder)
    {
        Path = System.IO.Path.Combine(folder, FileName);
        Exists = File.Exists(Path);
        try
        {
            if (Exists && ConfigText.Read(Path, out _) is { } read) (Wrap, Window, FilterHeight) = Parse(read.Text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep the defaults; the next change writes the file afresh.
        }
    }

    public string Path { get; }

    /// <summary>
    /// Gets whether the file was there when it was read, so a first run can tell it's a first run.
    /// </summary>
    public bool Exists { get; }

    /// <summary>
    /// Gets whether long lines carry on onto the next row rather than being cut off: View > Wrap
    /// long lines, Alt+Z, or the toolbar's Wrap.
    /// </summary>
    public bool Wrap { get; private set; }

    /// <summary>
    /// Gets where the window was, when it was last moved or closed; null before it's been saved.
    /// </summary>
    public WindowPlace? Window { get; private set; }

    /// <summary>
    /// Gets the height the filter pane was dragged to, at 96 DPI; 0 if it hasn't been.
    /// </summary>
    public int FilterHeight { get; private set; }

    /// <summary>
    /// Turns wrapping on or off and saves it. If the file can't be written, it still changes for
    /// as long as Lostek's open.
    /// </summary>
    /// <param name="wrap">Whether to wrap</param>
    public void SetWrap(bool wrap)
    {
        Wrap = wrap;
        Save(now => now with { Wrap = wrap });
    }

    /// <summary>
    /// Notes where the window is and saves it, if it's moved since it was last saved.
    /// </summary>
    /// <param name="window">Where it is</param>
    public void SetWindow(WindowPlace window)
    {
        if (Window == window) return;
        Window = window;
        Save(now => now with { Window = window });
    }

    /// <summary>
    /// Notes the height the filter pane's been dragged to and saves it, if it's changed.
    /// </summary>
    /// <param name="height">The height, at 96 DPI</param>
    public void SetFilterHeight(int height)
    {
        if (FilterHeight == height) return;
        FilterHeight = height;
        Save(now => now with { FilterHeight = height });
    }

    /// <summary>
    /// Makes one change to the file as it is now, so another Lostek's changes to the rest stay.
    /// If it can't be written, the change still lasts until Lostek closes.
    /// </summary>
    /// <param name="change">Makes the change to what's in the file</param>
    private void Save(Func<StateValues, StateValues> change)
    {
        try
        {
            // If it's gone or unreadable, what this Lostek has is the best there is.
            var now = File.Exists(Path) && ConfigText.Read(Path, out _) is { } read
                ? Parse(read.Text)
                : new StateValues(Wrap, Window, FilterHeight);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, Format(change(now)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Read-only, or held open; it lasts until Lostek closes.
        }
    }

    /// <summary>
    /// Writes state out as text.
    /// </summary>
    /// <param name="state">The state</param>
    /// <returns>The file's contents</returns>
    public static string Format(StateValues state)
    {
        var text = new System.Text.StringBuilder();
        text.Append("# Lostek's state: where the window was, and how the menus left things. Lostek\r\n");
        text.Append("# writes this as they change.\r\n\r\n");
        text.Append($"wrap = {OnOff(state.Wrap)}\r\n");
        if (state.Window is { } window)
        {
            // In pixels, at the DPI that follows, as the window was when it wasn't maximised.
            text.Append(CultureInfo.InvariantCulture, $"window = {window.X}, {window.Y}, {window.Width}, {window.Height}\r\n");
            text.Append(CultureInfo.InvariantCulture, $"window-dpi = {window.Dpi}\r\n");
            text.Append($"maximised = {OnOff(window.Maximised)}\r\n");
        }

        if (state.FilterHeight > 0) text.Append(CultureInfo.InvariantCulture, $"filter-height = {state.FilterHeight}\r\n");
        return text.ToString();
    }

    /// <summary>
    /// Reads state written by <see cref="Format"/>, skipping lines it doesn't know or can't read.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <returns>Whether to wrap, where the window was if it's all there, and the filter pane's height</returns>
    public static StateValues Parse(string text)
    {
        bool wrap = false, maximised = false;
        int[]? box = null;
        uint dpi = 96;
        int filterHeight = 0;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            int equals = line.IndexOf('=');
            if (line.StartsWith('#') || equals < 0) continue;

            string name = line[..equals].Trim().ToLowerInvariant();
            string value = line[(equals + 1)..].Trim().ToLower(CultureInfo.InvariantCulture);
            switch (name)
            {
                case "wrap" when value is "on" or "off": wrap = value == "on"; break;
                case "maximised" when value is "on" or "off": maximised = value == "on"; break;
                case "window": box = Box(value); break;
                case "window-dpi" when uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint d) && d is >= 48 and <= 960: dpi = d; break;
                case "filter-height" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int h) && h <= MostPixels: filterHeight = h; break;
            }
        }

        var window = box is null ? (WindowPlace?)null : new WindowPlace(box[0], box[1], box[2], box[3], dpi, maximised);
        return new StateValues(wrap, window, filterHeight);
    }

    // Bigger than any screen, so anything past it is a mistake rather than a window.
    private const int MostPixels = 100_000;

    /// <summary>
    /// Reads a window's place: left, top, width and height, with commas between.
    /// </summary>
    /// <returns>The four numbers; null unless they're all there and the size's sensible</returns>
    private static int[]? Box(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 4) return null;

        var numbers = new int[4];
        for (int i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numbers[i])) return null;
            if (Math.Abs(numbers[i]) > MostPixels) return null;
        }

        return numbers[2] > 0 && numbers[3] > 0 ? numbers : null;
    }

    private static string OnOff(bool value) => value ? "on" : "off";
}

/// <summary>
/// What state.txt holds.
/// </summary>
/// <param name="Wrap">Whether long lines wrap</param>
/// <param name="Window">Where the window was; null if it's not been saved</param>
/// <param name="FilterHeight">The height the filter pane was dragged to, at 96 DPI; 0 if it hasn't been</param>
internal readonly record struct StateValues(bool Wrap, WindowPlace? Window, int FilterHeight);

/// <summary>
/// Where the main window was: its place when it isn't maximised, in pixels on the screen, the
/// DPI those pixels were at, and whether it was maximised.
/// </summary>
internal readonly record struct WindowPlace(int X, int Y, int Width, int Height, uint Dpi, bool Maximised);
