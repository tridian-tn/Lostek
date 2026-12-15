using System.Text;

namespace Lostek.Tests;

public sealed class FilterScanTests : IDisposable
{
    private readonly List<string> _paths = [];
    private readonly List<LogFile> _files = [];

    public void Dispose()
    {
        foreach (var file in _files) file.Dispose();
        foreach (string path in _paths) File.Delete(path);
    }

    [Fact]
    public void PassesMatchingLines_WithTheirOffsetsAndNumbers()
    {
        var file = Open(Encoding.UTF8.GetBytes("ok\nan error\nok\nERROR again\n"));
        var hits = Scan(new FilterScan(file, Text("error"), exclude: false));

        Assert.Equal([(3L, 1L), (15L, 3L)], hits);
    }

    [Fact]
    public void CarriageReturnLines_AreSplitAndNumbered()
    {
        var file = Open(Encoding.UTF8.GetBytes("ok\ran error\rok\rERROR again\r"));
        var hits = Scan(new FilterScan(file, Text("error"), exclude: false));

        Assert.Equal([(3L, 1L), (15L, 3L)], hits);
    }

    [Fact]
    public void CarriageReturnLines_AreCountedThroughChunksThatAreSkipped()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 40_000; i++) text.Append(i % 7_000 == 6_999 ? $"line {i} error\r" : $"line {i} is fine and dandy\r");
        var file = Open(Encoding.UTF8.GetBytes(text.ToString()));

        var lines = Scan(new FilterScan(file, Text("error"), exclude: false)).Select(hit => hit.Line);

        Assert.Equal([6_999L, 13_999L, 20_999L, 27_999L, 34_999L], lines);
    }

    [Fact]
    public void Excluding_PassesTheOtherLines()
    {
        var file = Open(Encoding.UTF8.GetBytes("ok\nan error\nfine\n"));
        var hits = Scan(new FilterScan(file, Text("error"), exclude: true));

        Assert.Equal([(0L, 0L), (12L, 2L)], hits);
    }

    [Fact]
    public void CountsLinesThroughChunksThatAreSkipped()
    {
        // Well over one chunk, with a match only every few thousand lines, so most chunks are
        // counted without being decoded.
        var text = new StringBuilder();
        for (int i = 0; i < 40_000; i++) text.Append(i % 7_000 == 6_999 ? $"line {i} error\n" : $"line {i} is fine and dandy\n");
        var file = Open(Encoding.UTF8.GetBytes(text.ToString()));

        var lines = Scan(new FilterScan(file, Text("error"), exclude: false)).Select(hit => hit.Line);

        Assert.Equal([6_999L, 13_999L, 20_999L, 27_999L, 34_999L], lines);
    }

    [Fact]
    public void ALastLineWithNoNewline_IsHandedBack_UntilItsFinished()
    {
        string path = TempPath();
        File.WriteAllText(path, "ok\nerror on its w");
        var file = Track(new LogFile(path));
        var scan = new FilterScan(file, Text("error"), exclude: false);

        var hits = new List<(long, long)>();
        var partial = scan.Scan((offset, line) => hits.Add((offset, line)));

        Assert.Empty(hits);
        Assert.Equal(new FilterHit(3, 1, 0), partial);

        File.AppendAllText(path, "ay\nok\n");
        file.Refresh();
        partial = scan.Scan((offset, line) => hits.Add((offset, line)));

        Assert.Null(partial);
        Assert.Equal([(3L, 1L)], hits);
    }

    [Fact]
    public void CarriesOnFromWhereItGotTo()
    {
        string path = TempPath();
        File.WriteAllText(path, "error one\nok\n");
        var file = Track(new LogFile(path));
        var scan = new FilterScan(file, Text("error"), exclude: false);
        Assert.Equal([(0L, 0L)], Scan(scan));

        File.AppendAllText(path, "ok\nerror two\n");
        file.Refresh();

        Assert.Equal([(16L, 3L)], Scan(scan));
    }

    [Fact]
    public void CountsUtf16Lines()
    {
        var file = Open([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("ok\nan error\nok\nerror\n")]);
        var lines = Scan(new FilterScan(file, Text("error"), exclude: false)).Select(hit => hit.Line);

        Assert.Equal([1L, 3L], lines);
    }

    [Fact]
    public void ALineLongerThanAChunk_CountsAsOne()
    {
        string text = "error at the start " + new string('x', 600_000) + "\nok\nerror\n";
        var file = Open(Encoding.UTF8.GetBytes(text));

        var lines = Scan(new FilterScan(file, Text("error"), exclude: false)).Select(hit => hit.Line);

        Assert.Equal([0L, 2L], lines);
    }

    [Fact]
    public void StopsWhenCancelled()
    {
        var file = Open(Encoding.UTF8.GetBytes("error\nerror\n"));
        var hits = Scan(new FilterScan(file, Text("error"), exclude: false, cancelled: () => true));

        Assert.Empty(hits);
    }

    [Fact]
    public void TickedSearches_PassLinesMatchingAnyIncluded_AndNoneExcluded()
    {
        // Well over one chunk, so chunks with nothing included are skipped without decoding.
        var text = new StringBuilder();
        for (int i = 0; i < 40_000; i++)
        {
            text.Append((i % 10_000) switch
            {
                1_000 => $"line {i} ERROR db timeout\n",
                2_000 => $"line {i} WARN slow request\n",
                3_000 => $"line {i} warn heartbeat late\n",
                _ => $"line {i} heartbeat\n",
            });
        }

        var file = Open(Encoding.UTF8.GetBytes(text.ToString()));
        var filter = LineFilter.Combine([Search("Errors", "error"), Search("Warnings", "warn"), Search("Heartbeats", "heartbeat", exclude: true)])!;

        var lines = Scan(new FilterScan(file, filter)).Select(hit => hit.Line);

        Assert.Equal([1_000L, 2_000L, 11_000L, 12_000L, 21_000L, 22_000L, 31_000L, 32_000L], lines);
    }

    [Fact]
    public void TickedSearches_OnlyExcluding_PassEveryOtherLine()
    {
        var file = Open(Encoding.UTF8.GetBytes("ok\nheartbeat\nfine\nnoise\n"));
        var filter = LineFilter.Combine([Search("Heartbeats", "heartbeat", exclude: true), Search("Noise", "noise", exclude: true)])!;

        Assert.Equal([(0L, 0L), (13L, 2L)], Scan(new FilterScan(file, filter)));
    }

    private static SavedSearch Search(string name, string pattern, bool exclude = false, bool regex = false) => new(name, pattern, false, regex, exclude);

    private static Matcher Text(string text) => Matcher.Create(text, regex: false, matchCase: false, out _)!;

    private static List<(long Offset, long Line)> Scan(FilterScan scan)
    {
        var hits = new List<(long, long)>();
        scan.Scan((offset, line) => hits.Add((offset, line)));
        return hits;
    }

    private LogFile Open(byte[] content)
    {
        string path = TempPath();
        File.WriteAllBytes(path, content);
        return Track(new LogFile(path));
    }

    private LogFile Track(LogFile file)
    {
        _files.Add(file);
        return file;
    }

    private string TempPath()
    {
        string path = Path.GetTempFileName();
        _paths.Add(path);
        return path;
    }
}

