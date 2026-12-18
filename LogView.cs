using static Lostek.Native;

namespace Lostek;

/// <summary>
/// One tab: a log file and where it's scrolled to. Its position is a byte offset (the start of the
/// top line), not a line number, so it never has to count the lines in the file. The scroll bar
/// maps straight onto byte offsets for the same reason.
/// </summary>
/// <remarks>
/// With wrapping on, one line can take several rows, so the position also says how many of the
/// top line's rows are scrolled off the top. Rows are only ever worked out for the lines near
/// what's on screen, never for the whole file.
/// <para>
/// Every tab shares the one view window, so only the active tab touches it: the others keep their
/// place and note that their file has changed, ready for when they're shown.
/// </para>
/// </remarks>
internal sealed unsafe class LogView : IDisposable
{
    private const int ScrollRange = 1 << 20;
    private const int Margin = 4;
    private const int WheelDeltaPerLine = 40;
    private const int WheelDelta = 120;

    // How far one step sideways goes (an arrow key, or the scroll bar's arrow), and one notch of
    // a sideways wheel, in average characters.
    private const int ColumnsPerStep = 4;
    private const int ColumnsPerNotch = 3;
    private const uint DefaultFore = 0x000000;
    private const uint DefaultBack = 0xFFFFFF;
    private const uint SelectedFore = 0xFFFFFF;
    private const uint SelectedBack = 0xD77800;
    private const uint MatchFore = 0x000000;
    private const uint MatchBack = 0x50C8FF;

    // The outline round the line that was last clicked: the selection's blue, or white on a
    // line that's too dark for it to show.
    private const uint MarkColour = SelectedBack;
    private const uint MarkColourOnDark = 0xFFFFFF;

    private readonly Workspace _workspace;
    private readonly nint _hwnd;
    private readonly LogFile _file;
    private readonly Action<LogView> _changed;

    private int _wheel;
    private int _sideWheel;
    private bool _thumbTracking;
    private long _top;
    private int _topRow;
    private bool _follow = true;
    private long _visibleBytes;

    // Where the top line was when _visibleBytes was measured: after a jump that hasn't been drawn
    // yet, it describes somewhere else.
    private long _measuredTop = -1;
    private uint _scrollPage;

    // How far the text's scrolled sideways, in pixels, with wrapping off; and the widest line
    // drawn since the font or tab width last changed, which sets how far it can go. The whole
    // file's never measured, so the scroll bar's range grows as wider lines come on screen.
    private int _left;
    private int _widest;
    private int _scrollWidth;

    // The selection runs from the anchor, where it started, to the caret, where it's been dragged
    // to. No anchor means nothing's selected.
    private TextPos? _anchor;
    private TextPos _caret;

    // Whether the last click was below the last line, so no line was clicked to be outlined.
    private bool _clickedBelow;

    // Where the last line drawn ends, below which a click isn't on a line.
    private int _textBottom;

    /// <summary>
    /// Opens a tab on a file, at its end and following it.
    /// </summary>
    /// <param name="workspace">What the tabs share</param>
    /// <param name="hwnd">The view window every tab draws into</param>
    /// <param name="file">The file, already open</param>
    /// <param name="changed">Called whenever something the window shows about this tab changes</param>
    public LogView(Workspace workspace, nint hwnd, LogFile file, Action<LogView> changed)
    {
        _workspace = workspace;
        _hwnd = hwnd;
        _file = file;
        _changed = changed;
        Position = TailPosition();
    }

    public string Path => _file.Path;

    public string Name => System.IO.Path.GetFileName(_file.Path);

    /// <summary>
    /// Gets or sets whether this is the tab on show. Only the active tab draws, or sets the scroll bar.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets whether the file has changed since this tab was last on show.
    /// </summary>
    public bool HasUnseenChanges { get; private set; }

    /// <summary>
    /// Gets or sets the named group the tab's in, which the strip shows it under; null for none.
    /// </summary>
    public string? Group { get; set; }

    /// <summary>
    /// Gets whether the file's path no longer finds a file, as when it's been deleted or is mid-rotation.
    /// </summary>
    public bool IsMissing => _file.IsMissing;

    /// <summary>
    /// Gets whether the view is following the end of the file.
    /// </summary>
    public bool Following => _follow;

    /// <summary>
    /// Gets the encoding chosen by hand for this tab; null when it's worked out from the file.
    /// </summary>
    public TextEncoding? ChosenEncoding => _file.ChosenEncoding;

    /// <summary>
    /// Gets whether the file's lines end in a carriage return alone, once that's settled, so a
    /// search or filter on it splits lines the same way; null while it's still to be worked out.
    /// </summary>
    public bool? CarriageReturnLines => _file.SettledCarriageReturnLines;

    /// <summary>
    /// Reads the file in a given encoding, or goes back to working it out, staying on the same
    /// part of the file. The selection goes, because its offsets may not mean the same text.
    /// </summary>
    /// <param name="encoding">The encoding; null to work it out from the file</param>
    public void ChooseEncoding(TextEncoding? encoding)
    {
        try
        {
            _file.ChooseEncoding(encoding);
        }
        catch (IOException)
        {
            // Can't be read just now: the next poll looks again, in the encoding now chosen.
        }

        _anchor = null;

        // Lines read in the wrong encoding can be far wider than they really are.
        _widest = 0;
        _measuredTop = -1;
        Stay(() => Position = _follow ? TailPosition() : (_file.LineStartAt(_top), 0));
        Changed();
    }

    private bool Wrap => _workspace.State.Wrap;

    private int VisibleRows => _workspace.VisibleRows;

    /// <summary>
    /// Gets how far the text's scrolled sideways: always 0 with wrapping on.
    /// </summary>
    private int Left => Wrap ? 0 : _left;

    /// <summary>
    /// Gets where a row's text starts, which is left of the window when it's scrolled sideways.
    /// </summary>
    private int TextLeft => Margin - Left;

    /// <summary>
    /// Gets the width of the widest line drawn so far, margins and all.
    /// </summary>
    private int ContentWidth => _widest + 2 * Margin;

    private int MaxLeft => Math.Max(0, ContentWidth - _workspace.Width);

    private int SideStep => ColumnsPerStep * _workspace.AverageCharWidth;

    /// <summary>
    /// Gets or sets where the view is: the top line's start, and how many of its rows are above the
    /// window. The row is always 0 with wrapping off.
    /// </summary>
    private (long Line, int Row) Position
    {
        get => (_top, _topRow);
        set => (_top, _topRow) = value;
    }

