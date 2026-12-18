namespace Lostek.Tests;

public class TabGroupsTests
{
    private static readonly HashSet<string> NoneCollapsed = new(TabGroups.Names);

    [Fact]
    public void Destination_JoiningAGroup_GoesAfterItsLastTab()
    {
        // a, [G: b, c], d: d joins G, so it goes after c.
        Assert.Equal(3, TabGroups.Destination([null, "G", "G", null], 3, "G"));

        // a joins G from in front of it: it goes after c, which is index 2 once a's taken out.
        Assert.Equal(2, TabGroups.Destination([null, "G", "G", null], 0, "G"));
    }

    [Fact]
    public void Destination_JoiningAGroupByAnotherCase_FindsTheSameGroup()
    {
        Assert.Equal(2, TabGroups.Destination([null, "MyProject", null], 2, "myproject"));
    }

    [Fact]
    public void Destination_StartingAGroup_StaysPut()
    {
        Assert.Equal(1, TabGroups.Destination([null, null, null], 1, "New"));
    }

    [Fact]
    public void Destination_LeavingFromTheMiddleOfAGroup_GoesAfterIt()
    {
        // [G: a, b, c], d: b leaves, and goes after c so G stays together.
        Assert.Equal(2, TabGroups.Destination(["G", "G", "G", null], 1, null));
        Assert.Equal(2, TabGroups.Destination(["G", "G", "G", null], 0, null));
    }

    [Fact]
    public void Destination_LeavingFromTheEndOfAGroup_StaysPut()
    {
        Assert.Equal(2, TabGroups.Destination(["G", "G", "G", null], 2, null));
    }

    [Fact]
    public void Destination_MovingFromTheMiddleOfOneGroupToANewOne_LeavesTheOldOneTogether()
    {
        Assert.Equal(1, TabGroups.Destination(["A", "A", null], 0, "B"));
    }

    [Fact]
    public void Gather_PutsEachGroupsTabsAtItsFirst()
    {
        Assert.Equal([0, 2, 4, 1, 3], TabGroups.Gather(["G", null, "g", null, "G"]));
    }

    [Fact]
    public void Gather_LeavesTabsInNoGroupInOrder()
    {
        Assert.Equal([0, 1, 2], TabGroups.Gather([null, null, null]));
    }

    [Fact]
    public void Items_PutsAHeadingBeforeEachGroup()
    {
        var items = TabGroups.Items([null, "A", "A", "B", null], NoneCollapsed);

        Assert.Equal(
            [new StripItem(0, null), new StripItem(-1, "A"), new StripItem(1, "A"), new StripItem(2, "A"), new StripItem(-1, "B"), new StripItem(3, "B"), new StripItem(4, null)],
            items);
    }

    [Fact]
    public void Items_LeavesOutACollapsedGroupsTabsButNotItsHeading()
    {
        var collapsed = new HashSet<string>(TabGroups.Names) { "a" };

        var items = TabGroups.Items(["A", "A", null], collapsed);

        Assert.Equal([new StripItem(-1, "A"), new StripItem(2, null)], items);
    }

    [Fact]
    public void NearestShown_TakesTheAdjacentTabOnTheLeft_OverAFartherOneOnTheRight()
    {
        // left, (closed), three hidden, right: left is next to where the closed tab was.
        Assert.Equal(0, TabGroups.NearestShown([false, true, true, true, false], 1));
    }

    [Fact]
    public void NearestShown_TakesTheTabAfter_WhenBothSidesAreAsNear()
    {
        Assert.Equal(1, TabGroups.NearestShown([false, false], 1));
    }

    [Fact]
    public void NearestShown_ClosingTheLastTab_TakesTheOneBefore()
    {
        Assert.Equal(1, TabGroups.NearestShown([false, false], 2));
    }

    [Fact]
    public void NearestShown_EveryTabHidden_TakesTheNearest()
    {
        Assert.Equal(1, TabGroups.NearestShown([true, true], 2));
    }

    [Fact]
    public void NearestShown_NoTabs_IsMinusOne()
    {
        Assert.Equal(-1, TabGroups.NearestShown([], 0));
    }

    [Fact]
    public void Join_MovesTheTabAfterTheGroup_AndTakesTheGroupsSpelling()
    {
        var (a, b, c) = (new Tab("a", null), new Tab("b", "MyProject"), new Tab("c", null));
        var tabs = new List<Tab> { a, b, c };

        Assert.True(Join(tabs, a, "myproject"));

        Assert.Equal([b, a, c], tabs);
        Assert.Equal("MyProject", a.Group);
    }

    [Fact]
    public void Join_TheGroupItsInAlready_ChangesNothing()
    {
        var a = new Tab("a", "G");
        var tabs = new List<Tab> { a, new("b", null) };

        Assert.False(Join(tabs, a, "G"));
        Assert.False(Join(tabs, new Tab("closed", null), "G"));
    }

    [Fact]
    public void Join_Leaving_GoesAfterTheRestOfTheGroup()
    {
        var (a, b, c) = (new Tab("a", "G"), new Tab("b", "G"), new Tab("c", null));
        var tabs = new List<Tab> { a, b, c };

        Assert.True(Join(tabs, a, null));

        Assert.Equal([b, a, c], tabs);
        Assert.Null(a.Group);
    }

    [Fact]
    public void Merge_MovesEveryTabAfterTheOtherGroupsInOrder()
    {
        var (a1, a2, x, b1) = (new Tab("a1", "A"), new Tab("a2", "A"), new Tab("x", null), new Tab("b1", "B"));
        var tabs = new List<Tab> { a1, a2, x, b1 };

        TabGroups.Merge(tabs, "A", "b", t => t.Group, (t, g) => t.Group = g);

        Assert.Equal([x, b1, a1, a2], tabs);
        Assert.All(new[] { a1, a2, b1 }, t => Assert.Equal("B", t.Group));
    }

    private static bool Join(List<Tab> tabs, Tab tab, string? group) => TabGroups.Join(tabs, tab, group, t => t.Group, (t, g) => t.Group = g);

    private sealed class Tab(string name, string? group)
    {
        public string Name { get; } = name;

        public string? Group { get; set; } = group;

        public override string ToString() => Name;
    }

    [Fact]
    public void Distinct_ListsEachGroupOnceInOrder()
    {
        Assert.Equal(["B", "A"], TabGroups.Distinct([null, "B", "b", "A", null]));
    }
}
