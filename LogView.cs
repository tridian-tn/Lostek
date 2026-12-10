using System.Text;
using System.Text.Unicode;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// The scrolling text view. Its position is a byte offset (the start of the top line), not a
/// line number, so it never has to count the lines in the file. The scroll bar maps straight
/// onto byte offsets for the same reason.
/// </summary>
/// <remarks>
/// With wrapping on, one line can take several rows, so the position also says how many of the
/// top line's rows are scrolled off the top. Rows are only ever worked out for the lines near
/// what's on screen, never for the whole file.
/// </remarks>
internal sealed unsafe class LogView
{
    private const int ScrollRange = 1 << 20;
    private const int ViewBytes = 256 * 1024;
    private const int MaxLineBytes = 16 * 1024;
    private const int MaxLineChars = 4096;
    private const int Margin = 4;
    private const int WheelDeltaPerLine = 40;
    private const int VK_OEM_COMMA = 0xBC;
    private const uint DefaultFore = 0x000000;
    private const uint DefaultBack = 0xFFFFFF;
    private const uint HintFore = 0x808080;
    private const char ByteOrderMark = (char)0xFEFF;

    private readonly byte[] _view = new byte[ViewBytes];
    private readonly char[] _decoded = new char[MaxLineBytes];
    private readonly char[] _expanded = new char[MaxLineChars];
    private readonly HighlightRules _rules = new();
    private readonly Settings _settings = new();

    private nint _hwnd;
    private uint _dpi = 96;
    private nint _font;
    private nint _measureDc;
    private int _averageCharWidth = 8;
    private int _lineHeight = 16;
    private int _width;
    private int _height;
    private int _wheel;
    private bool _thumbTracking;

    private LogFile? _file;
    private long _top;
    private int _topRow;
    private bool _follow = true;
    private long _visibleBytes;
    private uint _scrollPage;
    private string? _title;

    private int VisibleRows => Math.Max(1, _height / _lineHeight);

    private bool Wrap => _settings.Values.Wrap;

    /// <summary>
    /// Gets or sets where the view is: the top line's start, and how many of its rows are above the
    /// window. The row is always 0 with wrapping off.
    /// </summary>
    private (long Line, int Row) Position
    {
        get => (_top, _topRow);
        set => (_top, _topRow) = value;
    }

    public void Attach(nint hwnd)
    {
        _hwnd = hwnd;
        _dpi = GetDpiForWindow(hwnd);
        CreateFont();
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
        Position = TailPosition();
        Changed();
    }

    /// <summary>
    /// Called on the poll timer: picks up growth, truncation and rotation, and edits to the
    /// highlight rules and settings.
    /// </summary>
    public void Poll()
    {
        if (_rules.ReloadIfChanged()) Changed();
        if (_settings.ReloadIfChanged()) Relayout();
        if (_file is null) return;

        try
        {
            long before = _file.Length;
            bool rotated = _file.ReopenIfReplaced();
            long after = _file.Refresh();
            if (!rotated && after == before) return;

            if (_follow) Position = TailPosition();
            else if (rotated || after < before) Position = (0, 0);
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
        KeepPosition();
        Changed();
    }

    public void OnDpiChanged(uint dpi)
    {
        _dpi = dpi;
        Relayout();
    }

    /// <summary>
    /// Remakes the font and works out the line height again, after the settings or the DPI change.
    /// </summary>
    private void Relayout()
    {
        CreateFont();
        KeepPosition();
        Changed();
    }

    /// <summary>
    /// Puts the view back where it should be after the rows have changed shape (a resize, a new
    /// font, wrapping turned on or off): on the tail if following, and otherwise on the same line,
    /// no further into it than it now has rows.
    /// </summary>
    private void KeepPosition()
    {
        if (_follow) Position = TailPosition();
        else _topRow = Math.Min(_topRow, RowsAt(_top) - 1);
    }

    /// <summary>
    /// Turns wrapping on or off, and saves the choice in the settings file.
    /// </summary>
    public void ToggleWrap()
    {
        _settings.SetWrap(!Wrap);
        Relayout();
    }

    /// <summary>
    /// Gets whether long lines are wrapped.
    /// </summary>
    public bool IsWrapping => Wrap;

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
            case VK_PRIOR: ScrollBy(-Math.Max(1, VisibleRows - 1)); return true;
            case VK_NEXT: ScrollBy(Math.Max(1, VisibleRows - 1)); return true;
            case VK_HOME: GoTop(); return true;
            case VK_END: GoTail(); return true;
            case 'O' when control: ShowOpenDialog(); return true;
            case 'H' when control: EditRules(); return true;
            case VK_OEM_COMMA when control: EditSettings(); return true;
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
        var file = _file!;
        int read;
        try
        {
            read = file.Read(_top, _view);
        }
        catch (IOException)
        {
            read = 0;
        }

        var data = _view.AsSpan(0, read);
        int unit = file.UnitSize;
        int y = 0;
        int position = 0;
        int skipRows = _topRow;
        while (y < _height && position < read)
        {
            int newline = file.IndexOfNewline(data[position..]);
            int end = newline < 0 ? read : position + newline;

            y = DrawLine(dc, y, data[position..end], skipRows);
            skipRows = 0;
            position = newline < 0 ? read : end + unit;
        }

        _visibleBytes = position;
        return y;
    }

