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
    /// <param name="indents">How far in each tab starts down the side, as for a tab in a group; none if null</param>
    /// <param name="gaps">The room left before each tab along the top or bottom, unless it starts a row; none if null</param>
    /// <returns>Each tab's bounds, and the strip's thickness (its height along the top or bottom)</returns>
    public static (TabBounds[] Tabs, int Thickness) Arrange(IReadOnlyList<int> widths, TabPosition position, int length, int tabHeight, int columnWidth,
        IReadOnlyList<int>? indents = null, IReadOnlyList<int>? gaps = null)
    {
        var tabs = new TabBounds[widths.Count];
        if (widths.Count == 0) return (tabs, 0);

        if (position is TabPosition.Left or TabPosition.Right)
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                int indent = Math.Clamp(indents?[i] ?? 0, 0, columnWidth / 2);
                tabs[i] = new TabBounds(indent, i * tabHeight, columnWidth, (i + 1) * tabHeight);
            }

            return (tabs, columnWidth);
        }

        int x = 0, row = 0;
        for (int i = 0; i < tabs.Length; i++)
        {
            int width = Math.Min(widths[i], Math.Max(1, length));
            int gap = x > 0 ? Math.Max(0, gaps?[i] ?? 0) : 0;
            if (x > 0 && x + gap + width > length)
            {
                x = 0;
                gap = 0;
                row++;
            }

            x += gap;
            tabs[i] = new TabBounds(x, row * tabHeight, x + width, (row + 1) * tabHeight);
            x += width;
        }

        return (tabs, (row + 1) * tabHeight);
    }
}

/// <summary>
/// What's at a point on the tab strip.
/// </summary>
/// <param name="Tab">The tab's index, or -1 for a group's heading or nothing</param>
/// <param name="Group">The group of the heading or tab; null for a tab in none, or nothing</param>
/// <param name="OnClose">Whether the point's on the tab's close button</param>
internal readonly record struct StripHit(int Tab, string? Group, bool OnClose)
{
    public static readonly StripHit None = new(-1, null, false);

    public bool IsHeading => Tab < 0 && Group is not null;
}

/// <summary>
/// The strip of tabs, drawn by hand like the view rather than with the common controls, so it can
/// go on any side and show a tab's state however suits.
/// </summary>
/// <remarks>
/// Each tab shows the file's name, an orange dot when the file's changed since the tab was last on
/// show, and a close button. A file that's gone missing is named in grey, with "(missing)". A
/// group's tabs follow its heading: indented under it down the side, and on a tinted band along the
/// top or bottom. The heading has the dot when any of the group's files has changed, so it still
/// shows with the group collapsed.
/// </remarks>
internal sealed unsafe class TabStrip
{
    private const uint StripBack = 0xF0F0F0;
    private const uint ActiveBack = 0xFFFFFF;
    private const uint GroupBack = 0xF4EAE4;
    private const uint GroupBar = 0xB08E7A;
    private const uint HeadingText = 0x483428;
    private const uint Divider = 0xD0D0D0;
    private const uint Accent = 0x2B76E8;
    private const uint Text = 0x000000;
    private const uint MissingText = 0x808080;
    private const uint CloseText = 0x707070;

    // At 96 DPI: the room before a tab's label for its dot, and after it for the close button; how
    // far a group's tabs are indented down the side, and the gap either side of a group along the top.
    private const int DotWidth = 20;
    private const int CloseWidth = 24;
    private const int Indent = 14;
    private const int GroupGap = 8;

    private StripItem[] _items = [];
    private TabBounds[] _bounds = [];
    private uint _dpi = 96;
    private nint _font;
    private nint _headingFont;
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

    private bool Across => Position is TabPosition.Top or TabPosition.Bottom;