public class FilterResultsTests
{
    [Fact]
    public void KeepsOnlyTheLatest_PastItsCapacity()
    {
        var results = new FilterResults(3);
        for (int i = 0; i < 5; i++) results.Add(new FilterHit(i * 10, i, 0));

        Assert.Equal(3, results.Count);
        Assert.Equal(5, results.Total);
        Assert.Equal(2, results.Dropped);
        Assert.Equal([2L, 3L, 4L], Enumerable.Range(0, results.Count).Select(i => results[i].Line));
    }

    [Fact]
    public void GrowsAsItFills_KeepingTheOrder()
    {
        var results = new FilterResults(5_000);
        for (int i = 0; i < 3_000; i++) results.Add(new FilterHit(i, i, 0));

        Assert.Equal(3_000, results.Count);
        Assert.Equal(0, results.Dropped);
        Assert.True(Enumerable.Range(0, results.Count).All(i => results[i].Line == i));
    }

    [Fact]
    public void Clear_EmptiesIt()
    {
        var results = new FilterResults(3);
        for (int i = 0; i < 5; i++) results.Add(new FilterHit(i, i, 0));
        results.Clear();
        results.Add(new FilterHit(7, 7, 0));

        Assert.Equal((1, 1L, 7L), (results.Count, results.Total, results[0].Line));
    }
}

