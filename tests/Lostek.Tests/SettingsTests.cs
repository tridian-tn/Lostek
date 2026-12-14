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

        Assert.Equal(new SettingsValues("Cascadia Mono", 11.5, -2, -1, 8, TabPosition.Left, false, false), values);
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
        string updated = Settings.WithValue("toolbar = on\nTOOLBAR=on\n", "toolbar", "off");

        Assert.Equal("toolbar = on\ntoolbar = off\n", updated);
        Assert.False(Settings.Parse(updated, out _).Toolbar);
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

[Collection("Config folder")]
public sealed class SettingsWriteTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-settings-write-" + Guid.NewGuid().ToString("N"));

    public SettingsWriteTests()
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
    public void Changes_ListsJustWhatsDifferent_AsItsWritten()
    {
        var before = SettingsValues.Defaults;
        var after = before with { FontSize = 10.5, LineSpacing = -2, Tabs = TabPosition.Left, Toolbar = false };

        Assert.Equal([("font-size", "10.5"), ("line-spacing", "-2"), ("tabs", "left"), ("toolbar", "off")], Settings.Changes(before, after));
        Assert.Empty(Settings.Changes(before, before));
    }

    [Theory]
    [InlineData("language = en-US", "en-US")]
    [InlineData("language = auto", "auto")]
    [InlineData("language = zh-Hant-TW", "zh-Hant-TW")]
    public void Parse_ReadsTheLanguage(string line, string expected)
    {
        Assert.Equal(expected, Settings.Parse(line, out int bad).Language);
        Assert.Equal(0, bad);
    }

    [Theory]
    [InlineData("language = english")]
    [InlineData("language = en_US")]
    [InlineData("language = ")]
    public void Parse_CountsALanguageItCantRead(string line)
    {
        Assert.Equal("auto", Settings.Parse(line, out int bad).Language);
        Assert.Equal(1, bad);
    }

    [Fact]
    public void Changes_ReadBackAsTheValuesWanted()
    {
        var wanted = SettingsValues.Defaults with { Font = "Cascadia Mono", FontSize = 11.25, TextOffset = 3, TabWidth = 8, Language = "en-US", Tabs = TabPosition.Right, RestoreSession = false };
        string text = Settings.DefaultText;
        foreach (var (name, value) in Settings.Changes(SettingsValues.Defaults, wanted)) text = Settings.WithValue(text, name, value);

        Assert.Equal(wanted, Settings.Parse(text, out int bad));
        Assert.Equal(0, bad);
    }

    [Fact]
    public void SetValues_ChangesJustThoseLines_KeepingComments()
    {
        string path = Path.Combine(_folder, "settings.txt");
        File.WriteAllText(path, "# my own note\r\nfont = Consolas\r\ntoolbar = on\r\n");
        var settings = new Settings();

        Assert.Null(settings.SetValues([("toolbar", "off"), ("tab-width", "8")]));

        Assert.Equal("# my own note\r\nfont = Consolas\r\ntoolbar = off\r\ntab-width = 8\r\n", File.ReadAllText(path));
        Assert.False(settings.Values.Toolbar);
        Assert.Equal(8, settings.Values.TabWidth);
    }

    [Fact]
    public void SetValues_OnAFileThatIsntSettings_KeepsItAsBak_AndStartsFromTheDefaults()
    {
        string path = Path.Combine(_folder, "settings.txt");
        byte[] binary = [0x4D, 0x5A, 0x00, 0x00, 0x01];
        File.WriteAllBytes(path, binary);
        var settings = new Settings();

        Assert.Null(settings.SetValues([("toolbar", "off")]));

        Assert.Equal(binary, File.ReadAllBytes(path + ".bak"));
        Assert.False(settings.Values.Toolbar);
        Assert.Null(settings.Describe());
        Assert.StartsWith("# Lostek settings", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("single-instance = off\n", false)]
    [InlineData("single-instance = on\n", true)]
    [InlineData("", true)]
    public void SingleInstance_IsReadAndOnByDefault(string text, bool expected)
    {
        Assert.Equal(expected, Settings.Parse(text, out int bad).SingleInstance);
        Assert.Equal(0, bad);
    }

    [Fact]
    public void Changes_WritesSingleInstance()
    {
        var changes = Settings.Changes(SettingsValues.Defaults, SettingsValues.Defaults with { SingleInstance = false });

        Assert.Equal([("single-instance", "off")], changes);
    }
}
