using System.Globalization;

namespace Lostek;

/// <summary>
/// How the menus and toolbar left things, kept between runs in state.txt: Lostek writes it as they
/// change. It's kept apart from settings.txt, which holds what's set up in the Settings window,
/// so a toggle isn't in two places at once.
/// </summary>
/// <remarks>
/// It's a plain text file like the others, one <c>name = value</c> per line, but nobody needs to
/// edit it. A line it doesn't know, or a file that's been saved over, just leaves the defaults.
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
            if (Exists && ConfigText.Read(Path, out _) is { } read) Wrap = Parse(read.Text);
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
    /// Turns wrapping on or off and saves it. If the file can't be written, it still changes for
    /// as long as Lostek's open.
    /// </summary>
    /// <param name="wrap">Whether to wrap</param>
    public void SetWrap(bool wrap)
    {
        Wrap = wrap;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, Format(this));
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
    public static string Format(ViewState state) =>
        "# Lostek's state: how the menus left things. Lostek writes this as they change.\r\n\r\n" +
        $"wrap = {(state.Wrap ? "on" : "off")}\r\n";

    /// <summary>
    /// Reads state written by <see cref="Format"/>, skipping lines it doesn't know.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <returns>Whether to wrap</returns>
    public static bool Parse(string text)
    {
        bool wrap = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            int equals = line.IndexOf('=');
            if (line.StartsWith('#') || equals < 0) continue;

            string name = line[..equals].Trim().ToLowerInvariant();
            string value = line[(equals + 1)..].Trim().ToLower(CultureInfo.InvariantCulture);
            if (name == "wrap" && value is "on" or "off") wrap = value == "on";
        }

        return wrap;
    }
}
