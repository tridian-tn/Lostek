namespace Lostek.Tests;

public class HighlightTests
{
    [Fact]
    public void ARuleThatRunsOutOfTime_ColoursNothingAfterwards()
    {
        var rule = new HighlightRule("(x+)+y", null, null, IsRegex: true);

        Assert.False(rule.Matches(new string('x', 40) + "!"));
        Assert.False(rule.Matches("xy"));

        // The regexes made are let go of after a few hundred, as typing patterns makes one a key.
        for (int i = 0; i < 300; i++) new HighlightRule($"other {i}", null, null, IsRegex: true).Matches("line");
        Assert.False(rule.Matches("xy"));
    }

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
        string shipped = File.ReadAllText(Path.Combine(TestPaths.RepoRoot(), "packaging", "highlight.txt"));

        Assert.Equal(HighlightRules.DefaultText.ReplaceLineEndings(), shipped.ReplaceLineEndings());
    }

    [Fact]
    public void Matches_IgnoresCaseBeyondAscii()
    {
        var rule = new HighlightRule("café", null, null);

        Assert.True(rule.Matches("CAFÉ opened"));
    }
}

public class HighlightFormatTests
{
    [Fact]
    public void Parse_ReadsOptions()
    {
        var rule = Assert.Single(HighlightRules.Parse("FF0000  -  +case+invert+bold+italic+underline+strike  Timed Out", out int bad));

        Assert.Equal(0, bad);
        Assert.Equal(new HighlightRule("Timed Out", null, 0x0000FF, MatchCase: true, Invert: true, Bold: true, Italic: true, Underline: true, Strikeout: true), rule);
        Assert.Equal(TextStyle.Bold | TextStyle.Italic | TextStyle.Underline | TextStyle.Strikeout, rule.Style);
        Assert.Equal(rule, Assert.Single(HighlightRules.Parse(rule.Format(), out _)));
    }

    [Theory]
    [InlineData("FFC8C8  -  +nope  error")]
    [InlineData("FFC8C8  -  +bold")]
    [InlineData("FFC8C8  -  \"\"")]
    public void Parse_CountsBadOptionsAndEmptyText(string line)
    {
        Assert.Empty(HighlightRules.Parse(line, out int bad));
        Assert.Equal(1, bad);
    }

    [Fact]
    public void Parse_KeepsSpacesInQuotes()
    {
        var rule = Assert.Single(HighlightRules.Parse("FFFFFF  000000  \"  at \"", out _));

        Assert.Equal("  at ", rule.Needle);
    }

    [Theory]
    [InlineData("error", "FFC8C8  -       error")]
    [InlineData(" ERROR ", "FFC8C8  -       \" ERROR \"")]
    [InlineData("+1 more", "FFC8C8  -       \"+1 more\"")]
    [InlineData("\"quoted\"", "FFC8C8  -       \"\"quoted\"\"")]
    public void Format_QuotesOnlyWhenItHasTo_AndReadsBack(string needle, string line)
    {
        var rule = new HighlightRule(needle, null, 0xC8C8FF);

        Assert.Equal(line, rule.Format());
        Assert.Equal(rule, Assert.Single(HighlightRules.Parse(line, out _)));
    }

    [Fact]
    public void Format_WritesOptions_AndReadsBack()
    {
        var rule = new HighlightRule("|ERROR|", 0x0000FF, 0x00FFFF, MatchCase: true, Bold: true);

        Assert.Equal("FFFF00  FF0000  +case+bold |ERROR|", rule.Format());
        Assert.Equal(rule, Assert.Single(HighlightRules.Parse(rule.Format(), out _)));
    }

    [Theory]
    [InlineData("ERROR here", true)]
    [InlineData("error here", false)]
    public void Matches_CanMatchCase(string line, bool expected)
    {
        Assert.Equal(expected, new HighlightRule("ERROR", null, null, MatchCase: true).Matches(line));
    }

    [Theory]
    [InlineData("took 1500 ms", true)]
    [InlineData("TOOK 25 MS", true)]
    [InlineData("took a while", false)]
    public void Matches_ARegex(string line, bool expected)
    {
        Assert.Equal(expected, new HighlightRule(@"took \d+ ms", null, null, IsRegex: true).Matches(line));
    }

    [Theory]
    [InlineData("ERROR here", true)]
    [InlineData("error here", false)]
    public void Matches_ARegex_CanMatchCase(string line, bool expected)
    {
        Assert.Equal(expected, new HighlightRule("ERR(OR)?", null, null, MatchCase: true, IsRegex: true).Matches(line));
    }

