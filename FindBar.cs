using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What's under the mouse on the Find bar.
/// </summary>
internal enum FindItem
{
    None,
    Saved,
    MatchCase,
    Regex,
    Filter,
    Previous,
    Next,
    Close,
}

/// <summary>
/// The Find bar along the bottom of the window: a text box (Windows' own EDIT control), a menu of
/// saved searches, Match case, Regex and Filter toggles, Previous and Next, a status message and a close button, drawn by hand
/// around the box like the toolbar.
/// </summary>
/// <remarks>
/// It finds as you type, starting from the current match, so adding letters narrows down where
/// you are rather than jumping about. Searches run on a background thread with a file handle of
/// their own; each one gets a number, a newer search cancels an older one, and only the latest
/// one's result is used.
/// </remarks>
internal static unsafe class FindBar
{
    /// <summary>
    /// Posted by the search thread when it's done.
    /// </summary>
    public const uint WM_FIND_DONE = WM_APP + 2;

    /// <summary>
    /// Posted by the search thread now and then, with how far it's got.
    /// </summary>
    public const uint WM_FIND_PROGRESS = WM_APP + 3;

    private const int EditId = 600;
    private static string SavedLabel => Strings.FindSaved;
    private const uint ErrorText = 0x2020C0;
    private const uint StatusText = 0x606060;
    private const uint ProgressMilliseconds = 200;

    private static nint _frame;
    private static nint _edit;
    private static nint _editProc;
    private static nint _font;
    private static nint _tickPen;
    private static uint _dpi = 96;
    private static Workspace _workspace = null!;
    private static Func<LogView?> _active = null!;
    private static Action _relayout = null!;
    private static Action _focusView = null!;

    private static bool _matchCase;
    private static bool _regex;
    private static string _status = "";
    private static bool _statusIsError;
    private static TextPos _origin;

    private static (FindItem Item, TabBounds Bounds)[] _items = [];
    private static TabBounds _box;

    // The search running, if any: its number, the tab it's for, and its answer once it's in.
    private static int _generation;
    private static LogView? _searchTab;
    private static bool _searchForward;
    private static SearchHit? _result;
    private static readonly object ResultLock = new();

    public static bool Visible { get; private set; }

    /// <summary>
    /// Gets where the bar is in the window's client area; empty when it's hidden.
    /// </summary>
    public static RECT Bounds { get; private set; }

    public static FindItem Hovered { get; set; }

