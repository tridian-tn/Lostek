namespace Lostek;

/// <summary>
/// The tabs that were open: each file, in order, and which one was on show.
/// </summary>
/// <param name="Paths">Each tab's file</param>
/// <param name="Active">The index of the tab on show, or -1 when there are none</param>
internal sealed record SessionState(IReadOnlyList<string> Paths, int Active)
{
    public static readonly SessionState Empty = new([], -1);

    public bool Equals(SessionState? other) => other is not null && Active == other.Active && Paths.SequenceEqual(other.Paths, StringComparer.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Active, Paths.Count);
}

/// <summary>
/// Saves and loads the tabs that are open, so the next start picks up where the last left off.
/// </summary>
/// <remarks>
/// A plain text file like the settings, written by Lostek rather than edited by hand, but easy to
/// read if you want to. Nothing here assumes the one file name, so named sessions can share it.
/// </remarks>
internal static class Session
{
    public const string FileName = "session.txt";

    private static SessionState? _lastSaved;

    /// <summary>
    /// Gets the session file, beside the other config files.
    /// </summary>
    public static string DefaultPath => Path.Combine(ConfigFile.Folder, FileName);

    /// <summary>
    /// Writes a session out as text.
    /// </summary>
    /// <param name="state">The session</param>
    /// <returns>The file's contents</returns>
    public static string Format(SessionState state)
    {
        var text = new System.Text.StringBuilder();
        text.Append("# Lostek session: the tabs that were open, in order, and which was on show.\r\n");
        text.Append("# Written by Lostek whenever the tabs change.\r\n\r\n");
        foreach (string path in state.Paths) text.Append("tab = ").Append(path).Append("\r\n");
        if (state.Active >= 0) text.Append("active = ").Append(state.Active).Append("\r\n");
        return text.ToString();
    }

    /// <summary>
    /// Reads a session written by <see cref="Format"/>. Lines it doesn't recognise are skipped, and
    /// an active tab that's out of range falls back to the last.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <returns>The session</returns>
    public static SessionState Parse(string text)
    {
        var paths = new List<string>();
        int active = -1;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            int equals = line.IndexOf('=');
            if (equals < 0) continue;

            string name = line[..equals].Trim().ToLowerInvariant();
            string value = line[(equals + 1)..].Trim();
            if (name == "tab" && value.Length > 0) paths.Add(value);
            else if (name == "active" && int.TryParse(value, out int index)) active = index;
        }

        if (paths.Count == 0) return SessionState.Empty;
        return new SessionState(paths, active >= 0 && active < paths.Count ? active : paths.Count - 1);
    }

    /// <summary>
    /// Reads the saved session.
    /// </summary>
    /// <param name="path">The session file</param>
    /// <returns>The session, or an empty one if there's no file or it can't be read</returns>
    public static SessionState Load(string path)
    {
        try
        {
            var state = File.Exists(path) ? Parse(File.ReadAllText(path)) : SessionState.Empty;
            _lastSaved = state;
            return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return SessionState.Empty;
        }
    }

    /// <summary>
    /// Saves the session, unless it's what was last saved or loaded: switching back and forth
    /// between two tabs needn't touch the disk every time.
    /// </summary>
    /// <param name="path">The session file</param>
    /// <param name="state">The session</param>
    public static void Save(string path, SessionState state)
    {
        if (state.Equals(_lastSaved)) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Format(state));
            _lastSaved = state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not being able to save the tabs isn't worth interrupting anyone over.
        }
    }
}
