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
        using var filter = new Filter(_path, Matcher.Create("error", false, false, out _)!, exclude: false, changed: () => { });

        var state = WaitFor(filter, s => s.CaughtUp);
        Assert.Equal(1, state.Rows);

        var before = DateTime.Now;
        File.AppendAllText(_path, "error two\n");
        filter.Wake();
        state = WaitFor(filter, s => s.Rows == 2);

        var rows = new FilterHit[2];
        filter.CopyRows(0, rows);
        Assert.Equal((0L, 0L), (rows[0].Line, rows[0].Arrived));
        Assert.Equal(2, rows[1].Line);
        Assert.True(new DateTime(rows[1].Arrived) >= before.AddSeconds(-1));
        Assert.Equal(2, state.LastLine);
    }

    [Fact]
    public void StartsAgain_WhenTheFileGetsShorter()
    {
        File.WriteAllText(_path, "error one\nerror two\nerror three\n");
        using var filter = new Filter(_path, Matcher.Create("error", false, false, out _)!, exclude: false, changed: () => { });
        WaitFor(filter, s => s.Rows == 3);

        File.WriteAllText(_path, "error\n");
        filter.Wake();
        var state = WaitFor(filter, s => s.Rows == 1);

        Assert.Equal(0, state.LastLine);
    }

    [Fact]
    public void KeepsAtMost_ItsLimit()
    {
        File.WriteAllText(_path, string.Concat(Enumerable.Range(0, 50).Select(i => $"error {i}\n")));
        using var filter = new Filter(_path, Matcher.Create("error", false, false, out _)!, exclude: false, changed: () => { }, mostKept: 10);

        var state = WaitFor(filter, s => s.CaughtUp);
        var rows = new FilterHit[10];
        filter.CopyRows(0, rows);

        Assert.Equal((10, 40L, 49L), (state.Rows, state.Dropped, state.LastLine));
        Assert.Equal(40, rows[0].Line);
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
        using var filter = new Filter(_path, Matcher.Create("error", false, false, out _)!, exclude: false, changed: () => { }, mostKept: 10);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!filter.State().CaughtUp && clock.ElapsedMilliseconds < 5_000) Thread.Sleep(20);

        Assert.Equal([10L, 11L, 12L], filter.Snapshot(8, 12).Select(hit => hit.Line));
        Assert.Equal(10, filter.Snapshot(0, long.MaxValue).Length);
        Assert.Empty(filter.Snapshot(25, 30));
    }
}
