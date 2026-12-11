using static Lostek.Native;

namespace Lostek;

/// <summary>
/// Which side of the window the tabs go on.
/// </summary>
internal enum TabPosition
{
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>
/// A rectangle, in pixels from the strip's own top left.
/// </summary>
internal readonly record struct TabBounds(int Left, int Top, int Right, int Bottom)
{
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>
/// Where the tabs go within the strip. Kept apart from the drawing so it can be tested alone.
/// </summary>
internal static class TabLayout
{
    /// <summary>
    /// Arranges tabs. Along the top or bottom they flow left to right, starting a new row when the
    /// next one won't fit, so every tab stays visible however many there are. Down the side they
    /// stack in one column.
    /// </summary>
    /// <param name="widths">Each tab's width along the top or bottom; ignored down the side</param>
    /// <param name="position">Which side the strip's on</param>
    /// <param name="length">The strip's length: the window's width along the top or bottom, its height down the side</param>
    /// <param name="tabHeight">Each tab's height</param>
    /// <param name="columnWidth">The strip's width down the side</param>
    /// <returns>Each tab's bounds, and the strip's thickness (its height along the top or bottom)</returns>
    public static (TabBounds[] Tabs, int Thickness) Arrange(IReadOnlyList<int> widths, TabPosition position, int length, int tabHeight, int columnWidth)
    {
        var tabs = new TabBounds[widths.Count];
        if (widths.Count == 0) return (tabs, 0);

        if (position is TabPosition.Left or TabPosition.Right)
        {
            for (int i = 0; i < tabs.Length; i++) tabs[i] = new TabBounds(0, i * tabHeight, columnWidth, (i + 1) * tabHeight);
            return (tabs, columnWidth);
        }

        int x = 0, row = 0;
        for (int i = 0; i < tabs.Length; i++)
        {
            int width = Math.Min(widths[i], Math.Max(1, length));
            if (x > 0 && x + width > length)
            {
                x = 0;
                row++;
            }

            tabs[i] = new TabBounds(x, row * tabHeight, x + width, (row + 1) * tabHeight);
            x += width;
        }

        return (tabs, (row + 1) * tabHeight);
    }
}

/// <summary>
/// The strip of tabs, drawn by hand like the view rather than with the common controls, so it can
/// go on any side and show a tab's state however suits.
/// </summary>
/// <remarks>
/// Each tab shows the file's name, an orange dot when the file's changed since the tab was last on
/// show, and a close button. A file that's gone missing is named in grey, with "(missing)".
/// </remarks>
internal sealed unsafe class TabStrip
{
    private const uint StripBack = 0xF0F0F0;
    private const uint ActiveBack = 0xFFFFFF;
    private const uint Divider = 0xD0D0D0;
    private const uint Accent = 0x2B76E8;
    private const uint Text = 0x000000;
    private const uint MissingText = 0x808080;
    private const uint CloseText = 0x707070;

    // At 96 DPI: the room before a tab's label for its dot, and after it for the close button.
    private const int DotWidth = 20;
    private const int CloseWidth = 24;

    private TabBounds[] _tabs = [];
    private uint _dpi = 96;
    private nint _font;
    private nint _dotBrush;

    /// <summary>
    /// Gets where the strip is in the window's client area.
    /// </summary>
    public RECT Bounds { get; private set; }

    /// <summary>
    /// Gets where the view goes: the client area less the strip.
    /// </summary>
    public RECT ViewBounds { get; private set; }

    public TabPosition Position { get; private set; }

    public void SetDpi(uint dpi)
    {
        _dpi = dpi;
        if (_font != 0) DeleteObject(_font);
        fixed (char* face = "Segoe UI")
        {
            _font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        if (_dotBrush == 0) _dotBrush = CreateSolidBrush(Accent);
    }

    /// <summary>
    /// Works out where the strip, its tabs and the view go.
    /// </summary>
    /// <param name="tabs">The open tabs, in order</param>
    /// <param name="position">Which side the strip's on</param>
    /// <param name="width">The window's client width</param>
    /// <param name="height">The window's client height</param>
    /// <param name="top">Where the area for the strip and view starts, below the toolbar</param>
    public void Arrange(IReadOnlyList<LogView> tabs, TabPosition position, int width, int height, int top)
    {
        height = Math.Max(0, height - top);
        Position = position;
        bool across = position is TabPosition.Top or TabPosition.Bottom;
        var widths = new int[tabs.Count];
        if (across)
        {
            nint dc = CreateCompatibleDC(0);
            nint old = SelectObject(dc, _font);
            // Room for the label plus what's drawn either side of it: the dot, the close button and a gap.
            int around = Scale(DotWidth + CloseWidth + 8);
            for (int i = 0; i < tabs.Count; i++) widths[i] = Math.Clamp(around + TextWidth(dc, Label(tabs[i])), Scale(90), Scale(240));
            SelectObject(dc, old);
            DeleteDC(dc);
        }

        var (bounds, thickness) = TabLayout.Arrange(widths, position, across ? width : height, Scale(26), Scale(180));
        _tabs = bounds;

        (Bounds, ViewBounds) = position switch
        {
            TabPosition.Bottom => (new RECT { left = 0, top = height - thickness, right = width, bottom = height }, new RECT { left = 0, top = 0, right = width, bottom = height - thickness }),
            TabPosition.Left => (new RECT { left = 0, top = 0, right = thickness, bottom = height }, new RECT { left = thickness, top = 0, right = width, bottom = height }),
            TabPosition.Right => (new RECT { left = width - thickness, top = 0, right = width, bottom = height }, new RECT { left = 0, top = 0, right = width - thickness, bottom = height }),
            _ => (new RECT { left = 0, top = 0, right = width, bottom = thickness }, new RECT { left = 0, top = thickness, right = width, bottom = height }),
        };

        Bounds = Below(Bounds, top);
        ViewBounds = Below(ViewBounds, top);
    }

    /// <summary>
    /// Finds the tab at a point in the window's client area.
    /// </summary>
    /// <param name="x">The point's x</param>
    /// <param name="y">The point's y</param>
    /// <returns>The tab's index (or -1), and whether the point's on its close button</returns>
    public (int Index, bool OnClose) HitTest(int x, int y)
    {
        x -= Bounds.left;
        y -= Bounds.top;
        for (int i = 0; i < _tabs.Length; i++)
        {
            var tab = _tabs[i];
            if (!tab.Contains(x, y)) continue;
            return (i, x >= tab.Right - Scale(CloseWidth));
        }

        return (-1, false);
    }

    /// <summary>
    /// Draws the strip into a device context the size of the strip.
    /// </summary>
    /// <param name="dc">Where to draw, with its origin at the strip's top left</param>
    /// <param name="tabs">The open tabs, in order</param>
    /// <param name="active">The index of the tab on show</param>
    public void Draw(nint dc, IReadOnlyList<LogView> tabs, int active)
    {
        int width = Bounds.right - Bounds.left;
        int height = Bounds.bottom - Bounds.top;
        Fill(dc, 0, 0, width, height, StripBack);

        nint oldFont = SelectObject(dc, _font);
        nint oldPen = SelectObject(dc, GetStockObject(NULL_PEN));
        nint oldBrush = SelectObject(dc, _dotBrush);
        SetBkMode(dc, TRANSPARENT);

        for (int i = 0; i < tabs.Count && i < _tabs.Length; i++) DrawTab(dc, tabs[i], _tabs[i], i == active);

        SelectObject(dc, oldBrush);
        SelectObject(dc, oldPen);
        SelectObject(dc, oldFont);
    }

    private void DrawTab(nint dc, LogView tab, TabBounds b, bool active)
    {
        Fill(dc, b.Left, b.Top, b.Right, b.Bottom, active ? ActiveBack : StripBack);

        // A divider between tabs, and an accent bar on the active one's outer edge.
        if (Position is TabPosition.Top or TabPosition.Bottom) Fill(dc, b.Right - 1, b.Top + Scale(5), b.Right, b.Bottom - Scale(5), Divider);
        else Fill(dc, b.Left + Scale(6), b.Bottom - 1, b.Right - Scale(6), b.Bottom, Divider);

        if (active)
        {
            int bar = Scale(2);
            switch (Position)
            {
                case TabPosition.Bottom: Fill(dc, b.Left, b.Bottom - bar, b.Right, b.Bottom, Accent); break;
                case TabPosition.Left: Fill(dc, b.Left, b.Top, b.Left + bar, b.Bottom, Accent); break;
                case TabPosition.Right: Fill(dc, b.Right - bar, b.Top, b.Right, b.Bottom, Accent); break;
                default: Fill(dc, b.Left, b.Top, b.Right, b.Top + bar, Accent); break;
            }
        }

        int middle = (b.Top + b.Bottom) / 2;
        if (tab.HasUnseenChanges)
        {
            int r = Scale(4);
            int cx = b.Left + Scale(11);
            Ellipse(dc, cx - r, middle - r, cx + r, middle + r);
        }

        SetTextColor(dc, tab.IsMissing ? MissingText : Text);
        var textRect = new RECT { left = b.Left + Scale(DotWidth), top = b.Top, right = b.Right - Scale(CloseWidth), bottom = b.Bottom };
        fixed (char* label = Label(tab))
        {
            DrawTextW(dc, label, -1, &textRect, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS);
        }

        SetTextColor(dc, CloseText);
        var closeRect = new RECT { left = b.Right - Scale(CloseWidth), top = b.Top, right = b.Right - Scale(4), bottom = b.Bottom };
        fixed (char* cross = "×")
        {
            DrawTextW(dc, cross, 1, &closeRect, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        }
    }

    private static RECT Below(RECT rect, int top) => new() { left = rect.left, top = rect.top + top, right = rect.right, bottom = rect.bottom + top };

    private static string Label(LogView tab) => tab.IsMissing ? string.Format(Strings.TabMissing, tab.Name) : tab.Name;

    private static int TextWidth(nint dc, string text)
    {
        SIZE size;
        fixed (char* p = text)
        {
            GetTextExtentPoint32W(dc, p, text.Length, &size);
        }

        return size.cx;
    }

    private static void Fill(nint dc, int left, int top, int right, int bottom, uint colour)
    {
        SetBkColor(dc, colour);
        var rect = new RECT { left = left, top = top, right = right, bottom = bottom };
        ExtTextOutW(dc, 0, 0, ETO_OPAQUE, &rect, null, 0, null);
    }

    private int Scale(int pixels) => (int)(pixels * _dpi / 96);
}
