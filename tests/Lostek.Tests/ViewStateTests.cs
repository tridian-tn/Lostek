namespace Lostek.Tests;

// Points the config folder elsewhere, so it can't run alongside the other classes that do.
[Collection("Config folder")]
public sealed class ViewStateTests : IDisposable
{
    // The settings file as Lostek wrote it before wrapping moved to state.txt.
    private const string OldSettings =
        "# Lostek settings\r\n\r\ntab-width = 4\r\n\r\n" +
        "# Whether long lines wrap onto the next row (on or off). View > Wrap long lines\r\n" +
        "# (Alt+Z) changes this for you.\r\nwrap = on\r\n\r\n" +
        "# Which side of the window the tabs go on: top, bottom, left or right.\r\ntabs = top\r\n";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-state-" + Guid.NewGuid().ToString("N"));

    public ViewStateTests()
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
    public void Wrap_IsSaved_AndReadBack()
    {
        var state = new ViewState(_folder);
        Assert.False(state.Exists);
        Assert.False(state.Wrap);

        state.SetWrap(true);
        var again = new ViewState(_folder);

        Assert.True(again.Exists);
        Assert.True(again.Wrap);
        Assert.Contains("wrap = on", File.ReadAllText(Path.Combine(_folder, "state.txt")));
    }

    [Theory]
    [InlineData("wrap = on\n", true)]
    [InlineData("WRAP=On\r\n", true)]
    [InlineData("wrap = off\n", false)]
    [InlineData("wrap = sideways\nnonsense\n", false)]
    [InlineData("", false)]
    public void Parse_TakesWrap_AndSkipsTheRest(string text, bool wrap)
    {
        Assert.Equal(wrap, ViewState.Parse(text));
    }

    [Fact]
    public void AStateFileThatIsntText_LeavesTheDefaults()
    {
        File.WriteAllBytes(Path.Combine(_folder, "state.txt"), [0x00, 0x77, 0x00, 0x01]);

        Assert.False(new ViewState(_folder).Wrap);
    }

    [Fact]
    public void WithoutOldWrap_TakesTheSettingAndLostekSCommentOut()
    {
        var (text, wrap) = Settings.WithoutOldWrap(OldSettings);

        Assert.True(wrap);
        Assert.Equal(
            "# Lostek settings\r\n\r\ntab-width = 4\r\n\r\n# Which side of the window the tabs go on: top, bottom, left or right.\r\ntabs = top\r\n",
            text);
    }

    [Fact]
    public void WithoutOldWrap_LeavesTextWithoutOneAsItIs()
    {
        Assert.Equal(("tab-width = 4\n", (bool?)null), Settings.WithoutOldWrap("tab-width = 4\n"));
    }

    [Fact]
    public void AnOldWrapSetting_MovesToStateTxt_TheFirstTime()
    {
        File.WriteAllText(Path.Combine(_folder, "settings.txt"), OldSettings);

        var workspace = new Workspace();

        Assert.True(workspace.State.Wrap);
        Assert.True(File.Exists(Path.Combine(_folder, "state.txt")));
        Assert.DoesNotContain("wrap", File.ReadAllText(Path.Combine(_folder, "settings.txt")));
        Assert.Empty(workspace.Settings.BadLines);
    }

    [Fact]
    public void AnOldWrapSetting_DoesntOverrideStateTxt_ButStillGoes()
    {
        File.WriteAllText(Path.Combine(_folder, "settings.txt"), OldSettings);
        File.WriteAllText(Path.Combine(_folder, "state.txt"), "wrap = off\r\n");

        var workspace = new Workspace();

        Assert.False(workspace.State.Wrap);
        Assert.DoesNotContain("wrap", File.ReadAllText(Path.Combine(_folder, "settings.txt")));
    }

    [Fact]
    public void AWrapLineInSettings_IsntCountedAsUnreadable()
    {
        Settings.Parse("wrap = on\n", out int bad);

        Assert.Equal(0, bad);
    }
}