public sealed class FilterTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void FindsWhatsThere_ThenNewArrivals_WithTheirTime()
    {
        File.WriteAllText(_path, "error one\nok\n");
        using var filter = new Filter(_path, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: false), changed: () => { });

        var state = WaitFor(filter, s => s.CaughtUp);
        Assert.Equal(1, state.Rows);

        var before = DateTime.Now;
        File.AppendAllText(_path, "error two\n");
        filter.Wake();
        state = WaitFor(filter, s => s.Rows == 2);

        var rows = new FilterHit[2];
        filter.CopyRows(0, rows, out _);
        Assert.Equal((0L, 0L), (rows[0].Line, rows[0].Arrived));
        Assert.Equal(2, rows[1].Line);
        Assert.True(new DateTime(rows[1].Arrived) >= before.AddSeconds(-1));
        Assert.Equal(2, state.LastLine);
    }

    [Fact]
    public void StartsAgain_WhenTheFileGetsShorter()
    {
        File.WriteAllText(_path, "error one\nerror two\nerror three\n");
        using var filter = new Filter(_path, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: false), changed: () => { });
        WaitFor(filter, s => s.Rows == 3);

        File.WriteAllText(_path, "error");
        filter.Wake();
        var state = WaitFor(filter, s => s.Rows == 1);

        // A pane that hasn't caught up yet may still ask for a row that's gone, which isn't the
        // last line, still being written, at the end.
        Assert.Equal(0, state.LastLine);
        Assert.Equal(0, filter.CopyRows(2, new FilterHit[1], out _));
    }

    [Fact]
    public void KeepsAtMost_ItsLimit()
    {
        File.WriteAllText(_path, string.Concat(Enumerable.Range(0, 50).Select(i => $"error {i}\n")));
        using var filter = new Filter(_path, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: false), changed: () => { }, mostKept: 10);

        var state = WaitFor(filter, s => s.CaughtUp);
        var rows = new FilterHit[10];
        filter.CopyRows(0, rows, out long from);

        // The first forty were dropped, so copying from the first ever starts at the earliest kept.
        Assert.Equal((10, 40L, 49L), (state.Rows, state.Dropped, state.LastLine));
        Assert.Equal((40L, 40L), (from, rows[0].Line));
    }

    [Fact]
    public void Since_HandsOverJustTheNewLines_AndTheEarliestStillKept()
    {
        File.WriteAllText(_path, "error one\nok\nerror two\n");
        using var filter = new Filter(_path, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: false), changed: () => { }, mostKept: 3);
        WaitFor(filter, s => s.CaughtUp);

        var all = filter.All(out long next, out int generation);
        Assert.Equal([0L, 2], all.Select(hit => hit.Line));

        File.AppendAllText(_path, "error three\nerror four\nerror fi");
        filter.Wake();
        WaitFor(filter, s => s.LastLine == 5);

        // The last line has no newline yet, so it isn't handed over; one line's dropped to make room.
        var hits = filter.Since(next, generation, out next, out long earliestLine);
        Assert.Equal([3L, 4], hits!.Select(hit => hit.Line));
        Assert.Equal(2, earliestLine);
        Assert.Empty(filter.Since(next, generation, out _, out _)!);
    }

    [Fact]
    public void Since_SaysToStartAfresh_WhenTheFilterHasStartedAgain()
    {
        File.WriteAllText(_path, "error one\nerror two\n");
        using var filter = new Filter(_path, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: false), changed: () => { });
        WaitFor(filter, s => s.Rows == 2);
        filter.All(out long next, out int generation);

        File.WriteAllText(_path, "error\n");
        filter.Wake();
        WaitFor(filter, s => s.Rows == 1 && s.CaughtUp);

        Assert.Null(filter.Since(next, generation, out _, out _));
    }

    private static FilterState WaitFor(Filter filter, Func<FilterState, bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 5_000)
        {
            var state = filter.State();
            if (done(state)) return state;
            filter.Wake();
            Thread.Sleep(20);
        }

        throw new TimeoutException($"The filter didn't get there: {filter.State()}");
    }
}

