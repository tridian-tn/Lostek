using System.Diagnostics.CodeAnalysis;

namespace Lostek;

/// <summary>
/// A search kept for using again.
/// </summary>
/// <param name="Name">What it's listed as</param>
/// <param name="Pattern">The text or regex to look for</param>
/// <param name="MatchCase">Whether case has to match</param>
/// <param name="Regex">Whether the pattern's a regex</param>
/// <param name="Exclude">Whether the filter pane lists the lines that don't match</param>
/// <remarks>
/// It's a class, and so is <see cref="KeyedSearch"/>, to keep the exe small: native AOT compiles
/// lists and LINQ again for each struct they're used with, but shares one copy among classes.
/// </remarks>
internal sealed record SavedSearch(string Name, string Pattern, bool MatchCase, bool Regex, bool Exclude)
{
    /// <summary>
    /// Says whether it searches for the same thing as another, whatever either's called.
    /// </summary>
    public bool SameSearchAs(SavedSearch other) =>
        Pattern == other.Pattern && MatchCase == other.MatchCase && Regex == other.Regex && Exclude == other.Exclude;

    /// <summary>
    /// Pairs each search with something to know it by that stays the same when it's edited: its
    /// name, and which of the searches with that name it is, counting from 0, so two with the
    /// same name are told apart.
    /// </summary>
    /// <param name="searches">The searches, in the file's order</param>
    /// <returns>Each search with its key</returns>
    public static IEnumerable<KeyedSearch> Keyed(IEnumerable<SavedSearch> searches)
    {
        var seen = new Dictionary<string, int>();
        foreach (var search in searches)
        {
            int nth = seen.GetValueOrDefault(search.Name);
            seen[search.Name] = nth + 1;
            yield return new KeyedSearch(search, $"{search.Name}\0{nth}");
        }
    }

    /// <summary>
    /// Writes it as a line of the searches file.
    /// </summary>
    /// <returns>The line, without a line ending</returns>
    public string Format()
    {
        var options = new List<string>();
        if (MatchCase) options.Add("case");
        if (Regex) options.Add("regex");
        if (Exclude) options.Add("exclude");
        string flags = options.Count == 0 ? "-" : string.Join("+", options);
        if (Name == Pattern && !Pattern.Contains('|')) return $"{flags,-8} {Pattern}";

        // A name can't hold a |, which would end it, so one taken from a regex gets a / instead.
        return $"{flags,-8} {Name.Replace('|', '/')} | {Pattern}";
    }
}

/// <summary>
/// A saved search with something to know it by.
/// </summary>
/// <param name="Search">The search</param>
/// <param name="Key">What to know it by, which stays the same when it's edited</param>
internal sealed record KeyedSearch(SavedSearch Search, string Key);

/// <summary>
/// The saved searches file, searches.txt.
/// </summary>
internal sealed class SavedSearches : ConfigFile
{
    /// <summary>
    /// What a new searches file starts with. It's also used as-is when the file can't be read or written.
    /// </summary>
    public const string DefaultText =
        """
        # Lostek saved searches
        #
        # One search per line: its options, then a name, a | and the text to look for.
        # Without a name and a |, the text is its own name (so text with a | in it, like
        # a regex with alternatives, needs a name). The options are - for none,
        # or any of these joined with +, like case+regex:
        #   case     match case
        #   regex    the text is a regular expression
        #   exclude  the filter pane lists the lines that don't match
        #
        # Pick one with the Find bar's Saved button or Edit > Saved searches; "Save this
        # search" there adds the one you're on. Save this file and Lostek picks the change
        # up straight away.

        regex    Errors | error|exception|fatal
        -        warn
        regex    Slow (a second or more) | \b\d{4,} ?ms\b

        """;

    public SavedSearches()
        : base("searches.txt", DefaultText)
    {
        Load();
    }

    public SavedSearch[] Searches { get; private set; } = [];

    /// <summary>
    /// Turns searches text into searches, skipping blank lines and comments.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">The number of lines that weren't comments but couldn't be read</param>
    /// <returns>The searches, in file order</returns>
    public static SavedSearch[] Parse(string text, out int badLines)
    {
        var bad = new List<int>();
        var searches = Parse(text, bad);
        badLines = bad.Count;
        return searches;
    }

    /// <summary>
    /// Turns searches text into searches, skipping blank lines and comments.
    /// </summary>
    /// <param name="text">The file's contents</param>
    /// <param name="badLines">Given the number, from 1, of each line that wasn't a comment but couldn't be read</param>
    /// <returns>The searches, in file order</returns>
    public static SavedSearch[] Parse(string text, List<int> badLines)
    {
        var searches = new List<SavedSearch>();
        string[] lines = text.Split('\n');
        for (int number = 1; number <= lines.Length; number++)
        {
            string line = lines[number - 1].Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            if (TryParse(line, out var search)) searches.Add(search);
            else badLines.Add(number);
        }

        return [.. searches];
    }

    /// <summary>
    /// Adds a search to the end of the file, unless there's one that searches for the same thing.
    /// The file's read again on the next poll, as if it had been edited.
    /// </summary>
    /// <param name="search">The search</param>
    /// <returns>Why it couldn't be saved, in words; null if it was, or was there already</returns>
    public string? Add(SavedSearch search)
    {
        if (Searches.Any(search.SameSearchAs)) return null;

        try
        {
            // Written back whole, in the encoding it was in, so a line added to a UTF-16 or ANSI file is too.
            ConfigProblem? problem = null;
            var read = File.Exists(Path) ? ConfigText.Read(Path, out problem) : ("", new System.Text.UTF8Encoding(false));
            string name = System.IO.Path.GetFileName(Path);
            if (read is not { } file) return problem is { TooBig: true } big ? string.Format(Strings.SearchesTooBig, name, big.Size) : string.Format(Strings.SearchesNotText, name);

            string existing = file.Text;
            string newline = existing.Contains("\r\n") || existing.Length == 0 ? "\r\n" : "\n";
            string before = existing.Length == 0 || existing.EndsWith('\n') ? "" : newline;
            File.WriteAllText(Path, existing + before + search.Format() + newline, file.Encoding);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ErrorText.Describe(e);
        }

        Searches = [.. Searches, search];
        return null;
    }

    protected override void Apply(string text)
    {
        var bad = new List<int>();
        Searches = Parse(text, bad);
        BadLines = bad;
    }

    private static bool TryParse(string line, [NotNullWhen(true)] out SavedSearch? search)
    {
        search = null;
        string[] parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;

        bool matchCase = false, regex = false, exclude = false;
        if (parts[0] != "-")
        {
            foreach (string option in parts[0].Split('+'))
            {
                switch (option.ToLowerInvariant())
                {
                    case "case": matchCase = true; break;
                    case "regex": regex = true; break;
                    case "exclude": exclude = true; break;
                    default: return false;
                }
            }
        }

        // The name can't hold a |, but the text can: a regex often does.
        string rest = parts[1];
        int bar = rest.IndexOf('|');
        string name = bar < 0 ? rest : rest[..bar].Trim();
        string pattern = bar < 0 ? rest : rest[(bar + 1)..].TrimStart();
        if (name.Length == 0 || pattern.Length == 0) return false;

        search = new SavedSearch(name, pattern, matchCase, regex, exclude);
        return true;
    }
}