    /// <summary>
    /// Brings the tab on show: catches up with the view's size, which may have changed while it was
    /// hidden, and clears its changed marker.
    /// </summary>
    public void Activate()
    {
        IsActive = true;
        HasUnseenChanges = false;
        KeepPosition();
        Changed();
    }

    /// <summary>
    /// Called on the poll timer: picks up growth, truncation and rotation.
    /// </summary>
    /// <returns>True if the tab needs drawing again: the file changed, or it went missing or came back</returns>
    public bool Poll()
    {
        bool wasMissing = _file.IsMissing;
        try
        {
            long before = _file.Length;
            bool rotated = _file.ReopenIfReplaced();
            long after = _file.Refresh();
            if (!rotated && after == before) return _file.IsMissing != wasMissing;

            if (_follow) Position = TailPosition();
            else if (rotated || after < before) Position = (0, 0);

            // Byte offsets into a different file, or a shorter one, no longer mean the same text.
            if (rotated || after < before) _anchor = null;
        }
        catch (IOException)
        {
            return _file.IsMissing != wasMissing;
        }

        if (!IsActive) HasUnseenChanges = true;
        Changed();
        return true;
    }

    /// <summary>
    /// Puts the view back where it should be after the rows have changed shape (a resize, a new
    /// font, wrapping turned on or off): on the tail if following, and otherwise on the same line,
    /// no further into it than it now has rows.
    /// </summary>
    public void Relayout()
    {
        KeepPosition();
        Changed();
    }

    /// <summary>
    /// As <see cref="Relayout"/>, after a change that makes lines a different width (a new font
    /// or tab width): the widest line is measured again as lines are drawn.
    /// </summary>
    public void Remeasure()
    {
        _widest = 0;
        Relayout();
    }

    /// <summary>
    /// Handles a key press.
    /// </summary>
    /// <param name="key">The virtual key code</param>
    /// <returns>True if the key was one of ours</returns>
    public bool OnKey(int key)
    {
        switch (key)
        {
            case VK_UP: ScrollBy(-1); return true;
            case VK_DOWN: ScrollBy(1); return true;
            case VK_PRIOR: ScrollBy(-Math.Max(1, VisibleRows - 1)); return true;
            case VK_NEXT: ScrollBy(Math.Max(1, VisibleRows - 1)); return true;
            case VK_HOME: GoTop(); return true;
            case VK_END: GoTail(); return true;
            case VK_LEFT: ScrollSideways(-SideStep); return true;
            case VK_RIGHT: ScrollSideways(SideStep); return true;
            default: return false;
        }
    }

    public void OnWheel(int delta)
    {
        // Accumulate so a precision touchpad's small deltas still add up to whole lines.
        _wheel += delta;
        int lines = _wheel / WheelDeltaPerLine;
        _wheel -= lines * WheelDeltaPerLine;
        if (lines != 0) ScrollBy(-lines);
    }

    /// <summary>
    /// Scrolls sideways for a tilted wheel or a sideways swipe, or Shift and the wheel.
    /// </summary>
    /// <param name="delta">The wheel's movement, positive for right</param>
    public void OnSideWheel(int delta)
    {
        if (Wrap) return;

        // Kept in pixels times a notch, so a touchpad's small deltas scroll smoothly.
        _sideWheel += delta * ColumnsPerNotch * _workspace.AverageCharWidth;
        int pixels = _sideWheel / WheelDelta;
        _sideWheel -= pixels * WheelDelta;
        ScrollSideways(pixels);
    }

    public void OnSideScrollBar(int code)
    {
        int page = Math.Max(SideStep, _workspace.Width - 2 * Margin - SideStep);
        switch (code)
        {
            case SB_LINELEFT: ScrollSideways(-SideStep); break;
            case SB_LINERIGHT: ScrollSideways(SideStep); break;
            case SB_PAGELEFT: ScrollSideways(-page); break;
            case SB_PAGERIGHT: ScrollSideways(page); break;
            case SB_LEFT: ScrollAcross(0); break;
            case SB_RIGHT: ScrollAcross(MaxLeft); break;
            case SB_THUMBTRACK:
            case SB_THUMBPOSITION:
                var si = new SCROLLINFO { cbSize = (uint)sizeof(SCROLLINFO), fMask = SIF_TRACKPOS };
                GetScrollInfo(_hwnd, SB_HORZ, &si);
                ScrollAcross(si.nTrackPos);
                break;
        }
    }

    public void OnScrollBar(int code)
    {
        switch (code)
        {
            case SB_LINEUP: ScrollBy(-1); break;
            case SB_LINEDOWN: ScrollBy(1); break;
            case SB_PAGEUP: ScrollBy(-Math.Max(1, VisibleRows - 1)); break;
            case SB_PAGEDOWN: ScrollBy(Math.Max(1, VisibleRows - 1)); break;
            case SB_TOP: GoTop(); break;
            case SB_BOTTOM: GoTail(); break;
            case SB_THUMBTRACK:
            case SB_THUMBPOSITION:
                _thumbTracking = code == SB_THUMBTRACK;
                var si = new SCROLLINFO { cbSize = (uint)sizeof(SCROLLINFO), fMask = SIF_TRACKPOS };
                GetScrollInfo(_hwnd, SB_VERT, &si);
                JumpTo(si.nTrackPos);
                break;
            case SB_ENDSCROLL:
                _thumbTracking = false;
                Changed();
                break;
        }
    }

    public void GoTop()
    {
        _follow = false;
        Position = (0, 0);
        Changed();
    }

    /// <summary>
    /// Starts following the tail, or stops where it is if it's already following.
    /// </summary>
    public void ToggleFollow()
    {
        if (!_follow)
        {
            GoTail();
            return;
        }

        _follow = false;
        Changed();
    }