public class FilterExportTests
{
    private static readonly Dictionary<long, string> Lines = new() { [0] = "first\tline", [40] = "second", [90] = "" };

    [Fact]
    public void Write_JustTheLines_AsTheyAre()
    {
        var writer = new StringWriter();
        int count = FilterExport.Write(writer, [new FilterHit(0, 0, 0), new FilterHit(40, 3, 0), new FilterHit(90, 7, 0)], offset => Lines[offset], table: false);

        Assert.Equal(3, count);
        Assert.Equal("first\tline\r\nsecond\r\n\r\n", writer.ToString());
    }

    [Fact]
    public void Write_ATable_WithNumbersCountingFromOne_AndTimesOnlyForArrivals()
    {
        long arrived = new DateTime(2026, 12, 10, 17, 38, 33).Ticks;
        var writer = new StringWriter();
        FilterExport.Write(writer, [new FilterHit(0, 0, 0), new FilterHit(40, 3, arrived)], offset => Lines[offset], table: true);

        Assert.Equal("Line\tArrived\tText\r\n1\t\tfirst\tline\r\n4\t2026-12-10 17:38:33\tsecond\r\n", writer.ToString());
    }

    [Fact]
    public void Write_ATable_WithACellForEachCaptureGroup_BeforeTheText()
    {
        var lines = new Dictionary<long, string> { [0] = "user=ann took 12 ms", [40] = "user=bob\tx took 7 ms" };
        var columns = CaptureColumns.For(Matcher.Create(@"user=(?<user>.+) took (\d+)", regex: true, matchCase: false, out _));
        var writer = new StringWriter();
        FilterExport.Write(writer, [new FilterHit(0, 0, 0), new FilterHit(40, 1, 0)], offset => lines[offset], table: true, columns);

        Assert.Equal("Line\tArrived\t1\tuser\tText\r\n1\t\t12\tann\tuser=ann took 12 ms\r\n2\t\t7\tbob x\tuser=bob\tx took 7 ms\r\n", writer.ToString());
    }

    [Fact]
    public void Write_JustTheLines_LeavesTheCaptureGroupsOut()
    {
        var columns = CaptureColumns.For(Matcher.Create(@"(sec)ond", regex: true, matchCase: false, out _));
        var writer = new StringWriter();
        FilterExport.Write(writer, [new FilterHit(40, 3, 0)], offset => Lines[offset], table: false, columns);

        Assert.Equal("second\r\n", writer.ToString());
    }

    [Theory]
    [InlineData("app.log", "error", false, "app - error")]
    [InlineData("app.log", "error", true, "app - not error")]
    [InlineData("app.log", @"took \d+ ms|""slow""", false, "app - took _d+ ms__slow_")]
    [InlineData("app.log", "a very long pattern that goes on and on and on past forty", false, "app - a very long pattern that goes on and on")]
    public void SuggestedName_KeepsItToWhatAFileNameCanHold(string log, string pattern, bool exclude, string expected)
    {
        Assert.Equal(expected, FilterExport.SuggestedName(log, pattern, exclude));
    }
}

public sealed class FilterSnapshotTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Snapshot_CountsFromTheFirstLineEverFound_AndLeavesOutDroppedOnes()
    {
        File.WriteAllText(_path, string.Concat(Enumerable.Range(0, 20).Select(i => $"error {i}\n")));
        using var filter = new Filter(_path, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: false), changed: () => { }, mostKept: 10);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!filter.State().CaughtUp && clock.ElapsedMilliseconds < 5_000) Thread.Sleep(20);

        Assert.Equal([10L, 11L, 12L], filter.Snapshot(8, 12).Select(hit => hit.Line));
        Assert.Equal(10, filter.Snapshot(0, long.MaxValue).Length);
        Assert.Empty(filter.Snapshot(25, 30));
    }
}

