using Text = System.Text.Encoding;

namespace Lostek.Tests;

public class MatcherTests
{
    [Fact]
    public void Text_IgnoresCaseUnlessAsked()
    {
        var any = Matcher.Create("error", regex: false, matchCase: false, out _)!;
        var exact = Matcher.Create("error", regex: false, matchCase: true, out _)!;

        Assert.True(any.Next("an ERROR here", 0, out int start, out int length));
        Assert.Equal((3, 5), (start, length));
        Assert.False(exact.Next("an ERROR here", 0, out _, out _));
    }

    [Fact]
    public void Text_RegexCharactersAreJustText()
    {
        var matcher = Matcher.Create("a.b", regex: false, matchCase: true, out _)!;

        Assert.False(matcher.Next("axb", 0, out _, out _));
        Assert.True(matcher.Next("a.b", 0, out _, out _));
    }

    [Fact]
    public void Regex_FindsPatterns()
    {
        var matcher = Matcher.Create(@"took \d+ ms", regex: true, matchCase: true, out _)!;

        Assert.True(matcher.Next("request took 315 ms to finish", 0, out int start, out int length));
        Assert.Equal((8, 11), (start, length));
    }

    [Fact]
    public void Regex_AMatchOfNothing_IsSkipped()
    {
        // ^ matches nothing at the start of every line; a* matches nothing between the letters.
        Assert.False(Matcher.Create("^", regex: true, matchCase: true, out _)!.Next("abc", 0, out _, out _));
        Assert.True(Matcher.Create("a*", regex: true, matchCase: true, out _)!.Next("xyaaz", 0, out int start, out int length));
        Assert.Equal((2, 2), (start, length));
    }

    [Fact]
    public void Regex_ABrokenPattern_SaysWhatsWrongInWords()
    {
        var matcher = Matcher.Create("error [a-z", regex: true, matchCase: true, out string? error);

        Assert.Null(matcher);
        Assert.Equal("Unterminated bracket at character 10", error);
    }

