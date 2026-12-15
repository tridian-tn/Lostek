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
    private bool _missing;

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
            return File.Exists(Path) && ConfigText.Read(Path, out _) is { } read ? read.Text : _defaultText;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return _defaultText;
        }
    }

    /// <summary>
    /// Gets what a new file of this kind starts with, with Windows line endings.
    /// </summary>
    public string DefaultContents => _defaultText.ReplaceLineEndings("\r\n");

    /// <summary>
    /// Gets the lines in the file that weren't comments but couldn't be read, numbered from 1, so
    /// the window can say where they are.
    /// </summary>
    public IReadOnlyList<int> BadLines { get; protected set; } = [];

    /// <summary>
    /// Gets what's wrong with the file as a whole, in words that follow its name, when it couldn't
    /// be used at all and the defaults are in use instead; null otherwise.
    /// </summary>
    public ConfigProblem? Problem { get; private set; }

    /// <summary>
    /// Says what's wrong with the file, for the title bar: the whole file, or which lines.
    /// </summary>
    /// <returns>The description, or null when nothing is</returns>
    public string? Describe()
    {
        string name = System.IO.Path.GetFileName(Path);
        if (Problem is { } problem) return problem.TooBig ? string.Format(Strings.ConfigTooBig, name, problem.Size) : string.Format(Strings.ConfigNotText, name);
        if (BadLines.Count == 0) return null;

        const int MostListed = 3;
        string lines = string.Join(", ", BadLines.Take(MostListed));
        if (BadLines.Count > MostListed) return string.Format(Strings.ConfigBadLinesMore, name, lines, BadLines.Count - MostListed);
        return string.Format(Language.IsSingular(BadLines.Count) ? Strings.ConfigBadLineOne : Strings.ConfigBadLinesOther, name, lines);
    }

    /// <summary>
    /// Gets the folder config files live in: beside the exe for a portable copy, and otherwise the
    /// user's roaming profile. It's worked out once, so a file turning up beside the exe while
    /// Lostek's running doesn't split its config between two folders.
    /// </summary>
    public static string Folder => FolderOverride ?? FoundFolder.Value;

    private static readonly Lazy<string> FoundFolder = new(() => IsPortable(AppContext.BaseDirectory)
        ? AppContext.BaseDirectory
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lostek"));

    /// <summary>
    /// Says whether a folder holds a portable copy's config: one of Lostek's config files,
    /// starting with the heading Lostek gives them, such as "# Lostek settings". Another
    /// program's settings.txt beside the exe doesn't count.
    /// </summary>
    /// <param name="folder">The folder</param>
    /// <returns>Whether it does</returns>
    internal static bool IsPortable(string folder) => FileNames.Any(name => HasHeading(System.IO.Path.Combine(folder, name)));

    /// <summary>
    /// Says whether a file starts with the heading Lostek gives its config files.
    /// </summary>
    private static bool HasHeading(string path)
    {
        try
        {
            return File.Exists(path) && ConfigText.Read(path, out _) is { } read && read.Text.TrimStart().StartsWith("# Lostek", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gets or sets a folder to use instead, so tests can make a workspace without touching the
    /// real settings.
    /// </summary>
    internal static string? FolderOverride { get; set; }

    /// <summary>
    /// Reads the file again if it's been saved since it was last read. A file that's been deleted
    /// is written out again with its defaults, as on first run, so deleting one resets it.
    /// </summary>
    /// <returns>True if it was read again</returns>
    public bool ReloadIfChanged()
    {
        if (!File.Exists(Path))
        {
            // Once only: if it can't be written back, there's no sense trying again every poll.
            if (_missing) return false;
            _missing = true;
            Load();
            return true;
        }

        _missing = false;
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
    /// Says whether what was last read is still what's in the file, and nothing's writing to it.
    /// The time alone doesn't say so: a file can be held open by an editor that's about to write.
    /// </summary>
    /// <returns>False if it's changed, or can't be opened to see</returns>
    public bool IsUpToDate()
    {
        try
        {
            using var file = File.Open(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return File.GetLastWriteTimeUtc(Path) == _lastWrite;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
        BadLines = [];
        Problem = null;
        EnsureExists();
        Reload();
    }

    /// <summary>
    /// Reads the file now, whether or not its last-write time has moved. Lostek's own writes call
    /// this: on some file systems, a write soon after another can leave the time where it was, so
    /// <see cref="ReloadIfChanged"/> wouldn't see it.
    /// </summary>
    /// <returns>True if it was read</returns>
    public bool Reload()
    {
        try
        {
            _lastWrite = File.GetLastWriteTimeUtc(Path);
            var read = ConfigText.Read(Path, out var problem);
            Problem = problem;
            Apply(read?.Text ?? _defaultText);
            if (read is null) BadLines = [];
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
            ConfigText.Write(Path, _defaultText.ReplaceLineEndings("\r\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep the built-in defaults.
        }
    }
}
