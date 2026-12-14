namespace Lostek.Tests;

public class WindowFitTests
{
    // A 1920 by 1080 monitor with a 48-pixel taskbar along the bottom.
    private static readonly (int, int, int, int) Work = (0, 0, 1920, 1032);

    [Fact]
    public void AWindowOnTheWorkArea_StaysWhereItWas()
    {
        Assert.Equal((100, 50, 900, 520), WindowFit.Fit(new WindowPlace(100, 50, 900, 520, 96, false), 96, Work));
    }

    [Fact]
    public void AWindowSnappedAgainstTheEdges_IsLetBe()
    {
        // Snapped to the left half: its invisible border runs 7 pixels past the work area.
        Assert.Equal((-7, 0, 974, 1039), WindowFit.Fit(new WindowPlace(-7, 0, 974, 1039, 96, false), 96, Work));
    }

    [Fact]
    public void AWindowRunningOffTheRight_IsMovedBackOn()
    {
        Assert.Equal((1020, 50, 900, 520), WindowFit.Fit(new WindowPlace(1500, 50, 900, 520, 96, false), 96, Work));
    }

    [Fact]
    public void AWindowRunningOffTheBottom_IsMovedUp()
    {
        Assert.Equal((100, 512, 900, 520), WindowFit.Fit(new WindowPlace(100, 900, 900, 520, 96, false), 96, Work));
    }

    [Fact]
    public void AWindowOnAMonitorThatsGone_ComesOntoTheNearestOne()
    {
        // It was on a monitor to the left that's since been unplugged.
        Assert.Equal((0, 50, 900, 520), WindowFit.Fit(new WindowPlace(-1500, 50, 900, 520, 96, false), 96, Work));
    }

    [Fact]
    public void AWindowBiggerThanTheWorkArea_IsCutDownToIt()
    {
        Assert.Equal((0, 0, 1920, 1032), WindowFit.Fit(new WindowPlace(-300, -200, 2560, 1400, 96, false), 96, Work));
    }

    [Fact]
    public void AWindowAboveTheTop_IsMovedDown_SoItsTitleBarCanBeReached()
    {
        Assert.Equal((100, 0, 900, 520), WindowFit.Fit(new WindowPlace(100, -300, 900, 520, 96, false), 96, Work));
    }

    [Fact]
    public void AMonitorWhoseDpiHasChanged_ScalesTheSize_ButNotThePlace()
    {
        Assert.Equal((100, 50, 1350, 780), WindowFit.Fit(new WindowPlace(100, 50, 900, 520, 96, false), 144, (0, 0, 2560, 1400)));
    }

    [Fact]
    public void AWorkAreaThatDoesntStartAtZero_IsFittedWithinIt()
    {
        // A second monitor to the right of the first, with its taskbar along the top.
        Assert.Equal((1920, 40, 900, 520), WindowFit.Fit(new WindowPlace(1700, 0, 900, 520, 96, false), 96, (1920, 40, 3840, 1080)));
    }

    [Fact]
    public void Carry_ToAMonitorOnTheRight_KeepsItsPlaceInTheWorkArea()
    {
        Assert.Equal((2020, 50, 900, 520), WindowFit.Carry((100, 50, 900, 520), (0, 0, 1920, 1032), 96, (1920, 0, 3840, 1032), 96));
    }

    [Fact]
    public void Carry_ToAMonitorAtAnotherDpi_ScalesItsPlaceAndSize()
    {
        Assert.Equal((2070, 75, 1350, 780), WindowFit.Carry((100, 50, 900, 520), (0, 0, 1920, 1032), 96, (1920, 0, 4480, 1400), 144));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Native.SW_SHOWNORMAL)]
    [InlineData(Native.SW_SHOW)]
    [InlineData(Native.SW_SHOWDEFAULT)]
    [InlineData(Native.SW_SHOWMAXIMIZED)]
    public void ShowCommand_SavedMaximised_AndNotAskedOtherwise_Maximises(int? asked)
    {
        Assert.Equal(Native.SW_SHOWMAXIMIZED, WindowFit.ShowCommand(true, asked));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(7)]
    public void ShowCommand_SavedMaximised_ButAskedToStartMinimised_DoesAsItsAsked(int asked)
    {
        Assert.Equal(Native.SW_SHOWDEFAULT, WindowFit.ShowCommand(true, asked));
    }

    [Fact]
    public void ShowCommand_NotSavedMaximised_DoesAsItsAsked()
    {
        Assert.Equal(Native.SW_SHOWDEFAULT, WindowFit.ShowCommand(false, null));
    }
}
