using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What a toolbar button does.
/// </summary>
internal enum ToolCommand
{
    Open,
    Follow,
    Wrap,
    Highlighting,
}

/// <summary>
/// How a button looks right now: whether its toggle is ticked, and whether it can be used.
/// </summary>
internal readonly record struct ToolState(bool Checked, bool Enabled);

/// <summary>
/// Where the toolbar's buttons go. Kept apart from the drawing so it can be tested alone.
/// </summary>
internal static class ToolbarLayout
{
    /// <summary>
    /// Lines buttons up left to right, with a margin before the first and a gap between each.
    /// </summary>
    /// <param name="widths">Each button's width</param>
    /// <param name="height">The toolbar's height</param>
    /// <param name="margin">The space around the buttons, top, bottom and left</param>
    /// <param name="gap">The space between buttons</param>
    /// <returns>Each button's bounds</returns>
    public static TabBounds[] Arrange(IReadOnlyList<int> widths, int height, int margin, int gap)
    {
        var buttons = new TabBounds[widths.Count];
        int x = margin;
        for (int i = 0; i < buttons.Length; i++)
        {
            buttons[i] = new TabBounds(x, margin, x + widths[i], height - margin);
            x += widths[i] + gap;
        }

        return buttons;
    }
}

/// <summary>
/// The toolbar across the top of the window, drawn by hand like the tab strip. Toggles show a tick
/// box, which follows the state it stands for rather than the clicks: scroll up and Follow tail
/// unticks itself.
/// </summary>
internal sealed unsafe class Toolbar
{
    private const uint Back = 0xF9F9F9;
    private const uint HoverBack = 0xE6E6E6;
    private const uint Divider = 0xDDDDDD;
    private const uint Text = 0x000000;
    private const uint DisabledText = 0xA0A0A0;
    private const uint BoxBorder = 0x808080;
    private const uint Accent = 0x2B76E8;

    private static readonly (ToolCommand Command, string Label, bool Toggle)[] Buttons =
    [
        (ToolCommand.Open, "Open...", false),
        (ToolCommand.Follow, "Follow tail", true),
        (ToolCommand.Wrap, "Wrap", true),
        (ToolCommand.Highlighting, "Highlighting...", false),
    ];

    private TabBounds[] _buttons = [];
    private uint _dpi = 96;
    private nint _font;
    private nint _tickPen;

    /// <summary>
    /// Gets where the toolbar is in the window's client area; empty when it's hidden.
    /// </summary>
    public RECT Bounds { get; private set; }

    /// <summary>
    /// Gets or sets the button the mouse is over, or -1.
    /// </summary>
    public int Hovered { get; set; } = -1;

    public void SetDpi(uint dpi)
    {
        _dpi = dpi;
        if (_font != 0) DeleteObject(_font);
        if (_tickPen != 0) DeleteObject(_tickPen);
        fixed (char* face = "Segoe UI")
        {
            _font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        _tickPen = CreatePen(PS_SOLID, Math.Max(1, Scale(2)), 0xFFFFFF);
    }

    /// <summary>
    /// Places the toolbar along the top of the client area, or nowhere if it's hidden.
    /// </summary>
    /// <param name="visible">Whether it's shown</param>
    /// <param name="width">The client area's width</param>
    /// <returns>Its height, for what goes below it</returns>
    public int Arrange(bool visible, int width)
    {
        if (!visible)
        {
            Bounds = default;
            _buttons = [];
            return 0;
        }

        int height = Scale(34);
        var widths = new int[Buttons.Length];
        nint dc = CreateCompatibleDC(0);
        nint old = SelectObject(dc, _font);
        for (int i = 0; i < Buttons.Length; i++)
        {
            widths[i] = TextWidth(dc, Buttons[i].Label) + Scale(Buttons[i].Toggle ? 36 : 20);
        }

        SelectObject(dc, old);
        DeleteDC(dc);

        _buttons = ToolbarLayout.Arrange(widths, height, Scale(4), Scale(2));
        Bounds = new RECT { left = 0, top = 0, right = width, bottom = height };
        return height;
    }

    /// <summary>
    /// Finds the button at a point in the window's client area.
    /// </summary>
    /// <param name="x">The point's x</param>
    /// <param name="y">The point's y</param>
    /// <returns>The button's index, or -1</returns>
    public int HitTest(int x, int y)
    {
        for (int i = 0; i < _buttons.Length; i++)
        {
            if (_buttons[i].Contains(x - Bounds.left, y - Bounds.top)) return i;
        }

        return -1;
    }

    public static ToolCommand CommandAt(int index) => Buttons[index].Command;

    /// <summary>
    /// Draws the toolbar into a device context the size of the toolbar.
    /// </summary>
    /// <param name="dc">Where to draw, with its origin at the toolbar's top left</param>
    /// <param name="state">How each button looks right now</param>
    public void Draw(nint dc, Func<ToolCommand, ToolState> state)
    {
        int width = Bounds.right - Bounds.left;
        int height = Bounds.bottom - Bounds.top;
        Fill(dc, 0, 0, width, height, Back);
        Fill(dc, 0, height - 1, width, height, Divider);

        nint oldFont = SelectObject(dc, _font);
        SetBkMode(dc, TRANSPARENT);
        for (int i = 0; i < _buttons.Length; i++)
        {
            var (command, label, toggle) = Buttons[i];
            DrawButton(dc, _buttons[i], label, toggle, state(command), i == Hovered);
        }

        SelectObject(dc, oldFont);
    }

    private void DrawButton(nint dc, TabBounds b, string label, bool toggle, ToolState state, bool hovered)
    {
        if (hovered && state.Enabled) Fill(dc, b.Left, b.Top, b.Right, b.Bottom, HoverBack);

        int left = b.Left + Scale(10);
        if (toggle)
        {
            int size = Scale(13);
            int top = (b.Top + b.Bottom - size) / 2;
            DrawTickBox(dc, left, top, size, state);
            left += size + Scale(6);
        }

        SetTextColor(dc, state.Enabled ? Text : DisabledText);
        var rect = new RECT { left = left, top = b.Top, right = b.Right, bottom = b.Bottom };
        fixed (char* text = label)
        {
            DrawTextW(dc, text, label.Length, &rect, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        }
    }

    /// <summary>
    /// Draws a tick box: an outline when clear, and filled with a white tick when ticked.
    /// </summary>
    private void DrawTickBox(nint dc, int left, int top, int size, ToolState state)
    {
        if (!state.Checked)
        {
            uint border = state.Enabled ? BoxBorder : DisabledText;
            Fill(dc, left, top, left + size, top + 1, border);
            Fill(dc, left, top + size - 1, left + size, top + size, border);
            Fill(dc, left, top, left + 1, top + size, border);
            Fill(dc, left + size - 1, top, left + size, top + size, border);
            return;
        }

        Fill(dc, left, top, left + size, top + size, state.Enabled ? Accent : DisabledText);

        POINT* tick = stackalloc POINT[3];
        tick[0] = new POINT { x = left + size * 3 / 13, y = top + size * 7 / 13 };
        tick[1] = new POINT { x = left + size * 5 / 13, y = top + size * 9 / 13 };
        tick[2] = new POINT { x = left + size * 10 / 13, y = top + size * 4 / 13 };
        nint oldPen = SelectObject(dc, _tickPen);
        Polyline(dc, tick, 3);
        SelectObject(dc, oldPen);
    }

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