    /// <summary>
    /// Draws the visible lines into a device context that already has the font selected.
    /// </summary>
    /// <param name="dc">Where to draw</param>
    /// <returns>How far down the drawing reached, so the caller can fill the rest</returns>
    public int Draw(nint dc)
    {
        long offset = _top;
        int read = ReadView(offset);
        int unit = _file.UnitSize;
        int left = TextLeft;
        int y = 0;
        int position = 0;
        int skipRows = _topRow;
        while (y < _workspace.Height)
        {
            if (position >= read)
            {
                // Lines that end exactly where the buffer does: read on from the next.
                if (read == 0 || offset + read >= _file.Length) break;
                (offset, read, position) = ReadOnFrom(offset + position);
                continue;
            }

            var data = _workspace.View.AsSpan(0, read);
            int newline = _file.IndexOfNewline(data[position..]);
            bool cutOff = newline < 0 && offset + read < _file.Length;
            if (cutOff && position > 0)
            {
                (offset, read, position) = ReadOnFrom(offset + position);
                continue;
            }

            int end = newline < 0 ? read : position + newline;
            y = DrawLine(dc, y, left, data[position..end], skipRows, offset + position, Wrap, _workspace.Matcher, showSelection: true, out int width);
            _widest = Math.Max(_widest, width);
            skipRows = 0;
            position = newline < 0 ? read : end + unit;
            if (cutOff)
            {
                long next = NextLine(offset);
                if (next < 0) break;
                (offset, read, position) = ReadOnFrom(next);
            }
        }

        _visibleBytes = offset + position - _top;
        _measuredTop = _top;
        _textBottom = y;
        return y;
    }

    /// <summary>
    /// Called after a paint: the thumbs' sizes depend on how many bytes fit on screen and how wide
    /// the lines are, which are only known once they've been drawn.
    /// </summary>
    public void AfterPaint()
    {
        // Scrolled further right than the lines now go, as after the window's been made wider.
        if (!Wrap && _left > MaxLeft)
        {
            _left = MaxLeft;
            Redraw();
        }

        if (PageSize() != _scrollPage || (!Wrap && ContentWidth != _scrollWidth)) UpdateScrollBar();
    }

    /// <summary>
    /// Describes the tab for the title bar.
    /// </summary>
    /// <returns>The title, without the app's name</returns>
    public string Title() =>
        $"{Name} ({Size(_file.Length)}{EncodingLabel()}){(_follow ? Strings.TitleFollowing : "")}{(IsMissing ? Strings.TitleMissing : "")} - {System.IO.Path.GetDirectoryName(_file.Path)}";

    /// <summary>
    /// Sets the scroll bar for this tab, when it's the one on show.
    /// </summary>
    public void UpdateScrollBar()
    {
        if (!IsActive) return;

        long length = _file.Length;
        _scrollPage = PageSize();

        var si = new SCROLLINFO
        {
            cbSize = (uint)sizeof(SCROLLINFO),
            fMask = SIF_RANGE | SIF_PAGE | SIF_DISABLENOSCROLL,
            nMin = 0,
            nMax = length == 0 ? 0 : ScrollRange,
            nPage = _scrollPage,
        };

        // Moving the thumb under the mouse while it's being dragged makes it fight the drag.
        if (!_thumbTracking)
        {
            si.fMask |= SIF_POS;
            si.nPos = length == 0 ? 0 : (int)((double)_top / length * ScrollRange);
        }

        SetScrollInfo(_hwnd, SB_VERT, &si, 1);

        // With wrapping on, the window hides this scroll bar.
        if (Wrap) return;

        _scrollWidth = ContentWidth;
        var side = new SCROLLINFO
        {
            cbSize = (uint)sizeof(SCROLLINFO),
            fMask = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_DISABLENOSCROLL,
            nMin = 0,
            nMax = _scrollWidth - 1,
            nPage = (uint)Math.Max(0, _workspace.Width),
            nPos = _left,
        };
        SetScrollInfo(_hwnd, SB_HORZ, &side, 1);
    }

    public void Dispose() => _file.Dispose();

    /// <summary>
    /// Gets whether any text is selected.
    /// </summary>
    public bool HasSelection => _anchor is { } anchor && anchor != _caret;

    /// <summary>
    /// Gets whether a line's marked as the one clicked, as it is after a click that didn't select
    /// anything.
    /// </summary>
    public bool HasLineMark => _anchor is { } anchor && anchor == _caret && !_clickedBelow;

    /// <summary>
    /// Starts a selection at a point in the view, or with <paramref name="extend"/>, moves the end
    /// of the current one there, as Shift+click does.
    /// </summary>
    /// <param name="x">The point's x, in the view</param>
    /// <param name="y">The point's y, in the view</param>
    /// <param name="extend">Keep the selection's start, and just move its end</param>
    public void StartSelection(int x, int y, bool extend)
    {
        var position = PositionAt(x, y);
        if (!extend || _anchor is null)
        {
            _anchor = position;
            _clickedBelow = y >= _textBottom;
        }

        _caret = position;
        Redraw();
    }

    /// <summary>
    /// Moves the end of the selection to a point in the view, as the mouse drags.
    /// </summary>
    /// <param name="x">The point's x, in the view</param>
    /// <param name="y">The point's y, in the view, kept within the view</param>
    public void ExtendSelection(int x, int y)
    {
        if (_anchor is null) return;

        var position = PositionAt(x, y);
        if (position == _caret) return;
        _caret = position;
        Redraw();
    }

    /// <summary>
    /// Selects the word at a point in the view, as double-click does.
    /// </summary>
    /// <param name="x">The point's x, in the view</param>
    /// <param name="y">The point's y, in the view</param>
    public void SelectWordAt(int x, int y)
    {
        var position = PositionAt(x, y);
        var line = LineText(position.Line);
        var (start, end) = Selection.WordAround(line, position.Index);
        Select(new TextPos(position.Line, start), new TextPos(position.Line, end));
    }

    /// <summary>
    /// Selects from one position to another.
    /// </summary>
    /// <param name="anchor">Where the selection starts</param>
    /// <param name="caret">Where it ends, which can be before its start</param>
    public void Select(TextPos anchor, TextPos caret)
    {
        _anchor = anchor;
        _caret = caret;
        _clickedBelow = false;
        Redraw();
    }

    public void SelectAll()
    {
        long last;
        try
        {
            last = _file.TailStart(1);
        }
        catch (IOException)
        {
            return;
        }

        _anchor = new TextPos(0, 0);
        _caret = new TextPos(last, int.MaxValue);
        Redraw();
    }

    public void ClearSelection()
    {
        if (_anchor is null) return;
        _anchor = null;
        Redraw();
    }

    /// <summary>
    /// Gets the selection, start first, or null if nothing's selected.
    /// </summary>
    public (TextPos Start, TextPos End)? SelectionRange =>
        _anchor is { } anchor && anchor != _caret ? (anchor < _caret ? (anchor, _caret) : (_caret, anchor)) : null;

    /// <summary>
    /// Gets the start of the top line on show, where a search starts when nothing's selected.
    /// </summary>
    public TextPos TopPosition => new(_top, 0);

