using System.Text;
using System.Text.Unicode;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// The scrolling text view. Its position is a byte offset (the start of the top line), not a
/// line number, so it never has to count the lines in the file. The scroll bar maps straight
/// onto byte offsets for the same reason.
/// </summary>
internal sealed unsafe class LogView
{
    private const int ScrollRange = 1 << 20;
    private const int ViewBytes = 256 * 1024;
    private const int MaxLineBytes = 16 * 1024;
    private const int MaxLineChars = 4096;
    private const int TabWidth = 4;
    private const int Margin = 4;
    private const int WheelDeltaPerLine = 40;
    private const int FontPoints = 10;
    private const uint DefaultFore = 0x000000;
    private const uint DefaultBack = 0xFFFFFF;
    private const uint HintFore = 0x808080;

    private readonly byte[] _view = new byte[ViewBytes];
    private readonly char[] _decoded = new char[MaxLineBytes];
    private readonly char[] _expanded = new char[MaxLineChars];
    private readonly HighlightRules _rules = new(HighlightRules.DefaultPath);

    private nint _hwnd;
    private nint _font;
    private int _lineHeight = 16;
    private int _width;
    private int _height;
    private int _wheel;
    private bool _thumbTracking;

    private LogFile? _file;
    private long _top;
    private bool _follow = true;
    private long _visibleBytes;
    private uint _scrollPage;
    private string? _title;

    private int VisibleLines => Math.Max(1, _height / _lineHeight);

    public void Attach(nint hwnd)
    {
        _hwnd = hwnd;
        CreateFont(GetDpiForWindow(hwnd));
    }

    /// <summary>
    /// Opens a file and jumps to its end, following it.
    /// </summary>
    /// <param name="path">The file to open</param>
    public void Open(string path)
    {
        LogFile file;
        try
        {
            file = new LogFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            fixed (char* text = $"Can't open {path}\n\n{e.Message}")
            fixed (char* caption = "Lostek")
            {
                MessageBoxW(_hwnd, text, caption, MB_ICONERROR);
            }

            return;
        }

        _file?.Dispose();
        _file = file;
        _follow = true;
        _top = TailTop();
        Changed();
    }

    /// <summary>
    /// Called on the poll timer: picks up growth, truncation and rotation, and edits to the highlight rules.
    /// </summary>
    public void Poll()
    {
        if (_rules.ReloadIfChanged()) Changed();
        if (_file is null) return;

        try
        {
            long before = _file.Length;
            bool rotated = _file.ReopenIfReplaced();
            long after = _file.Refresh();
            if (!rotated && after == before) return;

            if (_follow) _top = TailTop();
            else if (rotated || after < before) _top = 0;
        }
        catch (IOException)
        {
            return;
        }

        Changed();
    }

    public void Resize(int width, int height)
    {
        _width = width;
        _height = height;
        if (_follow) _top = TailTop();
        Changed();
    }

    public void OnDpiChanged(uint dpi)
    {
        CreateFont(dpi);
        if (_follow) _top = TailTop();
        Changed();
    }

