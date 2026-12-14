namespace Lostek;

/// <summary>
/// Where to break a long line into rows. Kept apart from the measuring (which needs a font and a
/// device context) so the rule itself can be tested on its own.
/// </summary>
internal static class Wrapping
{
    /// <summary>
    /// Works out where the row starting at <paramref name="start"/> ends. It breaks after the last
    /// space that fits, so words aren't split, and at the width itself when there's no space to
    /// break at, as in a long path or a run of hex.
    /// </summary>
    /// <param name="text">The whole line, tabs already expanded</param>
    /// <param name="start">Where the row starts</param>
    /// <param name="fit">How many characters from <paramref name="start"/> fit in the width</param>
    /// <returns>Where the row ends (exclusive), always past <paramref name="start"/> unless the line's empty</returns>
    public static int RowEnd(ReadOnlySpan<char> text, int start, int fit)
    {
        // At least one character, or a window narrower than a character (a minimised one, say)
        // would never get anywhere. That's before checking what's left, which may be just one.
        fit = Math.Max(1, fit);
        if (fit >= text.Length - start) return text.Length;

        // The character just past the width is included: if it's a space, breaking there fits exactly.
        int space = text.Slice(start, fit + 1).LastIndexOf(' ');
        return space > 0 ? start + space + 1 : start + fit;
    }
}
