using Text = System.Text.Encoding;

namespace Lostek.Tests;

public class SelectionTests
{
    private static readonly int[] Plain = [0, 1, 2, 3, 4, 5];

    [Fact]
    public void ColumnsOn_ASelectionWithinOneLine()
    {
        var covered = Selection.ColumnsOn(10, 5, new TextPos(10, 1), new TextPos(10, 3), Plain);

        Assert.Equal((1, 3, false), covered);
    }

    [Fact]
    public void ColumnsOn_TheFirstLineOfSeveral_RunsToItsEndAndPast()
    {
        var covered = Selection.ColumnsOn(10, 5, new TextPos(10, 2), new TextPos(40, 1), Plain);

        Assert.Equal((2, 5, true), covered);
    }

    [Fact]
    public void ColumnsOn_AMiddleLine_IsSelectedWhole()
    {
        var covered = Selection.ColumnsOn(20, 5, new TextPos(10, 2), new TextPos(40, 1), Plain);

        Assert.Equal((0, 5, true), covered);
    }

    [Fact]
    public void ColumnsOn_TheLastLine_RunsFromItsStart()
    {
        var covered = Selection.ColumnsOn(40, 5, new TextPos(10, 2), new TextPos(40, 3), Plain);

        Assert.Equal((0, 3, false), covered);
    }

    [Fact]
    public void ColumnsOn_StartingAtALinesEnd_ShowsOnlyThePastEndMarker()
    {
        var covered = Selection.ColumnsOn(10, 5, new TextPos(10, int.MaxValue), new TextPos(40, 0), Plain);

        Assert.Equal((5, 5, true), covered);
    }

    [Theory]
    [InlineData(5L)]
    [InlineData(50L)]
    public void ColumnsOn_ALineOutsideTheSelection_IsntSelected(long line)
    {
        Assert.Null(Selection.ColumnsOn(line, 5, new TextPos(10, 0), new TextPos(40, 0), Plain));
    }

    [Fact]
    public void ColumnsOn_UsesDrawnColumns_SoTabsCountTheirWidth()
    {
        // "a\tb" with tab stops every 4: a at 0, the tab at 1 to 3, b at 4, the end at 5.
        int[] columnOf = [0, 1, 4, 5];

        Assert.Equal((1, 5, false), Selection.ColumnsOn(0, 3, new TextPos(0, 1), new TextPos(0, 3), columnOf));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(99, 3)]
    public void IndexAtColumn_AColumnInsideATab_BelongsToTheTab(int column, int expected)
    {
        int[] columnOf = [0, 1, 4, 5];

        Assert.Equal(expected, Selection.IndexAtColumn(columnOf, 3, column));
    }

    [Theory]
    [InlineData("connection reset by peer", 13, 11, 16)]
    [InlineData("connection reset by peer", 0, 0, 10)]
    [InlineData("user_id=42 failed", 3, 0, 7)]
    [InlineData("user_id=42 failed", 7, 7, 8)]
    [InlineData("[ERROR] boom", 0, 0, 1)]
    [InlineData("tail", 99, 0, 4)]
    public void WordAround_FindsTheRunOfWordCharacters(string line, int index, int start, int end)
    {
        Assert.Equal((start, end), Selection.WordAround(line, index));
    }

    [Fact]
    public void TextPos_OrdersByLineThenCharacter()
    {
        Assert.True(new TextPos(10, 5) < new TextPos(20, 0));
        Assert.True(new TextPos(10, 1) < new TextPos(10, 2));
        Assert.True(new TextPos(10, int.MaxValue) > new TextPos(10, 100));
    }
}