    [Fact]
    public void Matches_ARegexThatMatchesNothing_ColoursBlankLines()
    {
        var rule = new HighlightRule("^$", null, null, IsRegex: true);

        Assert.True(rule.Matches(""));
        Assert.False(rule.Matches("text"));
    }

    [Fact]
    public void Matches_ARegex_TreatsItsCharactersAsPattern_AndPlainTextDoesnt()
    {
        Assert.True(new HighlightRule("a.c", null, null, IsRegex: true).Matches("abc"));
        Assert.False(new HighlightRule("a.c", null, null).Matches("abc"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Matches_ABrokenRegex_ColoursNothing_EvenInverted(bool invert)
    {
        var rule = new HighlightRule("error[", null, null, Invert: invert, IsRegex: true);

        Assert.False(rule.Matches("an error[ here"));
        Assert.False(rule.Matches("all fine"));
    }

    [Fact]
    public void PatternError_SaysWhatsWrong_OnlyForABrokenRegex()
    {
        Assert.Null(new HighlightRule("error[", null, null).PatternError);
        Assert.Null(new HighlightRule("error|fail", null, null, IsRegex: true).PatternError);
        Assert.Contains("character", new HighlightRule("error[", null, null, IsRegex: true).PatternError);
    }

    [Fact]
    public void Format_WritesRegex_AndReadsBack()
    {
        var rule = new HighlightRule(@"^\d{4}-\d\d .*\bfailed\b", null, 0xC8C8FF, MatchCase: true, IsRegex: true);

        Assert.Equal(@"FFC8C8  -       +regex+case ^\d{4}-\d\d .*\bfailed\b", rule.Format());
        Assert.Equal(rule, Assert.Single(HighlightRules.Parse(rule.Format(), out _)));
    }

    [Fact]
    public void Parse_ABrokenRegex_IsALineThatCantBeRead()
    {
        var rules = HighlightRules.Parse("FFC8C8  -  +regex error[\nFFC8C8  -  +regex error\n", out int bad);

        Assert.Equal(1, bad);
        Assert.Equal("error", Assert.Single(rules).Needle);
    }

    [Theory]
    [InlineData("all fine", true)]
    [InlineData("an error", false)]
    public void Matches_CanBeInverted(string line, bool expected)
    {
        Assert.Equal(expected, new HighlightRule("error", null, null, Invert: true).Matches(line));
    }

    [Fact]
    public void Document_KeepsCommentsAndUnreadableLines_AsRulesChange()
    {
        string text =
            "# header\r\n#\r\n\r\n" +
            "# errors in red\r\nFFC8C8  -  error\r\n" +
            "not a rule\r\n" +
            "FFF0AA  -  warn\r\n" +
            "\r\n# the end\r\n";

        var document = HighlightDocument.Parse(text);
        Assert.Equal(["# header", "#", ""], document.Header);
        Assert.Equal(["# errors in red"], document.Entries[0].Before);
        Assert.Equal(["not a rule"], document.Entries[1].Before);
        Assert.Equal(["", "# the end"], document.Trailer);
        Assert.Equal(text, document.Format("\r\n").Replace("FFC8C8  -       error", "FFC8C8  -  error").Replace("FFF0AA  -       warn", "FFF0AA  -  warn"));

        // Swap them, drop the first, add one: the comment goes with its rule.
        (document.Entries[0], document.Entries[1]) = (document.Entries[1], document.Entries[0]);
        document.Entries[1].Rule = document.Entries[1].Rule with { Bold = true };
        document.Entries.Add(new HighlightEntry(new HighlightRule("fatal", 0xFFFFFF, 0x2020C0)));

        Assert.Equal(
            "# header\r\n#\r\n\r\n" +
            "not a rule\r\nFFF0AA  -       warn\r\n" +
            "# errors in red\r\nFFC8C8  -       +bold error\r\n" +
            "C02020  FFFFFF  fatal\r\n" +
            "\r\n# the end\r\n",
            document.Format("\r\n"));
    }

    [Fact]
    public void Document_OfTheDefaults_ReadsBackAsTheDefaults()
    {
        var document = HighlightDocument.Parse(HighlightRules.DefaultText.ReplaceLineEndings("\r\n"));

        Assert.Equal(4, document.Entries.Count);
        Assert.Equal(HighlightRules.DefaultText.ReplaceLineEndings("\r\n"), document.Format("\r\n"));
    }
}

// Points the config folder elsewhere, so it can't run alongside the other classes that do.
[Collection("Config folder")]
public sealed class HighlightSaveTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-highlight-" + Guid.NewGuid().ToString("N"));

    public HighlightSaveTests()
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
    public void Save_ChangesTheRules_KeepingCommentsAndLineEndings()
    {
        string path = Path.Combine(_folder, "highlight.txt");
        File.WriteAllText(path, "# mine\n\n# errors\nFFC8C8  -  error\n");
        var rules = new HighlightRules();

        var document = rules.ReadDocument();
        document.Entries[0].Rule = document.Entries[0].Rule with { Bold = true };
        document.Entries.Add(new HighlightEntry(new HighlightRule(" at ", 0x000000, null)));

        Assert.Null(rules.Save(document));
        Assert.Equal("# mine\n\n# errors\nFFC8C8  -       +bold error\n-       000000  \" at \"\n", File.ReadAllText(path));
        Assert.Equal([new HighlightRule("error", null, 0xC8C8FF, Bold: true), new HighlightRule(" at ", 0x000000, null)], rules.Rules);
    }

    [Fact]
    public void Save_OverAFileThatIsntRules_KeepsItAsBak()
    {
        string path = Path.Combine(_folder, "highlight.txt");
        byte[] binary = [0x4D, 0x5A, 0x00, 0x00];
        File.WriteAllBytes(path, binary);
        var rules = new HighlightRules();

        var document = rules.ReadDocument();
        Assert.Equal(4, document.Entries.Count);

        Assert.Null(rules.Save(document));
        Assert.Equal(binary, File.ReadAllBytes(path + ".bak"));
        Assert.Null(rules.Describe());
        Assert.Equal(4, rules.Rules.Length);
    }

    [Fact]
    public void Save_KeepsTheFilesEncoding()
    {
        string path = Path.Combine(_folder, "highlight.txt");
        File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes("FFC8C8  -  café\r\n"));
        var rules = new HighlightRules();

        var document = rules.ReadDocument();
        document.Entries.Add(new HighlightEntry(new HighlightRule("crème", null, null)));
        Assert.Null(rules.Save(document));

        Assert.Equal("FFC8C8  -       café\r\n-       -       crème\r\n", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path)));
    }
}