    [Fact]
    public void Empty_IsNoMatcher()
    {
        Assert.Null(Matcher.Create("", regex: false, matchCase: false, out string? error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("error", false, "2026 [ERROR] boom", true)]
    [InlineData("error", false, "2026 [ERR OR] boom", false)]
    [InlineData("error", true, "2026 [ERROR] boom", false)]
    [InlineData("ERROR", true, "2026 [ERROR] boom", true)]
    [InlineData("e", false, "E", true)]
    [InlineData("ror]", false, "[ERROR]", true)]
    [InlineData("error", false, "", false)]
    public void MightMatch_RulesOutChunksWithoutTheText(string text, bool matchCase, string chunk, bool expected)
    {
        var matcher = Matcher.Create(text, regex: false, matchCase, out _)!;

        Assert.Equal(expected, matcher.MightMatch(System.Text.Encoding.UTF8.GetBytes(chunk), TextEncoding.Utf8));
    }

    [Fact]
    public void MightMatch_NeverRulesOutWhatItCantCheck()
    {
        // Non-ASCII text, UTF-16 files and regexes all have to be decoded to be sure.
        byte[] nothing = System.Text.Encoding.UTF8.GetBytes("nothing to see");

        Assert.True(Matcher.Create("café", false, false, out _)!.MightMatch(nothing, TextEncoding.Utf8));
        Assert.True(Matcher.Create("error", false, false, out _)!.MightMatch(nothing, TextEncoding.Utf16LittleEndian));
        Assert.True(Matcher.Create("err.r", true, false, out _)!.MightMatch(nothing, TextEncoding.Utf8));
    }

    [Fact]
    public void MightMatch_AgreesWithDecodingAndSearching()
    {
        // Lots of short random chunks of a few letters: wherever a decoded search finds the text,
        // the byte check must say it might be there.
        var random = new Random(1234);
        var matcher = Matcher.Create("Ab", regex: false, matchCase: false, out _)!;
        for (int i = 0; i < 5000; i++)
        {
            string chunk = new string(Enumerable.Range(0, random.Next(0, 12)).Select(_ => "aAbB x"[random.Next(6)]).ToArray());
            bool found = matcher.Next(chunk, 0, out _, out _);
            if (found) Assert.True(matcher.MightMatch(System.Text.Encoding.UTF8.GetBytes(chunk), TextEncoding.Utf8), chunk);
        }
    }

    [Fact]
    public void Next_StartsFromWhereItsTold()
    {
        var matcher = Matcher.Create("ab", regex: false, matchCase: true, out _)!;

        Assert.True(matcher.Next("ab ab ab", 1, out int start, out _));
        Assert.Equal(3, start);
        Assert.False(matcher.Next("ab", 3, out _, out _));
    }

    [Fact]
    public void Previous_FindsTheLastMatchBeforeAPoint()
    {
        var matcher = Matcher.Create("ab", regex: false, matchCase: true, out _)!;

        Assert.True(matcher.Previous("ab ab ab", 6, out int start, out _));
        Assert.Equal(3, start);
        Assert.False(matcher.Previous("ab ab ab", 0, out _, out _));
    }

    [Fact]
    public void Previous_StepsBackOverWholeRegexMatches()
    {
        var matcher = Matcher.Create(@"\d+", regex: true, matchCase: true, out _)!;

        // 123, not the 3 or 23 inside it.
        Assert.True(matcher.Previous("id 123 45", 7, out int start, out int length));
        Assert.Equal((3, 3), (start, length));
    }

    [Fact]
    public void ALineARegexRunsOutOfTimeOn_IsKeptOut_RatherThanLetThrough()
    {
        // Nested repeats over a long run with nothing to finish it backtrack far longer than a regex gets.
        var slow = Matcher.Create("(a+)+b", regex: true, matchCase: true, out _)!;
        string line = new string('a', 40) + "!";

        Assert.False(slow.IsIn(line));
        Assert.True(slow.KeepsOut(line));
        Assert.False(LineFilter.For(slow, exclude: true).Passes(line));
    }
}

public sealed class TextSearchTests : IDisposable
{
    private readonly List<string> _paths = [];
    private readonly List<LogFile> _files = [];

    public void Dispose()
    {
        foreach (var file in _files) file.Dispose();
        foreach (string path in _paths) File.Delete(path);
    }

    [Fact]
    public void Forward_FindsTheNextMatchFromAPosition()
    {
        // Lines start at 0, 10, 21 and 31.
        var search = Search(Text.UTF8.GetBytes("ok line 0\nERROR at 1\nok line 2\nERROR at 3\n"), "error");

        Assert.Equal(new SearchHit(new TextPos(10, 0), new TextPos(10, 5), false), search.Forward(new TextPos(0, 0)));
        Assert.Equal(new SearchHit(new TextPos(31, 0), new TextPos(31, 5), false), search.Forward(new TextPos(10, 1)));
    }

    [Fact]
    public void Forward_GoesRoundToTheTop()
    {
        var search = Search(Text.UTF8.GetBytes("ERROR at 0\nok line 1\nok line 2\n"), "error");

        Assert.Equal(new SearchHit(new TextPos(0, 0), new TextPos(0, 5), true), search.Forward(new TextPos(11, 0)));
    }

    [Fact]
    public void Forward_GoingRound_FindsAnEarlierMatchOnTheStartingLine()
    {
        var search = Search(Text.UTF8.GetBytes("x ERROR y\nok\n"), "error");

        Assert.Equal(new SearchHit(new TextPos(0, 2), new TextPos(0, 7), true), search.Forward(new TextPos(0, 3)));
    }

    [Fact]
    public void Backward_FindsTheMatchBeforeAPosition()
    {
        var search = Search(Text.UTF8.GetBytes("ok line 0\nERROR at 1\nok line 2\nERROR at 3\n"), "error");

        Assert.Equal(new SearchHit(new TextPos(10, 0), new TextPos(10, 5), false), search.Backward(new TextPos(31, 0)));
    }

    [Fact]
    public void Backward_GoesRoundToTheBottom()
    {
        var search = Search(Text.UTF8.GetBytes("ok line 0\nok line 1\nERROR at 2\n"), "error");

        Assert.Equal(new SearchHit(new TextPos(20, 0), new TextPos(20, 5), true), search.Backward(new TextPos(0, 0)));
    }

    [Fact]
    public void NotThere_IsNull()
    {
        var search = Search(Text.UTF8.GetBytes("ok\nfine\n"), "error");

        Assert.Null(search.Forward(new TextPos(0, 0)));
        Assert.Null(search.Backward(new TextPos(3, 0)));
    }

    [Fact]
    public void BothWays_AcrossManyChunks_FindEveryMatchInOrder()
    {
        // About 2.4 MB: matches scattered across many 256 KB chunks, so lines straddle chunks
        // going both ways.
        var lines = Enumerable.Range(0, 30_000).Select(i => i % 997 == 0 ? $"line {i} has the NEEDLE in it" : $"line {i} is just filler text, nothing to see").ToList();
        var search = Search(Text.UTF8.GetBytes(string.Join("\n", lines) + "\n"), "needle");
        int expected = lines.Count(line => line.Contains("NEEDLE"));

        var forward = new List<TextPos>();
        var at = new TextPos(0, 0);
        while (search.Forward(at) is { Wrapped: false } hit)
        {
            forward.Add(hit.Start);
            at = hit.End;
        }

        var backward = new List<TextPos>();
        at = search.Backward(new TextPos(_files[^1].TailStart(1), int.MaxValue))!.Value.Start;
        backward.Add(at);
        while (search.Backward(at) is { Wrapped: false } hit)
        {
            backward.Add(hit.Start);
            at = hit.Start;
        }

        Assert.Equal(expected, forward.Count);
        Assert.Equal(forward, Enumerable.Reverse(backward));
    }

    [Fact]
    public void Backward_ALineLongerThanAChunk_IsStillSearched()
    {
        string longLine = new string('x', 300_000) + " NEEDLE";
        var search = Search(Text.UTF8.GetBytes($"first\n{longLine}\nlast\n"), "first");

        Assert.Equal(new TextPos(0, 0), search.Backward(new TextPos(300_015, 0))!.Value.Start);
    }

    [Fact]
    public void Utf16_FindsInDecodedText()
    {
        var search = Search([0xFF, 0xFE, .. Text.Unicode.GetBytes("Café opened\r\nжурнал failed\r\n")], "журнал");

        // The second line starts after the BOM and "Café opened\r\n": 2 + 13 * 2 bytes.
        Assert.Equal(new TextPos(28, 0), search.Forward(new TextPos(0, 0))!.Value.Start);
    }

    [Fact]
    public void CarriageReturnLines_FindsTheLine_PastChunksThatAreSkipped()
    {
        // Well over one chunk before the match, so whole chunks are skipped up to their last line end.
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < 10_000; i++) text.Append($"line {i} is fine\r");
        int start = text.Length;
        text.Append("found the NEEDLE here\rafter\r");
        var search = Search(Text.UTF8.GetBytes(text.ToString()), "needle");

        var hit = search.Forward(new TextPos(0, 0))!.Value;

        Assert.Equal(new TextPos(start, 10), hit.Start);
        Assert.Equal(new TextPos(start, 16), hit.End);
    }

    [Fact]
    public void Cancelled_GivesNothing()
    {
        var search = new TextSearch(Open(Text.UTF8.GetBytes("ERROR\n")), Matcher.Create("error", false, false, out _)!, cancelled: () => true);

        Assert.Null(search.Forward(new TextPos(0, 0)));
    }

    private TextSearch Search(byte[] content, string text) => new(Open(content), Matcher.Create(text, regex: false, matchCase: false, out _)!);

    private LogFile Open(byte[] content)
    {
        string path = Path.GetTempFileName();
        _paths.Add(path);
        File.WriteAllBytes(path, content);
        var file = new LogFile(path);
        _files.Add(file);
        return file;
    }
}