/// <summary>
/// What a copy gathers from the file, through a real tab with its settings kept in a temporary folder.
/// </summary>
// Both classes that point the config folder elsewhere are in this collection, so they never run
// at the same time and write into each other's folders.
[Collection("Config folder")]
public sealed class CopyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-copy-" + Guid.NewGuid().ToString("N"));
    private readonly List<LogView> _views = [];

    public CopyTests()
    {
        Directory.CreateDirectory(_folder);
        ConfigFile.FolderOverride = _folder;
    }

    public void Dispose()
    {
        foreach (var view in _views) view.Dispose();
        ConfigFile.FolderOverride = null;
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void SelectAll_CopiesTheFileAsItIs_WithRealTabsAndWindowsLineEndings()
    {
        var view = Open(Text.UTF8.GetBytes("one\ttwo\nthree\r\nfour\n"));

        view.SelectAll();

        Assert.Equal("one\ttwo\r\nthree\r\nfour", view.SelectedText(1000));
    }

    [Fact]
    public void APartialSelection_CopiesFromItsStartToItsEnd()
    {
        // Lines start at 0, 8 and 15.
        var view = Open(Text.UTF8.GetBytes("one\ttwo\nthree\r\nfour\n"));

        view.Select(new TextPos(0, 4), new TextPos(15, 2));

        Assert.Equal("two\r\nthree\r\nfo", view.SelectedText(1000));
    }

    [Fact]
    public void ASelectionWithinOneLine_CopiesJustThatPart()
    {
        // The second line starts at byte 8, and "three" is characters 0 to 5 of it.
        var view = Open(Text.UTF8.GetBytes("one\ttwo\nthree\r\nfour\n"));

        view.Select(new TextPos(8, 0), new TextPos(8, 5));

        Assert.Equal("three", view.SelectedText(1000));
    }

    [Fact]
    public void ASelectionMadeBackwards_CopiesTheSame()
    {
        var view = Open(Text.UTF8.GetBytes("one\ttwo\nthree\r\nfour\n"));

        view.Select(new TextPos(15, 2), new TextPos(0, 4));

        Assert.Equal("two\r\nthree\r\nfo", view.SelectedText(1000));
    }

    [Fact]
    public void UpToALinesEnd_IncludesNoNewline_UnlessItCarriesOn()
    {
        var view = Open(Text.UTF8.GetBytes("one\ntwo\n"));

        view.Select(new TextPos(0, 0), new TextPos(0, int.MaxValue));
        Assert.Equal("one", view.SelectedText(1000));

        view.Select(new TextPos(0, 0), new TextPos(4, 0));
        Assert.Equal("one\r\n", view.SelectedText(1000));
    }

    [Fact]
    public void Utf16_CopiesTheDecodedText()
    {
        var view = Open([0xFF, 0xFE, .. Text.Unicode.GetBytes("Café\r\nжурнал\r\n")]);

        view.SelectAll();

        Assert.Equal("Café\r\nжурнал", view.SelectedText(1000));
    }

    [Fact]
    public void LinesAcrossMoreThanOneRead_AreAllCopied()
    {
        // Far more than the 256 KB read at a time, so lines straddle the reads.
        string line = new string('x', 997);
        var view = Open(Text.UTF8.GetBytes(string.Concat(Enumerable.Repeat(line + "\n", 600))));

        view.SelectAll();

        Assert.Equal(string.Join("\r\n", Enumerable.Repeat(line, 600)), view.SelectedText(10_000_000));
    }

    [Fact]
    public void MoreThanTheLimit_GivesNothing()
    {
        var view = Open(Text.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0123456789\n", 1000))));

        view.SelectAll();

        Assert.Null(view.SelectedText(500));
    }

    [Fact]
    public void NothingSelected_GivesNothing()
    {
        var view = Open(Text.UTF8.GetBytes("one\n"));

        Assert.False(view.HasSelection);
        Assert.Null(view.SelectedText(1000));
    }

    [Fact]
    public void LinesText_CopiesTheLinesGiven_AsTheyAreInTheFile()
    {
        // Lines start at 0, 8, 15 and 20: the filter pane hands over just the ones it lists.
        var view = Open(Text.UTF8.GetBytes("one\ttwo\nthree\r\nfour\nfive"));

        Assert.Equal("one\ttwo\r\nfour\r\nfive", view.LinesText([0, 15, 20], 1000));
    }

    [Fact]
    public void LinesText_IncludesEmptyLines()
    {
        var view = Open(Text.UTF8.GetBytes("a\n\nb\n"));

        Assert.Equal("a\r\n\r\nb", view.LinesText([0, 2, 3], 1000));
    }

    [Fact]
    public void LinesText_GivesUp_PastTheLimit()
    {
        var view = Open(Text.UTF8.GetBytes("abcdef\nghijkl\n"));

        Assert.Null(view.LinesText([0, 7], 10));
        Assert.Equal("abcdef", view.LinesText([0], 10));
    }

    [Fact]
    public void LineMark_IsShown_WhenNothingsSelected()
    {
        var view = Open(Text.UTF8.GetBytes("abcdef\nghijkl\n"));

        view.Select(new TextPos(7, 2), new TextPos(7, 2));

        Assert.True(view.HasLineMark);
        Assert.False(view.HasSelection);
    }

    [Fact]
    public void LineMark_Goes_WhenSomethingsSelected_OrTheSelectionsCleared()
    {
        var view = Open(Text.UTF8.GetBytes("abcdef\nghijkl\n"));
        view.Select(new TextPos(7, 2), new TextPos(7, 2));

        view.Select(new TextPos(7, 2), new TextPos(7, 4));
        Assert.False(view.HasLineMark);

        view.Select(new TextPos(7, 2), new TextPos(7, 2));
        view.ClearSelection();
        Assert.False(view.HasLineMark);
    }

    [Fact]
    public void LineMark_IsntShown_ForAClickBelowTheText()
    {
        // Nothing's been drawn, so every point in the view is below the text.
        var view = Open(Text.UTF8.GetBytes("abcdef\nghijkl\n"));

        view.StartSelection(10, 5, extend: false);

        Assert.False(view.HasLineMark);
    }

    [Theory]
    [InlineData(0xFFFFFFu, 0xD77800u)]
    [InlineData(0xC8C8FFu, 0xD77800u)]
    [InlineData(0xD77800u, 0xFFFFFFu)]
    [InlineData(0x2020C0u, 0xFFFFFFu)]
    [InlineData(0x000000u, 0xFFFFFFu)]
    public void LineMark_ShowsAgainstTheLinesBackground(uint back, uint expected)
    {
        // White, pale red, the selection's own blue, dark red and black, as COLORREFs.
        Assert.Equal(expected, LogView.MarkColourOn(back));
    }

    private LogView Open(byte[] content)
    {
        string path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".log");
        File.WriteAllBytes(path, content);
        var view = new LogView(new Workspace(), 0, new LogFile(path), _ => { });
        _views.Add(view);
        return view;
    }
}