    /// <summary>
    /// Scrolls a position into view if it isn't already, a third of the way down so there's
    /// something to see before it, and stops following so it stays there. With wrapping off, it
    /// scrolls sideways too, if need be, to show the text up to <paramref name="end"/>.
    /// </summary>
    /// <param name="position">The position</param>
    /// <param name="end">Where the text to show ends, as for a match; null to leave the sideways scroll alone</param>
    public void Reveal(TextPos position, TextPos? end = null)
    {
        _follow = false;

        // On show already, and not on the bottom row, which may be cut off.
        bool onShow = _measuredTop == _top && position.Line >= _top && position.Line < _top + _visibleBytes
            && NextLine(position.Line) is long next && (next < 0 || next < _top + _visibleBytes);
        if (!onShow) Stay(() => Position = (_file.LinesBack(position.Line, Math.Max(1, VisibleRows / 3)), 0));
        if (!Wrap && end is { } last) RevealAcross(position, last);

        Changed();
    }

    /// <summary>
    /// Scrolls sideways to show part of a line if it isn't already, as <see cref="SideScroll.Reveal"/> says.
    /// </summary>
    /// <param name="start">Where the part starts</param>
    /// <param name="end">Where it ends; on a later line, the part runs to the end of this one</param>
    private void RevealAcross(TextPos start, TextPos end)
    {
        var line = LineText(start.Line);
        int count = ExpandTabs(line);
        var columnOf = _workspace.ColumnOf;
        int from = columnOf[Math.Min(start.Index, line.Length)];
        int to = end.Line == start.Line ? columnOf[Math.Clamp(end.Index, 0, line.Length)] : count;

        // Measured in the font the line's drawn in, as a bold one's wider in a proportional font.
        nint dc = _workspace.MeasureDc;
        var style = LookOf(line).Style;
        nint oldFont = style != TextStyle.None ? SelectObject(dc, _workspace.FontFor(style)) : 0;
        int fromX, toX;
        fixed (char* chars = _workspace.Expanded)
        {
            fromX = TextWidth(dc, chars, from);
            toX = TextWidth(dc, chars, to);
            _widest = Math.Max(_widest, TextWidth(dc, chars, count));
        }

        if (oldFont != 0) SelectObject(dc, oldFont);

        _left = SideScroll.Reveal(fromX, toX, _left, _workspace.Width - 2 * Margin, MaxLeft);
    }

    /// <summary>
    /// Selects a whole line and scrolls it into view, as picking it in the filter pane does. It
    /// doesn't scroll sideways, so stepping through the pane keeps the same part of each line on show.
    /// </summary>
    /// <param name="lineStart">The line's start</param>
    public void GoToLine(long lineStart)
    {
        Select(new TextPos(lineStart, 0), new TextPos(lineStart, int.MaxValue));
        Reveal(new TextPos(lineStart, 0));
    }

    /// <summary>
    /// Draws one line as a single row, cut off at the edge, for the filter pane. It doesn't show
    /// the selection, which can change without the pane being drawn again.
    /// </summary>
    /// <param name="dc">Where to draw, with the font selected</param>
    /// <param name="y">Where the row goes</param>
    /// <param name="lineStart">The line's start</param>
    /// <param name="bytes">The line's bytes, as <see cref="LineBytes"/> reads them</param>
    /// <param name="matcher">What to mark matches of, if anything</param>
    public void DrawRow(nint dc, int y, long lineStart, ReadOnlySpan<byte> bytes, Matcher? matcher) =>
        DrawLine(dc, y, Margin, bytes, 0, lineStart, wrap: false, matcher, showSelection: false, out _);

    /// <summary>
    /// Reads one line's bytes, cut short past the longest the view shows, so the filter pane can
    /// work out its capture groups and draw it from the one read.
    /// </summary>
    /// <param name="lineStart">The line's start</param>
    /// <returns>A copy of the bytes, without the line ending; empty if they can't be read</returns>
    public byte[] LineBytes(long lineStart) => ReadLine(lineStart).ToArray();

    /// <summary>
    /// Decodes a line's bytes, as <see cref="LineBytes"/> reads them.
    /// </summary>
    /// <param name="bytes">The bytes</param>
    /// <returns>The text</returns>
    public string TextOf(ReadOnlySpan<byte> bytes) => new string(Decode(bytes));

    /// <summary>
    /// Scrolls while a selection's being dragged past the edge of the view.
    /// </summary>
    /// <param name="rows">How many rows, negative for up</param>
    /// <param name="pixels">How far sideways, negative for left</param>
    public void DragScroll(int rows, int pixels)
    {
        ScrollBy(rows);
        ScrollSideways(pixels);
    }

    /// <summary>
    /// Gets the selected text as it is in the file: real tabs rather than the spaces they're
    /// drawn as, and Windows line endings between lines.
    /// </summary>
    /// <param name="maxChars">The most to gather before giving up</param>
    /// <returns>The text; null if nothing's selected or there's more than <paramref name="maxChars"/></returns>
    public string? SelectedText(int maxChars)
    {
        if (_anchor is not { } anchor || anchor == _caret) return null;
        var (start, end) = anchor < _caret ? (anchor, _caret) : (_caret, anchor);

        // Even the most compact text takes a byte a character, so this much file is too much text.
        if (end.Line - start.Line > (long)maxChars * 2) return null;

        var text = new System.Text.StringBuilder();
        int unit = _file.UnitSize;
        long offset = start.Line;
        while (true)
        {
            int read;
            try
            {
                read = _file.Read(offset, _workspace.View);
            }
            catch (IOException)
            {
                return text.ToString();
            }

            if (read == 0) return text.ToString();

            var data = _workspace.View.AsSpan(0, read);
            int position = 0;
            while (position < read)
            {
                int newline = _file.IndexOfNewline(data[position..]);
                bool cutOff = newline < 0 && offset + read < _file.Length;

                // A line that runs past the buffer is read again from its start, unless it's
                // longer than the buffer, when it's taken as far as it goes.
                if (cutOff && position > 0) break;

                int lineEnd = newline < 0 ? read : position + newline;
                long lineStart = offset + position;
                var line = Decode(data[position..lineEnd]);
                int from = lineStart == start.Line ? Math.Min(start.Index, line.Length) : 0;
                int to = lineStart == end.Line ? Math.Min(end.Index, line.Length) : line.Length;
                text.Append(line[from..Math.Max(from, to)]);

                if (lineStart >= end.Line) return text.ToString();
                if (text.Length > maxChars) return null;
                text.Append("\r\n");

                if (cutOff)
                {
                    long next = NextLine(lineStart);
                    if (next < 0) return text.ToString();
                    position = read;
                    offset = next - read;
                    break;
                }

                position = newline < 0 ? read : lineEnd + unit;
            }

            offset += position;
        }
    }

