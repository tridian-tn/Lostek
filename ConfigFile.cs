namespace Lostek;

/// <summary>
/// A plain text file the user edits to configure Lostek, read again whenever it's saved. Created
/// with its defaults on first run, and opened in whatever edits .txt files rather than through a
/// settings screen.
/// </summary>
internal abstract class ConfigFile
{
    /// <summary>
    /// Every config file's name. If any of them sits beside the exe, that copy is portable and
    /// keeps all of them there, so an older portable copy that predates one of the files doesn't
    /// quietly start writing it to the user's profile.
    /// </summary>
    private static readonly string[] FileNames = ["settings.txt", "highlight.txt", "searches.txt"];

    private readonly string _defaultText;
    private DateTime _lastWrite;

    /// <summary>
    /// Works out where the file lives. Nothing's read until the derived class calls <see cref="Load"/>.
    /// </summary>
    /// <param name="fileName">The file's name, one of <see cref="FileNames"/></param>
    /// <param name="defaultText">What a new file starts with</param>
    protected ConfigFile(string fileName, string defaultText)
    {
        Path = System.IO.Path.Combine(Folder, fileName);
        _defaultText = defaultText;
    }

    /// <summary>
    /// Gets every config file's name, in the order they're exported.
    /// </summary>
    public static IReadOnlyList<string> Names => FileNames;

    public string Path { get; }

    /// <summary>
    /// Gets the file's text: what's on disk, or the defaults if it's missing or can't be read.
    /// </summary>
    /// <returns>The text</returns>
    public string CurrentText()
    {
        try
        {
            return File.Exists(Path) ? File.ReadAllText(Path) : _defaultText;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return _defaultText;
        }
    }

    /// <summary>
    /// Gets the number of lines in the file that couldn't be read, so the window can say so.
    /// </summary>
    public int BadLines { get; protected set; }

    /// <summary>
    /// Gets the folder config files live in: beside the exe for a portable copy, and otherwise the
    /// user's roaming profile.
    /// </summary>
    public static string Folder => FolderOverride ??
        (FileNames.Any(name => File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, name)))
            ? AppContext.BaseDirectory
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lostek"));

    /// <summary>
    /// Gets or sets a folder to use instead, so tests can make a workspace without touching the
    /// real settings.
    /// </summary>
    internal static string? FolderOverride { get; set; }

    /// <summary>
    /// Reads the file again if it's been saved since it was last read.
    /// </summary>
    /// <returns>True if it was read again</returns>
    public bool ReloadIfChanged()
    {
        DateTime lastWrite;
        try
        {
            lastWrite = File.GetLastWriteTimeUtc(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return lastWrite != _lastWrite && Reload();
    }

    /// <summary>
    /// Takes in the file's text, replacing whatever was read before.
    /// </summary>
    /// <param name="text">The file's contents</param>
    protected abstract void Apply(string text);

    /// <summary>
    /// Applies the defaults, writes them out if there's no file yet, then reads the file. Called
    /// at the end of a derived class's constructor, once it's ready for <see cref="Apply"/>.
    /// </summary>
    protected void Load()
    {
        Apply(_defaultText);
        BadLines = 0;
        EnsureExists();
        Reload();
    }

    private bool Reload()
    {
        try
        {
            _lastWrite = File.GetLastWriteTimeUtc(Path);
            Apply(File.ReadAllText(Path));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The editor may still have the file open mid-save; the next poll tries again.
            _lastWrite = default;
            return false;
        }
    }

    private void EnsureExists()
    {
        try
        {
            if (File.Exists(Path)) return;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, _defaultText.ReplaceLineEndings("\r\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep the built-in defaults.
        }
    }
}