// Points the config folder elsewhere, so it can't run alongside the other classes that do.
[Collection("Config folder")]
public sealed class QuickSaveTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-quicksave-" + Guid.NewGuid().ToString("N"));

    public QuickSaveTests()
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
    public void SavesInQuickSuccession_AreEachReadBack()
    {
        // Windows' clock moves on in steps of about 15 ms, so saves this close together share a
        // last-write time, and only reading back regardless of it picks each one up.
        var rules = new HighlightRules();
        for (int i = 0; i < 50; i++)
        {
            var document = rules.ReadDocument();
            document.Entries[0].Rule = document.Entries[0].Rule with { Bold = i % 2 == 0 };
            Assert.Null(rules.Save(document));
            Assert.Equal(i % 2 == 0, rules.Rules[0].Bold);
        }
    }

    [Fact]
    public void SettingsSetInQuickSuccession_AreEachReadBack()
    {
        var settings = new Settings();
        for (int i = 0; i < 50; i++)
        {
            Assert.Null(settings.SetValues([("tab-width", (i % 2 == 0 ? 8 : 4).ToString())]));
            Assert.Equal(i % 2 == 0 ? 8 : 4, settings.Values.TabWidth);
        }
    }
}

public class HighlightCopyTests
{
    private static readonly HighlightRule Exception = new("exception", null, 0xC8C8FF);

    [Fact]
    public void Copy_LooksForTheSame_AndIsntKeptUnchanged()
    {
        var copy = HighlightEntry.CopyOf(Exception);

        Assert.Equal(Exception, copy.Rule);
        Assert.True(copy.IsUneditedCopy);
        Assert.False(copy.IsWorthKeeping);
    }

    [Fact]
    public void Copy_IsKept_OnceItsChanged()
    {
        var copy = HighlightEntry.CopyOf(Exception);

        copy.Change(Exception with { Needle = "exception in request" });

        Assert.False(copy.IsUneditedCopy);
        Assert.True(copy.IsWorthKeeping);
    }

    [Fact]
    public void Copy_IsKept_WithOnlyItsColourChanged()
    {
        var copy = HighlightEntry.CopyOf(Exception);

        copy.Change(Exception with { Back = 0xC8FFC8 });

        Assert.True(copy.IsWorthKeeping);
    }

    [Fact]
    public void Copy_ChangedToWhatItWas_IsStillUnedited()
    {
        // As when Look for's text is set to what it already is.
        var copy = HighlightEntry.CopyOf(Exception);

        copy.Change(Exception);

        Assert.True(copy.IsUneditedCopy);
    }

    [Fact]
    public void NewRule_LookingForNothing_IsntKept()
    {
        Assert.False(new HighlightEntry(new HighlightRule("", null, null)).IsWorthKeeping);
        Assert.True(new HighlightEntry(Exception).IsWorthKeeping);
    }
}