    /// <summary>
    /// Gets whole lines' text as it is in the file, with Windows line endings between them, as
    /// copying rows from the filter pane does. A line's cut short past the longest the view shows.
    /// </summary>
    /// <param name="lineStarts">Where each line starts</param>
    /// <param name="maxChars">The most to gather before giving up</param>
    /// <returns>The text; null if there's more than <paramref name="maxChars"/></returns>
    public string? LinesText(IEnumerable<long> lineStarts, int maxChars)
    {
        var text = new System.Text.StringBuilder();
        bool first = true;
        foreach (long lineStart in lineStarts)
        {
            if (!first) text.Append("\r\n");
            first = false;
            text.Append(LineText(lineStart));
            if (text.Length > maxChars) return null;
        }

        return text.ToString();
    }

    /// <summary>
    /// Finds the text position at a point in the view, walking the rows on screen the way
    /// <see cref="Draw"/> lays them out, so it matches what's drawn through wrapping and tabs.
    /// Below the last line is the end of the last line.
    /// </summary>
    /// <param name="x">The point's x, in the view</param>
    /// <param name="y">The point's y, in the view</param>
    /// <returns>The position</returns>
    private TextPos PositionAt(int x, int y)
    {
        long offset = _top;
        int read = ReadView(offset);
        y = Math.Max(0, y);
        int unit = _file.UnitSize;
        int lineHeight = _workspace.LineHeight;
        int rowTop = 0;
        int position = 0;
        int skipRows = _topRow;
        var last = new TextPos(_top, 0);
        while (rowTop < _workspace.Height)
        {
            if (position >= read)
            {
                if (read == 0 || offset + read >= _file.Length) break;
                (offset, read, position) = ReadOnFrom(offset + position);
                continue;
            }

            var data = _workspace.View.AsSpan(0, read);
            int newline = _file.IndexOfNewline(data[position..]);
            bool cutOff = newline < 0 && offset + read < _file.Length;
            if (cutOff && position > 0)
            {
                (offset, read, position) = ReadOnFrom(offset + position);
                continue;
            }

            int end = newline < 0 ? read : position + newline;
            long lineStart = offset + position;

            var line = Decode(data[position..end]);
            int count = ExpandTabs(line);
            var text = _workspace.Expanded.AsSpan(0, count);
            int start = 0, row = 0;
            do
            {
                int rowEnd = Wrap ? Wrapping.RowEnd(text, start, Fit(text, start)) : count;
                if (row++ >= skipRows)
                {
                    if (y < rowTop + lineHeight)
                    {
                        int column = ColumnAt(text, start, rowEnd, x - TextLeft);
                        return new TextPos(lineStart, Selection.IndexAtColumn(_workspace.ColumnOf, line.Length, column));
                    }

                    rowTop += lineHeight;
                }

                start = rowEnd;
            }
            while (start < count);

            last = new TextPos(lineStart, line.Length);
            skipRows = 0;
            position = newline < 0 ? read : end + unit;
            if (cutOff)
            {
                long next = NextLine(lineStart);
                if (next < 0) break;
                (offset, read, position) = ReadOnFrom(next);
            }
        }

        return last;
    }

    /// <summary>
    /// Reads the view buffer from a line start, for walking down the lines on show past the end
    /// of what was read. A line that runs past the end of the buffer is read again from its own
    /// start, so long lines further down still show; one longer than the whole buffer goes as far
    /// as it goes, and the walk carries on from the line after it.
    /// </summary>
    /// <param name="lineStart">The line's start</param>
    /// <returns>Where the buffer now starts in the file, how much is in it, and where in it to carry on</returns>
    private (long Offset, int Read, int Position) ReadOnFrom(long lineStart) => (lineStart, ReadView(lineStart), 0);

    /// <summary>
    /// Finds where the next line starts.
    /// </summary>
    /// <param name="lineStart">A line's start</param>
    /// <returns>The next line's start; -1 if there isn't one, or the file can't be read just now</returns>
    private long NextLine(long lineStart)
    {
        try
        {
            return _file.LinesForward(lineStart, 1);
        }
        catch (IOException)
        {
            return -1;
        }
    }

    /// <summary>
    /// Moves the view, or leaves it where it was if the file can't be read just now, as when a
    /// network share's gone; the next poll catches up once it's back.
    /// </summary>
    /// <param name="move">What moves it</param>
    private void Stay(Action move)
    {
        var (position, follow) = (Position, _follow);
        try
        {
            move();
        }
        catch (IOException)
        {
            (Position, _follow) = (position, follow);
        }
    }

