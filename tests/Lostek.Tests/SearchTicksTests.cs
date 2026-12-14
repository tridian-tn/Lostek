namespace Lostek.Tests;

public class SearchTicksTests
{
    private readonly SearchTicks _ticks = new();

    [Fact]
    public void SearchesWithTheSameName_AreTickedApart()
    {
        var searches = Searches("Errors|error", "Warnings|warn", "Errors|fatal");

        Tick(searches, 2);

        Assert.Equal([false, false, true], searches.Select(_ticks.Contains));
    }

    [Fact]
    public void PickingATickedSearch_UnticksIt()
    {
        var searches = Searches("Errors|error", "Warnings|warn");
        Tick(searches, 0);
        Tick(searches, 1);

        Tick(searches, 0);

        Assert.Equal(["warn"], Ticked());
    }

    [Theory]
    [InlineData("edited", "Errors|error|panic,Errors|fatal", "error|panic")]
    [InlineData("moved", "Errors|fatal,Errors|error", "error")]
    [InlineData("moved, with the other edited", "Errors|fatal|panic,Errors|error", "error")]
    [InlineData("another added above", "Errors|oops,Errors|error,Errors|fatal", "error")]
    public void ATick_StaysWithItsSearch(string change, string now, string expected)
    {
        Tick(Searches("Errors|error", "Errors|fatal"), 0);

        var searches = Searches(now.Split(','));
        _ticks.Follow(searches);
        Assert.True(Ticked().SequenceEqual([expected]), change);

        Assert.False(_ticks.Settle(searches));
        Assert.True(Ticked().SequenceEqual([expected]), change);
    }

    [Fact]
    public void ADeletedSearchsTick_GoesOnceSettled_AndNotToAnotherWithItsName()
    {
        Tick(Searches("Errors|error", "Errors|fatal"), 0);
        var now = Searches("Errors|fatal");

        _ticks.Follow(now);
        Assert.Equal(["error"], Ticked());

        Assert.True(_ticks.Settle(now));
        Assert.Equal(0, _ticks.Count);
        Assert.False(_ticks.Settle(now));
    }

    [Fact]
    public void Ticks_OutlastAFileThatsReadHalfwayThroughASave()
    {
        Tick(Searches("Errors|error", "Warnings|warn"), 1);

        _ticks.Follow([]);
        Assert.Equal(["warn"], Ticked());

        var now = Searches("Errors|error", "Warnings|warn|caution");
        _ticks.Follow(now);
        Assert.Equal(["warn|caution"], Ticked());
        Assert.False(_ticks.Settle(now));
    }

    [Fact]
    public void PickingFromAMenuMadeBeforeAReload_TicksTheSearchAsItIsNow()
    {
        var listed = Searches("Errors|error", "Warnings|warn");
        var now = Searches("Warnings|warn|caution", "Errors|error");

        Assert.True(_ticks.Toggle(1, listed, now));

        Assert.Equal([true, false], now.Select(_ticks.Contains));
    }

    [Fact]
    public void PickingASearchThatsGone_TicksNothing()
    {
        var listed = Searches("Errors|error", "Warnings|warn");

        Assert.False(_ticks.Toggle(0, listed, Searches("Problems|error", "Warnings|warn")));

        Assert.Equal(0, _ticks.Count);
    }

    [Fact]
    public void ASearchPickedWhileAnothersMissing_IsTickedAsWell()
    {
        Tick(Searches("Errors|error"), 0);
        var now = Searches("Warnings|warn");
        _ticks.Follow(now);

        Tick(now, 0);
        Assert.Equal(["warn", "error"], Ticked());

        _ticks.Settle(now);
        Assert.Equal(["warn"], Ticked());
    }

    [Fact]
    public void WhileASearchIsMissing_TheOthersCanStillBeTickedAndUnticked()
    {
        var before = Searches("Errors|error", "Warnings|warn", "Slow|ms");
        Tick(before, 0);
        Tick(before, 1);
        var now = Searches("Warnings|warn", "Slow|ms");

        _ticks.Follow(now);
        Assert.Equal([true, false], now.Select(_ticks.Contains));

        Tick(now, 0);
        Tick(now, 1);
        Assert.Equal([false, true], now.Select(_ticks.Contains));

        _ticks.Settle(now);
        Assert.Equal(["ms"], Ticked());
    }

    [Fact]
    public void AnEditedSearch_IsFoundAgain_AfterAReadWithNeitherOfItsName()
    {
        Tick(Searches("Errors|error", "Errors|fatal"), 1);

        _ticks.Follow([]);
        _ticks.Follow(Searches("Errors|error", "Errors|panic"));

        Assert.Equal(["panic"], Ticked());
    }

    [Fact]
    public void AHalfSavedEdit_DoesntPassATickToAnotherSearch()
    {
        Tick(Searches("Errors|error", "Errors|fatal"), 0);

        _ticks.Follow(Searches("Errors|fat"));
        _ticks.Follow(Searches("Errors|fatal", "Errors|error"));

        Assert.Equal(["error"], Ticked());
    }

    private void Tick(SavedSearch[] searches, int index) => Assert.True(_ticks.Toggle(index, searches, searches));

    private string[] Ticked() => _ticks.Searches.Select(search => search.Pattern).ToArray();

    /// <summary>
    /// Makes searches afresh, as reading the file again does.
    /// </summary>
    /// <param name="searches">Each one's name, a | and its pattern</param>
    private static SavedSearch[] Searches(params string[] searches) =>
        searches.Select(search => search.Split('|', 2)).Select(parts => new SavedSearch(parts[0], parts[1], false, true, false)).ToArray();
}