    /// <summary>
    /// Creates the text box, hidden, and remembers what the bar needs from the window.
    /// </summary>
    public static void Create(nint frame, nint instance, Workspace workspace, Func<LogView?> active, Action relayout, Action focusView)
    {
        _frame = frame;
        _workspace = workspace;
        _active = active;
        _relayout = relayout;
        _focusView = focusView;

        fixed (char* edit = "EDIT")
        {
            _edit = CreateWindowExW(0, edit, null, WS_CHILD | ES_AUTOHSCROLL, 0, 0, 0, 0, frame, EditId, instance, null);
        }

        // Its own keys first: Enter, Esc and F3 mean something here that they don't to a text box.
        _editProc = SetWindowLongPtrW(_edit, GWLP_WNDPROC, (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&EditProc);
    }

    public static void SetDpi(uint dpi)
    {
        _dpi = dpi;
        if (_font != 0) DeleteObject(_font);
        if (_tickPen != 0) DeleteObject(_tickPen);
        fixed (char* face = "Segoe UI")
        {
            _font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        _tickPen = CreatePen(PS_SOLID, Math.Max(1, Scale(2)), 0xFFFFFF);
        if (_edit != 0) SendMessageW(_edit, WM_SETFONT, _font, 1);
    }

    /// <summary>
    /// Says whether a WM_COMMAND came from the bar's text box changing.
    /// </summary>
    public static bool IsTextChange(nint wParam, nint lParam) => lParam == _edit && HiWord(wParam) == (int)EN_CHANGE;

    /// <summary>
    /// Places the bar along the bottom of the client area, and its text box within it.
    /// </summary>
    /// <param name="width">The client area's width</param>
    /// <param name="bottom">The client area's bottom</param>
    /// <returns>Its height, for what goes above it</returns>
    public static int Arrange(int width, int bottom)
    {
        if (!Visible)
        {
            Bounds = default;
            _items = [];
            return 0;
        }

        int height = Scale(36);
        int top = bottom - height;
        Bounds = new RECT { left = 0, top = top, right = width, bottom = bottom };

        // In the bar's own coordinates, from its top left.
        int margin = Scale(6);
        _box = new TabBounds(margin, Scale(6), margin + Scale(260), height - Scale(6));

        nint dc = CreateCompatibleDC(0);
        nint old = SelectObject(dc, _font);
        var items = new List<(FindItem, TabBounds)>();
        int x = _box.Right + Scale(8);
        foreach (var (item, label, toggle) in new[] { (FindItem.Saved, SavedLabel, false), (FindItem.MatchCase, Strings.MatchCase, true), (FindItem.Regex, Strings.FindRegex, true), (FindItem.Filter, Strings.FindFilter, true), (FindItem.Previous, Strings.FindPrevious, false), (FindItem.Next, Strings.FindNext, false) })
        {
            int w = Chrome.TextWidth(dc, label) + Scale(toggle ? 36 : 20);
            items.Add((item, new TabBounds(x, Scale(4), x + w, height - Scale(4))));
            x += w + Scale(2);
        }

        SelectObject(dc, old);
        DeleteDC(dc);

        int close = Scale(30);
        items.Add((FindItem.Close, new TabBounds(width - close - Scale(4), Scale(4), width - Scale(4), height - Scale(4))));
        _items = [.. items];

        // The text box sits inside the drawn box, clear of its border.
        int inset = Scale(4);
        int editHeight = Math.Max(1, _box.Bottom - _box.Top - 2 * inset + Scale(2));
        MoveWindow(_edit, _box.Left + inset, top + (height - editHeight) / 2, _box.Right - _box.Left - 2 * inset, editHeight, 1);
        return height;
    }

    public static FindItem HitTest(int x, int y)
    {
        x -= Bounds.left;
        y -= Bounds.top;
        foreach (var (item, bounds) in _items)
        {
            if (bounds.Contains(x, y)) return item;
        }

        return FindItem.None;
    }

    /// <summary>
    /// Draws the bar into a device context the size of the bar.
    /// </summary>
    public static void Draw(nint dc)
    {
        int width = Bounds.right - Bounds.left;
        int height = Bounds.bottom - Bounds.top;
        Chrome.Fill(dc, 0, 0, width, height, Chrome.BarBack);
        Chrome.Fill(dc, 0, 0, width, 1, Chrome.Divider);
        Chrome.Fill(dc, _box.Left, _box.Top, _box.Right, _box.Bottom, 0xFFFFFF);
        Chrome.Outline(dc, _box.Left, _box.Top, _box.Right, _box.Bottom, _statusIsError ? ErrorText : Chrome.BoxBorder);

        nint oldFont = SelectObject(dc, _font);
        SetBkMode(dc, TRANSPARENT);
        int statusLeft = _box.Right;
        int statusRight = width;
        foreach (var (item, b) in _items)
        {
            if (item == Hovered) Chrome.Fill(dc, b.Left, b.Top, b.Right, b.Bottom, Chrome.HoverBack);
            switch (item)
            {
                case FindItem.MatchCase or FindItem.Regex or FindItem.Filter:
                    int size = Scale(13);
                    var (ticked, label) = item switch
                    {
                        FindItem.MatchCase => (_matchCase, Strings.MatchCase),
                        FindItem.Regex => (_regex, Strings.FindRegex),
                        _ => (FilterPane.Visible, Strings.FindFilter),
                    };
                    Chrome.TickBox(dc, b.Left + Scale(10), (b.Top + b.Bottom - size) / 2, size, ticked, true, _tickPen);
                    Chrome.Label(dc, label, b.Left + Scale(29), b.Top, b.Right, b.Bottom, Chrome.Text);
                    break;
                case FindItem.Saved:
                    Chrome.Label(dc, SavedLabel, b.Left, b.Top, b.Right, b.Bottom, Chrome.Text, centred: true);
                    break;
                case FindItem.Previous or FindItem.Next:
                    Chrome.Label(dc, item == FindItem.Previous ? Strings.FindPrevious : Strings.FindNext, b.Left, b.Top, b.Right, b.Bottom, Chrome.Text, centred: true);
                    statusLeft = b.Right;
                    break;
                case FindItem.Close:
                    Chrome.Label(dc, "×", b.Left, b.Top, b.Right, b.Bottom, Chrome.Text, centred: true);
                    statusRight = b.Left;
                    break;
            }
        }

        Chrome.Label(dc, _status, statusLeft + Scale(10), 0, statusRight - Scale(6), height, _statusIsError ? ErrorText : StatusText);
        SelectObject(dc, oldFont);
    }

    public static void Click(FindItem item)
    {
        switch (item)
        {
            case FindItem.MatchCase:
                _matchCase = !_matchCase;
                OnTextChanged();
                break;
            case FindItem.Regex:
                _regex = !_regex;
                OnTextChanged();
                break;
            case FindItem.Saved: ShowSavedSearches(); break;
            case FindItem.Filter: MainWindow.ToggleFilter(); break;
            case FindItem.Previous: Find(forward: false); break;
            case FindItem.Next: Find(forward: true); break;
            case FindItem.Close: Close(); break;
        }

        if (item != FindItem.Close && Visible) SetFocus(_edit);
    }

    /// <summary>
    /// Gets what the bar's searching for, with the filter pane's Exclude, as a search to save;
    /// null while the bar's closed or its box is empty.
    /// </summary>
    public static SavedSearch? CurrentSearch
    {
        get
        {
            string text = Visible ? GetText() : "";
            return text.Length == 0 ? null : new SavedSearch(text, text, _matchCase, _regex, FilterPane.Exclude);
        }
    }

    /// <summary>
    /// Searches for a saved search: its text and options in the bar, opening it if need be, and
    /// its Exclude in the filter pane.
    /// </summary>
    /// <param name="search">The search</param>
    public static void Use(SavedSearch search)
    {
        _matchCase = search.MatchCase;
        _regex = search.Regex;
        FilterPane.Exclude = search.Exclude;
        if (!Visible) Open();

        // Changing the text searches again by itself; setting the same text may not.
        bool same = GetText() == search.Pattern;
        SetText(search.Pattern);
        if (same) OnTextChanged();

        SetFocus(_edit);
        SendMessageW(_edit, EM_SETSEL, 0, -1);
    }

    /// <summary>
    /// Shows the saved searches above the Saved button.
    /// </summary>
    private static void ShowSavedSearches()
    {
        foreach (var (item, bounds) in _items)
        {
            if (item != FindItem.Saved) continue;

            var at = new POINT { x = Bounds.left + bounds.Left, y = Bounds.top + bounds.Top };
            ClientToScreen(_frame, &at);
            AppMenu.ShowSavedSearches(_frame, at.x, at.y);
            return;
        }
    }

    /// <summary>
    /// Opens the bar, or moves to it if it's open already, with its text selected to type over.
    /// A short selection on one line is taken as what to look for, as in most editors.
    /// </summary>
    public static void Open()
    {
        var tab = _active();
        if (tab?.SelectionRange is { } range && range.Start.Line == range.End.Line && tab.SelectedText(200) is { Length: > 0 } selected)
        {
            SetText(selected);
        }

        _origin = tab?.SelectionRange?.Start ?? tab?.TopPosition ?? default;
        if (!Visible)
        {
            Visible = true;
            ShowWindow(_edit, SW_SHOW);
            _relayout();
            OnTextChanged();
        }

        SetFocus(_edit);
        SendMessageW(_edit, EM_SETSEL, 0, -1);
    }

    public static void Close()
    {
        if (!Visible) return;

        Visible = false;
        Cancel();
        _workspace.Matcher = null;
        ShowWindow(_edit, SW_HIDE);
        _relayout();
        _focusView();
    }

    /// <summary>
    /// Finds the next match after the current one, or the previous one before it, from the
    /// selection if there is one and from the top of the view if not. F3 opens the bar first if
    /// it's closed.
    /// </summary>
    /// <param name="forward">Next, or previous</param>
    public static void Find(bool forward)
    {
        if (!Visible) Open();
        if (_active() is not { } tab || Current() is not { } matcher) return;

        var range = tab.SelectionRange;
        var from = forward ? range?.End ?? tab.TopPosition : range?.Start ?? tab.TopPosition;
        Start(tab, matcher, from, forward);
    }

    /// <summary>
    /// Searches again as the text or a toggle changes, from where the last match started.
    /// </summary>
    public static void OnTextChanged()
    {
        Cancel();
        var matcher = Current();
        _workspace.Matcher = matcher;
        FilterPane.MatcherChanged(matcher);
        InvalidateRect(_frame, null, 0);
        _active()?.Redraw();
        if (matcher is null || _active() is not { } active) return;

        Start(active, matcher, _origin, forward: true);
    }

    /// <summary>
    /// Forgets the last search when another tab comes on show, and starts afresh from its top.
    /// </summary>
    public static void TabChanged()
    {
        Cancel();
        _origin = _active()?.TopPosition ?? default;
        SetStatus("", false);
    }

    /// <summary>
    /// Takes a finished search's answer, if it's still the latest search and its tab's on show.
    /// </summary>
    public static void OnSearchDone(nint generation)
    {
        if (generation != Volatile.Read(ref _generation) || _searchTab is not { } tab || tab != _active()) return;

        SearchHit? result;
        lock (ResultLock) result = _result;
        if (result is not { } hit)
        {
            SetStatus(Strings.FindNotFound, false);
            return;
        }

        tab.Select(hit.Start, hit.End);
        tab.Reveal(hit.Start, hit.End);
        _origin = hit.Start;
        SetStatus(hit.Wrapped ? (_searchForward ? Strings.FindWentRoundToTop : Strings.FindWentRoundToBottom) : "", false);
    }

    public static void OnProgress(nint generation, nint percent)
    {
        if (generation == Volatile.Read(ref _generation)) SetStatus(string.Format(Strings.FindSearching, percent), false);
    }

    /// <summary>
    /// Makes a matcher from what's in the box, saying what's wrong if it's a broken regex.
    /// </summary>
    private static Matcher? Current()
    {
        var matcher = Matcher.Create(GetText(), _regex, _matchCase, out string? error);
        if (error is not null) SetStatus(error, true);
        else if (_statusIsError) SetStatus("", false);
        if (matcher is null && error is null) SetStatus("", false);
        return matcher;
    }

    /// <summary>
    /// Starts a search on a thread of its own, cancelling any that's running.
    /// </summary>
    private static void Start(LogView tab, Matcher matcher, TextPos from, bool forward)
    {
        int generation = Interlocked.Increment(ref _generation);
        _searchTab = tab;
        _searchForward = forward;
        lock (ResultLock) _result = null;
        if (!_statusIsError) SetStatus("", false);

        string path = tab.Path;
        var encoding = tab.ChosenEncoding;
        var carriageReturnLines = tab.CarriageReturnLines;
        var thread = new Thread(() =>
        {
            SearchHit? hit = null;
            try
            {
                using var file = new LogFile(path, encoding, carriageReturnLines);
                long length = Math.Max(1, file.Length);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var search = new TextSearch(
                    file,
                    matcher,
                    cancelled: () => Volatile.Read(ref _generation) != generation,
                    progress: scanned =>
                    {
                        if (clock.ElapsedMilliseconds < ProgressMilliseconds) return;
                        clock.Restart();
                        PostMessageW(_frame, WM_FIND_PROGRESS, generation, (nint)Math.Min(99, scanned * 100 / length));
                    });
                hit = forward ? search.Forward(from) : search.Backward(from);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Taken as not found: the file's gone, or can't be read just now.
            }

            if (Volatile.Read(ref _generation) != generation) return;
            lock (ResultLock) _result = hit;
            PostMessageW(_frame, WM_FIND_DONE, generation, 0);
        })
        {
            IsBackground = true,
            Name = "Find",
        };
        thread.Start();
    }

    private static void Cancel() => Interlocked.Increment(ref _generation);

    private static void SetStatus(string status, bool error)
    {
        if (status == _status && error == _statusIsError) return;

        _status = status;
        _statusIsError = error;
        var bounds = Bounds;
        InvalidateRect(_frame, &bounds, 0);
    }

    private static string GetText()
    {
        int length = GetWindowTextLengthW(_edit);
        if (length == 0) return "";

        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            int read = GetWindowTextW(_edit, p, buffer.Length);
            return new string(p, 0, read);
        }
    }

    private static void SetText(string text)
    {
        fixed (char* p = text)
        {
            SetWindowTextW(_edit, p);
        }
    }

    [UnmanagedCallersOnly]
    private static nint EditProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            return OnEditMessage(hwnd, msg, wParam, lParam);
        }
        catch (Exception e)
        {
            Unexpected.Report(e);
            return CallWindowProcW(_editProc, hwnd, msg, wParam, lParam);
        }
    }

    private static nint OnEditMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        bool shift = GetKeyState(VK_SHIFT) < 0;
        bool control = GetKeyState(VK_CONTROL) < 0;
        switch (msg)
        {
            case WM_KEYDOWN when wParam is VK_RETURN or VK_F3:
                Find(forward: !shift);
                return 0;
            case WM_KEYDOWN when wParam == VK_ESCAPE:
                Close();
                return 0;
            case WM_KEYDOWN when control && wParam is 'A' or 'F':
                SendMessageW(hwnd, EM_SETSEL, 0, -1);
                return 0;
            case WM_CHAR when wParam is '\r' or (char)0x1B or (char)0x01 or (char)0x06:
                // Already handled as keys; left alone, a text box beeps at Enter, Esc, Ctrl+A and Ctrl+F.
                return 0;
        }

        return CallWindowProcW(_editProc, hwnd, msg, wParam, lParam);
    }

    private static int Scale(int pixels) => (int)(pixels * _dpi / 96);
}
