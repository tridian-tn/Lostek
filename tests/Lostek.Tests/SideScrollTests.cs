namespace Lostek.Tests;

public class SideScrollTests
{
    [Fact]
    public void Reveal_PartAlreadyInView_StaysPut()
    {
        Assert.Equal(200, SideScroll.Reveal(fromX: 250, toX: 400, left: 200, width: 600, maxLeft: 5000));
    }

    [Fact]
    public void Reveal_PartFitsFromTheLineStart_GoesBackToTheStart()
    {
        Assert.Equal(0, SideScroll.Reveal(fromX: 100, toX: 300, left: 800, width: 600, maxLeft: 5000));
    }

    [Fact]
    public void Reveal_PartPastTheRightEdge_PutsAThirdOfTheWindowBeforeIt()
    {
        Assert.Equal(1800, SideScroll.Reveal(fromX: 2000, toX: 2100, left: 0, width: 600, maxLeft: 5000));
    }

    [Fact]
    public void Reveal_PartLeftOfTheView_ScrollsBackToIt()
    {
        Assert.Equal(1300, SideScroll.Reveal(fromX: 1500, toX: 1700, left: 3000, width: 600, maxLeft: 5000));
    }

    [Fact]
    public void Reveal_NeverGoesPastTheFurthestItCanScroll()
    {
        Assert.Equal(1000, SideScroll.Reveal(fromX: 1500, toX: 1550, left: 0, width: 600, maxLeft: 1000));
    }

    [Fact]
    public void Reveal_PartEndingExactlyAtTheRightEdge_CountsAsInView()
    {
        Assert.Equal(100, SideScroll.Reveal(fromX: 500, toX: 700, left: 100, width: 600, maxLeft: 5000));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    [InlineData(499)]
    public void DragSteps_InsideTheView_None(int at)
    {
        Assert.Equal(0, SideScroll.DragSteps(at, size: 500, step: 16));
    }

    [Theory]
    [InlineData(500, 1)]
    [InlineData(514, 1)]
    [InlineData(515, 2)]
    [InlineData(-1, -1)]
    [InlineData(-16, -2)]
    public void DragSteps_PastAnEdge_MoreTheFurtherPast(int at, int steps)
    {
        Assert.Equal(steps, SideScroll.DragSteps(at, size: 500, step: 16));
    }

    [Fact]
    public void DragSteps_FarPastAnEdge_StopsAtTen()
    {
        Assert.Equal(10, SideScroll.DragSteps(5000, size: 500, step: 16));
        Assert.Equal(-10, SideScroll.DragSteps(-5000, size: 500, step: 16));
    }
}
