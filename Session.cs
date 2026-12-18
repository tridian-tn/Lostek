namespace Lostek;

/// <summary>
/// The tabs that were open: each file, in order, which one was on show, any encoding chosen for a
/// file by hand, and the groups the tabs were in.
/// </summary>
/// <param name="Paths">Each tab's file</param>
/// <param name="Active">The index of the tab on show, or -1 when there are none</param>
/// <param name="Encodings">Each tab's chosen encoding, null where it's worked out; null for none chosen at all</param>
/// <param name="Groups">Each tab's group, null where it's in none; null for no groups at all</param>
/// <param name="Collapsed">The groups that were collapsed; null for none</param>
internal sealed record SessionState(IReadOnlyList<string> Paths, int Active, IReadOnlyList<TextEncoding?>? Encodings = null,
    IReadOnlyList<string?>? Groups = null, IReadOnlyList<string>? Collapsed = null)
{
    public static readonly SessionState Empty = new([], -1);

    /// <summary>
    /// Gets the encoding chosen for a tab.
    /// </summary>
    /// <param name="index">The tab</param>
    /// <returns>The encoding, or null if it's worked out from the file</returns>
    public TextEncoding? EncodingOf(int index) => Encodings is { } encodings && index < encodings.Count ? encodings[index] : null;

    /// <summary>
    /// Gets the group a tab was in.
    /// </summary>
    /// <param name="index">The tab</param>
    /// <returns>The group's name, or null if it was in none</returns>
    public string? GroupOf(int index) => Groups is { } groups && index < groups.Count ? groups[index] : null;

    /// <summary>
    /// Gets whether a group was collapsed.
    /// </summary>
    /// <param name="group">The group's name</param>
    /// <returns>True if it was</returns>
    public bool IsCollapsed(string group) => Collapsed?.Contains(group, TabGroups.Names) ?? false;

    public bool Equals(SessionState? other) =>
        other is not null && Active == other.Active && Paths.SequenceEqual(other.Paths, StringComparer.OrdinalIgnoreCase)
        && Enumerable.Range(0, Paths.Count).All(i => EncodingOf(i) == other.EncodingOf(i) && GroupOf(i) == other.GroupOf(i))
        && (Collapsed ?? []).SequenceEqual(other.Collapsed ?? []);

    public override int GetHashCode() => HashCode.Combine(Active, Paths.Count);
}

/// <summary>
/// Saves and loads sets of tabs: the one kept up to date as the tabs change, so the next start
/// picks up where the last left off, and named ones saved on purpose to come back to.
/// </summary>
/// <remarks>
/// Each is a plain text file like the settings, written by Lostek rather than edited by hand, but
/// easy to read, share or tidy up.
/// </remarks>
internal static class Session
{
    public const string FileName = "session.txt";
    public const string Extension = ".txt";

    /// <summary>
    /// What each file was last written with or read as, so an unchanged session isn't written
    /// again. Kept per file, so loading a named session doesn't make the automatic one look saved.
    /// </summary>
    private static readonly Dictionary<string, SessionState> LastWritten = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the session file that's kept up to date, beside the other config files.
    /// </summary>
    public static string DefaultPath => Path.Combine(ConfigFile.Folder, FileName);

    /// <summary>
    /// Gets the folder named sessions are saved in, beside the other config files.
    /// </summary>
    public static string NamedFolder => Path.Combine(ConfigFile.Folder, "sessions");