    /// <summary>
    /// Reads as much of the file as the view buffer holds.
    /// </summary>
    /// <param name="offset">Where to start</param>
    /// <returns>How many bytes were read; 0 if they couldn't be</returns>
    private int ReadView(long offset)
    {
        try
        {
            return _file.Read(offset, _workspace.View);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>
    /// Finds the column nearest a distance into a row: a click on a character's right half lands
    /// after it, as in any text box.
    /// </summary>
    private int ColumnAt(ReadOnlySpan<char> text, int rowStart, int rowEnd, int x)
    {
        int count = rowEnd - rowStart;
        if (x <= 0 || count == 0) return rowStart;

        int* widths = stackalloc int[count];
        int fit;
        SIZE size;
        fixed (char* chars = text)
        {
            GetTextExtentExPointW(_workspace.MeasureDc, chars + rowStart, count, int.MaxValue, &fit, widths, &size);
        }

        int before = 0;
        for (int i = 0; i < count; i++)
        {
            if (x < (before + widths[i]) / 2) return rowStart + i;
            before = widths[i];
        }

        return rowEnd;
    }

    /// <summary>
    /// Reads one line's text, decoded, cut short past the longest the view shows.
    /// </summary>
    /// <param name="lineStart">The line's start</param>
    /// <returns>The text, without its line ending; empty if it can't be read</returns>
    public string LineText(long lineStart) => new string(Decode(ReadLine(lineStart)));

    /// <summary>
    /// Reads one line's bytes into the shared view buffer, cut short past the longest the view shows.
    /// </summary>
    /// <param name="lineStart">The line's start</param>
    /// <returns>The bytes, without the line ending, until the buffer's next used; empty if they can't be read</returns>
    private ReadOnlySpan<byte> ReadLine(long lineStart)
    {
        int read;
        try
        {
            read = _file.Read(lineStart, _workspace.View.AsSpan(0, Workspace.MaxLineBytes + 4));
        }
        catch (IOException)
        {
            return [];
        }

        var bytes = _workspace.View.AsSpan(0, read);
        int newline = _file.IndexOfNewline(bytes);
        return newline >= 0 ? bytes[..newline] : bytes;
    }

    /// <summary>
    /// Asks for the view to be drawn again, if this tab's on show.
    /// </summary>
    public void Redraw()
    {
        if (IsActive) InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Draws one line, as one row or, wrapping, as many as it takes.
    /// </summary>
    /// <param name="dc">Where to draw</param>
    /// <param name="y">Where the line's first drawn row goes</param>
    /// <param name="left">Where the text starts across the row</param>
    /// <param name="bytes">The line's bytes, without its newline</param>
    /// <param name="skipRows">How many of its rows are scrolled off the top</param>
    /// <param name="lineStart">The line's byte offset, to tell whether it's selected</param>
    /// <param name="wrap">Whether to wrap it, or draw one row cut off at the edge</param>
    /// <param name="matcher">What to mark matches of, if anything</param>
    /// <param name="showSelection">Whether to show the selection, and the outline round a line that's been clicked</param>
    /// <param name="width">The line's width, not wrapping; 0 wrapping, when it isn't measured</param>
    /// <returns>Where the next line goes</returns>
    private int DrawLine(nint dc, int y, int left, ReadOnlySpan<byte> bytes, int skipRows, long lineStart, bool wrap, Matcher? matcher, bool showSelection, out int width)
    {
        int top = y;
        var line = Decode(bytes);
        int length = line.Length;
        var (fore, back, style) = LookOf(line);

        int count = ExpandTabs(line);
        SetTextColor(dc, fore);
        SetBkColor(dc, back);

        // Rows are measured in the plain font, so a bold font that's wider than it would run past
        // where wrapping expects; a fixed-width font's bold is the same width, as Consolas's is.
        nint oldFont = style != TextStyle.None ? SelectObject(dc, _workspace.FontFor(style)) : 0;

        var selected = showSelection ? SelectedColumns(lineStart, length) : null;
        var text = _workspace.Expanded.AsSpan(0, count);
        int offset = _workspace.Settings.Values.TextOffset;
        int lineHeight = _workspace.LineHeight;
        int start = 0;
        int row = 0;
        fixed (char* chars = _workspace.Expanded)
        {
            width = wrap ? 0 : TextWidth(dc, chars, count);
            do
            {
                int end = wrap ? Wrapping.RowEnd(text, start, Fit(text, start)) : count;
                if (row++ >= skipRows)
                {
                    var rect = new RECT { left = 0, top = y, right = _workspace.Width, bottom = y + lineHeight };
                    ExtTextOutW(dc, left, y + offset, ETO_OPAQUE | ETO_CLIPPED, &rect, chars + start, (uint)(end - start), null);
                    if (matcher is not null) DrawMatches(dc, y, left, chars, start, end, line, matcher);
                    if (selected is { } columns) DrawSelected(dc, y, left, chars, start, end, end >= count, columns);
                    SetTextColor(dc, fore);
                    SetBkColor(dc, back);

                    y += lineHeight;
                }

                start = end;
            }
            while (start < count && y < _workspace.Height);
        }

        if (oldFont != 0) SelectObject(dc, oldFont);
        if (showSelection && IsMarked(lineStart) && y > top) DrawMark(dc, top, y, skipRows == 0, start >= count, MarkColourOn(back));

        return y;
    }

    /// <summary>
    /// Gets whether a line's the one last clicked, with nothing selected.
    /// </summary>
    /// <param name="lineStart">The line's byte offset</param>
    private bool IsMarked(long lineStart) => HasLineMark && _caret.Line == lineStart;

    /// <summary>
    /// Outlines the line last clicked, so it's clear which it was. It's only a thin line round the
    /// edge of its rows, so the text can still be seen, and selected, as ever.
    /// </summary>
    /// <param name="dc">Where to draw</param>
    /// <param name="top">The top of the line's first row on show</param>
    /// <param name="bottom">The bottom of its last row on show</param>
    /// <param name="topEdge">Whether its first row's on show, rather than scrolled off the top</param>
    /// <param name="bottomEdge">Whether its last row's on show, rather than off the bottom</param>
    /// <param name="colour">The outline's colour</param>
    private void DrawMark(nint dc, int top, int bottom, bool topEdge, bool bottomEdge, uint colour)
    {
        int thickness = Math.Max(1, (int)_workspace.Dpi / 96);
        int right = _workspace.Width;
        SetBkColor(dc, colour);
        Fill(dc, 0, top, thickness, bottom);
        Fill(dc, right - thickness, top, right, bottom);
        if (topEdge) Fill(dc, 0, top, right, top + thickness);
        if (bottomEdge) Fill(dc, 0, bottom - thickness, right, bottom);
    }

    /// <summary>
    /// Works out what colour to outline a line in, so it shows against the line's background:
    /// blue on a light line, as most are, and white on a dark one, a blue one included.
    /// </summary>
    /// <param name="back">The line's background, as a COLORREF</param>
    /// <returns>The outline's colour</returns>
    public static uint MarkColourOn(uint back)
    {
        int red = (int)(back & 0xFF), green = (int)((back >> 8) & 0xFF), blue = (int)((back >> 16) & 0xFF);
        int lightness = (299 * red + 587 * green + 114 * blue) / 1000;
        return lightness >= 160 ? MarkColour : MarkColourOnDark;
    }

    /// <summary>
    /// Fills a rectangle with the background colour that's set.
    /// </summary>
    private static void Fill(nint dc, int left, int top, int right, int bottom)
    {
        var rect = new RECT { left = left, top = top, right = right, bottom = bottom };
        ExtTextOutW(dc, 0, 0, ETO_OPAQUE, &rect, null, 0, null);
    }

    /// <summary>
    /// Works out how a line's drawn, from the first highlight rule that matches it.
    /// </summary>
    /// <param name="line">The line's decoded text</param>
    /// <returns>The text and background colours, and the font's style</returns>
    private (uint Fore, uint Back, TextStyle Style) LookOf(ReadOnlySpan<char> line)
    {
        foreach (var rule in _workspace.Rules.Rules)
        {
            if (rule.Matches(line)) return (rule.Fore ?? DefaultFore, rule.Back ?? DefaultBack, rule.Style);
        }

        return (DefaultFore, DefaultBack, TextStyle.None);
    }

    /// <summary>
    /// Draws the selected part of one row over the top of it, in the selection's colours. A
    /// selection that carries on to the next line shows a little past the row's end, so selecting
    /// a line's end (and so its newline) can be seen.
    /// </summary>
    private void DrawSelected(nint dc, int y, int left, char* chars, int rowStart, int rowEnd, bool lastRow, (int From, int To, bool PastEnd) columns)
    {
        bool marker = columns.PastEnd && lastRow;
        int extra = marker ? Math.Max(4, _workspace.AverageCharWidth / 2) : 0;
        DrawSpan(dc, y, left, chars, rowStart, rowEnd, columns.From, columns.To, extra, SelectedFore, SelectedBack);
    }

    /// <summary>
    /// Marks every match of the Find bar's search in one row of a line.
    /// </summary>
    /// <param name="line">The line's decoded text, matching the workspace's column map</param>
    private void DrawMatches(nint dc, int y, int left, char* chars, int rowStart, int rowEnd, ReadOnlySpan<char> line, Matcher matcher)
    {
        var columnOf = _workspace.ColumnOf;
        int from = 0;
        while (matcher.Next(line, from, out int start, out int length))
        {
            DrawSpan(dc, y, left, chars, rowStart, rowEnd, columnOf[start], columnOf[start + length], 0, MatchFore, MatchBack);
            from = start + length;
        }
    }

    /// <summary>
    /// Redraws part of one row in other colours: whichever columns of <paramref name="from"/> to
    /// <paramref name="to"/> fall within the row, plus <paramref name="extra"/> pixels after them.
    /// </summary>
    private void DrawSpan(nint dc, int y, int textLeft, char* chars, int rowStart, int rowEnd, int from, int to, int extra, uint fore, uint back)
    {
        from = Math.Clamp(from, rowStart, rowEnd);
        to = Math.Clamp(to, rowStart, rowEnd);
        if (from >= to && extra == 0) return;

        int left = textLeft + TextWidth(dc, chars + rowStart, from - rowStart);
        int right = textLeft + TextWidth(dc, chars + rowStart, to - rowStart) + extra;

        SetTextColor(dc, fore);
        SetBkColor(dc, back);
        var rect = new RECT { left = left, top = y, right = right, bottom = y + _workspace.LineHeight };
        ExtTextOutW(dc, left, y + _workspace.Settings.Values.TextOffset, ETO_OPAQUE | ETO_CLIPPED, &rect, chars + from, (uint)Math.Max(0, to - from), null);
    }

    /// <summary>
    /// Works out which drawn columns of a line are selected.
    /// </summary>
    /// <param name="lineStart">The line's byte offset</param>
    /// <param name="length">The line's length in characters</param>
    /// <returns>The columns, after <see cref="ExpandTabs"/> has run for this line; null if none are</returns>
    private (int From, int To, bool PastEnd)? SelectedColumns(long lineStart, int length)
    {
        if (_anchor is not { } anchor || anchor == _caret) return null;
        var (start, end) = anchor < _caret ? (anchor, _caret) : (_caret, anchor);
        return Selection.ColumnsOn(lineStart, length, start, end, _workspace.ColumnOf);
    }

    private static int TextWidth(nint dc, char* chars, int count)
    {
        if (count <= 0) return 0;
        SIZE size;
        GetTextExtentPoint32W(dc, chars, count, &size);
        return size.cx;
    }

    /// <summary>
    /// Works out how many characters from <paramref name="start"/> fit across the window, measured
    /// with the real font, so a proportional one wraps in the right place too.
    /// </summary>
    /// <param name="text">The line, tabs expanded</param>
    /// <param name="start">Where the row starts</param>
    /// <returns>How many characters fit</returns>
    private int Fit(ReadOnlySpan<char> text, int start)
    {
        int width = Math.Max(1, _workspace.Width - 2 * Margin);

        // No row holds more than this, even of the narrowest characters, so there's no need to
        // measure the rest of a long line every row.
        int most = Math.Min(text.Length - start, width / Math.Max(1, _workspace.AverageCharWidth / 3) + 1);

        int fit;
        SIZE size;
        fixed (char* chars = text)
        {
            GetTextExtentExPointW(_workspace.MeasureDc, chars + start, most, width, &fit, null, &size);
        }

        return fit;
    }

    /// <summary>
    /// Counts the rows the line starting at <paramref name="lineStart"/> takes. Always 1 with
    /// wrapping off. Uses the same buffers as painting, so it mustn't be called while painting.
    /// </summary>
    /// <param name="lineStart">The start of a line</param>
    /// <returns>How many rows it takes</returns>
    private int RowsAt(long lineStart)
    {
        if (!Wrap) return 1;

        int read;
        try
        {
            // Lines past this are cut short for display anyway, so there's no need to read more.
            read = _file.Read(lineStart, _workspace.View.AsSpan(0, Workspace.MaxLineBytes + 4));
        }
        catch (IOException)
        {
            return 1;
        }

        var bytes = _workspace.View.AsSpan(0, read);
        int newline = _file.IndexOfNewline(bytes);
        if (newline >= 0) bytes = bytes[..newline];

        var text = _workspace.Expanded.AsSpan(0, ExpandTabs(Decode(bytes)));
        int rows = 0;
        int start = 0;
        do
        {
            start = Wrapping.RowEnd(text, start, Fit(text, start));
            rows++;
        }
        while (start < text.Length);

        return rows;
    }

    /// <summary>
    /// Turns one line's bytes into text in the workspace's decode buffer, in the file's encoding.
    /// </summary>
    /// <param name="bytes">The line's bytes, without its newline</param>
    /// <returns>The line's text, without a byte-order mark or carriage return</returns>
    private ReadOnlySpan<char> Decode(ReadOnlySpan<byte> bytes) => LineDecoder.Decode(bytes, _file.Encoding, _workspace.Decoded);

    /// <summary>
    /// Copies a line into the workspace's expanded buffer ready to draw, with tabs turned into
    /// spaces and nulls into spaces (GDI would draw them as boxes).
    /// </summary>
    /// <param name="line">The decoded line</param>
    /// <returns>The number of characters to draw</returns>
    private int ExpandTabs(ReadOnlySpan<char> line)
    {
        var expanded = _workspace.Expanded;
        var columnOf = _workspace.ColumnOf;
        int tabWidth = _workspace.Settings.Values.TabWidth;
        int column = 0;
        int i = 0;
        for (; i < line.Length && column < Workspace.MaxLineChars; i++)
        {
            columnOf[i] = column;
            char c = line[i];
            if (c != '\t')
            {
                expanded[column++] = c == '\0' ? ' ' : c;
                continue;
            }

            int spaces = tabWidth - column % tabWidth;
            while (spaces-- > 0 && column < Workspace.MaxLineChars) expanded[column++] = ' ';
        }

        // Characters past the drawing limit, and the line's end, all sit at the last column.
        for (; i <= line.Length; i++) columnOf[i] = column;
        return column;
    }

    /// <summary>
    /// Scrolls sideways by some pixels, as far as the widest line drawn allows.
    /// </summary>
    /// <param name="pixels">How far, negative for left</param>
    private void ScrollSideways(int pixels) => ScrollAcross(_left + pixels);

    /// <summary>
    /// Scrolls sideways to a given place, as far as the widest line drawn allows. Does nothing
    /// with wrapping on, when there's nothing to the side.
    /// </summary>
    /// <param name="left">How far from the left, in pixels</param>
    private void ScrollAcross(int left)
    {
        if (Wrap) return;

        left = Math.Clamp(left, 0, MaxLeft);
        if (left == _left) return;
        _left = left;
        if (!IsActive) return;
        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    private void KeepPosition()
    {
        if (_follow) Stay(() => Position = TailPosition());
        else _topRow = Math.Min(_topRow, RowsAt(_top) - 1);
    }

    /// <summary>
    /// Scrolls by whole rows: lines with wrapping off, and rows within lines with it on.
    /// </summary>
    /// <param name="rows">How many rows, negative for up</param>
    private void ScrollBy(int rows) => Stay(() => ScrollRows(rows));

    /// <summary>
    /// Scrolls as <see cref="ScrollBy"/> does, letting an error reading the file out.
    /// </summary>
    /// <param name="rows">How many rows, negative for up</param>
    private void ScrollRows(int rows)
    {
        if (rows == 0) return;

        if (rows < 0)
        {
            _follow = false;
            if (Wrap) RowsBack(-rows);
            else _top = _file.LinesBack(_top, -rows);
        }
        else
        {
            var tail = TailPosition();
            if (Wrap)
            {
                RowsForward(rows, tail);
            }
            else
            {
                long next = _file.LinesForward(_top, rows);
                _top = next < 0 ? tail.Line : next;
            }

            if (!IsBefore(Position, tail)) Position = tail;

            // Scrolling down onto the last screenful picks the tail back up.
            _follow = Position == tail;
        }

        Changed();
    }

    private void RowsBack(int rows)
    {
        for (int i = 0; i < rows; i++)
        {
            if (_topRow > 0)
            {
                _topRow--;
                continue;
            }

            if (_top == 0) break;
            _top = _file.LinesBack(_top, 1);
            _topRow = RowsAt(_top) - 1;
        }
    }

    private void RowsForward(int rows, (long Line, int Row) tail)
    {
        for (int i = 0; i < rows && IsBefore(Position, tail); i++)
        {
            if (_topRow + 1 < RowsAt(_top))
            {
                _topRow++;
                continue;
            }

            long next = _file.LinesForward(_top, 1);
            if (next < 0) break;
            Position = (next, 0);
        }
    }

    private static bool IsBefore((long Line, int Row) a, (long Line, int Row) b) => a.Line < b.Line || (a.Line == b.Line && a.Row < b.Row);

    private void GoTail()
    {
        Stay(() =>
        {
            _follow = true;
            Position = TailPosition();
        });
        Changed();
    }

    private void JumpTo(int scrollPosition)
    {
        Stay(() =>
        {
            long offset = (long)((double)scrollPosition / ScrollRange * _file.Length);
            var tail = TailPosition();
            Position = (_file.LineStartAt(offset), 0);
            if (!IsBefore(Position, tail)) Position = tail;
            _follow = Position == tail;
        });
        Changed();
    }

    /// <summary>
    /// Works out where the view goes to show the end of the file, with the last row at the bottom
    /// of the window.
    /// </summary>
    /// <returns>The top line and row</returns>
    private (long Line, int Row) TailPosition()
    {
        int rows = VisibleRows;
        if (!Wrap) return (_file.TailStart(rows), 0);

        // Back a line at a time from the last one, until there are enough rows to fill the window.
        long line = _file.TailStart(1);
        while (true)
        {
            int lineRows = RowsAt(line);
            if (lineRows >= rows) return (line, lineRows - rows);

            rows -= lineRows;
            if (line == 0) return (0, 0);
            line = _file.LinesBack(line, 1);
        }
    }

    /// <summary>
    /// Tells the window something's changed: the scroll bar and a repaint if this tab's on show,
    /// and the title and tab strip either way.
    /// </summary>
    private void Changed()
    {
        if (IsActive)
        {
            UpdateScrollBar();
            InvalidateRect(_hwnd, null, 0);
        }

        _changed(this);
    }

    private uint PageSize()
    {
        long length = _file.Length;
        if (length == 0) return 0;
        return (uint)Math.Clamp(_visibleBytes * ScrollRange / length, 1, ScrollRange);
    }

    /// <summary>
    /// Says what encoding the file's read in, for the title: only when it's UTF-16, or chosen by hand.
    /// </summary>
    private string EncodingLabel()
    {
        if (_file.ChosenEncoding is { } chosen) return string.Format(Strings.EncodingChosen, TextEncodings.Label(chosen));
        return _file.Encoding == TextEncoding.Utf8 ? "" : $", {TextEncodings.Label(_file.Encoding)}";
    }

    /// <summary>
    /// Describes a file's size, for the title: to a tenth of a kilobyte, megabyte or gigabyte, or
    /// in bytes under a kilobyte.
    /// </summary>
    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => string.Format(Strings.SizeGigabytes, (bytes / (double)(1L << 30)).ToString("0.0")),
        >= 1L << 20 => string.Format(Strings.SizeMegabytes, (bytes / (double)(1L << 20)).ToString("0.0")),
        >= 1L << 10 => string.Format(Strings.SizeKilobytes, (bytes / (double)(1L << 10)).ToString("0.0")),
        _ => Language.Plural(bytes, Strings.SizeBytesOne, Strings.SizeBytesOther),
    };
}
