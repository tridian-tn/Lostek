using static Lostek.Native;

namespace Lostek;

/// <summary>
/// Drawing shared by the hand-drawn bars: the toolbar and the Find bar.
/// </summary>
internal static unsafe class Chrome
{
    public const uint BarBack = 0xF9F9F9;
    public const uint HoverBack = 0xE6E6E6;
    public const uint Divider = 0xDDDDDD;
    public const uint Text = 0x000000;
    public const uint DisabledText = 0xA0A0A0;
    public const uint BoxBorder = 0x808080;
    public const uint Accent = 0x2B76E8;

    public static void Fill(nint dc, int left, int top, int right, int bottom, uint colour)
    {
        SetBkColor(dc, colour);
        var rect = new RECT { left = left, top = top, right = right, bottom = bottom };
        ExtTextOutW(dc, 0, 0, ETO_OPAQUE, &rect, null, 0, null);
    }

    /// <summary>
    /// Draws a one-pixel outline.
    /// </summary>
    public static void Outline(nint dc, int left, int top, int right, int bottom, uint colour)
    {
        Fill(dc, left, top, right, top + 1, colour);
        Fill(dc, left, bottom - 1, right, bottom, colour);
        Fill(dc, left, top, left + 1, bottom, colour);
        Fill(dc, right - 1, top, right, bottom, colour);
    }

    public static int TextWidth(nint dc, string text)
    {
        SIZE size;
        fixed (char* p = text)
        {
            GetTextExtentPoint32W(dc, p, text.Length, &size);
        }

        return size.cx;
    }

    /// <summary>
    /// Draws text vertically centred in a rectangle, cut short with an ellipsis if it doesn't fit.
    /// </summary>
    public static void Label(nint dc, string text, int left, int top, int right, int bottom, uint colour, bool centred = false)
    {
        SetTextColor(dc, colour);
        var rect = new RECT { left = left, top = top, right = right, bottom = bottom };
        fixed (char* p = text)
        {
            DrawTextW(dc, p, text.Length, &rect, (centred ? DT_CENTER : DT_LEFT) | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS);
        }
    }

    /// <summary>
    /// Draws a tick box: an outline when clear, and filled with a white tick when ticked.
    /// </summary>
    /// <param name="tickPen">A white pen, about two pixels wide at the current DPI</param>
    public static void TickBox(nint dc, int left, int top, int size, bool ticked, bool enabled, nint tickPen)
    {
        if (!ticked)
        {
            Outline(dc, left, top, left + size, top + size, enabled ? BoxBorder : DisabledText);
            return;
        }

        Fill(dc, left, top, left + size, top + size, enabled ? Accent : DisabledText);

        POINT* tick = stackalloc POINT[3];
        tick[0] = new POINT { x = left + size * 3 / 13, y = top + size * 7 / 13 };
        tick[1] = new POINT { x = left + size * 5 / 13, y = top + size * 9 / 13 };
        tick[2] = new POINT { x = left + size * 10 / 13, y = top + size * 4 / 13 };
        nint oldPen = SelectObject(dc, tickPen);
        Polyline(dc, tick, 3);
        SelectObject(dc, oldPen);
    }
}