    /// <summary>
    /// Lists the named sessions, by name.
    /// </summary>
    /// <param name="folder">The folder they're in</param>
    /// <returns>Each one's name and file, in name order; none if the folder isn't there</returns>
    public static List<(string Name, string Path)> Named(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.EnumerateFiles(folder, "*" + Extension)
                .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Path: path))
                .OrderBy(session => session.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Writes a session out as text.
    /// </summary>
    /// <param name="state">The session</param>
    /// <returns>The file's contents</returns>
    public static string Format(SessionState state)
    {
        var text = new System.Text.StringBuilder();
        text.Append("# Lostek session: a set of tabs, in order, and which was on show.\r\n\r\n");
        for (int i = 0; i < state.Paths.Count; i++)
        {
            text.Append("tab = ").Append(state.Paths[i]).Append("\r\n");
            if (state.EncodingOf(i) is { } encoding) text.Append("encoding = ").Append(TextEncodings.Name(encoding)).Append("\r\n");
            if (state.GroupOf(i) is { } group) text.Append("group = ").Append(group).Append("\r\n");
        }

        foreach (string group in state.Collapsed ?? []) text.Append("collapsed = ").Append(group).Append("\r\n");

        if (state.Active >= 0) text.Append("active = ").Append(state.Active).Append("\r\n");
        return text.ToString();
    }

    /// <summary>
    /// Reads a session written by <see cref="Format"/>. Lines it doesn't recognise are skipped, and
    /// an active tab that's out of range falls back to the last. An encoding or group is for the
    /// tab before it.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <returns>The session</returns>
    public static SessionState Parse(string text)
    {
        var paths = new List<string>();
        var encodings = new List<TextEncoding?>();
        var groups = new List<string?>();
        var collapsed = new List<string>();
        int active = -1;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            int equals = line.IndexOf('=');
            if (equals < 0) continue;

            string name = line[..equals].Trim().ToLowerInvariant();
            string value = line[(equals + 1)..].Trim();
            if (name == "tab" && value.Length > 0)
            {
                paths.Add(value);
                encodings.Add(null);
                groups.Add(null);
            }
            else if (name == "encoding" && encodings.Count > 0)
            {
                encodings[^1] = TextEncodings.Parse(value);
            }
            else if (name == "group" && groups.Count > 0 && value.Length > 0)
            {
                groups[^1] = value;
            }
            else if (name == "collapsed" && value.Length > 0 && !collapsed.Contains(value, TabGroups.Names))
            {
                collapsed.Add(value);
            }
            else if (name == "active" && int.TryParse(value, out int index))
            {
                active = index;
            }
        }

        if (paths.Count == 0) return SessionState.Empty;
        // A collapsed group with no tabs in it is no group at all.
        collapsed.RemoveAll(group => !groups.Contains(group, TabGroups.Names));
        return new SessionState(paths, active >= 0 && active < paths.Count ? active : paths.Count - 1, encodings.Any(e => e is not null) ? encodings : null,
            groups.Any(g => g is not null) ? groups : null, collapsed.Count > 0 ? collapsed : null);
    }

    /// <summary>
    /// Reads a saved session.
    /// </summary>
    /// <param name="path">The session file</param>
    /// <returns>The session, or an empty one if there's no file or it can't be read</returns>
    public static SessionState Load(string path)
    {
        try
        {
            // One that's too big or isn't text, as when something's been saved over it, is no session.
            var state = File.Exists(path) && ConfigText.Read(path, out _) is { } read ? Parse(read.Text) : SessionState.Empty;
            LastWritten[path] = state;
            return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return SessionState.Empty;
        }
    }

    /// <summary>
    /// Saves a session, unless it's what that file was last written with or read as: switching back
    /// and forth between two tabs needn't touch the disk every time.
    /// </summary>
    /// <param name="path">The session file</param>
    /// <param name="state">The session</param>
    /// <param name="always">Write it even if it's unchanged, as when it's saved on purpose and may since have been deleted</param>
    /// <returns>Why it couldn't be saved, or null if it was (or didn't need to be)</returns>
    public static string? Save(string path, SessionState state, bool always = false)
    {
        if (!always && LastWritten.TryGetValue(path, out var last) && state.Equals(last)) return null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ConfigText.Write(path, Format(state));
            LastWritten[path] = state;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Describe(e);
        }
    }
}
