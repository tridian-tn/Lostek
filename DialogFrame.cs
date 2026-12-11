using static Lostek.Native;

namespace Lostek;

/// <summary>
/// What the hand-built dialog windows (Settings and Highlighting) share: a frame sized for its
/// controls and centred over the main window, controls in the Windows UI font, and a modal
/// message loop that gives Tab, Enter and Esc their dialog meanings.
/// </summary>
internal sealed unsafe class DialogFrame
{
    private static readonly HashSet<string> Registered = [];

    public nint Hwnd { get; private set; }

    public nint Owner { get; private set; }

    /// <summary>
    /// Gets the font the controls use: Segoe UI, at the size Windows' own dialogs are.
    /// </summary>
    public nint Font { get; private set; }

    public uint Dpi { get; private set; } = 96;

    /// <summary>
    /// Gets whether it's open, and its message loop running.
    /// </summary>
    public bool IsOpen { get; private set; }

    // The smallest the window can be dragged to, outside measurements included, when it can be resized.
    private POINT _minimum;

    /// <summary>
    /// Makes the window, hidden, over its owner.
    /// </summary>
    /// <param name="owner">The main window, which it's centred over and disables while it's open</param>
    /// <param name="className">The window class's name, registered the first time</param>
    /// <param name="proc">The window procedure</param>
    /// <param name="title">The title</param>
    /// <param name="clientWidth">The inside's width, in pixels at 96 DPI</param>
    /// <param name="clientHeight">The inside's height, in pixels at 96 DPI</param>
    /// <param name="minimum">For a window that can be resized, the smallest its inside can be, in
    /// pixels at 96 DPI; null for one that can't</param>
    /// <returns>Whether it was made</returns>
    public bool Create(nint owner, string className, delegate* unmanaged<nint, uint, nint, nint, nint> proc, string title, int clientWidth, int clientHeight, (int Width, int Height)? minimum = null)
    {
        Owner = owner;
        Dpi = GetDpiForWindow(owner);
        nint instance = GetModuleHandleW(null);
        if (Registered.Count == 0)
        {
            var controls = new INITCOMMONCONTROLSEX { dwSize = (uint)sizeof(INITCOMMONCONTROLSEX), dwICC = ICC_STANDARD_CLASSES | ICC_UPDOWN_CLASS };
            InitCommonControlsEx(&controls);
        }

        if (!Registered.Contains(className))
        {
            fixed (char* name = className)
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = proc,
                    hInstance = instance,
                    hCursor = LoadCursorW(0, IDC_ARROW),
                    hbrBackground = COLOR_WINDOW + 1,
                    lpszClassName = name,
                };
                if (RegisterClassExW(&windowClass) == 0) return false;
            }

