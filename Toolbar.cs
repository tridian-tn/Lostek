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
    private static readonly (ToolCommand Command, bool Toggle)[] Buttons =
    [
        (ToolCommand.Open, false),
        (ToolCommand.Follow, true),
        (ToolCommand.Wrap, true),
        (ToolCommand.Highlighting, false),
    ];

    /// <summary>
    /// Gets a button's text, looked up as it's needed so it's in the language Lostek's using.
    /// </summary>
    private static string Label(ToolCommand command) => command switch
    {
        ToolCommand.Open => Strings.ToolOpen,
        ToolCommand.Follow => Strings.ToolFollowTail,
        ToolCommand.Wrap => Strings.ToolWrap,
        _ => Strings.ToolHighlighting,
    };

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
            widths[i] = Chrome.TextWidth(dc, Label(Buttons[i].Command)) + Scale(Buttons[i].Toggle ? 36 : 20);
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
        Chrome.Fill(dc, 0, 0, width, height, Chrome.BarBack);
        Chrome.Fill(dc, 0, height - 1, width, height, Chrome.Divider);

        nint oldFont = SelectObject(dc, _font);
        SetBkMode(dc, TRANSPARENT);
        for (int i = 0; i < _buttons.Length; i++)
        {
            var (command, toggle) = Buttons[i];
            string label = Label(command);
            DrawButton(dc, _buttons[i], label, toggle, state(command), i == Hovered);
        }

        SelectObject(dc, oldFont);
    }

    private void DrawButton(nint dc, TabBounds b, string label, bool toggle, ToolState state, bool hovered)
    {
        if (hovered && state.Enabled) Chrome.Fill(dc, b.Left, b.Top, b.Right, b.Bottom, Chrome.HoverBack);

        int left = b.Left + Scale(10);
        if (toggle)
        {
            int size = Scale(13);
            int top = (b.Top + b.Bottom - size) / 2;
            Chrome.TickBox(dc, left, top, size, state.Checked, state.Enabled, _tickPen);
            left += size + Scale(6);
        }

        Chrome.Label(dc, label, left, b.Top, b.Right, b.Bottom, state.Enabled ? Chrome.Text : Chrome.DisabledText);
    }

    private int Scale(int pixels) => (int)(pixels * _dpi / 96);
}