    public void SetDpi(uint dpi)
    {
        _dpi = dpi;
        if (_font != 0) DeleteObject(_font);
        if (_headingFont != 0) DeleteObject(_headingFont);
        fixed (char* face = "Segoe UI")
        {
            _font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
            _headingFont = CreateFontW(-Scale(12), 0, 0, 0, 600, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        if (_dotBrush == 0) _dotBrush = CreateSolidBrush(Accent);
    }

    /// <summary>
    /// Works out where the strip, its headings and tabs, and the view go.
    /// </summary>
    /// <param name="tabs">The open tabs, in order, with each group's together</param>
    /// <param name="collapsed">The groups that are collapsed, whose tabs aren't shown</param>
    /// <param name="position">Which side the strip's on</param>
    /// <param name="width">The window's client width</param>
    /// <param name="height">The window's client height</param>
    /// <param name="top">Where the area for the strip and view starts, below the toolbar</param>
    public void Arrange(IReadOnlyList<LogView> tabs, IReadOnlySet<string> collapsed, TabPosition position, int width, int height, int top)
    {
        height = Math.Max(0, height - top);
        Position = position;
        _items = [.. TabGroups.Items(tabs.Select(tab => tab.Group).ToList(), collapsed)];

        var widths = new int[_items.Length];
        var indents = new int[_items.Length];
        var gaps = new int[_items.Length];
        nint dc = CreateCompatibleDC(0);
        nint old = SelectObject(dc, _font);
        for (int i = 0; i < _items.Length; i++)
        {
            var item = _items[i];
            if (item.IsHeading)
            {
                // The chevron goes where a tab's dot does, and the dot where its close button does.
                SelectObject(dc, _headingFont);
                widths[i] = Math.Clamp(Scale(DotWidth + CloseWidth + 4) + TextWidth(dc, HeadingLabel(item.Group!, tabs, collapsed)), Scale(60), Scale(240));
                SelectObject(dc, _font);
            }
            else
            {
                // Room for the label plus what's drawn either side of it: the dot, the close button and a gap.
                widths[i] = Math.Clamp(Scale(DotWidth + CloseWidth + 8) + TextWidth(dc, Label(tabs[item.Tab])), Scale(90), Scale(240));
                if (item.Group is not null) indents[i] = Scale(Indent);
            }

            // A gap before each group, and before the first tab after one that's in none.
            if (item.IsHeading || (item.Group is null && i > 0 && _items[i - 1].Group is not null)) gaps[i] = Scale(GroupGap);
        }

        SelectObject(dc, old);
        DeleteDC(dc);

        bool across = position is TabPosition.Top or TabPosition.Bottom;
        var (bounds, thickness) = TabLayout.Arrange(widths, position, across ? width : height, Scale(26), Scale(180), indents, gaps);
        _bounds = bounds;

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
    /// Finds the heading or tab at a point in the window's client area.
    /// </summary>
    /// <param name="x">The point's x</param>
    /// <param name="y">The point's y</param>
    /// <returns>What's there</returns>
    public StripHit HitTest(int x, int y)
    {
        x -= Bounds.left;
        y -= Bounds.top;
        for (int i = 0; i < _bounds.Length; i++)
        {
            var bounds = _bounds[i];
            if (!bounds.Contains(x, y)) continue;

            var item = _items[i];
            return new StripHit(item.Tab, item.Group, !item.IsHeading && x >= bounds.Right - Scale(CloseWidth));
        }

        return StripHit.None;
    }

    /// <summary>
    /// Draws the strip into a device context the size of the strip.
    /// </summary>
    /// <param name="dc">Where to draw, with its origin at the strip's top left</param>
    /// <param name="tabs">The open tabs, in order</param>
    /// <param name="active">The index of the tab on show</param>
    /// <param name="collapsed">The groups that are collapsed</param>
    public void Draw(nint dc, IReadOnlyList<LogView> tabs, int active, IReadOnlySet<string> collapsed)
    {
        int width = Bounds.right - Bounds.left;
        int height = Bounds.bottom - Bounds.top;
        Fill(dc, 0, 0, width, height, StripBack);

        nint oldFont = SelectObject(dc, _font);
        nint oldPen = SelectObject(dc, GetStockObject(NULL_PEN));
        nint oldBrush = SelectObject(dc, _dotBrush);
        SetBkMode(dc, TRANSPARENT);

        string? activeGroup = active >= 0 && active < tabs.Count ? tabs[active].Group : null;
        for (int i = 0; i < _items.Length && i < _bounds.Length; i++)
        {
            var item = _items[i];
            if (item.IsHeading)
            {
                string group = item.Group!;
                bool holdsActive = activeGroup is not null && collapsed.Contains(group) && TabGroups.Names.Equals(activeGroup, group);
                DrawHeading(dc, group, _bounds[i], tabs, collapsed, holdsActive);
            }
            else if (item.Tab < tabs.Count)
            {
                DrawTab(dc, tabs[item.Tab], _bounds[i], item.Tab == active, item.Group is not null);
            }
        }

        SelectObject(dc, oldBrush);
        SelectObject(dc, oldPen);
        SelectObject(dc, oldFont);
    }

    /// <summary>
    /// Draws a group's heading: a chevron saying whether it's collapsed, its name (and how many
    /// tabs it has, when they're hidden), and the dot when any of its files has changed.
    /// </summary>
    /// <param name="holdsActive">Whether the group's collapsed with the tab on show in it, so the heading stands in for the tab</param>
    private void DrawHeading(nint dc, string group, TabBounds b, IReadOnlyList<LogView> tabs, IReadOnlySet<string> collapsed, bool holdsActive)
    {
        bool isCollapsed = collapsed.Contains(group);
        Fill(dc, b.Left, b.Top, b.Right, b.Bottom, holdsActive ? ActiveBack : GroupBack);
        if (Across) GroupEdge(dc, b);
        else Fill(dc, b.Left + Scale(6), b.Bottom - 1, b.Right - Scale(6), b.Bottom, Divider);
        if (holdsActive) ActiveEdge(dc, b);

        SetTextColor(dc, HeadingText);
        var chevronRect = new RECT { left = b.Left, top = b.Top, right = b.Left + Scale(DotWidth), bottom = b.Bottom };
        fixed (char* chevron = isCollapsed ? "▸" : "▾")
        {
            DrawTextW(dc, chevron, 1, &chevronRect, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        }

        nint old = SelectObject(dc, _headingFont);
        var textRect = new RECT { left = b.Left + Scale(DotWidth), top = b.Top, right = b.Right - Scale(CloseWidth), bottom = b.Bottom };
        fixed (char* label = HeadingLabel(group, tabs, collapsed))
        {
            DrawTextW(dc, label, -1, &textRect, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS);
        }

        SelectObject(dc, old);

        if (tabs.Any(tab => tab.HasUnseenChanges && tab.Group is { } g && TabGroups.Names.Equals(g, group))) Dot(dc, b.Right - Scale(CloseWidth / 2), (b.Top + b.Bottom) / 2);
    }

    private void DrawTab(nint dc, LogView tab, TabBounds b, bool active, bool grouped)
    {
        Fill(dc, b.Left, b.Top, b.Right, b.Bottom, active ? ActiveBack : grouped && Across ? GroupBack : StripBack);

        // A divider between tabs, and an accent bar on the active one's outer edge. A grouped tab
        // has the group's bar along its inner edge, or down the side, a line in the indent.
        if (Across) Fill(dc, b.Right - 1, b.Top + Scale(5), b.Right, b.Bottom - Scale(5), Divider);
        else Fill(dc, b.Left + Scale(6), b.Bottom - 1, b.Right - Scale(6), b.Bottom, Divider);

        if (grouped && Across) GroupEdge(dc, b);
        else if (grouped) Fill(dc, b.Left - Scale(Indent) + Scale(7), b.Top, b.Left - Scale(Indent) + Scale(9), b.Bottom, GroupBar);

        if (active) ActiveEdge(dc, b);

        int middle = (b.Top + b.Bottom) / 2;
        if (tab.HasUnseenChanges) Dot(dc, b.Left + Scale(11), middle);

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

    /// <summary>
    /// Draws the accent bar on the outer edge of the tab on show.
    /// </summary>
    private void ActiveEdge(nint dc, TabBounds b)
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

    /// <summary>
    /// Draws the group's bar along the edge nearest the view, so a group's heading and tabs read as one.
    /// </summary>
    private void GroupEdge(nint dc, TabBounds b)
    {
        int bar = Scale(2);
        if (Position == TabPosition.Bottom) Fill(dc, b.Left, b.Top, b.Right, b.Top + bar, GroupBar);
        else Fill(dc, b.Left, b.Bottom - bar, b.Right, b.Bottom, GroupBar);
    }

    private void Dot(nint dc, int cx, int cy)
    {
        int r = Scale(4);
        Ellipse(dc, cx - r, cy - r, cx + r, cy + r);
    }

    private static RECT Below(RECT rect, int top) => new() { left = rect.left, top = rect.top + top, right = rect.right, bottom = rect.bottom + top };

    private static string Label(LogView tab) => tab.IsMissing ? string.Format(Strings.TabMissing, tab.Name) : tab.Name;

    /// <summary>
    /// Gets a heading's text: the group's name, and how many tabs it has while they're hidden.
    /// </summary>
    private static string HeadingLabel(string group, IReadOnlyList<LogView> tabs, IReadOnlySet<string> collapsed) =>
        collapsed.Contains(group) ? string.Format(Strings.GroupCollapsed, group, tabs.Count(tab => tab.Group is { } g && TabGroups.Names.Equals(g, group))) : group;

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
