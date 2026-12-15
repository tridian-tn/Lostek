using System.Text;

namespace Lostek.Tests;

public class ConfigTextTests
{
    [Fact]
    public void Decode_FollowsAByteOrderMark()
    {
        Assert.Equal("café", ConfigText.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("café")]).Text);
        Assert.Equal("café", ConfigText.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("café")]).Text);
        Assert.Equal("café", ConfigText.Decode([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("café")]).Text);
    }

    [Fact]
    public void Decode_RecognisesUtf16WithoutAByteOrderMark()
    {
        var (text, encoding) = ConfigText.Decode(Encoding.Unicode.GetBytes("-  warn\r\n-  error\r\n"));

        Assert.Equal("-  warn\r\n-  error\r\n", text);
        Assert.Equal(Encoding.Unicode.GetBytes("x"), encoding.GetBytes("x"));
    }

    [Fact]
    public void Decode_ReadsAnsi_WhenItIsntValidUtf8()
    {
        // An older editor saves é as the one byte 0xE9, which isn't UTF-8.
        var (text, encoding) = ConfigText.Decode(Encoding.Latin1.GetBytes("80FF80  -  café\r\n"));

        Assert.Equal("80FF80  -  café\r\n", text);
        Assert.Equal(Encoding.Latin1.WebName, encoding.WebName);
    }

    [Fact]
    public void Read_RefusesAFileThatsTooBig_OrIsntText()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, new string('x', 2000));
            Assert.Null(ConfigText.Read(path, out var problem, maxBytes: 1000));
            Assert.Equal(new ConfigProblem(TooBig: true, 2000), problem);
            Assert.Equal("2 KB", problem?.Size);

            File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48]);
            Assert.Null(ConfigText.Read(path, out problem));
            Assert.Equal(new ConfigProblem(TooBig: false, 10), problem);

            File.WriteAllText(path, "wrap = on\n");
            Assert.Equal("wrap = on\n", ConfigText.Read(path, out problem)?.Text);
            Assert.Null(problem);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Write_PutsTheNewTextInPlace_AndLeavesNothingBeside()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(folder, "settings.txt");
            File.WriteAllText(path, "wrap = off\n");

            ConfigText.Write(path, "wrap = on\n");

            Assert.Equal("wrap = on\n", File.ReadAllText(path));
            Assert.Equal(["settings.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Write_LeavesTheOldFileAsItWas_WhenItCantPutTheNewOneInPlace()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(folder, "settings.txt");
        try
        {
            File.WriteAllText(path, "wrap = off\n");
            File.SetAttributes(path, FileAttributes.ReadOnly);

            Assert.Throws<UnauthorizedAccessException>(() => ConfigText.Write(path, "wrap = on\n"));

            Assert.Equal("wrap = off\n", File.ReadAllText(path));
            Assert.Equal(["settings.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Write_KeepsAnsi_UnlessTheTextWontFitInIt()
    {
        string path = Path.GetTempFileName();
        try
        {
            ConfigText.Write(path, "café", Encoding.Latin1);
            Assert.Equal(Encoding.Latin1.GetBytes("café"), File.ReadAllBytes(path));

            // Chinese can't be ANSI, so the file goes over to UTF-8 rather than losing it to question marks.
            ConfigText.Write(path, "café 错误", Encoding.Latin1);
            Assert.Equal(Encoding.UTF8.GetBytes("café 错误"), File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void APortableCopy_IsKnownByLosteksOwnHeading_NotJustAFileName()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.txt"), "[General]\ntheme=dark\n");
            Assert.False(ConfigFile.IsPortable(folder));

            File.WriteAllText(Path.Combine(folder, "highlight.txt"), "# Lostek highlight rules\n");
            Assert.True(ConfigFile.IsPortable(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

// Points the config folder elsewhere, so it can't run alongside the other classes that do.
[Collection("Config folder")]
public sealed class MalformedConfigTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-malformed-" + Guid.NewGuid().ToString("N"));

    public MalformedConfigTests()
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
    public void UnreadableLines_AreNamedByNumber()
    {
        Write("settings.txt", "# fine\ntoolbar = off\nnonsense\nfont-size = 500\n\nmore nonsense\nstill more\nand more\n");

        var settings = new Settings();

        Assert.Equal([3, 4, 6, 7, 8], settings.BadLines);
        Assert.False(settings.Values.Toolbar);
        Assert.Equal("settings.txt lines 3, 4, 6 and 2 more can't be read", settings.Describe());
    }

    [Fact]
    public void OneUnreadableLine_IsSaidOfOneLine()
    {
        Write("highlight.txt", "FFC8C8  -  error\nnot a rule\n");

        Assert.Equal("highlight.txt line 2 can't be read", new HighlightRules().Describe());
    }

    [Fact]
    public void AFileThatsTooBig_IsLeftUnread_AndTheDefaultsUsed()
    {
        Write("highlight.txt", string.Concat(Enumerable.Repeat("2026-12-10 09:00:00.000 [INFO ] a log line saved over the rules\n", 20_000)));

        var rules = new HighlightRules();

        Assert.Equal(HighlightRules.Parse(HighlightRules.DefaultText, out _), rules.Rules);
        Assert.Empty(rules.BadLines);
        Assert.Equal("highlight.txt is too big to be one of Lostek's files (1 MB), so it's on its defaults", rules.Describe());
    }

    [Fact]
    public void AFileThatIsntText_IsLeftUnread_AndTheDefaultsUsed()
    {
        File.WriteAllBytes(Path.Combine(_folder, "settings.txt"), [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00]);

        var settings = new Settings();

        Assert.Equal(SettingsValues.Defaults, settings.Values);
        Assert.Equal("settings.txt isn't a text file, so it's on its defaults", settings.Describe());
    }

    [Fact]
    public void ADeletedFile_ComesBackWithItsDefaults()
    {
        Write("settings.txt", "toolbar = off\n");
        var settings = new Settings();
        Assert.False(settings.Values.Toolbar);

        File.Delete(settings.Path);

        Assert.True(settings.ReloadIfChanged());
        Assert.True(settings.Values.Toolbar);
        Assert.Equal(Settings.DefaultText.ReplaceLineEndings(), File.ReadAllText(settings.Path).ReplaceLineEndings());
        Assert.False(settings.ReloadIfChanged());
    }

    [Fact]
    public void FixingAFile_ClearsWhatWasSaidAboutIt()
    {
        File.WriteAllBytes(Path.Combine(_folder, "settings.txt"), [0x00, 0x01, 0x02, 0x00]);
        var settings = new Settings();
        Assert.NotNull(settings.Describe());

        Write("settings.txt", "toolbar = off\n");
        File.SetLastWriteTimeUtc(settings.Path, DateTime.UtcNow.AddMinutes(1));

        Assert.True(settings.ReloadIfChanged());
        Assert.Null(settings.Describe());
        Assert.False(settings.Values.Toolbar);
    }

    [Fact]
    public void TakingTheOldWrap_LeavesAFileThatIsntSettingsAlone()
    {
        byte[] binary = [0x4D, 0x5A, 0x00, 0x00, 0x01];
        File.WriteAllBytes(Path.Combine(_folder, "settings.txt"), binary);
        var settings = new Settings();

        Assert.Null(settings.TakeOldWrap());
        Assert.Equal(binary, File.ReadAllBytes(settings.Path));
    }

    [Fact]
    public void AddingASearch_KeepsTheFilesEncoding()
    {
        File.WriteAllBytes(Path.Combine(_folder, "searches.txt"), Encoding.Latin1.GetBytes("-  café\r\n"));
        var searches = new SavedSearches();

        Assert.Null(searches.Add(new SavedSearch("crème", "crème", false, false, false)));

        Assert.Equal("-  café\r\n-        crème\r\n", Encoding.Latin1.GetString(File.ReadAllBytes(searches.Path)));
    }

    [Fact]
    public void AddingASearch_ToAFileThatIsntText_SaysSo()
    {
        File.WriteAllBytes(Path.Combine(_folder, "searches.txt"), [0x00, 0x01, 0x00, 0x02]);
        var searches = new SavedSearches();

        Assert.Equal("searches.txt isn't a text file: put it right, or delete it to start again.", searches.Add(new SavedSearch("x", "x", false, false, false)));
    }

    [Fact]
    public void ASessionThatIsntText_HasNoTabs()
    {
        string path = Path.Combine(_folder, "broken.txt");
        File.WriteAllBytes(path, [0x00, 0x74, 0x00, 0x61, 0x00, 0x62]);

        Assert.Empty(Session.Load(path).Paths);
    }

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_folder, name), text);
}