public class LineFilterTests
{
    [Theory]
    [InlineData("an ERROR here", true)]
    [InlineData("a warning", true)]
    [InlineData("an error in a heartbeat", false)]
    [InlineData("all fine", false)]
    public void Combine_IncludesAny_AndExcludesAny(string line, bool passes)
    {
        var filter = LineFilter.Combine([Search("error"), Search("warn"), Search("heartbeat", exclude: true)])!;

        Assert.Equal(passes, filter.Passes(line));
    }

    [Fact]
    public void Combine_LeavesOutABrokenRegex()
    {
        var filter = LineFilter.Combine([Search("error[", regex: true), Search("warn")])!;

        Assert.True(filter.Passes("a warning"));
        Assert.False(filter.Passes("an error[ here"));
    }

    [Fact]
    public void Combine_WithNothingUsable_IsNoFilter()
    {
        Assert.Null(LineFilter.Combine([]));
        Assert.Null(LineFilter.Combine([Search("error[", regex: true)]));
    }

    [Theory]
    [InlineData("ok", true)]
    [InlineData("an ERROR", false)]
    public void For_OneSearch_ExcludingPassesTheLinesThatDontMatch(string line, bool passes)
    {
        Assert.Equal(passes, LineFilter.For(Matcher.Create("error", false, false, out _)!, exclude: true).Passes(line));
    }

    [Theory]
    [InlineData("an ERROR here")]
    [InlineData("a warning")]
    [InlineData("an error in a heartbeat")]
    [InlineData("all fine")]
    [InlineData("café heartbeat")]
    public void Passes_FromBytes_AgreesWithPassesFromText(string line)
    {
        var filter = LineFilter.Combine([Search("error"), Search("warn"), Search("heartbeat", exclude: true)])!;
        var decoded = new char[LineDecoder.MaxLineBytes];
        var bytes = Encoding.UTF8.GetBytes(line);

        bool fromBytes = filter.Passes(bytes, TextEncoding.Utf8, b => LineDecoder.Decode(b, TextEncoding.Utf8, decoded));

        Assert.Equal(filter.Passes(line), fromBytes);
    }

    [Fact]
    public void Any_FindsTheEarliestMatch_AndTheLongestThere()
    {
        var any = Matcher.Any([Matcher.Create("warn", false, false, out _)!, Matcher.Create("error", false, false, out _)!, Matcher.Create("err", false, false, out _)!]);

        Assert.True(any.Next("an error then a warning", 0, out int start, out int length));
        Assert.Equal((3, 5), (start, length));
        Assert.True(any.Next("an error then a warning", 4, out start, out length));
        Assert.Equal((16, 4), (start, length));
    }

    [Fact]
    public void Any_MightMatch_IfAnyMight()
    {
        var any = Matcher.Any([Matcher.Create("warn", false, false, out _)!, Matcher.Create("error", false, false, out _)!]);

        Assert.True(any.MightMatch("an ERROR"u8, TextEncoding.Utf8));
        Assert.False(any.MightMatch("all fine"u8, TextEncoding.Utf8));
    }

    private static SavedSearch Search(string pattern, bool exclude = false, bool regex = false) => new(pattern, pattern, false, regex, exclude);
}

public class CaptureColumnsTests
{
    [Fact]
    public void ARegexsGroups_AreColumns_NamedOrNumbered()
    {
        var columns = CaptureColumns.For(Regex(@"(\w+)=(?<value>\d+) in (\d+) ms"))!;

        Assert.Equal(["1", "2", "value"], columns.Names);
        Assert.Equal(["took", "40", "12"], columns.ValuesIn("took=12 in 40 ms"));
    }

    [Theory]
    [InlineData("error")]
    [InlineData("no groups here")]
    [InlineData("(?:not captured)")]
    public void NoGroups_MeansNoColumns(string pattern)
    {
        Assert.Null(CaptureColumns.For(Regex(pattern)));
    }

    [Fact]
    public void PlainText_OrNothingToMatch_MeansNoColumns()
    {
        Assert.Null(CaptureColumns.For(Matcher.Create("(plain text)", regex: false, matchCase: false, out _)));
        Assert.Null(CaptureColumns.For(null));
    }

