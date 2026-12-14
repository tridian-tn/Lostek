namespace Lostek;

/// <summary>
/// The arithmetic of scrolling sideways with wrapping off. Kept apart from the measuring (which
/// needs a font and a device context) so it can be tested on its own.
/// </summary>
internal static class SideScroll
{
    /// <summary>
    /// Works out how far to scroll sideways to show part of a line. It stays put if the part's
    /// already in view; otherwise it goes back to the line's start if the part fits from there,
    /// and failing that puts a third of the window before the part.
    /// </summary>
    /// <param name="fromX">Where the part starts, in pixels from the line's start</param>
    /// <param name="toX">Where it ends, in pixels from the line's start</param>
    /// <param name="left">How far it's scrolled now</param>
    /// <param name="width">How wide the text area is</param>
    /// <param name="maxLeft">The furthest it can scroll</param>
    /// <returns>How far to scroll</returns>
    public static int Reveal(int fromX, int toX, int left, int width, int maxLeft)
    {
        width = Math.Max(1, width);
        if (fromX >= left && toX <= left + width) return left;
        return Math.Clamp(toX <= width ? 0 : fromX - width / 3, 0, Math.Max(0, maxLeft));
    }

    /// <summary>
    /// Works out how many steps to scroll a dragged selection along one way: none while the mouse
    /// is inside the view, and more the further past its edge it is, up to 10.
    /// </summary>
    /// <param name="at">Where the mouse is, across or down</param>
    /// <param name="size">The view's width or height</param>
    /// <param name="step">How big one step is, in pixels</param>
    /// <returns>How many steps, negative for left or up</returns>
    public static int DragSteps(int at, int size, int step)
    {
        int past = at < 0 ? -at : at - size + 1;
        if (past <= 0) return 0;
        int steps = Math.Min(10, 1 + past / Math.Max(1, step));
        return at < 0 ? -steps : steps;
    }
}
