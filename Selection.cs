namespace Lostek;

/// <summary>
/// A place in the text: the start of a line, as a byte offset like the view's own position, and a
/// character within it. Positions survive the file growing, because nothing before them moves.
/// </summary>
/// <param name="Line">The byte offset of the line's start</param>
/// <param name="Index">The character within the line, counting a tab as one; <see cref="int.MaxValue"/> for the line's end</param>
internal readonly record struct TextPos(long Line, int Index) : IComparable<TextPos>
{
    public int CompareTo(TextPos other) => Line != other.Line ? Line.CompareTo(other.Line) : Index.CompareTo(other.Index);

    public static bool operator <(TextPos a, TextPos b) => a.CompareTo(b) < 0;

    public static bool operator >(TextPos a, TextPos b) => a.CompareTo(b) > 0;

    public static bool operator <=(TextPos a, TextPos b) => a.CompareTo(b) <= 0;

    public static bool operator >=(TextPos a, TextPos b) => a.CompareTo(b) >= 0;
}

/// <summary>
/// The rules of selecting text, kept apart from the window so they can be tested on their own.
/// </summary>
internal static class Selection
{
    /// <summary>
    /// Works out which part of a line a selection covers, in drawn columns (after tabs are expanded).
    /// </summary>
    /// <param name="line">The line's start</param>
    /// <param name="length">The line's length in characters</param>
    /// <param name="start">The selection's start</param>
    /// <param name="end">The selection's end, after its start</param>
    /// <param name="columnOf">Each character's drawn column, with one more entry for the line's end</param>
    /// <returns>The columns covered, and whether the selection carries on past the line's end; null if it misses the line</returns>
    public static (int From, int To, bool PastEnd)? ColumnsOn(long line, int length, TextPos start, TextPos end, ReadOnlySpan<int> columnOf)
    {
        if (line < start.Line || line > end.Line) return null;

        int from = line == start.Line ? Math.Min(start.Index, length) : 0;
        int to = line == end.Line ? Math.Min(end.Index, length) : length;
        bool pastEnd = line < end.Line;
        if (from >= to && !pastEnd) return null;

        return (columnOf[from], columnOf[to], pastEnd);
    }

    /// <summary>
    /// Finds the character drawn at a column. A column inside an expanded tab belongs to the tab.
    /// </summary>
    /// <param name="columnOf">Each character's drawn column, with one more entry for the line's end</param>
    /// <param name="length">The line's length in characters</param>
    /// <param name="column">The drawn column</param>
    /// <returns>The character's index, or the line's length past its end</returns>
    public static int IndexAtColumn(ReadOnlySpan<int> columnOf, int length, int column)
    {
        if (column >= columnOf[length]) return length;

        // The last character starting at or before the column.
        int low = 0, high = length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (columnOf[middle] <= column) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    /// <summary>
    /// Finds the word around a character, for double-click. A word is a run of letters, digits and
    /// underscores; anything else is selected on its own, so double-clicking a bracket selects the bracket.
    /// </summary>
    /// <param name="line">The line's text</param>
    /// <param name="index">The character clicked</param>
    /// <returns>Where the word starts and ends (exclusive)</returns>
    public static (int Start, int End) WordAround(ReadOnlySpan<char> line, int index)
    {
        if (line.Length == 0) return (0, 0);
        index = Math.Clamp(index, 0, line.Length - 1);
        if (!IsWordChar(line[index])) return (index, index + 1);

        int start = index, end = index + 1;
        while (start > 0 && IsWordChar(line[start - 1])) start--;
        while (end < line.Length && IsWordChar(line[end])) end++;
        return (start, end);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
