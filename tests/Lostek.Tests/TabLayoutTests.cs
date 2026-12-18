namespace Lostek.Tests;

public class TabLayoutTests
{
    [Fact]
    public void NoTabs_TakesNoRoom()
    {
        var (tabs, thickness) = TabLayout.Arrange([], TabPosition.Top, 800, 26, 180);

        Assert.Empty(tabs);
        Assert.Equal(0, thickness);
    }

    [Fact]
    public void AlongTheTop_TabsSitSideBySideInOneRow()
    {
        var (tabs, thickness) = TabLayout.Arrange([100, 150, 120], TabPosition.Top, 800, 26, 180);

        Assert.Equal([new TabBounds(0, 0, 100, 26), new TabBounds(100, 0, 250, 26), new TabBounds(250, 0, 370, 26)], tabs);
        Assert.Equal(26, thickness);
    }

    [Fact]
    public void AlongTheTop_TooManyForOneRow_FlowOntoTheNext()
    {
        var (tabs, thickness) = TabLayout.Arrange([200, 200, 200, 200], TabPosition.Bottom, 500, 26, 180);

        Assert.Equal(new TabBounds(0, 0, 200, 26), tabs[0]);
        Assert.Equal(new TabBounds(200, 0, 400, 26), tabs[1]);
        Assert.Equal(new TabBounds(0, 26, 200, 52), tabs[2]);
        Assert.Equal(new TabBounds(200, 26, 400, 52), tabs[3]);
        Assert.Equal(52, thickness);
    }

    [Fact]
    public void AlongTheTop_ATabWiderThanTheWindow_IsCutToFit()
    {
        var (tabs, _) = TabLayout.Arrange([300], TabPosition.Top, 120, 26, 180);

        Assert.Equal(new TabBounds(0, 0, 120, 26), tabs[0]);
    }

    [Fact]
    public void DownTheSide_TabsStackInAColumn()
    {
        foreach (var position in new[] { TabPosition.Left, TabPosition.Right })
        {
            var (tabs, thickness) = TabLayout.Arrange([100, 400], position, 600, 26, 180);

            Assert.Equal([new TabBounds(0, 0, 180, 26), new TabBounds(0, 26, 180, 52)], tabs);
            Assert.Equal(180, thickness);
        }
    }

    [Fact]
    public void DownTheSide_IndentedTabsStartFurtherIn()
    {
        var (tabs, _) = TabLayout.Arrange([100, 100], TabPosition.Left, 600, 26, 180, indents: [0, 14]);

        Assert.Equal([new TabBounds(0, 0, 180, 26), new TabBounds(14, 26, 180, 52)], tabs);
    }

    [Fact]
    public void AlongTheTop_AGapIsLeftBeforeATab_ButNotAtTheStartOfARow()
    {
        var (tabs, thickness) = TabLayout.Arrange([100, 100, 100], TabPosition.Top, 220, 26, 180, gaps: [8, 8, 8]);

        Assert.Equal([new TabBounds(0, 0, 100, 26), new TabBounds(108, 0, 208, 26), new TabBounds(0, 26, 100, 52)], tabs);
        Assert.Equal(52, thickness);
    }

    [Fact]
    public void Contains_IncludesTheTopLeftAndExcludesTheBottomRight()
    {
        var bounds = new TabBounds(10, 10, 20, 20);

        Assert.True(bounds.Contains(10, 10));
        Assert.True(bounds.Contains(19, 19));
        Assert.False(bounds.Contains(20, 15));
        Assert.False(bounds.Contains(15, 20));
    }

    [Fact]
    public void Toolbar_ButtonsLineUpWithAMarginAndGaps()
    {
        var buttons = ToolbarLayout.Arrange([60, 90, 50], 34, 4, 2);

        Assert.Equal([new TabBounds(4, 4, 64, 30), new TabBounds(66, 4, 156, 30), new TabBounds(158, 4, 208, 30)], buttons);
    }
}
