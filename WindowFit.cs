using static Lostek.Native;

namespace Lostek;

/// <summary>
/// Puts a saved window back on screen. Kept apart from finding the monitor (which needs Windows)
/// so the rule itself can be tested on its own.
/// </summary>
internal static class WindowFit
{
    /// <summary>
    /// Works out where a saved window goes on the monitor it's nearest. Its size is scaled if the
    /// monitor's DPI has changed since, then cut down to the monitor's work area if it's bigger,
    /// and it's moved onto the work area if it's partly off it, as after a monitor's been
    /// unplugged or its resolution lowered. Its top-left corner is kept on screen above all, so
    /// the title bar can always be reached.
    /// </summary>
    /// <param name="saved">Where it was</param>
    /// <param name="dpi">The monitor's DPI now</param>
    /// <param name="work">The monitor's work area: the screen less the taskbar</param>
    /// <returns>Its left, top, width and height</returns>
    public static (int X, int Y, int Width, int Height) Fit(WindowPlace saved, uint dpi, (int Left, int Top, int Right, int Bottom) work)
    {
        int width = Scale(saved.Width, dpi, saved.Dpi);
        int height = Scale(saved.Height, dpi, saved.Dpi);

        // Windows' frame has an invisible border for resizing, a few pixels outside what's seen,
        // so a window snapped against an edge runs a little off the work area. This much is let be.
        int slack = Scale(16, dpi, 96);

        int workWidth = work.Right - work.Left, workHeight = work.Bottom - work.Top;
        if (width > workWidth + 2 * slack) width = workWidth;
        if (height > workHeight + 2 * slack) height = workHeight;

        int x = saved.X, y = saved.Y;
        if (x + width > work.Right + slack) x = work.Right - width;
        if (x < work.Left - slack) x = work.Left;
        if (y + height > work.Bottom + slack) y = work.Bottom - height;
        if (y < work.Top - slack) y = work.Top;
        return (x, y, width, height);
    }

    /// <summary>
    /// Works out how to show the window at the start. It opens maximised if it was, unless it's
    /// been asked to start some other way, as by a shortcut set to run minimised.
    /// </summary>
    /// <param name="maximised">Whether it was maximised when it was saved</param>
    /// <param name="asked">The SW_ value Lostek was started with; null if none was given</param>
    /// <returns>The SW_ value for ShowWindow</returns>
    public static int ShowCommand(bool maximised, int? asked) =>
        maximised && asked is null or SW_SHOWNORMAL or SW_SHOW or SW_SHOWDEFAULT or SW_SHOWMAXIMIZED ? SW_SHOWMAXIMIZED : SW_SHOWDEFAULT;

    /// <summary>
    /// Works out where a window's place goes when it's been moved to another monitor while it was
    /// maximised: as far into the new monitor's work area as it was into the old one's, and
    /// scaled from the old monitor's DPI to the new one's.
    /// </summary>
    /// <param name="place">Its left, top, width and height on the old monitor</param>
    /// <param name="from">The old monitor's work area</param>
    /// <param name="fromDpi">The old monitor's DPI</param>
    /// <param name="to">The new monitor's work area</param>
    /// <param name="toDpi">The new monitor's DPI</param>
    /// <returns>Its left, top, width and height on the new monitor</returns>
    public static (int X, int Y, int Width, int Height) Carry(
        (int X, int Y, int Width, int Height) place, (int Left, int Top, int Right, int Bottom) from, uint fromDpi,
        (int Left, int Top, int Right, int Bottom) to, uint toDpi) =>
        (to.Left + Scale(place.X - from.Left, toDpi, fromDpi), to.Top + Scale(place.Y - from.Top, toDpi, fromDpi),
            Scale(place.Width, toDpi, fromDpi), Scale(place.Height, toDpi, fromDpi));

    private static int Scale(int pixels, uint dpi, uint from) => (int)Math.Round(pixels * (double)dpi / Math.Max(1u, from));
}