    [Fact]
    public void AGroupThatCaughtNothing_IsEmpty()
    {
        var columns = CaptureColumns.For(Regex(@"took (\d+) ms( slow)?"))!;

        Assert.Equal(["12", ""], columns.ValuesIn("took 12 ms"));
    }

    [Fact]
    public void AMatchOfNothing_IsSkipped_AsTheFilterSkipsIt()
    {
        var columns = CaptureColumns.For(Regex(@"(\d*)"))!;

        Assert.Equal(["42"], columns.ValuesIn("id 42"));
    }

    [Fact]
    public void SeveralSearches_ShareAColumn_ForGroupsOfTheSameName()
    {
        var filter = LineFilter.Combine([Search(@"user (?<user>\w+) logged in"), Search(@"(?<user>\w+) logged out after (?<minutes>\d+)")])!;
        var columns = CaptureColumns.For(filter.Include)!;

        Assert.Equal(["user", "minutes"], columns.Names);
        Assert.Equal(["ann", ""], columns.ValuesIn("user ann logged in"));
        Assert.Equal(["bob", "5"], columns.ValuesIn("bob logged out after 5"));
    }

    [Fact]
    public void UnnamedGroups_InSeveralSearches_GetColumnsOfTheirOwn_HeadedWithTheSearchsName()
    {
        var filter = LineFilter.Combine(
            [new SavedSearch("Logins", @"user (\w+) logged in", false, true, false), new SavedSearch("Timing", @"took (\d+) ms", false, true, false)])!;
        var columns = CaptureColumns.For(filter.Include)!;

        Assert.Equal(["Logins 1", "Timing 1"], columns.Names);
        Assert.Equal(["ann", ""], columns.ValuesIn("user ann logged in"));
        Assert.Equal(["", "12"], columns.ValuesIn("took 12 ms"));
    }

    [Fact]
    public void ASearchWithoutGroups_DoesntCount_TowardsHeadingNumbersWithNames()
    {
        var filter = LineFilter.Combine([new SavedSearch("Errors", "error", false, false, false), new SavedSearch("Timing", @"took (\d+) ms", false, true, false)])!;

        Assert.Equal(["1"], CaptureColumns.For(filter.Include)!.Names);
    }

    [Theory]
    [InlineData("short", 10, "short")]
    [InlineData("a\tb\r\nc", 10, "a b  c")]
    [InlineData("exactly10!", 10, "exactly10!")]
    [InlineData("eleven char", 10, "eleven ch\u2026")]
    [InlineData("abcdefgh\U0001F600xyz", 10, "abcdefgh\u2026")]
    [InlineData("abcdefg\U0001F600xyz", 10, "abcdefg\U0001F600\u2026")]
    [InlineData("ab", 1, "\u2026")]
    public void Fit_CutsLongValuesShort_WithoutSplittingACharacter(string value, int most, string expected)
    {
        Assert.Equal(expected, CaptureColumns.Fit(value, most));
    }

    [Fact]
    public void TheFirstSearchWithGroupsThatMatches_GivesTheValues()
    {
        var filter = LineFilter.Combine(
            [new SavedSearch("plain", "error", false, false, false), Search(@"(?<code>E\d+)"), Search(@"(?<code>\d+)")])!;
        var columns = CaptureColumns.For(filter.Include)!;

        Assert.Equal(["code"], columns.Names);
        Assert.Equal(["E42"], columns.ValuesIn("error E42 at 7"));
        Assert.Equal(["7"], columns.ValuesIn("error at 7"));
        Assert.Equal([""], columns.ValuesIn("error"));
    }

    [Fact]
    public void ExcludedSearches_GiveNoColumns()
    {
        var filter = LineFilter.Combine([new SavedSearch("not", @"(\d+)", false, true, Exclude: true)])!;

        Assert.Null(CaptureColumns.For(filter.Include));
    }

    private static Matcher Regex(string pattern) => Matcher.Create(pattern, regex: true, matchCase: false, out _)!;

    private static SavedSearch Search(string pattern) => new(pattern, pattern, false, true, false);
}
