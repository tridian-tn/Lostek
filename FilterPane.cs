using System.Numerics;
using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What's under the mouse on the filter pane's header.
/// </summary>
internal enum PaneItem
{
    None,
    Searches,
    Exclude,
    Close,
}

/// <summary>
/// The filter pane under the log: every line of the tab on show that matches the Find bar's
/// search (or, excluding, every line that doesn't), or, when saved searches are ticked in it, every
/// line that matches one that includes and none that excludes, with its line number, what any capture
/// groups caught and, for lines that arrive while it's open, the time they came. Picking a line
/// shows it in the log above, and Shift picks a run of them to copy. Clicking a column's heading
/// sorts the lines by it.
/// </summary>
/// <remarks>
/// It's a window of its own, with its own scroll bar, and its header can be dragged to resize it.
/// Rows are counted from the first line the filter found, not the first it still holds, so the
/// view and the chosen row stay on the same lines as the earliest are dropped to make room.
/// </remarks>
internal static unsafe class FilterPane
{
    /// <summary>
    /// Posted by the filter's thread when it has something new to show.
    /// </summary>
    public const uint WM_FILTER_CHANGED = WM_APP + 4;

    // Posted by a sort's thread when it's done, or stopped.
    private const uint WM_SORTED = WM_APP + 6;

    private const int Margin = 4;
    private const int WheelDeltaPerLine = 40;
    private const uint GutterBack = 0xF3F3F3;
    private const uint GutterText = 0x808080;
    private const uint CurrentText = 0xFFFFFF;
    private const uint ViewBack = 0xFFFFFF;
    private const uint HeaderText = 0x404040;

    private static nint _hwnd;
    private static nint _frame;
    private static Workspace _workspace = null!;
    private static Func<LogView?> _active = null!;
    private static Action _relayout = null!;
    private static Func<int, bool> _otherKeys = null!;
    private static Action _focusView = null!;
    private static nint _font;
    private static nint _tickPen;
    private static uint _dpi = 96;
    private static nint _arrow;
    private static nint _hand;
    private static nint _appStarting;
    private static nint _sizeNs;

    private static Filter? _filter;
    private static Matcher? _matcher;
    private static bool _exclude;

    // The saved searches ticked in the pane. While any are, they're what it filters by, rather than
    // the Find bar's search.
    private static readonly SearchTicks Ticked = new();

    // When the saved searches were last read again, and how long they then have to stay as they are
    // to count as settled: a little under the time between polls, so the next one's enough.
    private const int SettleMilliseconds = 200;
    private static long _searchesRead;

    // What it's filtering by, as worked out when it last started, and the ticked searches that
    // went into it, so a reload that leaves them as they were doesn't start it again.
    private static LineFilter? _lines;
    private static SavedSearch[] _filteredBy = [];

    // A column for each capture group in what's being filtered by, if there are any. Each is as
    // wide as its heading, or as the widest value shown in it so far if that's wider, in pixels;
    // a value's cut short past a limit, so one long one can't push the lines out of sight.
    private const int MostColumnChars = 40;
    private static CaptureColumns? _columns;
    private static int[] _headingWidths = [];
    private static int[] _valueWidths = [];

    // The log font the values were measured in, so they're measured afresh when it changes.
    private static nint _measuredFont;

    // While the rows are sorted by a column, they're kept in that order here, and counted from the
    // first in it rather than from the first line the filter found; null while they're in the
    // file's order. The column's a capture column's number, or one of these.
    private const int LineColumn = -1;
    private static int TextColumn => _columns?.Names.Length ?? 0;
    private static SortedRows? _sorted;
    private static int _sortColumn;
    private static bool _sortDescending;

    // What can follow a heading: up for ascending, down for descending, and an ellipsis while
    // the rows are being sorted by it.
    private const char Ascending = '\u25B2', Descending = '\u25BC', Sorting = '\u2026';
    private static readonly char[] Marks = [Ascending, Descending, Sorting];

    // How far through the filter's lines the sorted rows have got, and which start of it that was.
    private static long _sortedNext;
    private static int _sortedGeneration;

    // Each new line takes a few reads from the file to find its place. When a lot come at once,
    // and putting them in their places would take more reads than this, every line's sorted again
    // instead, on a thread of its own, so the window isn't held up.
    private const int MostReadsAtOnce = 2048;

    // A sort that's still going, on a thread of its own; null when there's none. The rows stay as
    // they were until it's done.
    private static SortJob? _sorting;

    // When the last sort finished, and how long it took, in milliseconds. A sort that wasn't asked
    // for waits at least this long after the last, or twice as long as that one took, so a busy
    // log doesn't keep a thread sorting, and one that fails doesn't try again straight away.
    private const int LeastSortGap = 2000;
    private const nuint SortTimerId = 1;
    private static long _sortEnded;
    private static long _sortTook;

    // The most saved searches the Searches menu lists, and the id of its Untick all.
    private const int MostSearches = 200;
    private const int UntickAllId = MostSearches + 1;
    private static FilterState _state;
    private static FilterHit[] _rows = new FilterHit[64];

    private static long _top;
    private static long _current = -1;

    // Where a run of chosen rows started, Shift+click or Shift+arrow extending it to the current row.
    private static long _anchor = -1;
    private static bool _follow = true;
    private static int _wheel;

    // The height asked for, by default or by dragging; the window may be too small to give it all.
    private static int _height;
    private static int _width;
    private static int _clientHeight;
    private static (PaneItem Item, TabBounds Bounds)[] _items = [];
    private static bool _resizing;
    private static int _resizeFromY;
    private static int _resizeFromHeight;

    // The height asked for when the drag started, so a click that doesn't move it saves nothing.
    private static int _heightBeforeResize;

    public static bool Visible { get; private set; }

    /// <summary>
    /// Gets or sets whether the pane lists the lines that don't match. Setting it takes effect
    /// with the next search, as when a saved search is picked.
    /// </summary>
    public static bool Exclude
    {
        get => _exclude;
        set => _exclude = value;
    }

    /// <summary>
    /// Gets whether the keyboard's in the pane, so Copy and Select all mean its rows.
    /// </summary>
    public static bool HasFocus => Visible && GetFocus() == _hwnd;

    /// <summary>
    /// Gets whether any rows are chosen.
    /// </summary>
    public static bool HasChosenRows => _filter is not null && ChosenRange() is not null;

    private static int HeaderHeight => Scale(26);

    // The headings are in the pane's own font, so their row's height goes with that, not the log's.
    private static int HeadingHeight => Scale(22);

    // Where the rows start: under the header and the columns' headings.
    private static int RowsTop => HeaderHeight + HeadingHeight;

    // The header, the headings and two rows: the smallest the pane's drawn.
    private static int LeastHeight => RowsTop + 2 * _workspace.LineHeight;

    private static int VisibleRows => Math.Max(1, (_clientHeight - RowsTop) / _workspace.LineHeight);

    /// <summary>
    /// Gets how many rows there are: the sorted ones, or every one the filter holds.
    /// </summary>
    private static int RowCount => _sorted?.Count ?? _state.Rows;

