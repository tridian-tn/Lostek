using System.Text;

namespace Lostek.Tests;

public class ConfigFuzzTests
{
    public static IEnumerable<object[]> Garbage()
    {
        var random = new Random(1234);
        for (int i = 0; i < 50; i++)
        {
            var bytes = new byte[random.Next(0, 4000)];
            random.NextBytes(bytes);

            // Raw bytes, as a binary file would read; and text made of the config files' own pieces, jumbled.
            yield return [Encoding.UTF8.GetString(bytes)];
            string[] pieces = ["=", "|", "#", "[", "]", "+", "-", "\n", "\r\n", " ", "\t", "regex", "case", "exclude", "tab", "active", "encoding", "font", "font-size",
                "wrap", "FFC8C8", "#FFFFFF", "999999999999", "-1", "NaN", "1e308", "[settings.txt]", "[searches.txt]", "\0", "\uFEFF", "utf-16le", "C:\\x.log", "é"];
            var text = new StringBuilder();
            for (int j = random.Next(0, 300); j > 0; j--) text.Append(pieces[random.Next(pieces.Length)]);
            yield return [text.ToString()];
        }
    }

    [Theory]
    [MemberData(nameof(Garbage))]
    public void NoParserThrows_OnGarbage(string text)
    {
        Settings.Parse(text, out _);
        HighlightRules.Parse(text, out _);
        SavedSearches.Parse(text, out _);
        Session.Parse(text);
        SettingsBundle.Parse(text, ConfigFile.Names);
        foreach (var search in SavedSearches.Parse(text, out _)) Matcher.Create(search.Pattern, search.Regex, search.MatchCase, out _);
    }
}
