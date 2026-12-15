namespace Lostek.Tests;

public class SortedRowsTests
{
    // Each line's key, by line number: what a capture column would hold.
    private static readonly string[] Keys = ["12", "beta", "", "7", "Alpha", "1534", "7", "alpha"];

    private static FilterHit Hit(long line) => new(line * 100, line, 0);

    private static FilterHit[] Hits(params long[] lines) => [.. lines.Select(Hit)];

    private static string KeyOf(FilterHit hit) => Keys[hit.Line];

    private static long[] Lines(SortedRows rows) => [.. rows.Slice(0, long.MaxValue).Select(hit => hit.Line)];

    [Fact]
    public void Ascending_PutsNumbersFirst_AsNumbers_ThenText_ThenNothing()
    {
        var rows = new SortedRows(Hits(0, 1, 2, 3, 4, 5, 6, 7), KeyOf, descending: false);

        // 7, 7, 12, 1534, then alpha before beta ignoring case, Alpha before alpha, and the empty last.
        Assert.Equal([3L, 6, 0, 5, 4, 7, 1, 2], Lines(rows));
    }

    [Fact]
    public void Descending_TurnsItRound_ButNothingStillGoesLast_AndTiesStayInLineOrder()
    {
        var rows = new SortedRows(Hits(0, 1, 2, 3, 4, 5, 6, 7), KeyOf, descending: true);

        Assert.Equal([1L, 7, 4, 5, 0, 3, 6, 2], Lines(rows));
    }

    [Fact]
    public void ByLineNumber_Descending_IsNewestFirst()
    {
        var rows = new SortedRows(Hits(3, 0, 5), keyOf: null, descending: true);

        Assert.Equal([5L, 3, 0], Lines(rows));
    }

    [Fact]
    public void Insert_PutsALineInItsPlace_AfterAnyItTies()
    {
        var rows = new SortedRows(Hits(0, 3, 5), KeyOf, descending: false);

        Assert.Equal([1], rows.Insert([Hit(6)]));
        Assert.Equal([4], rows.Insert([Hit(2)]));
        Assert.Equal([3L, 6, 0, 5, 2], Lines(rows));
    }

    [Fact]
    public void Insert_PutsSeveralInTheirPlaces_InTheirOwnOrderWhereTheyGoTogether()
    {
        var rows = new SortedRows(Hits(0, 5), KeyOf, descending: false);

        // 7 and 7 both go before 12; Alpha and alpha both go after 1534, Alpha first.
        Assert.Equal([0, 0, 2, 2], rows.Insert(Hits(7, 6, 4, 3)));
        Assert.Equal([3L, 6, 0, 5, 4, 7], Lines(rows));
    }

    [Fact]
    public void Insert_KeepsGoingPastTheFirstSize()
    {
        var rows = new SortedRows([], keyOf: null, descending: true);
        for (long line = 0; line < 100; line++) Assert.Equal([0], rows.Insert([Hit(line)]));
        rows.Insert([.. Enumerable.Range(100, 50).Select(line => Hit(line))]);

        Assert.Equal(150, rows.Count);
        Assert.Equal(149, rows[0].Line);
        Assert.Equal(0, rows[149].Line);
    }

    [Fact]
    public void WholeNumbersTooBigForADouble_StillSortByEveryDigit()
    {
        string[] keys = ["9007199254740993", "9007199254740992", "-9007199254740993", "9007199254740992.0", "12345678901234567890123"];
        var rows = new SortedRows(Hits(0, 1, 2, 3, 4), hit => keys[hit.Line], descending: false);

        // The decimal's the same as a double as the two after it, and goes before them both.
        Assert.Equal([2L, 3, 1, 0, 4], Lines(rows));
    }

    [Fact]
    public void LinesThatOnlyDifferFarIn_StayInLineOrder()
    {
        string start = new('x', 200);
        string[] keys = [start + "b", start + "a"];
        var rows = new SortedRows(Hits(0, 1), hit => keys[hit.Line], descending: false);

        Assert.Equal([0L, 1], Lines(rows));
    }

    [Fact]
    public void Sorting_ReadsTheFirstLinesTheWayGiven_AndStops_WhenAsked()
    {
        var firstReads = new List<long>();
        var rows = new SortedRows(Hits(0, 3), KeyOf, descending: false, hit =>
        {
            firstReads.Add(hit.Line);
            return KeyOf(hit);
        });

        Assert.Equal([0L, 3], firstReads);
        Assert.Equal([3L, 0], Lines(rows));
        Assert.Throws<OperationCanceledException>(() => new SortedRows(Hits(0, 3), KeyOf, descending: false, cancel: new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Clear_TakesOutEveryLine()
    {
        var rows = new SortedRows(Hits(0, 3), KeyOf, descending: false);
        rows.Clear();

        Assert.Equal(0, rows.Count);
        Assert.Equal([0], rows.Insert([Hit(0)]));
        Assert.Equal([0L], Lines(rows));
    }

    [Fact]
    public void RemoveBefore_TakesOutTheEarliestLines_SayingWhereTheyWere()
    {
        var rows = new SortedRows(Hits(0, 1, 2, 3, 4, 5, 6, 7), KeyOf, descending: false);

        Assert.Equal([0, 2, 6, 7], rows.RemoveBefore(4));
        Assert.Equal([6L, 5, 4, 7], Lines(rows));
    }

    [Fact]
    public void CopySliceAndIndexOf_WorkInSortedOrder()
    {
        var rows = new SortedRows(Hits(0, 3, 5), KeyOf, descending: false);
        var into = new FilterHit[5];

        Assert.Equal(2, rows.Copy(1, into));
        Assert.Equal([0L, 5], into[..2].Select(hit => hit.Line));
        Assert.Equal([0L, 5], rows.Slice(1, 9).Select(hit => hit.Line));
        Assert.Empty(rows.Slice(3, 9));
        Assert.Equal(2, rows.IndexOf(500));
        Assert.Equal(-1, rows.IndexOf(100));
    }
}