    /// <summary>
    /// Gets what rows are counted from: the first line the filter ever found, or the first sorted one.
    /// </summary>
    private static long RowBase => _sorted is null ? _state.Dropped : 0;

    /// <summary>
    /// Copies some of the rows, in the order they're shown.
    /// </summary>
    /// <param name="first">The first, counted from <see cref="RowBase"/></param>
    /// <param name="into">Where to copy them</param>
    /// <param name="exactly">Copy nothing if the first's been dropped since the pane last looked,
    /// rather than starting from the earliest still held, as choosing a row needs</param>
    /// <returns>How many were copied</returns>
    private static int CopyRows(long first, Span<FilterHit> into, bool exactly = false)
    {
        if (_sorted is { } sorted) return sorted.Copy((int)first, into);

        int copied = _filter!.CopyRows(RowBase + first, into, out long from);
        return exactly && from != RowBase + first ? 0 : copied;
    }

    /// <summary>
    /// Gets a run of rows, in the order they're shown.
    /// </summary>
    /// <param name="first">The first, counted from <see cref="RowBase"/></param>
    /// <param name="last">The last</param>
    /// <returns>The rows still held</returns>
    private static FilterHit[] Rows(long first, long last) => _sorted is { } sorted ? sorted.Slice(first, last) : _filter!.Snapshot(first, last);

