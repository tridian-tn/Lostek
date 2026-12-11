using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Lostek.Tests;

public class LanguageTests
{
    [Theory]
    [InlineData("auto", new[] { "en-US" }, "en-US")]
    [InlineData("auto", new[] { "en-GB", "en-US" }, "en-GB")]
    [InlineData("auto", new[] { "fr-FR", "en-US" }, "en-US")]
    [InlineData("auto", new[] { "fr-FR", "de-DE" }, "en-GB")]
    [InlineData("auto", new string[0], "en-GB")]
    [InlineData("AUTO", new[] { "en-US" }, "en-US")]
    public void Choose_TakesTheFirstOfTheUsersLanguagesThereIsTextFor(string setting, string[] preferred, string expected)
    {
        Assert.Equal(expected, Language.Choose(setting, preferred));
    }

    [Theory]
    [InlineData("en-AU", "en-GB")]
    [InlineData("en", "en-GB")]
    [InlineData("EN-us", "en-US")]
    public void Choose_FallsBackToTheSameLanguage_DefaultFirst(string preferred, string expected)
    {
        Assert.Equal(expected, Language.Choose("auto", [preferred]));
    }

    [Theory]
    [InlineData("en-US", new[] { "en-GB" }, "en-US")]
    [InlineData("en-GB", new[] { "en-US" }, "en-GB")]
    [InlineData("fr-FR", new[] { "en-US" }, "en-US")]
    public void Choose_PutsTheSettingFirst_WhenThereIsTextForIt(string setting, string[] preferred, string expected)
    {
        Assert.Equal(expected, Language.Choose(setting, preferred));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(2, false)]
    public void English_TakesTheSingularForOneOnly(long count, bool singular)
    {
        Assert.Equal(singular, Language.IsSingular(count));
    }

    [Fact]
    public void Plural_FillsInTheCount()
    {
        Assert.Equal("1 byte", Language.Plural(1, Strings.SizeBytesOne, Strings.SizeBytesOther));
        Assert.Equal("512 bytes", Language.Plural(512, Strings.SizeBytesOne, Strings.SizeBytesOther));
    }

    [Fact]
    public void UsEnglish_IsReturned_ForUsEnglish()
    {
        var us = CultureInfo.GetCultureInfo("en-US");

        Assert.Equal("Gray {0}", Strings.ResourceManager.GetString("ColourGrey", us));
        Assert.Equal("Grey {0}", Strings.ResourceManager.GetString("ColourGrey", CultureInfo.GetCultureInfo("en-GB")));

        // Anything the US file leaves out comes from the British English.
        Assert.Equal("Match case", Strings.ResourceManager.GetString("MatchCase", us));
    }
}

/// <summary>
/// Checks the translation files against the British English they translate.
/// </summary>
public class TranslationFileTests
{
    public static IEnumerable<object[]> Translations() =>
        Directory.GetFiles(TestPaths.RepoRoot(), "Strings.*.resx").Select(path => new object[] { Path.GetFileName(path) });

    [Fact]
    public void EachLanguageListed_HasAFile_AndEachFileIsListed()
    {
        var files = Directory.GetFiles(TestPaths.RepoRoot(), "Strings.*.resx").Select(path => Path.GetFileName(path)[8..^5]).Order();
        var listed = Language.Available.Select(language => language.Name).Where(name => name != Language.Default).Order();

        Assert.Equal(listed, files);
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void EveryName_IsOneTheBritishEnglishHas(string file)
    {
        var english = Read("Strings.resx");
        var translation = Read(file);

        // A regex error can be named without the British English naming it: it splits the name into words.
        Assert.Empty(translation.Keys.Where(name => !english.ContainsKey(name) && !name.StartsWith("Regex", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void EveryTranslation_FillsInTheSamePlaces(string file)
    {
        var english = Read("Strings.resx");
        foreach (var (name, text) in Read(file))
        {
            if (english.TryGetValue(name, out string? original)) Assert.True(Placeholders(original).SetEquals(Placeholders(text)), $"{file}: {name} fills in different places");
        }
    }

    [Fact]
    public void EveryString_HasText()
    {
        Assert.Empty(Read("Strings.resx").Where(entry => entry.Value.Length == 0));
    }

    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(Path.Combine(TestPaths.RepoRoot(), file)).Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!);

    private static HashSet<int> Placeholders(string text) =>
        Regex.Matches(text, @"\{(\d+)(?:[:,][^}]*)?\}").Select(match => int.Parse(match.Groups[1].Value)).ToHashSet();
}
