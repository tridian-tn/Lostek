namespace Lostek.Tests;

public class SettingsTests
{
    [Fact]
    public void Parse_TheDefaultFile_GivesTheDefaults()
    {
        var values = Settings.Parse(Settings.DefaultText, out int badLines);

        Assert.Equal(SettingsValues.Defaults, values);
        Assert.Equal(0, badLines);
    }

    [Fact]
    public void Parse_ReadsEverySetting()
    {
        const string text = """
            font = Cascadia Mono
            FONT-SIZE = 11.5
            line-spacing=-2
            text-offset = -1
            tab-width = 8
            wrap = On
            tabs = Left
            restore-session = off
            toolbar = off
            """;

        var values = Settings.Parse(text, out int badLines);

        Assert.Equal(new SettingsValues("Cascadia Mono", 11.5, -2, -1, 8, true, TabPosition.Left, false, false), values);
        Assert.Equal(0, badLines);
    }

    [Fact]
    public void Parse_MissingSettingsKeepTheirDefaults()
    {
        var values = Settings.Parse("tab-width = 2", out _);

        Assert.Equal(SettingsValues.Defaults with { TabWidth = 2 }, values);
    }

    [Theory]
    [InlineData("font =")]
    [InlineData("font = A font name far too long for GDI to take")]
    [InlineData("font-size = 5")]
    [InlineData("font-size = 73")]
    [InlineData("font-size = ten")]
    [InlineData("line-spacing = 41")]
    [InlineData("text-offset = -11")]
    [InlineData("tab-width = 0")]
    [InlineData("tab-width = 4.5")]
    [InlineData("wrap = sometimes")]
    [InlineData("tabs = middle")]
    [InlineData("tabs = 2")]
    [InlineData("restore-session = maybe")]
    [InlineData("toolbar = hidden")]
    [InlineData("colour = red")]
    [InlineData("tab-width 4")]
    public void Parse_UnreadableLines_AreCountedAndKeepTheDefault(string line)
    {
        var values = Settings.Parse($"# comment\n\n{line}\n", out int badLines);

        Assert.Equal(SettingsValues.Defaults, values);
        Assert.Equal(1, badLines);
    }

    [Fact]
    public void Parse_FontSizeIgnoresTheMachinesDecimalSeparator()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal(10.5, Settings.Parse("font-size = 10.5", out _).FontSize);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact]
    public void WithValue_ChangesTheLineInPlaceAndKeepsTheRest()
    {
        const string text = "# a comment\r\nfont = Consolas\r\nwrap = off\r\ntab-width = 4\r\n";

        string updated = Settings.WithValue(text, "wrap", "on");

        Assert.Equal("# a comment\r\nfont = Consolas\r\nwrap = on\r\ntab-width = 4\r\n", updated);
    }

    [Fact]
    public void WithValue_ChangesTheLastLineForTheSetting_BecauseThatsTheOneThatCounts()
    {
        string updated = Settings.WithValue("wrap = on\nWRAP=off\n", "wrap", "on");

        Assert.Equal("wrap = on\nwrap = on\n", updated);
        Assert.True(Settings.Parse(updated, out _).Wrap);
    }

    [Fact]
    public void WithValue_IgnoresCommentsThatMentionTheSetting()
    {
        string updated = Settings.WithValue("# wrap = on is allowed\nfont = Consolas", "wrap", "on");

        Assert.Equal("# wrap = on is allowed\nfont = Consolas\nwrap = on\n", updated);
    }

    [Theory]
    [InlineData("", "wrap = on\r\n")]
    [InlineData("font = Consolas\r\n", "font = Consolas\r\nwrap = on\r\n")]
    [InlineData("font = Consolas", "font = Consolas\r\nwrap = on\r\n")]
    [InlineData("font = Consolas\nfont-size = 10", "font = Consolas\nfont-size = 10\nwrap = on\n")]
    public void WithValue_AddsTheSettingWhenItsMissing(string text, string expected)
    {
        Assert.Equal(expected, Settings.WithValue(text, "wrap", "on"));
    }

    [Fact]
    public void PortableSettingsFile_MatchesTheBuiltInDefaults()
    {
        string shipped = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "packaging", "settings.txt"));

        Assert.Equal(Settings.DefaultText.ReplaceLineEndings(), shipped.ReplaceLineEndings());
    }
}
