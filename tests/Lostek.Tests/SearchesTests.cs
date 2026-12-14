namespace Lostek.Tests;

// Both classes that point the config folder elsewhere are in this collection, so they never run
// at the same time and write into each other's folders.
[Collection("Config folder")]
public sealed class SavedSearchesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-searches-" + Guid.NewGuid().ToString("N"));

    public SavedSearchesTests()
    {
        Directory.CreateDirectory(_folder);
        ConfigFile.FolderOverride = _folder;
    }

    public void Dispose()
    {
        ConfigFile.FolderOverride = null;
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void Parse_ReadsOptionsNamesAndText()
    {
        var searches = SavedSearches.Parse(
            """
            # a comment
            -              warn
            case+regex     Slow | took \d{4,} ms
            exclude        Not health checks | GET /health

            """,
            out int bad);

        Assert.Equal(0, bad);
        Assert.Equal(
            [
                new SavedSearch("warn", "warn", false, false, false),
                new SavedSearch("Slow", @"took \d{4,} ms", true, true, false),
                new SavedSearch("Not health checks", "GET /health", false, false, true),
            ],
            searches);
    }

    [Fact]
    public void Parse_KeepsEveryBarAfterTheFirst_InTheText()
    {
        var search = Assert.Single(SavedSearches.Parse("regex  Errors | error|fatal", out _));

        Assert.Equal(("Errors", "error|fatal"), (search.Name, search.Pattern));
    }

    [Theory]
    [InlineData("caps   error")]
    [InlineData("case")]
    [InlineData("-  Name |")]
    [InlineData("-  | text")]
    public void Parse_CountsLinesItCantRead(string line)
    {
        Assert.Empty(SavedSearches.Parse(line, out int bad));
        Assert.Equal(1, bad);
    }

    [Theory]
    [InlineData("warn", false, false, false)]
    [InlineData(@"took \d+ ms", true, true, true)]
    [InlineData("error|fatal", false, true, false)]
    public void Format_ReadsBackAsTheSameSearch(string pattern, bool matchCase, bool regex, bool exclude)
    {
        var search = new SavedSearch(pattern, pattern, matchCase, regex, exclude);

        var read = Assert.Single(SavedSearches.Parse(search.Format(), out _));

        Assert.True(read.SameSearchAs(search));
    }

    [Fact]
    public void Format_GivesARegexWithABarAName_ThatCantEndEarly()
    {
        var search = new SavedSearch("error|fatal", "error|fatal", false, true, false);

        Assert.Equal("regex    error/fatal | error|fatal", search.Format());
    }

    [Fact]
    public void Add_AppendsToTheFile_AndSkipsOneThatsThereAlready()
    {
        var searches = new SavedSearches();
        int before = searches.Searches.Length;
        var added = new SavedSearch("timeout", "timeout", true, false, false);

        Assert.Null(searches.Add(added));
        Assert.Null(searches.Add(added with { Name = "another name" }));

        string text = File.ReadAllText(searches.Path);
        Assert.EndsWith("case     timeout\r\n", text);
        Assert.Single(SavedSearches.Parse(text, out _), search => search.Pattern == "timeout");
        Assert.Equal(before + 1, SavedSearches.Parse(text, out _).Length);
    }

    [Fact]
    public void Add_StartsANewLine_WhenTheFileDoesntEndWithOne_InTheFilesOwnLineEndings()
    {
        File.WriteAllText(Path.Combine(_folder, "searches.txt"), "-  warn");
        var searches = new SavedSearches();

        searches.Add(new SavedSearch("error", "error", false, false, false));

        Assert.Equal("-  warn\n-        error\n", File.ReadAllText(searches.Path));
    }

    [Fact]
    public void PortableSearchesFile_MatchesTheBuiltInDefaults()
    {
        string shipped = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "packaging", "searches.txt"));

        Assert.Equal(SavedSearches.DefaultText.ReplaceLineEndings(), shipped.ReplaceLineEndings());
    }

    [Fact]
    public void AFileThatCantBeOpened_SaysSo_UntilItsReadAgain()
    {
        var searches = new SavedSearches();
        File.WriteAllText(searches.Path, "- new | new\n");
        File.SetLastWriteTimeUtc(searches.Path, DateTime.UtcNow.AddMinutes(1));

        using (File.Open(searches.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(searches.ReloadIfChanged());
            Assert.True(searches.ReadFailed);
        }

        Assert.True(searches.ReloadIfChanged());
        Assert.False(searches.ReadFailed);
        Assert.Equal("new", Assert.Single(searches.Searches).Name);
    }

    [Fact]
    public void Defaults_AllRead()
    {
        Assert.Equal(3, SavedSearches.Parse(SavedSearches.DefaultText, out int bad).Length);
        Assert.Equal(0, bad);
    }
}
