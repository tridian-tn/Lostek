namespace Lostek.Tests;

public class WrappingTests
{
    [Fact]
    public void RowEnd_EverythingFits_EndsAtTheEndOfTheLine()
    {
        Assert.Equal(11, Wrapping.RowEnd("hello world", 0, 20));
        Assert.Equal(11, Wrapping.RowEnd("hello world", 6, 5));
    }

    [Fact]
    public void RowEnd_BreaksAfterTheLastSpaceThatFits()
    {
        // "the quick " fits in 12 but "brown" would be cut, so the row ends after the space.
        Assert.Equal(10, Wrapping.RowEnd("the quick brown fox", 0, 12));
    }

    [Fact]
    public void RowEnd_ASpaceJustPastTheWidth_BreaksExactlyAtTheWidth()
    {
        // "the quick" is 9 and fits exactly; the space after it belongs to this row.
        Assert.Equal(10, Wrapping.RowEnd("the quick brown", 0, 9));
    }

    [Fact]
    public void RowEnd_NoSpaceToBreakAt_BreaksAtTheWidth()
    {
        Assert.Equal(8, Wrapping.RowEnd(@"C:\a\very\long\path\without\spaces", 0, 8));
    }

    [Fact]
    public void RowEnd_ALeadingSpaceIsntABreakPoint()
    {
        // Breaking after a space at the very start would make a row of just that space.
        Assert.Equal(5, Wrapping.RowEnd(" abcdefgh", 0, 5));
    }

    [Fact]
    public void RowEnd_NothingFits_StillMovesOn()
    {
        Assert.Equal(1, Wrapping.RowEnd("abc", 0, 0));
        Assert.Equal(3, Wrapping.RowEnd("abcdef", 2, 0));
    }

    [Fact]
    public void RowEnd_EmptyLine_IsOneEmptyRow()
    {
        Assert.Equal(0, Wrapping.RowEnd("", 0, 10));
    }

    [Fact]
    public void RowEnd_WalkingALine_CoversItInRows()
    {
        const string line = "2026-12-10 14:00:00 [ERROR] Request failed for /api/orders/1234 after 3 retries";
        var rows = new List<string>();
        int start = 0;
        do
        {
            int end = Wrapping.RowEnd(line, start, 30);
            rows.Add(line[start..end]);
            start = end;
        }
        while (start < line.Length);

        Assert.Equal(line, string.Concat(rows));
        Assert.All(rows[..^1], row => Assert.True(row.Length <= 31, $"'{row}' is longer than the width"));
        Assert.Equal(["2026-12-10 14:00:00 [ERROR] ", "Request failed for ", "/api/orders/1234 after 3 ", "retries"], rows);
    }

    [Fact]
    public void RowEnd_NothingFits_TakesOneCharacter()
    {
        Assert.Equal(1, Wrapping.RowEnd("abc", 0, 0));
    }

    [Fact]
    public void RowEnd_NothingFits_AndOneCharacterLeft_EndsTheLine()
    {
        // As in a minimised window, where the width is next to nothing.
        Assert.Equal(3, Wrapping.RowEnd("abc", 2, 0));
    }

    [Fact]
    public void RowEnd_AnEmptyLine_EndsWhereItStarts()
    {
        Assert.Equal(0, Wrapping.RowEnd("", 0, 0));
    }
}
