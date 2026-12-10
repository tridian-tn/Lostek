namespace Lostek.Tests;

public sealed class SettingsBundleTests : IDisposable
{
    private static readonly string[] Known = ["settings.txt", "highlight.txt", "searches.txt"];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-bundle-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void FormatThenParse_GivesBackEachFile()
    {
        var files = new (string, string)[] { ("settings.txt", "font = Consolas\nwrap = on\n"), ("highlight.txt", "FFC8C8 - error\r\n\r\nFFF0AA - warn") };

        var parsed = SettingsBundle.Parse(SettingsBundle.Format(files, new DateTime(2026, 12, 10, 18, 45, 0)), Known);

        Assert.Equal(2, parsed.Count);
        Assert.Equal("font = Consolas\r\nwrap = on\r\n", parsed["settings.txt"]);
        Assert.Equal("FFC8C8 - error\r\n\r\nFFF0AA - warn\r\n", parsed["highlight.txt"]);
    }

    [Fact]
    public void Format_SaysWhatItIs_AndPutsEachFileUnderItsName()
    {
        string text = SettingsBundle.Format([("settings.txt", "wrap = on")], new DateTime(2026, 12, 10, 18, 45, 0));

        Assert.Equal("# Lostek settings, exported 2026-12-10 18:45. File > Import settings reads it back.\r\n\r\n[settings.txt]\r\nwrap = on\r\n", text);
    }

    [Fact]
    public void Parse_TakesOtherBracketedLines_AsText()
    {
        var parsed = SettingsBundle.Parse("[searches.txt]\n-  [notes.txt]\n[SEARCHES.TXT]\n-  warn\n", Known);

        Assert.Equal("-  warn\r\n", Assert.Single(parsed).Value);
    }

    [Fact]
    public void Parse_FindsNothing_InAFileThatIsntABundle()
    {
        Assert.Empty(SettingsBundle.Parse("font = Consolas\nwrap = on\n", Known));
    }

    [Fact]
    public void Import_ReplacesTheFiles_KeepingTheOldOnesAsBak()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.txt"), "old settings");
        File.WriteAllText(Path.Combine(_folder, "highlight.txt"), "old rules");

        string? error = SettingsBundle.Import(_folder, new Dictionary<string, string> { ["settings.txt"] = "new settings", ["searches.txt"] = "new searches" });

        Assert.Null(error);
        Assert.Equal("new settings", File.ReadAllText(Path.Combine(_folder, "settings.txt")));
        Assert.Equal("old settings", File.ReadAllText(Path.Combine(_folder, "settings.txt.bak")));
        Assert.Equal("new searches", File.ReadAllText(Path.Combine(_folder, "searches.txt")));
        Assert.False(File.Exists(Path.Combine(_folder, "searches.txt.bak")));
        Assert.Equal("old rules", File.ReadAllText(Path.Combine(_folder, "highlight.txt")));
    }
}
