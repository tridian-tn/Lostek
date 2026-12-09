namespace Lostek.Tests;

public class HighlightTests
{
    [Fact]
    public void Parse_ReadsColoursAsColorrefs()
    {
        var rules = HighlightRules.Parse("FF8000  #0000FF  timed out", out int badLines);

        var rule = Assert.Single(rules);
        Assert.Equal(0, badLines);
        Assert.Equal("timed out", rule.Needle);
        Assert.Equal(0x0080FFu, rule.Back);
        Assert.Equal(0xFF0000u, rule.Fore);
    }

    [Fact]
    public void Parse_SkipsCommentsAndCountsBadLines()
    {
        var rules = HighlightRules.Parse("# comment\n\nFFC8C8 - error\nnot a rule\nGGGGGG - warn\n", out int badLines);

        var rule = Assert.Single(rules);
        Assert.Equal("error", rule.Needle);
        Assert.Null(rule.Fore);
        Assert.Equal(2, badLines);
    }

    [Theory]
    [InlineData("2026-12-09 [ERROR] boom", true)]
    [InlineData("an Error happened", true)]
    [InlineData("all fine", false)]
    public void Matches_IgnoresCase(string line, bool expected)
    {
        var rule = new HighlightRule("error", null, null);

        Assert.Equal(expected, rule.Matches(line));
    }

    [Fact]
    public void PortableRulesFile_MatchesTheBuiltInDefaults()
    {
        // The portable zip ships packaging/highlight.txt beside the exe; it should say exactly what
        // a fresh install would write.
        string shipped = File.ReadAllText(Path.Combine(RepoRoot(), "packaging", "highlight.txt"));

        Assert.Equal(HighlightRules.DefaultText.ReplaceLineEndings(), shipped.ReplaceLineEndings());
    }

    [Fact]
    public void Matches_IgnoresCaseBeyondAscii()
    {
        var rule = new HighlightRule("café", null, null);

        Assert.True(rule.Matches("CAFÉ opened"));
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Lostek.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Couldn't find the repository root above the test output.");
    }
}
