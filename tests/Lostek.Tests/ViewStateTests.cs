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
        Assert.Equal(wrap, ViewState.Parse(text).Wrap);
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
    public void WindowAndFilterHeight_AreSaved_AndReadBack()
    {
        var state = new ViewState(_folder);
        Assert.Null(state.Window);
        Assert.Equal(0, state.FilterHeight);

        state.SetWindow(new WindowPlace(-1200, 40, 900, 520, 144, true));
        state.SetFilterHeight(180);
        var again = new ViewState(_folder);

        Assert.Equal(new WindowPlace(-1200, 40, 900, 520, 144, true), again.Window);
        Assert.Equal(180, again.FilterHeight);
        Assert.False(again.Wrap);
    }

    [Fact]
    public void SetWrap_KeepsTheWindowsPlace()
    {
        var state = new ViewState(_folder);
        state.SetWindow(new WindowPlace(10, 20, 800, 600, 96, false));
        state.SetWrap(true);

        Assert.Equal(new WindowPlace(10, 20, 800, 600, 96, false), new ViewState(_folder).Window);
    }

    [Fact]
    public void TwoLosteks_EachSaveOnlyWhatTheyChange()
    {
        var first = new ViewState(_folder);
        var second = new ViewState(_folder);

        first.SetWrap(true);
        first.SetFilterHeight(250);
        second.SetWindow(new WindowPlace(10, 20, 800, 600, 96, false));
        var after = new ViewState(_folder);

        Assert.True(after.Wrap);
        Assert.Equal(250, after.FilterHeight);
        Assert.Equal(new WindowPlace(10, 20, 800, 600, 96, false), after.Window);
    }

    [Fact]
    public void AStateFileThatsBeenSavedOver_IsReplacedWithWhatThisLostekHas()
    {
        var state = new ViewState(_folder);
        state.SetWrap(true);
        File.WriteAllBytes(state.Path, [0x00, 0x77, 0x00, 0x01]);

        state.SetFilterHeight(250);
        var after = new ViewState(_folder);

        Assert.True(after.Wrap);
        Assert.Equal(250, after.FilterHeight);
    }

    [Fact]
    public void SetWindow_TheSamePlaceAgain_DoesntWriteTheFile()
    {
        var state = new ViewState(_folder);
        var place = new WindowPlace(10, 20, 800, 600, 96, false);
        state.SetWindow(place);
        File.Delete(state.Path);

        state.SetWindow(place);
        state.SetFilterHeight(0);

        Assert.False(File.Exists(state.Path));
    }

    [Fact]
    public void Format_WithoutAWindowOrFilterHeight_LeavesTheirLinesOut()
    {
        string text = ViewState.Format(new StateValues(false, null, 0));

        Assert.DoesNotContain("window =", text);
        Assert.DoesNotContain("window-dpi", text);
        Assert.DoesNotContain("maximised", text);
        Assert.DoesNotContain("filter-height", text);
    }

    [Fact]
    public void Parse_AWindowWithoutItsDpi_TakesItAs96()
    {
        var (_, window, _) = ViewState.Parse("window = 1, 2, 300, 400\nmaximised = on\n");

        Assert.Equal(new WindowPlace(1, 2, 300, 400, 96, true), window);
    }

    [Theory]
    [InlineData("window = 1, 2, 300\n")]
    [InlineData("window = 1, 2, 300, 400, 5\n")]
    [InlineData("window = 1, 2, wide, 400\n")]
    [InlineData("window = 1, 2, 0, 400\n")]
    [InlineData("window = 1, 2, 300, -400\n")]
    [InlineData("window = 1, 2, 300, 4000000\n")]
    [InlineData("maximised = on\n")]
    public void Parse_AWindowThatIsntAllThere_IsLeftToWindows(string text)
    {
        Assert.Null(ViewState.Parse(text).Window);
    }

    [Theory]
    [InlineData("window-dpi = 20\n")]
    [InlineData("window-dpi = 5000\n")]
    [InlineData("window-dpi = lots\n")]
    public void Parse_ADpiOutOfRange_StaysAt96(string dpi)
    {
        Assert.Equal(96u, ViewState.Parse("window = 1, 2, 300, 400\n" + dpi).Window?.Dpi);
    }

    [Theory]
    [InlineData("filter-height = -5\n")]
    [InlineData("filter-height = tall\n")]
    [InlineData("filter-height = 999999\n")]
    public void Parse_AFilterHeightThatCantBeRead_IsTheDefault(string text)
    {
        Assert.Equal(0, ViewState.Parse(text).FilterHeight);
    }

    [Fact]
    public void AWrapLineInSettings_IsntCountedAsUnreadable()
    {
        Settings.Parse("wrap = on\n", out int bad);

        Assert.Equal(0, bad);
    }
}