            Registered.Add(className);
        }

        if (Font != 0) DeleteObject(Font);
        fixed (char* face = "Segoe UI")
        {
            Font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        // Sized for the controls inside, but no bigger than the screen it's on, and centred over
        // the main window without hanging off that screen's edges.
        uint style = WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_CLIPCHILDREN | (minimum is null ? 0 : WS_THICKFRAME | WS_MAXIMIZEBOX);
        // The dialog frame keeps the title bar free of an icon, resizable or not.
        const uint exStyle = WS_EX_DLGMODALFRAME | WS_EX_CONTROLPARENT;
        var size = new RECT { right = Scale(clientWidth), bottom = Scale(clientHeight) };
        AdjustWindowRectExForDpi(&size, style, 0, exStyle, Dpi);
        int width = size.right - size.left, height = size.bottom - size.top;

        if (minimum is { } least)
        {
            var smallest = new RECT { right = Scale(least.Width), bottom = Scale(least.Height) };
            AdjustWindowRectExForDpi(&smallest, style, 0, exStyle, Dpi);
            _minimum = new POINT { x = smallest.right - smallest.left, y = smallest.bottom - smallest.top };
        }

        var monitor = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        GetMonitorInfoW(MonitorFromWindow(owner, MONITOR_DEFAULTTONEAREST), &monitor);
        var work = monitor.rcWork;
        width = Math.Min(width, work.right - work.left);
        height = Math.Min(height, work.bottom - work.top);

        RECT bounds;
        GetWindowRect(owner, &bounds);
        int x = Math.Clamp(bounds.left + (bounds.right - bounds.left - width) / 2, work.left, work.right - width);
        int y = Math.Clamp(bounds.top + (bounds.bottom - bounds.top - height) / 2, work.top, work.bottom - height);

        fixed (char* name = className)
        fixed (char* caption = title)
        {
            Hwnd = CreateWindowExW(exStyle, name, caption, style, x, y, width, height, owner, 0, instance, null);
        }

        return Hwnd != 0;
    }

    /// <summary>
    /// Shows the window and runs its message loop, with the owner disabled, until it's closed.
    /// </summary>
    public void Run()
    {
        EnableWindow(Owner, 0);
        ShowWindow(Hwnd, SW_SHOW);
        IsOpen = true;

        MSG msg;
        while (IsOpen)
        {
            int got = GetMessageW(&msg, 0, 0, 0);
            if (got <= 0)
            {
                // WM_QUIT belongs to the main loop: close, and pass it back.
                if (got == 0) PostQuitMessage((int)msg.wParam);
                Close();
                break;
            }

            if (IsDialogMessageW(Hwnd, &msg) != 0) continue;
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    /// <summary>
    /// Closes the window, giving the owner back the keyboard and mouse first, so it's the one that
    /// comes to the front.
    /// </summary>
    public void Close()
    {
        if (!IsOpen && Hwnd == 0) return;

        IsOpen = false;
        EnableWindow(Owner, 1);
        if (Hwnd != 0) DestroyWindow(Hwnd);
        Hwnd = 0;
        SetForegroundWindow(Owner);
    }

    /// <summary>
    /// Adds a control, in the dialog's font.
    /// </summary>
    /// <param name="kind">The control's window class, such as BUTTON</param>
    /// <param name="text">Its text, if any</param>
    /// <param name="style">Its styles, besides being a visible child</param>
    /// <param name="id">Its id, which its notifications carry</param>
    /// <param name="x">Where it goes, in pixels at 96 DPI</param>
    /// <param name="y">Where it goes, in pixels at 96 DPI</param>
    /// <param name="width">Its size, in pixels at 96 DPI</param>
    /// <param name="height">Its size, in pixels at 96 DPI</param>
    /// <param name="exStyle">Its extended styles</param>
    /// <returns>The control's window</returns>
    public nint Add(string kind, string? text, uint style, int id, int x, int y, int width, int height, uint exStyle = 0)
    {
        nint control;
        fixed (char* className = kind)
        fixed (char* caption = text)
        {
            control = CreateWindowExW(exStyle, className, text is null ? null : caption, WS_CHILD | WS_VISIBLE | style,
                Scale(x), Scale(y), Scale(width), Scale(height), Hwnd, id, GetModuleHandleW(null), null);
        }

        SendMessageW(control, WM_SETFONT, Font, 0);
        return control;
    }

    public nint Item(int id) => GetDlgItem(Hwnd, id);

    /// <summary>
    /// Moves the keyboard to a control, with a text box's text selected to type over. These
    /// windows aren't Windows' own dialogs, so WM_NEXTDLGCTL, which does this in those, does nothing.
    /// </summary>
    /// <param name="id">The control</param>
    public void Focus(int id)
    {
        nint control = Item(id);
        SetFocus(control);
        SendMessageW(control, EM_SETSEL, 0, -1);
    }

    /// <summary>
    /// Says something's wrong, over the dialog.
    /// </summary>
    public void Tell(string message)
    {
        fixed (char* text = message)
        fixed (char* caption = "Lostek")
        {
            MessageBoxW(Hwnd, text, caption, MB_ICONERROR);
        }
    }

    /// <summary>
    /// Answers WM_GETMINMAXINFO, so a window that can be resized can't be made too small for its controls.
    /// </summary>
    /// <param name="info">The message's lParam</param>
    public void Limit(nint info)
    {
        if (_minimum.x > 0) ((MINMAXINFO*)info)->ptMinTrackSize = _minimum;
    }

    /// <summary>
    /// Moves a control, in pixels at 96 DPI, as a window that can be resized lays itself out.
    /// </summary>
    public void Place(int id, int x, int y, int width, int height) =>
        MoveWindow(Item(id), Scale(x), Scale(y), Math.Max(0, Scale(width)), Math.Max(0, Scale(height)), 1);

    /// <summary>
    /// Gets the inside's size, in pixels at 96 DPI.
    /// </summary>
    public (int Width, int Height) ClientSize()
    {
        RECT client;
        GetClientRect(Hwnd, &client);
        return ((int)(client.right * 96L / Dpi), (int)(client.bottom * 96L / Dpi));
    }

    /// <summary>
    /// Answers WM_CTLCOLORSTATIC and WM_CTLCOLORBTN, so labels and tick boxes sit on the window's
    /// own background rather than grey patches.
    /// </summary>
    /// <param name="dc">The control's device context, from wParam</param>
    /// <returns>The brush to paint behind it</returns>
    public static nint Background(nint dc)
    {
        SetBkMode(dc, TRANSPARENT);
        return GetSysColorBrush(COLOR_WINDOW);
    }

    public int Scale(int pixels) => (int)(pixels * Dpi / 96);

    /// <summary>
    /// Measures the widest of some text in the dialogs' font, so labels can be given the room a
    /// translation needs rather than English's.
    /// </summary>
    /// <param name="texts">The text</param>
    /// <returns>The widest's width, in pixels at 96 DPI</returns>
    public static int Widest(params string[] texts)
    {
        nint dc = CreateCompatibleDC(0);
        nint font;
        fixed (char* face = "Segoe UI")
        {
            font = CreateFontW(-12, 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        nint old = SelectObject(dc, font);
        int widest = texts.Max(text => Chrome.TextWidth(dc, text));
        SelectObject(dc, old);
        DeleteObject(font);
        DeleteDC(dc);
        return widest;
    }
}
