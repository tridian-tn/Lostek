namespace Lostek;

/// <summary>
/// Reads the files an open dialog returned when it lets you pick several.
/// </summary>
internal static class OpenDialogPaths
{
    /// <summary>
    /// One file comes back as its full path. Several come back as the folder, then each name, each
    /// followed by a null, with an extra null at the end.
    /// </summary>
    /// <param name="buffer">The dialog's buffer</param>
    /// <returns>The full path of each file picked</returns>
    public static List<string> Parse(ReadOnlySpan<char> buffer)
    {
        var parts = new List<string>();
        while (buffer.Length > 0 && buffer[0] != '\0')
        {
            int end = buffer.IndexOf('\0');
            if (end < 0) end = buffer.Length;
            parts.Add(new string(buffer[..end]));
            buffer = end < buffer.Length ? buffer[(end + 1)..] : [];
        }

        if (parts.Count <= 1) return parts;
        return parts.Skip(1).Select(name => Path.Combine(parts[0], name)).ToList();
    }
}