    /// <summary>
    /// Creates the pane's window, hidden, and remembers what it needs from the main window.
    /// </summary>
    /// <param name="frame">The main window</param>
    /// <param name="instance">The module</param>
    /// <param name="workspace">What the tabs share</param>
    /// <param name="active">Gets the tab on show</param>
    /// <param name="relayout">Lays the main window out again</param>
    /// <param name="otherKeys">Handles a key the pane doesn't use</param>
    /// <param name="focusView">Moves the keyboard back to the log</param>
    public static void Create(nint frame, nint instance, Workspace workspace, Func<LogView?> active, Action relayout, Func<int, bool> otherKeys, Action focusView)
    {
        _frame = frame;
        _workspace = workspace;
        _active = active;
        _relayout = relayout;
        _otherKeys = otherKeys;
        _focusView = focusView;
        _arrow = LoadCursorW(0, IDC_ARROW);
        _hand = LoadCursorW(0, IDC_HAND);
        _appStarting = LoadCursorW(0, IDC_APPSTARTING);
        _sizeNs = LoadCursorW(0, IDC_SIZENS);

        // Saved at 96 DPI, which is what the pane starts at until it's told otherwise.
        _height = workspace.State.FilterHeight;

        fixed (char* paneClass = "Lostek.Filter")
        {
            // No class cursor: the pane picks its own, a resizing one over the header.
            var pane = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS_DBLCLKS,
                lpfnWndProc = &PaneProc,
                hInstance = instance,
                lpszClassName = paneClass,
            };
            RegisterClassExW(&pane);
            _hwnd = CreateWindowExW(0, paneClass, null, WS_CHILD | WS_VSCROLL, 0, 0, 0, 0, frame, 0, instance, null);
        }
    }

    public static void SetDpi(uint dpi)
    {
        if (_height > 0) _height = (int)(_height * (long)dpi / _dpi);
        _dpi = dpi;
        if (_font != 0) DeleteObject(_font);
        if (_tickPen != 0) DeleteObject(_tickPen);
        fixed (char* face = "Segoe UI")
        {
            _font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        _tickPen = CreatePen(PS_SOLID, Math.Max(1, Scale(2)), 0xFFFFFF);
        MeasureHeadings();
    }

    /// <summary>
    /// Gets whether the pane's open but has nothing to filter by yet.
    /// </summary>
    public static bool NeedsPattern => Visible && _lines is null;

    /// <summary>
    /// Opens the pane, filtering by the Find bar's search if there is one, or closes it.
    /// </summary>
    public static void Toggle()
    {
        Visible = !Visible;
        if (Visible)
        {
            _matcher = _workspace.Matcher ?? _matcher;
            Restart();
        }
        else
        {
            Stop();
            _focusView();
        }

        _relayout();
    }

    /// <summary>
    /// Filters by a new search, as the Find bar's text or toggles change.
    /// </summary>
    /// <param name="matcher">The search, or null if the box is empty or the regex broken</param>
    public static void MatcherChanged(Matcher? matcher)
    {
        _matcher = matcher;

        // Ticked saved searches go on filtering whatever the Find bar's doing.
        if (Visible && Ticked.Count == 0) Restart();
    }

    /// <summary>
    /// Takes in saved searches that have been read again: ticked ones that have changed are
    /// filtered by as they are now.
    /// </summary>
    public static void SearchesChanged()
    {
        _searchesRead = Environment.TickCount64;
        if (Ticked.Count == 0) return;

        Ticked.Follow(_workspace.Searches.Searches);
        if (!Ticked.Searches.SequenceEqual(_filteredBy)) TickedChanged();
    }

    /// <summary>
    /// Takes ticks from saved searches that have gone, once their file's stayed the same for a
    /// while. They're kept while it can't be opened or isn't usable: the searches may well be back
    /// when it is.
    /// </summary>
    public static void SearchesSettled()
    {
        var file = _workspace.Searches;
        if (Ticked.Count == 0 || Ticked.IsSettled(file.Searches) || Environment.TickCount64 - _searchesRead < SettleMilliseconds) return;
        if (file.Problem is null && file.IsUpToDate() && Ticked.Settle(file.Searches)) TickedChanged();
    }

    /// <summary>
    /// Filters the tab that's now on show, or nothing if none is.
    /// </summary>
    public static void TabChanged()
    {
        if (Visible) Restart();
    }

    /// <summary>
    /// Asks the filter to look for new lines, on the poll timer.
    /// </summary>
    public static void Wake() => _filter?.Wake();

    /// <summary>
    /// Draws the pane again, as when the font or the highlight rules change.
    /// </summary>
    public static void Redraw()
    {
        if (!Visible) return;
        ClampTop();
        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Places the pane along the bottom of the area the log has, if it's open.
    /// </summary>
    /// <param name="area">The area for the log and the pane, in the main window</param>
    /// <returns>What's left for the log</returns>
    public static RECT Arrange(RECT area)
    {
        if (!Visible)
        {
            ShowWindow(_hwnd, SW_HIDE);
            return area;
        }

        int total = Math.Max(0, area.bottom - area.top);
        if (_height == 0) _height = total * 2 / 5;

        int least = LeastHeight;
        int height = Math.Min(total, Math.Clamp(_height, least, Math.Max(least, total - Scale(60))));
        MoveWindow(_hwnd, area.left, area.bottom - height, Math.Max(0, area.right - area.left), height, 1);
        ShowWindow(_hwnd, SW_SHOW);

        area.bottom -= height;
        return area;
    }

    [UnmanagedCallersOnly]
    private static nint PaneProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            return OnPaneMessage(hwnd, msg, wParam, lParam);
        }
        catch (Exception e)
        {
            Unexpected.Report(e);
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static nint OnPaneMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_PAINT:
                Paint(hwnd);
                return 0;
            case WM_ERASEBKGND:
                return 1;
            case WM_SIZE:
                _width = LoWord(lParam);
                _clientHeight = HiWord(lParam);
                ArrangeHeader();
                Redraw();
                return 0;
            case FilterPane.WM_FILTER_CHANGED:
                OnFilterChanged();
                return 0;
            case WM_SORTED:
                OnSorted();
                return 0;
            case WM_TIMER when wParam == (nint)SortTimerId:
                KillTimer(hwnd, SortTimerId);
                TakeInSorted();
                ClampTop();
                UpdateScrollBar();
                InvalidateRect(_hwnd, null, 0);
                return 0;
            case WM_LBUTTONDOWN:
            case WM_LBUTTONDBLCLK:
                OnClick((short)LoWord(lParam), (short)HiWord(lParam), (wParam & MK_SHIFT) != 0);
                return 0;
            case WM_RBUTTONDOWN:
                OnRightClick((short)HiWord(lParam));
                return 0;
            case WM_CONTEXTMENU:
                ShowContextMenu(lParam);
                return 0;
            case WM_MOUSEMOVE when _resizing:
                Resize();
                return 0;
            case WM_SETCURSOR when LoWord(lParam) == HTCLIENT:
                SetCursor(OverHeaderSpace() ? _sizeNs : OverHeadings() ? _hand : _sorting is { Asked: true } ? _appStarting : _arrow);
                return 1;
            case WM_LBUTTONUP:
                if (_resizing) ReleaseCapture();
                return 0;
            case WM_CAPTURECHANGED:
                if (_resizing && _height != _heightBeforeResize) SaveHeight();
                _resizing = false;
                return 0;
            case WM_VSCROLL:
                OnScrollBar(LoWord(wParam));
                return 0;
            case WM_MOUSEWHEEL:
                _wheel += (short)HiWord(wParam);
                int lines = _wheel / WheelDeltaPerLine;
                _wheel -= lines * WheelDeltaPerLine;
                if (lines != 0) ScrollBy(-lines);
                return 0;
            case WM_KEYDOWN:
                if (OnKey((int)wParam)) return 0;
                break;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void OnFilterChanged()
    {
        if (_filter is null) return;

        _filter.Noticed();
        _state = _filter.State();
        if (_sorted is not null) TakeInSorted();
        ClampTop();
        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    private static void OnClick(int x, int y, bool extend)
    {
        SetFocus(_hwnd);
        if (y < HeaderHeight)
        {
            switch (ItemAt(x, y))
            {
                case PaneItem.Searches:
                    ShowSearchesMenu(_items.First(entry => entry.Item == PaneItem.Searches).Bounds);
                    break;
                case PaneItem.Exclude:
                    _exclude = !_exclude;
                    Restart();
                    break;
                case PaneItem.Close:
                    Toggle();
                    break;
                default:
                    POINT at;
                    GetCursorPos(&at);
                    _resizing = true;
                    _heightBeforeResize = _height;
                    _resizeFromY = at.y;
                    _resizeFromHeight = _clientHeight;
                    SetCapture(_hwnd);
                    break;
            }

            return;
        }

        if (y < RowsTop)
        {
            SortBy(HeadingAt(x));
            return;
        }

        if (RowAt(y) is long index) Choose(index, extend);
    }

    /// <summary>
    /// Chooses the row under the mouse before the menu comes up, unless it's already among those
    /// chosen, so Copy copies what was right-clicked.
    /// </summary>
    private static void OnRightClick(int y)
    {
        SetFocus(_hwnd);
        if (RowAt(y) is not long index) return;

        long row = RowBase + index;
        if (ChosenRange() is not { } range || row < range.First || row > range.Last) Choose(index, extend: false);
    }

    /// <summary>
    /// Shows Copy, Select all, Filter by saved searches and Export filter results at the mouse, or
    /// at the pane's corner when the menu key was used.
    /// </summary>
    private static void ShowContextMenu(nint lParam)
    {
        POINT at;
        if (lParam == -1)
        {
            at = new POINT { x = 0, y = HeaderHeight };
            ClientToScreen(_hwnd, &at);
        }
        else
        {
            at = new POINT { x = (short)LoWord(lParam), y = (short)HiWord(lParam) };
        }

        nint menu = AppMenu.CreateContextMenu(export: true);
        TrackPopupMenu(menu, TPM_RIGHTBUTTON, at.x, at.y, 0, _frame, null);
        DestroyMenu(menu);
    }

    /// <summary>
    /// Finds the row at a height in the pane.
    /// </summary>
    /// <returns>The row, counting from the earliest the filter holds; null if there's none there</returns>
    private static long? RowAt(int y)
    {
        if (y < RowsTop) return null;
        long index = TopIndex + (y - RowsTop) / _workspace.LineHeight;
        return index < RowCount ? index : null;
    }

    /// <summary>
    /// Follows the mouse while the header's dragged: the pane's top edge goes where the mouse goes.
    /// </summary>
    private static void Resize()
    {
        POINT at;
        GetCursorPos(&at);
        _height = Math.Max(0, _resizeFromHeight - (at.y - _resizeFromY));
        _relayout();
    }

    /// <summary>
    /// Saves the height the pane's been dragged to, at 96 DPI. Dragged right down, it's the least
    /// the pane can be, as it's drawn, rather than 0, which would mean it hadn't been dragged.
    /// </summary>
    private static void SaveHeight()
    {
        _height = Math.Max(_height, LeastHeight);
        _workspace.State.SetFilterHeight(Math.Max(1, (int)(_height * 96L / _dpi)));
    }

    /// <summary>
    /// Says whether the mouse is over the header but not one of its buttons, where dragging resizes.
    /// </summary>
    private static bool OverHeaderSpace()
    {
        POINT at;
        GetCursorPos(&at);
        ScreenToClient(_hwnd, &at);
        return at.y >= 0 && at.y < HeaderHeight && ItemAt(at.x, at.y) == PaneItem.None;
    }

    /// <summary>
    /// Says whether the mouse is over the columns' headings while there are rows to sort by them.
    /// </summary>
    private static bool OverHeadings()
    {
        if (_filter is null) return false;

        POINT at;
        GetCursorPos(&at);
        ScreenToClient(_hwnd, &at);
        return at.y >= HeaderHeight && at.y < RowsTop;
    }

    private static bool OnKey(int key)
    {
        int page = Math.Max(1, VisibleRows - 1);
        bool shift = GetKeyState(VK_SHIFT) < 0;
        switch (key)
        {
            case VK_UP: Move(-1, shift); return true;
            case VK_DOWN: Move(1, shift); return true;
            case VK_PRIOR: Move(-page, shift); return true;
            case VK_NEXT: Move(page, shift); return true;
            case VK_HOME: Choose(0, shift); return true;
            case VK_END: Choose(RowCount - 1, shift); return true;
            case VK_ESCAPE when _sorting is { Asked: true }: StopSort(); return true;
            case VK_ESCAPE: _focusView(); return true;

            // Swallowed: passed on, they'd scroll the log sideways while the pane has the keys.
            case VK_LEFT or VK_RIGHT: return true;
            default: return _otherKeys(key);
        }
    }

    /// <summary>
    /// Moves the chosen row up or down, starting from the top row if none's chosen.
    /// </summary>
    private static void Move(int rows, bool extend)
    {
        long current = _current - RowBase;
        if (current < 0 || current >= RowCount) current = TopIndex - (rows > 0 ? 1 : 0);
        Choose(Math.Clamp(current + rows, 0, RowCount - 1), extend);
    }

    /// <summary>
    /// Chooses a row: shows its line in the log, and scrolls the pane to it if need be.
    /// </summary>
    /// <param name="index">The row, counting from the earliest the filter holds</param>
    /// <param name="extend">Choose every row from where the run started to this one, as Shift does</param>
    private static void Choose(long index, bool extend)
    {
        if (_filter is null || index < 0 || index >= RowCount) return;

        Span<FilterHit> hit = stackalloc FilterHit[1];
        if (CopyRows(index, hit, exactly: true) == 0) return;

        _current = RowBase + index;
        if (!extend || _anchor < RowBase) _anchor = _current;
        long top = TopIndex;
        if (index < top) top = index;
        else if (index >= top + VisibleRows) top = index - VisibleRows + 1;
        SetTop(top);

        _active()?.GoToLine(hit[0].Offset);
        InvalidateRect(_hwnd, null, 0);
    }

    private static void OnScrollBar(int code)
    {
        int page = Math.Max(1, VisibleRows - 1);
        switch (code)
        {
            case SB_LINEUP: ScrollBy(-1); break;
            case SB_LINEDOWN: ScrollBy(1); break;
            case SB_PAGEUP: ScrollBy(-page); break;
            case SB_PAGEDOWN: ScrollBy(page); break;
            case SB_TOP: SetTop(0); break;
            case SB_BOTTOM: SetTop(long.MaxValue); break;
            case SB_THUMBTRACK:
            case SB_THUMBPOSITION:
                var si = new SCROLLINFO { cbSize = (uint)sizeof(SCROLLINFO), fMask = SIF_TRACKPOS };
                GetScrollInfo(_hwnd, SB_VERT, &si);
                SetTop(si.nTrackPos);
                break;
        }
    }

    private static void ScrollBy(int rows) => SetTop(TopIndex + rows);

    /// <summary>
    /// Gets the top row, counting from the earliest the filter holds.
    /// </summary>
    private static long TopIndex => Math.Max(0, _top - RowBase);

    private static long LastTop => Math.Max(0, RowCount - VisibleRows);

    /// <summary>
    /// Scrolls to a row, and follows new lines if that's the bottom.
    /// </summary>
    private static void SetTop(long index)
    {
        index = Math.Clamp(index, 0, LastTop);
        _top = RowBase + index;
        _follow = index >= LastTop;
        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Keeps the top row within the rows there are, and on the last page while following, which
    /// it only does in the file's order: sorted, the new lines go wherever they sort.
    /// </summary>
    private static void ClampTop()
    {
        long index = _follow && _sorted is null ? LastTop : Math.Min(TopIndex, LastTop);
        _top = RowBase + index;
    }

    private static void UpdateScrollBar()
    {
        var si = new SCROLLINFO
        {
            cbSize = (uint)sizeof(SCROLLINFO),
            fMask = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_DISABLENOSCROLL,
            nMin = 0,
            nMax = Math.Max(0, RowCount - 1),
            nPage = (uint)VisibleRows,
            nPos = (int)TopIndex,
        };
        SetScrollInfo(_hwnd, SB_VERT, &si, 1);
    }

    /// <summary>
    /// Starts filtering afresh: the tab on show, by the current search, from the top.
    /// </summary>
    private static void Restart()
    {
        Stop();
        _state = default;
        _sorted = null;
        _top = 0;
        _current = -1;
        _anchor = -1;
        _follow = true;

        _lines = CurrentLines();
        _filteredBy = [.. Ticked.Searches];

        _columns = CaptureColumns.For(_lines?.Include);
        _valueWidths = new int[_columns?.Names.Length ?? 0];
        MeasureHeadings();
        if (_lines is { } lines && _active() is { } tab)
        {
            nint hwnd = _hwnd;
            _filter = new Filter(tab.Path, lines, () => PostMessageW(hwnd, WM_FILTER_CHANGED, 0, 0), encoding: tab.ChosenEncoding,
                carriageReturnLines: tab.CarriageReturnLines);
        }

        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Works out what to filter by: the ticked saved searches if there are any, and otherwise the
    /// Find bar's search, with the pane's Exclude.
    /// </summary>
    /// <returns>The filter; null if there's nothing to filter by</returns>
    private static LineFilter? CurrentLines()
    {
        if (Ticked.Count > 0) return LineFilter.Combine(Ticked.Searches);
        return _matcher is { } matcher ? LineFilter.For(matcher, _exclude) : null;
    }

    /// <summary>
    /// Names a saved search as the pane shows it: "not" before one that excludes.
    /// </summary>
    private static string Named(SavedSearch search) => search.Exclude ? string.Format(Strings.FilterNotSearch, search.Name) : search.Name;

    /// <summary>
    /// Shows the saved searches with the ticked ones ticked, under the Searches button. Picking
    /// one ticks or unticks it, and the menu comes back so several can be ticked in one go; Esc or
    /// a click elsewhere puts it away.
    /// </summary>
    /// <param name="button">The Searches button</param>
    private static void ShowSearchesMenu(TabBounds button)
    {
        while (true)
        {
            MainWindow.ReloadSearches();
            var searches = _workspace.Searches.Searches;
            nint menu = CreatePopupMenu();
            for (int i = 0; i < Math.Min(searches.Length, MostSearches); i++)
            {
                var search = searches[i];
                uint flags = MF_STRING | (Ticked.Contains(search) ? MF_CHECKED : 0);

                // One whose regex is broken is left out of the filter, so it says so here.
                string label = Matcher.Create(search.Pattern, search.Regex, search.MatchCase, out _) is null
                    ? string.Format(Strings.FilterSearchBroken, Named(search))
                    : Named(search);
                fixed (char* text = label.Replace("&", "&&"))
                {
                    AppendMenuW(menu, flags, (nuint)(i + 1), text);
                }
            }

            if (searches.Length == 0)
            {
                fixed (char* text = Strings.FilterNoSavedSearches)
                {
                    AppendMenuW(menu, MF_STRING | MF_GRAYED, 0, text);
                }
            }

            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            fixed (char* text = Strings.FilterUntickAll)
            {
                AppendMenuW(menu, MF_STRING | (Ticked.Count > 0 ? 0 : MF_GRAYED), UntickAllId, text);
            }

            var at = new POINT { x = button.Left, y = button.Bottom };
            ClientToScreen(_hwnd, &at);
            int chosen = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_NONOTIFY, at.x, at.y, 0, _hwnd, null);
            DestroyMenu(menu);
            if (chosen <= 0) return;

            if (chosen == UntickAllId)
            {
                Ticked.Clear();
                TickedChanged();
                return;
            }

            if (Ticked.Toggle(chosen - 1, searches, _workspace.Searches.Searches)) TickedChanged();
        }
    }

    /// <summary>
    /// Shows the Searches menu from the View menu or the pane's right-click menu, opening the
    /// pane first if it's closed, so the saved searches can be ticked from the keyboard too.
    /// </summary>
    public static void ShowSearchesMenu()
    {
        if (!Visible) Toggle();
        if (_items.FirstOrDefault(entry => entry.Item == PaneItem.Searches) is { Item: PaneItem.Searches } searches) ShowSearchesMenu(searches.Bounds);
    }

    /// <summary>
    /// Filters by the searches now ticked, or the Find bar's again if none are, with the header
    /// showing Exclude only for the Find bar's.
    /// </summary>
    private static void TickedChanged()
    {
        ArrangeHeader();
        if (Visible) Restart();
        InvalidateRect(_hwnd, null, 0);
    }

    private static void Stop()
    {
        CancelSort();
        _filter?.Dispose();
        _filter = null;
    }

    private static void ArrangeHeader()
    {
        nint dc = CreateCompatibleDC(0);
        nint old = SelectObject(dc, _font);
        int height = HeaderHeight;
        int close = Scale(28);
        int closeLeft = _width - close - Scale(2);
        int excludeWidth = Ticked.Count > 0 ? 0 : Chrome.TextWidth(dc, Strings.FilterExclude) + Scale(36);
        int searchesWidth = Chrome.TextWidth(dc, SearchesLabel()) + Scale(20);
        int searchesRight = closeLeft - excludeWidth - Scale(4);
        var items = new List<(PaneItem, TabBounds)>
        {
            (PaneItem.Searches, new TabBounds(searchesRight - searchesWidth, Scale(2), searchesRight, height - Scale(2))),
        };

        // Exclude is for the Find bar's search: a ticked saved search says for itself.
        if (Ticked.Count == 0) items.Add((PaneItem.Exclude, new TabBounds(closeLeft - excludeWidth - Scale(4), Scale(2), closeLeft - Scale(4), height - Scale(2))));
        items.Add((PaneItem.Close, new TabBounds(closeLeft, Scale(2), closeLeft + close, height - Scale(2))));
        _items = [.. items];
        SelectObject(dc, old);
        DeleteDC(dc);
    }

    /// <summary>
    /// Gets the Searches button's text, with how many are ticked when any are.
    /// </summary>
    private static string SearchesLabel() =>
        Ticked.Count > 0 ? string.Format(Strings.FilterSearchesTicked, Ticked.Count) : Strings.FilterSearches;

    private static PaneItem ItemAt(int x, int y)
    {
        foreach (var (item, bounds) in _items)
        {
            if (bounds.Contains(x, y)) return item;
        }

        return PaneItem.None;
    }

    private static void Paint(nint hwnd)
    {
        PAINTSTRUCT ps;
        nint screen = BeginPaint(hwnd, &ps);
        int width = Math.Max(1, _width);
        int height = Math.Max(1, _clientHeight);
        nint dc = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, width, height);
        nint oldBitmap = SelectObject(dc, bitmap);
        try
        {
            DrawHeader(dc, width);
            int y = DrawRows(dc, width);
            if (y < height) Chrome.Fill(dc, 0, y, width, height, ViewBack);

            // After the rows, which widen the columns to fit what they show.
            DrawHeadings(dc, width);

            BitBlt(screen, 0, 0, width, height, dc, 0, 0, SRCCOPY);
        }
        finally
        {
            // Even if drawing failed, so nothing's leaked and the pane isn't left asking to be painted.
            SelectObject(dc, oldBitmap);
            DeleteObject(bitmap);
            DeleteDC(dc);
            EndPaint(hwnd, &ps);
        }
    }

    private static void DrawHeader(nint dc, int width)
    {
        int height = HeaderHeight;
        Chrome.Fill(dc, 0, 0, width, height, Chrome.BarBack);
        Chrome.Fill(dc, 0, 0, width, 1, Chrome.Divider);
        Chrome.Fill(dc, 0, height - 1, width, height, Chrome.Divider);

        nint oldFont = SelectObject(dc, _font);
        SetBkMode(dc, TRANSPARENT);
        int textRight = width;
        foreach (var (item, b) in _items)
        {
            textRight = Math.Min(textRight, b.Left);
            if (item == PaneItem.Exclude)
            {
                int size = Scale(13);
                Chrome.TickBox(dc, b.Left + Scale(10), (b.Top + b.Bottom - size) / 2, size, _exclude, true, _tickPen);
                Chrome.Label(dc, Strings.FilterExclude, b.Left + Scale(29), b.Top, b.Right, b.Bottom, Chrome.Text);
            }
            else if (item == PaneItem.Searches)
            {
                Chrome.Label(dc, SearchesLabel(), b.Left, b.Top, b.Right, b.Bottom, Chrome.Text, centred: true);
            }
            else
            {
                Chrome.Label(dc, "×", b.Left, b.Top, b.Right, b.Bottom, Chrome.Text, centred: true);
            }
        }

        Chrome.Label(dc, Describe(), Scale(8), 0, textRight - Scale(8), height, HeaderText);
        SelectObject(dc, oldFont);
    }

    /// <summary>
    /// Says what the pane's showing, for its header.
    /// </summary>
    private static string Describe()
    {
        if (_lines is null) return Ticked.Count > 0 ? Strings.FilterTickedUnusable : Strings.FilterNeedsPattern;
        if (_filter is null) return Strings.FilterNeedsFile;

        // Sorted, a last line with no newline yet isn't among the rows until it has one.
        int rows = _sorted is not null && _state.Partial ? _state.Rows - 1 : _state.Rows;
        long total = _state.Dropped + rows;
        bool one = Language.IsSingular(total);
        string count = Ticked.Count > 0
            ? string.Format(one ? Strings.FilterPassingOne : Strings.FilterPassingOther, total, TickedNames())
            : string.Format(
                one ? (_exclude ? Strings.FilterNotMatchingOne : Strings.FilterMatchingOne) : (_exclude ? Strings.FilterNotMatchingOther : Strings.FilterMatchingOther),
                total,
                _matcher?.Pattern);
        if (!_state.CaughtUp) return string.Format(Strings.FilterScanning, _state.Percent, count);
        if (_sorting is { Asked: true }) return string.Format(Strings.FilterSorting, count);

        return _state.Dropped > 0 ? string.Format(Strings.FilterShowingLast, count, rows) : count;
    }

    /// <summary>
    /// Gets how wide the gutter is: the line number, a space, the time and a space, in the log's
    /// own fixed-width font.
    /// </summary>
    private static int GutterWidth()
    {
        int digits = Math.Max(4, (_state.LastLine + 1).ToString().Length);
        return Margin + (digits + 10) * _workspace.AverageCharWidth + Margin;
    }

    /// <summary>
    /// Gets how wide a capture column is, in pixels: as wide as its heading or the widest value
    /// shown in it so far.
    /// </summary>
    private static int ColumnWidth(int column) => Math.Max(_headingWidths[column], _valueWidths[column]);

    /// <summary>
    /// Measures the capture columns' headings in the pane's font, as they're drawn, with room for
    /// the mark that shows which way a column's sorted, or that it's being sorted.
    /// </summary>
    private static void MeasureHeadings()
    {
        if (_columns is null || _font == 0)
        {
            _headingWidths = new int[_columns?.Names.Length ?? 0];
            return;
        }

        nint dc = CreateCompatibleDC(0);
        nint old = SelectObject(dc, _font);
        _headingWidths = [.. _columns.Names.Select(name => Margin + Marks.Max(mark => Chrome.TextWidth(dc, $"{name} {mark}")) + Margin)];
        SelectObject(dc, old);
        DeleteDC(dc);
    }

    /// <summary>
    /// Gets a column's heading as it's shown: with a mark if the rows are sorted by it, or are
    /// being sorted by it.
    /// </summary>
    /// <param name="name">The column's name</param>
    /// <param name="column">The column</param>
    private static string Heading(string name, int column) =>
        _sorting is { Asked: true } job && job.Column == column ? $"{name} {Sorting}"
        : IsSortedBy(column) ? $"{name} {(_sortDescending ? Descending : Ascending)}"
        : name;

    /// <summary>
    /// Draws the rows on show: each line's number and arrival time in a gutter, what its capture
    /// groups caught if there are any, then the line as the log draws it.
    /// </summary>
    /// <returns>How far down the drawing reached</returns>
    private static int DrawRows(nint dc, int width)
    {
        int y = RowsTop;
        if (_filter is null || _active() is not { } tab) return y;

        int visible = VisibleRows + 1;
        if (_rows.Length < visible) _rows = new FilterHit[visible];
        int count = CopyRows(TopIndex, _rows.AsSpan(0, visible), exactly: true);
        if (count == 0 && _sorted is null && TopIndex < RowCount)
        {
            // The filter's dropped the top rows since the pane last looked: catch up first, so the
            // rows drawn are the ones a click picks. If it's dropped more even since, nothing's
            // drawn until the next change it posts, which is on its way.
            _state = _filter.State();
            ClampTop();
            UpdateScrollBar();
            count = CopyRows(TopIndex, _rows.AsSpan(0, visible), exactly: true);
        }

        nint oldFont = SelectObject(dc, _workspace.Font);
        if (_measuredFont != _workspace.Font)
        {
            _measuredFont = _workspace.Font;
            Array.Clear(_valueWidths);
        }

        // Each line's read once, for its values and to draw it. The values are worked out and
        // measured in the log's font first, so the columns are wide enough for every row before
        // any's drawn.
        var bytes = new byte[count][];
        var values = new string[count][];
        for (int i = 0; i < count; i++)
        {
            bytes[i] = tab.LineBytes(_rows[i].Offset);
            if (_columns is null) continue;

            values[i] = [.. _columns.ValuesIn(tab.TextOf(bytes[i])).Select(value => CaptureColumns.Fit(value, MostColumnChars))];
            for (int c = 0; c < values[i].Length; c++) _valueWidths[c] = Math.Max(_valueWidths[c], Margin + Chrome.TextWidth(dc, values[i][c]) + Margin);
        }

        int lineHeight = _workspace.LineHeight;
        int digits = Math.Max(4, (_state.LastLine + 1).ToString().Length);
        int gutter = GutterWidth();
        int offset = _workspace.Settings.Values.TextOffset;
        var matcher = _filter.Lines.Include;
        var chosen = ChosenRange();
        for (int i = 0; i < count; i++)
        {
            var hit = _rows[i];
            long row = RowBase + TopIndex + i;
            bool current = chosen is { } range && row >= range.First && row <= range.Last;
            string number = (hit.Line + 1).ToString().PadLeft(digits);
            string time = hit.Arrived == 0 ? "" : new DateTime(hit.Arrived).ToString("HH:mm:ss");
            string label = $"{number} {time}";

            SetTextColor(dc, current ? CurrentText : GutterText);
            SetBkColor(dc, current ? Chrome.Accent : GutterBack);
            var rect = new RECT { left = 0, top = y, right = gutter, bottom = y + lineHeight };
            fixed (char* text = label)
            {
                ExtTextOutW(dc, Margin, y + offset, ETO_OPAQUE | ETO_CLIPPED, &rect, text, (uint)label.Length, null);
            }

            int x = gutter;
            if (values[i] is { } cells)
            {
                SetTextColor(dc, Chrome.Text);
                for (int c = 0; c < cells.Length; c++)
                {
                    // Each time round: filling the divider leaves its colour as the background.
                    SetBkColor(dc, ViewBack);
                    int right = x + ColumnWidth(c);
                    var cell = new RECT { left = x, top = y, right = right - 1, bottom = y + lineHeight };
                    fixed (char* text = cells[c])
                    {
                        ExtTextOutW(dc, x + Margin, y + offset, ETO_OPAQUE | ETO_CLIPPED, &cell, text, (uint)cells[c].Length, null);
                    }

                    Chrome.Fill(dc, right - 1, y, right, y + lineHeight, Chrome.Divider);
                    x = right;
                }
            }

            // The log draws from its own left edge, so move that edge past the gutter and columns.
            POINT old;
            SetViewportOrgEx(dc, x, 0, &old);
            tab.DrawRow(dc, y, hit.Offset, bytes[i], matcher);
            SetViewportOrgEx(dc, old.x, old.y, null);

            y += lineHeight;
        }

        SelectObject(dc, oldFont);
        return y;
    }

    /// <summary>
    /// Draws the columns' headings, between the header and the rows: Line over the gutter, each
    /// capture column's, and Text over the lines.
    /// </summary>
    private static void DrawHeadings(nint dc, int width)
    {
        int top = HeaderHeight, bottom = RowsTop;
        Chrome.Fill(dc, 0, top, width, bottom, Chrome.BarBack);
        Chrome.Fill(dc, 0, bottom - 1, width, bottom, Chrome.Divider);

        nint oldFont = SelectObject(dc, _font);
        SetBkMode(dc, TRANSPARENT);
        int x = GutterWidth();
        Chrome.Label(dc, Heading(Strings.FilterHeadingLine, LineColumn), Margin, top, x - Margin, bottom, HeaderText);
        Chrome.Fill(dc, x - 1, top, x, bottom, Chrome.Divider);
        for (int c = 0; c < (_columns?.Names.Length ?? 0); c++)
        {
            int right = x + ColumnWidth(c);
            Chrome.Label(dc, Heading(_columns!.Names[c], c), x + Margin, top, right - Margin, bottom, HeaderText);
            Chrome.Fill(dc, right - 1, top, right, bottom, Chrome.Divider);
            x = right;
        }

        Chrome.Label(dc, Heading(Strings.FilterHeadingText, TextColumn), x + Margin, top, width - Margin, bottom, HeaderText);
        SelectObject(dc, oldFont);
    }

    /// <summary>
    /// Says whether the rows are sorted by a column.
    /// </summary>
    private static bool IsSortedBy(int column) => _sorted is not null && _sortColumn == column;

    /// <summary>
    /// Finds the column whose heading is at a point across the pane.
    /// </summary>
    /// <param name="x">The point</param>
    /// <returns>The column: <see cref="LineColumn"/>, a capture column's number or <see cref="TextColumn"/></returns>
    private static int HeadingAt(int x)
    {
        int right = GutterWidth();
        if (x < right) return LineColumn;
        for (int c = 0; c < (_columns?.Names.Length ?? 0); c++)
        {
            right += ColumnWidth(c);
            if (x < right) return c;
        }

        return TextColumn;
    }

    /// <summary>
    /// Sorts by a column whose heading's been clicked: ascending, then descending, then back to
    /// the file's order. Line goes straight to descending, newest first, as ascending is the
    /// file's order. Clicking the heading of a sort that's still going stops it.
    /// </summary>
    private static void SortBy(int column)
    {
        if (_filter is null) return;

        if (_sorting is { Asked: true } going && going.Column == column)
        {
            StopSort();
            return;
        }

        if (IsSortedBy(column) && _sortDescending)
        {
            // Back to the file's order, following the newest lines as the pane does when it opens.
            CancelSort();
            _sorted = null;
            _current = _anchor = -1;
            _follow = true;
            ClampTop();
            UpdateScrollBar();
            InvalidateRect(_hwnd, null, 0);
            return;
        }

        StartSort(column, descending: IsSortedBy(column) || column == LineColumn, asked: true);
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Starts sorting every line the filter holds by a column, on a thread of its own with a file
    /// handle of its own, stopping any sort that's still going. The rows stay as they are until
    /// it's done.
    /// </summary>
    /// <param name="column">The column</param>
    /// <param name="descending">Whether the biggest come first</param>
    /// <param name="asked">Whether a heading was clicked for it, so it starts at the top with
    /// none chosen, and Esc stops it; otherwise it's sorting again because a lot came at once or
    /// the file was replaced, and the view and the chosen rows stay on the lines they were on</param>
    private static void StartSort(int column, bool descending, bool asked)
    {
        CancelSort();
        if (_filter is null || _active() is not { } tab) return;

        var hits = _filter.All(out long next, out int generation);
        var job = new SortJob(column, descending, asked, next, generation);
        _sorting = job;

        var keyOf = KeyOf(tab, column);
        var columns = _columns;
        string path = tab.Path;
        var encoding = tab.ChosenEncoding;
        bool? carriageReturnLines = tab.CarriageReturnLines;
        nint hwnd = _hwnd;
        var thread = new Thread(() =>
        {
            try
            {
                using var file = keyOf is null ? null : new LogFile(path, encoding, carriageReturnLines);
                job.Result = new SortedRows(hits, keyOf, descending, file is null ? null : KeyReader(file, columns, column), job.Cancel.Token);

                // Reading every line leaves tens of megabytes behind for a big filter, which the
                // heap would keep hold of, so it's given back now. Sorts are seconds apart at
                // the most, even on a busy log, so the pause this takes is rare.
                if (file is not null) GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
                // Stopped, or the file couldn't be read: the rows stay as they were.
            }

            job.Done = true;
            PostMessageW(hwnd, WM_SORTED, 0, 0);
        })
        {
            IsBackground = true,
            Name = "Sort",
        };
        thread.Start();
    }

    /// <summary>
    /// Stops a sort that's still going, if there is one. The rows stay as they are.
    /// </summary>
    private static void CancelSort()
    {
        _sorting?.Cancel.Cancel();
        _sorting = null;
        KillTimer(_hwnd, SortTimerId);
    }

    /// <summary>
    /// Sorts everything again, as when a lot of lines came at once or the file was replaced, once
    /// long enough has gone by since the last sort; until then, it waits on a timer.
    /// </summary>
    private static void SortAgain()
    {
        long wait = _sortEnded + Math.Max(LeastSortGap, 2 * _sortTook) - Environment.TickCount64;
        if (wait > 0)
        {
            SetTimer(_hwnd, SortTimerId, (uint)Math.Min(wait, int.MaxValue), 0);
            return;
        }

        StartSort(_sortColumn, _sortDescending, asked: false);
    }

    /// <summary>
    /// Stops the sort that was asked for, as Esc or clicking its heading again does, and shows
    /// the rows as they were.
    /// </summary>
    private static void StopSort()
    {
        CancelSort();
        TakeInSorted();
        ClampTop();
        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Shows the rows a sort's put in order, once it's done, then takes in the lines that came
    /// while it was going.
    /// </summary>
    private static void OnSorted()
    {
        // A sort that's been stopped says it's done too, and is passed over.
        if (_sorting is not { Done: true } job) return;

        _sorting = null;
        _sortEnded = Environment.TickCount64;
        _sortTook = _sortEnded - job.Started;
        if (job.Result is { } sorted)
        {
            long topLine = job.Asked ? -1 : OffsetAt(TopIndex), currentLine = job.Asked ? -1 : OffsetAt(_current), anchorLine = job.Asked ? -1 : OffsetAt(_anchor);
            _sorted = sorted;
            _sortColumn = job.Column;
            _sortDescending = job.Descending;
            _sortedNext = job.Next;
            _sortedGeneration = job.Generation;
            _top = Math.Max(0, IndexOf(topLine));
            _current = IndexOf(currentLine);
            _anchor = _current < 0 ? -1 : IndexOf(anchorLine) is var anchor and >= 0 ? anchor : _current;
            if (job.Asked) _follow = false;
        }

        TakeInSorted();
        ClampTop();
        UpdateScrollBar();
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Gets where the line at a sorted row starts.
    /// </summary>
    /// <returns>The offset; -1 if there's no such row</returns>
    private static long OffsetAt(long row) => _sorted is { } sorted && row >= 0 && row < sorted.Count ? sorted[(int)row].Offset : -1;

    /// <summary>
    /// Finds the sorted row a line's at.
    /// </summary>
    /// <returns>The row; -1 if it isn't there, or the offset's -1</returns>
    private static int IndexOf(long offset) => offset < 0 || _sorted is null ? -1 : _sorted.IndexOf(offset);

    /// <summary>
    /// Gets how to find what a line's sorted by in a column, reading it through the tab, for the
    /// window's own thread.
    /// </summary>
    /// <returns>Gets a line's key; null for the line number, which needs no reading</returns>
    private static Func<FilterHit, string>? KeyOf(LogView tab, int column)
    {
        if (column == LineColumn) return null;
        if (_columns is not { } columns || column >= columns.Names.Length) return hit => tab.LineText(hit.Offset);
        return hit => columns.ValuesIn(tab.LineText(hit.Offset))[column];
    }

    /// <summary>
    /// Gets how to find what a line's sorted by in a column, reading it with a file handle and
    /// buffers of its own, for a sort's thread.
    /// </summary>
    /// <param name="file">The file, opened for the sort</param>
    /// <param name="columns">The capture columns, if there are any</param>
    /// <param name="column">The column: a capture column's number, or past them for the line's text</param>
    /// <returns>Gets a line's key, cut short as the tab's lines are</returns>
    private static Func<FilterHit, string> KeyReader(LogFile file, CaptureColumns? columns, int column)
    {
        var bytes = new byte[LineDecoder.MaxLineBytes + 4];
        var decoded = new char[LineDecoder.MaxLineBytes];
        string Text(FilterHit hit)
        {
            var line = bytes.AsSpan(0, file.Read(hit.Offset, bytes));
            int newline = file.IndexOfNewline(line);
            return new string(LineDecoder.Decode(newline >= 0 ? line[..newline] : line, file.Encoding, decoded));
        }

        if (columns is null || column >= columns.Names.Length) return Text;
        return hit => columns.ValuesIn(Text(hit))[column];
    }

    /// <summary>
    /// Takes the filter's new lines into the sorted rows, each in its place, and lets go of those
    /// it's dropped, keeping the view and the chosen rows on the lines they were on. While the
    /// filter's first look through the file is still going, or a sort is, that waits until it's
    /// done. A lot at once sorts everything again, once long enough has gone by since the last
    /// sort; a fresh start on a replaced file does too, from the top with none chosen.
    /// </summary>
    private static void TakeInSorted()
    {
        if (_filter is null || _sorted is not { } sorted || _sorting is not null || !_state.CaughtUp) return;

        var hits = _filter.Since(_sortedNext, _sortedGeneration, out long next, out long earliestLine);
        if (hits is null)
        {
            // None of the lines held are in the file now, so nothing's kept from them.
            sorted.Clear();
            _top = 0;
            _current = _anchor = -1;
            SortAgain();
            return;
        }

        if (sorted.ReadsKeys && (long)hits.Length * (BitOperations.Log2((uint)sorted.Count + 1) + 2) > MostReadsAtOnce)
        {
            SortAgain();
            return;
        }

        _sortedNext = next;
        int[] removed = sorted.RemoveBefore(earliestLine);
        if (removed.Length > 0)
        {
            // A chosen row that's gone takes the choice with it.
            bool currentGone = Array.BinarySearch(removed, (int)_current) >= 0;
            _top = Shifted(_top, removed);
            _current = currentGone ? -1 : Shifted(_current, removed);
            _anchor = currentGone ? -1 : Array.BinarySearch(removed, (int)_anchor) >= 0 ? _current : Shifted(_anchor, removed);
        }

        if (hits.Length == 0) return;

        // Each row moves down past the new lines put above it. At the very top, a new line's
        // shown; anywhere else above the view, it pushes the view down.
        int[] places = sorted.Insert(hits);
        _top += places.Count(place => place < _top || (place == _top && _top > 0));
        if (_current >= 0) _current += places.Count(place => place <= _current);
        if (_anchor >= 0) _anchor += places.Count(place => place <= _anchor);
    }

    /// <summary>
    /// A sort going on a thread of its own, and the rows it's put in order once it's done.
    /// </summary>
    /// <param name="column">The column it's sorting by</param>
    /// <param name="descending">Whether the biggest come first</param>
    /// <param name="asked">Whether a heading was clicked for it</param>
    /// <param name="next">Where the filter's lines it sorts got to, for taking in those after</param>
    /// <param name="generation">Which start of the filter they're from</param>
    private sealed class SortJob(int column, bool descending, bool asked, long next, int generation)
    {
        public int Column => column;
        public bool Descending => descending;
        public bool Asked => asked;
        public long Next => next;
        public int Generation => generation;
        public CancellationTokenSource Cancel { get; } = new();
        public long Started { get; } = Environment.TickCount64;

        // Set on the sort's thread, Result first, and read on the window's once Done is.
        public SortedRows? Result;
        public volatile bool Done;
    }

    /// <summary>
    /// Moves a row up past the rows taken out above it.
    /// </summary>
    /// <param name="row">The row; -1 for none</param>
    /// <param name="removed">Where the rows taken out were, in order</param>
    /// <returns>Where it is now</returns>
    private static long Shifted(long row, int[] removed) => row < 0 ? row : row - removed.Count(at => at < row);

    /// <summary>
    /// Chooses every row, for copying, without moving the log.
    /// </summary>
    public static void SelectAll()
    {
        if (_filter is null || RowCount == 0) return;

        _anchor = RowBase;
        _current = RowBase + RowCount - 1;
        InvalidateRect(_hwnd, null, 0);
    }

    /// <summary>
    /// Gets the chosen rows' lines as they are in the file, with Windows line endings between them.
    /// </summary>
    /// <param name="maxChars">The most to gather before giving up</param>
    /// <returns>The text; null if no rows are chosen or there's more than <paramref name="maxChars"/></returns>
    public static string? SelectedText(int maxChars)
    {
        if (_filter is null || _active() is not { } tab || ChosenRange() is not { } range) return null;
        return tab.LinesText(Rows(range.First, range.Last).Select(hit => hit.Offset), maxChars);
    }

    /// <summary>
    /// Gets whether there are lines to export.
    /// </summary>
    public static bool CanExport => Visible && _filter is not null && RowCount > 0;

    /// <summary>
    /// Gets the lines to export, as they are now: the chosen rows if a run of them is chosen, and
    /// every row otherwise. A last line with no newline yet isn't among them.
    /// </summary>
    /// <returns>The lines, whether they're the chosen ones, what was looked for, whether it's the lines that don't match and the capture columns; null if there's nothing to export</returns>
    public static (FilterHit[] Hits, bool Chosen, string Pattern, bool Exclude, CaptureColumns? Columns)? ExportRows()
    {
        if (!CanExport) return null;

        var range = ChosenRange() is { } run && run.Last > run.First ? run : ((long First, long Last)?)null;
        var hits = range is { } r ? Rows(r.First, r.Last) : Rows(0, long.MaxValue);
        bool chosen = range is not null;
        if (hits.Length == 0) return null;
        return Ticked.Count > 0 ? (hits, chosen, TickedNames(), false, _columns) : (hits, chosen, _matcher?.Pattern ?? "", _exclude, _columns);
    }

    /// <summary>
    /// Names the ticked saved searches, for the header and an exported file's name.
    /// </summary>
    private static string TickedNames() => string.Join(", ", _filteredBy.Select(Named));

    /// <summary>
    /// Gets the chosen rows, as counted from the first line the filter found, earliest first.
    /// Rows dropped to make room since they were chosen aren't among them.
    /// </summary>
    private static (long First, long Last)? ChosenRange()
    {
        if (_current < 0) return null;

        long first = Math.Max(Math.Min(_anchor, _current), RowBase);
        long last = Math.Min(Math.Max(_anchor, _current), RowBase + RowCount - 1);
        return first <= last ? (first, last) : null;
    }

    private static int Scale(int pixels) => (int)(pixels * _dpi / 96);
}
