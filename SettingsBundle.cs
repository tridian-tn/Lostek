namespace Lostek;

/// <summary>
/// The config files in one file, to share them or carry them to another PC: each file's text under
/// a line with its name in square brackets.
/// </summary>
internal static class SettingsBundle
{
    /// <summary>
    /// Puts config files' text together into one.
    /// </summary>
    /// <param name="files">Each file's name and text, in order</param>
    /// <param name="exported">When it's being written, for its first line</param>
    /// <returns>The bundle's text, with Windows line endings</returns>
    public static string Format(IEnumerable<(string Name, string Text)> files, DateTime exported)
    {
        var text = new System.Text.StringBuilder();
        text.Append($"# Lostek settings, exported {exported:yyyy-MM-dd HH:mm}. File > Import settings reads it back.\r\n");
        foreach (var (name, body) in files)
        {
            text.Append("\r\n[").Append(name).Append("]\r\n");
            string lines = body.ReplaceLineEndings("\r\n");
            text.Append(lines);
            if (!lines.EndsWith("\r\n")) text.Append("\r\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// Takes a bundle apart. Only the names in <paramref name="known"/> start a file, so a line in
    /// square brackets that isn't one of them is just text.
    /// </summary>
    /// <param name="text">The bundle's text</param>
    /// <param name="known">The config files' names</param>
    /// <returns>Each file found, by name, with its text; empty if it isn't a bundle</returns>
    public static Dictionary<string, string> Parse(string text, IReadOnlyCollection<string> known)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        var body = new System.Text.StringBuilder();
        foreach (string raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length > 2 && line[0] == '[' && line[^1] == ']' && known.Contains(line[1..^1], StringComparer.OrdinalIgnoreCase))
            {
                if (current is not null) files[current] = Tidy(body);
                current = line[1..^1].ToLowerInvariant();
                body.Clear();
                continue;
            }

            // Text before the first file is the bundle's own comment.
            if (current is not null) body.Append(raw).Append("\r\n");
        }

        if (current is not null) files[current] = Tidy(body);
        return files;
    }

    /// <summary>
    /// Writes files from a bundle into the config folder, each replacing the file of its name. The
    /// file it replaces is kept beside it with .bak on the end, in case the bundle wasn't wanted.
    /// </summary>
    /// <param name="folder">The config folder</param>
    /// <param name="files">Each file's name and text</param>
    /// <returns>Why it couldn't all be written, in words; null if it was</returns>
    public static string? Import(string folder, IReadOnlyDictionary<string, string> files)
    {
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var (name, text) in files)
            {
                string path = Path.Combine(folder, name);
                if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
                File.WriteAllText(path, text);
            }

            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Describe(e);
        }
    }

    /// <summary>
    /// Drops the blank lines the format puts between files, so a file comes back as it went in.
    /// </summary>
    private static string Tidy(System.Text.StringBuilder body)
    {
        string text = body.ToString();
        while (text.EndsWith("\r\n\r\n")) text = text[..^2];
        return text;
    }
}