    /// <summary>
    /// Handles a key press.
    /// </summary>
    /// <param name="key">The virtual key code</param>
    /// <returns>True if the key was one of ours</returns>
    public bool OnKey(int key)
    {
        bool control = GetKeyState(VK_CONTROL) < 0;
        switch (key)
        {
            case VK_UP: ScrollBy(-1); return true;
            case VK_DOWN: ScrollBy(1); return true;
            case VK_PRIOR: ScrollBy(-Math.Max(1, VisibleLines - 1)); return true;
            case VK_NEXT: ScrollBy(Math.Max(1, VisibleLines - 1)); return true;
            case VK_HOME: GoTop(); return true;
            case VK_END: GoTail(); return true;
            case 'O' when control: ShowOpenDialog(); return true;
            case 'H' when control: EditRules(); return true;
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

    public void OnScrollBar(int code)
    {
        switch (code)
        {
            case SB_LINEUP: ScrollBy(-1); break;
            case SB_LINEDOWN: ScrollBy(1); break;
            case SB_PAGEUP: ScrollBy(-Math.Max(1, VisibleLines - 1)); break;
            case SB_PAGEDOWN: ScrollBy(Math.Max(1, VisibleLines - 1)); break;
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

    public void OnDrop(nint drop)
    {
        char* path = stackalloc char[1024];
        uint length = DragQueryFileW(drop, 0, path, 1024);
        DragFinish(drop);
        if (length > 0) Open(new string(path, 0, (int)length));
    }

    public void Paint()
    {
        PAINTSTRUCT ps;
        nint screen = BeginPaint(_hwnd, &ps);

        // Draw into a bitmap and copy it across in one go, so a fast-moving log doesn't flicker.
        int width = Math.Max(1, _width);
        int height = Math.Max(1, _height);
        nint dc = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, width, height);
        nint oldBitmap = SelectObject(dc, bitmap);
        nint oldFont = SelectObject(dc, _font);

        int y = _file is null ? DrawHint(dc) : DrawLines(dc);
        FillBelow(dc, y);

        BitBlt(screen, 0, 0, width, height, dc, 0, 0, SRCCOPY);
        SelectObject(dc, oldFont);
        SelectObject(dc, oldBitmap);
        DeleteObject(bitmap);
        DeleteDC(dc);
        EndPaint(_hwnd, &ps);

        // The thumb size depends on how many bytes fit on screen, which is only known now.
        if (PageSize() != _scrollPage) UpdateScrollBar();
    }

    private int DrawLines(nint dc)
    {
        int read;
        try
        {
            read = _file!.Read(_top, _view);
        }
        catch (IOException)
        {
            read = 0;
        }

        var data = _view.AsSpan(0, read);
        int y = 0;
        int position = 0;
        while (y < _height && position < read)
        {
            int newline = data[position..].IndexOf((byte)'\n');
            int end = newline < 0 ? read : position + newline;
            var line = data[position..end];
            if (line.Length > 0 && line[^1] == (byte)'\r') line = line[..^1];

            DrawLine(dc, y, line);
            y += _lineHeight;
            position = newline < 0 ? read : end + 1;
        }

        _visibleBytes = position;
        return y;
    }

    private void DrawLine(nint dc, int y, ReadOnlySpan<byte> line)
    {
        uint fore = DefaultFore, back = DefaultBack;
        foreach (var rule in _rules.Rules)
        {
            if (rule.Matches(line))
            {
                fore = rule.Fore ?? DefaultFore;
                back = rule.Back ?? DefaultBack;
                break;
            }
        }

        int count = Decode(line);
        SetTextColor(dc, fore);
        SetBkColor(dc, back);
        var rect = new RECT { left = 0, top = y, right = _width, bottom = y + _lineHeight };
        fixed (char* text = _expanded)
        {
            ExtTextOutW(dc, Margin, y, ETO_OPAQUE | ETO_CLIPPED, &rect, text, (uint)count, null);
        }
    }

    private int DrawHint(nint dc)
    {
        SetTextColor(dc, HintFore);
        SetBkColor(dc, DefaultBack);
        var rect = new RECT { left = 0, top = 0, right = _width, bottom = _lineHeight };
        fixed (char* text = "Drop a log file here, or press Ctrl+O to open one.")
        {
            ExtTextOutW(dc, Margin, 0, ETO_OPAQUE | ETO_CLIPPED, &rect, text, 50, null);
        }

        return _lineHeight;
    }

    private void FillBelow(nint dc, int y)
    {
        if (y >= _height) return;
        SetBkColor(dc, DefaultBack);
        var rect = new RECT { left = 0, top = y, right = _width, bottom = _height };
        ExtTextOutW(dc, 0, 0, ETO_OPAQUE, &rect, null, 0, null);
    }

    /// <summary>
    /// Turns one line's bytes into display characters in <see cref="_expanded"/>. Lines that
    /// aren't valid UTF-8 are taken as Latin-1, which suits old ANSI logs better than a row of
    /// replacement characters.
    /// </summary>
    /// <param name="line">The line's bytes, without its line ending</param>
    /// <returns>The number of characters to draw</returns>
    private int Decode(ReadOnlySpan<byte> line)
    {
        if (line.Length > MaxLineBytes)
        {
            // Cut on a character boundary so a long UTF-8 line doesn't stop being valid UTF-8.
            int cut = MaxLineBytes;
            while (cut > 0 && (line[cut] & 0xC0) == 0x80) cut--;
            line = line[..cut];
        }

        int decoded = Utf8.IsValid(line)
            ? Encoding.UTF8.GetChars(line, _decoded)
            : Encoding.Latin1.GetChars(line, _decoded);

        int column = 0;
        for (int i = 0; i < decoded && column < MaxLineChars; i++)
        {
            char c = _decoded[i];
            if (c != '\t')
            {
                _expanded[column++] = c;
                continue;
            }

            int spaces = TabWidth - column % TabWidth;
            while (spaces-- > 0 && column < MaxLineChars) _expanded[column++] = ' ';
        }

        return column;
    }

    private void ScrollBy(int lines)
    {
        if (_file is null || lines == 0) return;

        if (lines < 0)
        {
            _follow = false;
            _top = _file.LinesBack(_top, -lines);
        }
        else
        {
            long tail = TailTop();
            long next = _file.LinesForward(_top, lines);
            _top = next < 0 || next >= tail ? tail : next;

            // Scrolling down onto the last screenful picks the tail back up.
            _follow = _top == tail;
        }

        Changed();
    }

    private void GoTop()
    {
        _follow = false;
        _top = 0;
        Changed();
    }

    private void GoTail()
    {
        _follow = true;
        _top = TailTop();
        Changed();
    }

    private void JumpTo(int scrollPosition)
    {
        if (_file is null) return;

        long offset = (long)((double)scrollPosition / ScrollRange * _file.Length);
        long tail = TailTop();
        _top = Math.Min(_file.LineStartAt(offset), tail);
        _follow = _top == tail;
        Changed();
    }

    private long TailTop() => _file?.TailStart(VisibleLines) ?? 0;

    private void Changed()
    {
        UpdateScrollBar();
        UpdateTitle();
        InvalidateRect(_hwnd, null, 0);
    }

    private uint PageSize()
    {
        long length = _file?.Length ?? 0;
        if (length == 0) return 0;
        return (uint)Math.Clamp(_visibleBytes * ScrollRange / length, 1, ScrollRange);
    }

    private void UpdateScrollBar()
    {
        long length = _file?.Length ?? 0;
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
    }

    private void UpdateTitle()
    {
        string title = _file is null
            ? "Lostek"
            : $"{Path.GetFileName(_file.Path)} ({FormatSize(_file.Length)}){(_follow ? " - following" : "")} - {Path.GetDirectoryName(_file.Path)} - Lostek";
        if (_rules.BadLines > 0) title = $"[{_rules.BadLines} unreadable highlight rule(s), Ctrl+H to fix] {title}";
        if (title == _title) return;

        _title = title;
        fixed (char* text = title)
        {
            SetWindowTextW(_hwnd, text);
        }
    }

    private void ShowOpenDialog()
    {
        const int size = 1024;
        char* path = stackalloc char[size];
        path[0] = '\0';

        fixed (char* filter = "Log files (*.log;*.txt)\0*.log;*.txt\0All files (*.*)\0*.*\0\0")
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = _hwnd,
                lpstrFilter = filter,
                lpstrFile = path,
                nMaxFile = size,
                Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR,
            };
            if (GetOpenFileNameW(&ofn) != 0) Open(new string(path));
        }
    }

    /// <summary>
    /// Opens the highlight rules in whatever edits .txt files. There's no settings screen:
    /// saving the file is enough, because <see cref="Poll"/> notices and reloads it.
    /// </summary>
    private void EditRules()
    {
        fixed (char* verb = "open")
        fixed (char* file = _rules.Path)
        {
            ShellExecuteW(_hwnd, verb, file, null, null, SW_SHOWNORMAL);
        }
    }

    private void CreateFont(uint dpi)
    {
        if (_font != 0) DeleteObject(_font);

        int height = -(int)(FontPoints * dpi / 72);
        fixed (char* face = "Consolas")
        {
            _font = CreateFontW(height, 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, face);
        }

        nint dc = CreateCompatibleDC(0);
        nint old = SelectObject(dc, _font);
        TEXTMETRICW tm;
        GetTextMetricsW(dc, &tm);
        SelectObject(dc, old);
        DeleteDC(dc);
        _lineHeight = Math.Max(1, tm.tmHeight);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0.0} KB",
        _ => $"{bytes} bytes",
    };
}