    /// <summary>
    /// Draws one line, as one row or, wrapping, as many as it takes.
    /// </summary>
    /// <param name="dc">Where to draw</param>
    /// <param name="y">Where the line's first drawn row goes</param>
    /// <param name="bytes">The line's bytes, without its newline</param>
    /// <param name="skipRows">How many of its rows are scrolled off the top</param>
    /// <returns>Where the next line goes</returns>
    private int DrawLine(nint dc, int y, ReadOnlySpan<byte> bytes, int skipRows)
    {
        var line = Decode(bytes);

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

        int count = ExpandTabs(line);
        SetTextColor(dc, fore);
        SetBkColor(dc, back);

        var text = _expanded.AsSpan(0, count);
        int offset = _settings.Values.TextOffset;
        int start = 0;
        int row = 0;
        fixed (char* chars = _expanded)
        {
            do
            {
                int end = Wrap ? Wrapping.RowEnd(text, start, Fit(text, start)) : count;
                if (row++ >= skipRows)
                {
                    var rect = new RECT { left = 0, top = y, right = _width, bottom = y + _lineHeight };
                    ExtTextOutW(dc, Margin, y + offset, ETO_OPAQUE | ETO_CLIPPED, &rect, chars + start, (uint)(end - start), null);
                    y += _lineHeight;
                }

                start = end;
            }
            while (start < count && y < _height);
        }

        return y;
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
        int width = Math.Max(1, _width - 2 * Margin);

        // No row holds more than this, even of the narrowest characters, so there's no need to
        // measure the rest of a long line every row.
        int most = Math.Min(text.Length - start, width / Math.Max(1, _averageCharWidth / 3) + 1);

        int fit;
        SIZE size;
        fixed (char* chars = text)
        {
            GetTextExtentExPointW(_measureDc, chars + start, most, width, &fit, null, &size);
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
        if (!Wrap || _file is null) return 1;

        int read;
        try
        {
            // Lines past this are cut short for display anyway, so there's no need to read more.
            read = _file.Read(lineStart, _view.AsSpan(0, MaxLineBytes + 4));
        }
        catch (IOException)
        {
            return 1;
        }

        var bytes = _view.AsSpan(0, read);
        int newline = _file.IndexOfNewline(bytes);
        if (newline >= 0) bytes = bytes[..newline];

        var text = _expanded.AsSpan(0, ExpandTabs(Decode(bytes)));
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

    private int DrawHint(nint dc)
    {
        SetTextColor(dc, HintFore);
        SetBkColor(dc, DefaultBack);
        var rect = new RECT { left = 0, top = 0, right = _width, bottom = _lineHeight };
        fixed (char* text = "Drop a log file here, or press Ctrl+O to open one.")
        {
            ExtTextOutW(dc, Margin, _settings.Values.TextOffset, ETO_OPAQUE | ETO_CLIPPED, &rect, text, 50, null);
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
    /// Turns one line's bytes into text in <see cref="_decoded"/>, in the file's encoding.
    /// UTF-8 lines that aren't valid UTF-8 are taken as Latin-1, which suits old ANSI logs better
    /// than a row of replacement characters.
    /// </summary>
    /// <param name="bytes">The line's bytes, without its newline</param>
    /// <returns>The line's text, without a byte-order mark or carriage return</returns>
    private ReadOnlySpan<char> Decode(ReadOnlySpan<byte> bytes)
    {
        var encoding = _file!.Encoding;
        if (bytes.Length > MaxLineBytes)
        {
            // Cut on a character boundary so a long UTF-8 line doesn't stop being valid UTF-8.
            int cut = MaxLineBytes;
            if (encoding == TextEncoding.Utf8)
            {
                while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
            }

            bytes = bytes[..cut];
        }

        int count = encoding switch
        {
            TextEncoding.Utf16LittleEndian => Encoding.Unicode.GetChars(bytes, _decoded),
            TextEncoding.Utf16BigEndian => Encoding.BigEndianUnicode.GetChars(bytes, _decoded),
            _ when Utf8.IsValid(bytes) => Encoding.UTF8.GetChars(bytes, _decoded),
            _ => Encoding.Latin1.GetChars(bytes, _decoded),
        };

        var line = _decoded.AsSpan(0, count);
        if (line.Length > 0 && line[0] == ByteOrderMark) line = line[1..];
        if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
        return line;
    }

    /// <summary>
    /// Copies a line into <see cref="_expanded"/> ready to draw, with tabs turned into spaces and
    /// nulls into spaces (GDI would draw them as boxes).
    /// </summary>
    /// <param name="line">The decoded line</param>
    /// <returns>The number of characters to draw</returns>
    private int ExpandTabs(ReadOnlySpan<char> line)
    {
        int tabWidth = _settings.Values.TabWidth;
        int column = 0;
        for (int i = 0; i < line.Length && column < MaxLineChars; i++)
        {
            char c = line[i];
            if (c != '\t')
            {
                _expanded[column++] = c == '\0' ? ' ' : c;
                continue;
            }

            int spaces = tabWidth - column % tabWidth;
            while (spaces-- > 0 && column < MaxLineChars) _expanded[column++] = ' ';
        }

        return column;
    }

    /// <summary>
    /// Scrolls by whole rows: lines with wrapping off, and rows within lines with it on.
    /// </summary>
    /// <param name="rows">How many rows, negative for up</param>
    private void ScrollBy(int rows)
    {
        if (_file is null || rows == 0) return;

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
            _top = _file!.LinesBack(_top, 1);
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

            long next = _file!.LinesForward(_top, 1);
            if (next < 0) break;
            Position = (next, 0);
        }
    }

    private static bool IsBefore((long Line, int Row) a, (long Line, int Row) b) => a.Line < b.Line || (a.Line == b.Line && a.Row < b.Row);

    /// <summary>
    /// Gets whether the view is following the end of the file.
    /// </summary>
    public bool Following => _follow;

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

    private void GoTail()
    {
        _follow = true;
        Position = TailPosition();
        Changed();
    }

    private void JumpTo(int scrollPosition)
    {
        if (_file is null) return;

        long offset = (long)((double)scrollPosition / ScrollRange * _file.Length);
        var tail = TailPosition();
        Position = (_file.LineStartAt(offset), 0);
        if (!IsBefore(Position, tail)) Position = tail;
        _follow = Position == tail;
        Changed();
    }

    /// <summary>
    /// Works out where the view goes to show the end of the file, with the last row at the bottom
    /// of the window.
    /// </summary>
    /// <returns>The top line and row</returns>
    private (long Line, int Row) TailPosition()
    {
        if (_file is null) return (0, 0);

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
            : $"{Path.GetFileName(_file.Path)} ({FormatSize(_file.Length)}{EncodingLabel(_file.Encoding)}){(_follow ? " - following" : "")} - {Path.GetDirectoryName(_file.Path)} - Lostek";
        string? problems = (_rules.BadLines, _settings.BadLines) switch
        {
            (0, 0) => null,
            (int rules, 0) => $"{rules} unreadable line(s) in highlight.txt",
            (0, int settings) => $"{settings} unreadable line(s) in settings.txt",
            (int rules, int settings) => $"unreadable lines: {rules} in highlight.txt, {settings} in settings.txt",
        };
        if (problems is not null) title = $"[{problems}] {title}";
        if (title == _title) return;

        _title = title;
        fixed (char* text = title)
        {
            SetWindowTextW(_hwnd, text);
        }
    }

    public void ShowOpenDialog()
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

    public void EditRules() => Edit(_rules);

    public void EditSettings() => Edit(_settings);

    /// <summary>
    /// Opens a config file in whatever edits .txt files. There's no settings screen: saving the
    /// file is enough, because <see cref="Poll"/> notices and reloads it.
    /// </summary>
    private void Edit(ConfigFile config)
    {
        fixed (char* verb = "open")
        fixed (char* file = config.Path)
        {
            ShellExecuteW(_hwnd, verb, file, null, null, SW_SHOWNORMAL);
        }
    }

    /// <summary>
    /// Makes the font from the settings, and selects it into the device context that wrapping
    /// measures with. That DC lives as long as the view, so measuring a row costs no setup.
    /// </summary>
    private void CreateFont()
    {
        var settings = _settings.Values;
        int height = -(int)Math.Round(settings.FontSize * _dpi / 72);
        nint font;
        fixed (char* face = settings.Font)
        {
            font = CreateFontW(height, 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, face);
        }

        // The new font goes into the DC before the old one's deleted: a font that's selected
        // somewhere can't be.
        if (_measureDc == 0) _measureDc = CreateCompatibleDC(0);
        SelectObject(_measureDc, font);
        if (_font != 0) DeleteObject(_font);
        _font = font;

        TEXTMETRICW tm;
        GetTextMetricsW(_measureDc, &tm);
        _lineHeight = Math.Max(1, tm.tmHeight + settings.LineSpacing);
        _averageCharWidth = Math.Max(1, tm.tmAveCharWidth);
    }

    private static string EncodingLabel(TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf16LittleEndian => ", UTF-16 LE",
        TextEncoding.Utf16BigEndian => ", UTF-16 BE",
        _ => "",
    };

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0.0} KB",
        _ => $"{bytes} bytes",
    };
}
