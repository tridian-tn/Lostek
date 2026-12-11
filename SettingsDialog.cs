using System.Globalization;
using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// The Settings window: every setting in settings.txt as a control, with Windows' own font dialog
/// for the font. It writes only the settings that change, so the file's comments and anything
/// else in it stay as they were, and the file can still be edited by hand.
/// </summary>
/// <remarks>
/// It's modal: the main window's disabled while it's open, and it runs a message loop of its own,
/// which hands Tab, Enter and Esc to <c>IsDialogMessageW</c> so they work as they do in any dialog.
/// </remarks>
internal static unsafe class SettingsDialog
{
    private const int FontNameId = 10;
    private const int ChooseFontId = 11;
    private const int SpacingId = 20;
    private const int OffsetId = 22;
    private const int TabWidthId = 24;
    private const int TabsId = 30;
    private const int ToolbarId = 41;
    private const int RestoreId = 42;
    private const int EditFileId = 50;
    private const int ApplyId = 51;

    // The layout, in pixels at 96 DPI.
    private const int Margin = 12;
    private const int LabelWidth = 120;
    private const int FieldLeft = Margin + LabelWidth + 8;
    private const int RowHeight = 23;
    private const int RowGap = 8;
    private const int ButtonWidth = 80;
    private const int ClientWidth = 400;

    private static readonly TabPosition[] Positions = [TabPosition.Top, TabPosition.Bottom, TabPosition.Left, TabPosition.Right];

    private static nint _hwnd;
    private static nint _owner;
    private static nint _font;
    private static uint _dpi = 96;
    private static bool _open;
    private static bool _registered;
    private static Workspace _workspace = null!;
    private static Action _applied = null!;
    private static Action _editFile = null!;
    private static string _fontName = "";
    private static double _fontSize;

    /// <summary>
    /// Shows the window over the main one, and returns once it's closed.
    /// </summary>
    /// <param name="owner">The main window, disabled while this is open</param>
    /// <param name="workspace">Where the settings are</param>
    /// <param name="applied">Called once new settings have been written and read back, to take them in</param>
    /// <param name="editFile">Opens settings.txt in a text editor, for the Edit file button</param>
    public static void Show(nint owner, Workspace workspace, Action applied, Action editFile)
    {
        if (_open) return;

        _owner = owner;
        _workspace = workspace;
        _applied = applied;
        _editFile = editFile;
        _dpi = GetDpiForWindow(owner);
        if (!Create()) return;

        EnableWindow(owner, 0);
        ShowWindow(_hwnd, SW_SHOW);
        _open = true;

        MSG msg;
        while (_open)
        {
            int got = GetMessageW(&msg, 0, 0, 0);
            if (got <= 0)
            {
                // WM_QUIT belongs to the main loop: close, and pass it back.
                if (got == 0) PostQuitMessage((int)msg.wParam);
                Close();
                break;
            }

            if (IsDialogMessageW(_hwnd, &msg) != 0) continue;
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    private static bool Create()
    {
        nint instance = GetModuleHandleW(null);
        if (!_registered)
        {
            var controls = new INITCOMMONCONTROLSEX { dwSize = (uint)sizeof(INITCOMMONCONTROLSEX), dwICC = ICC_STANDARD_CLASSES | ICC_UPDOWN_CLASS };
            InitCommonControlsEx(&controls);

            fixed (char* name = "Lostek.Settings")
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &Proc,
                    hInstance = instance,
                    hCursor = LoadCursorW(0, IDC_ARROW),
                    hbrBackground = COLOR_WINDOW + 1,
                    lpszClassName = name,
                };
                if (RegisterClassExW(&windowClass) == 0) return false;
            }

            _registered = true;
        }

        if (_font != 0) DeleteObject(_font);
        fixed (char* face = "Segoe UI")
        {
            _font = CreateFontW(-Scale(12), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
        }

        // Sized for the controls inside, then centred over the main window.
        const uint style = WS_POPUP | WS_CAPTION | WS_SYSMENU;
        const uint exStyle = WS_EX_DLGMODALFRAME | WS_EX_CONTROLPARENT;
        var size = new RECT { right = Scale(ClientWidth), bottom = Scale(ButtonsTop + RowHeight + Margin) };
        AdjustWindowRectExForDpi(&size, style, 0, exStyle, _dpi);
        int width = size.right - size.left, height = size.bottom - size.top;
        RECT owner;
        GetWindowRect(_owner, &owner);
        int x = owner.left + (owner.right - owner.left - width) / 2;
        int y = owner.top + (owner.bottom - owner.top - height) / 2;

        fixed (char* name = "Lostek.Settings")
        fixed (char* title = "Settings")
        {
            _hwnd = CreateWindowExW(exStyle, name, title, style, x, y, width, height, _owner, 0, instance, null);
        }

        if (_hwnd == 0) return false;
        AddControls(instance);
        return true;
    }

    private const int ButtonsTop = Margin + 7 * (RowHeight + RowGap) + 12;

    private static void AddControls(nint instance)
    {
        var values = _workspace.Settings.Values;
        _fontName = values.Font;
        _fontSize = values.FontSize;

        int row = Margin;
        Label("Font:", row);
        Add("STATIC", FontLabel(), SS_LEFT | SS_CENTERIMAGE | SS_ENDELLIPSIS, FontNameId, FieldLeft, row, ClientWidth - FieldLeft - Margin - ButtonWidth - 8, RowHeight);
        Add("BUTTON", "Choose...", BS_PUSHBUTTON | WS_TABSTOP, ChooseFontId, ClientWidth - Margin - ButtonWidth, row, ButtonWidth, RowHeight);

        row += RowHeight + RowGap;
        Number("Line spacing:", "pixels added, -10 to 40", SpacingId, row, values.LineSpacing, -10, 40);
        row += RowHeight + RowGap;
        Number("Text offset:", "pixels lower, -10 to 40", OffsetId, row, values.TextOffset, -10, 40);
        row += RowHeight + RowGap;
        Number("Tab width:", "columns, 1 to 16", TabWidthId, row, values.TabWidth, 1, 16);

        row += RowHeight + RowGap;
        Label("Tabs go along the:", row);
        // A drop-down list's height is how far it drops, not how tall the box is.
        nint tabs = Add("COMBOBOX", null, CBS_DROPDOWNLIST | WS_TABSTOP | WS_VSCROLL, TabsId, FieldLeft, row, 110, RowHeight * 6);
        foreach (string name in (ReadOnlySpan<string>)["Top", "Bottom", "Left side", "Right side"])
        {
            fixed (char* text = name)
            {
                SendMessageW(tabs, CB_ADDSTRING, 0, (nint)text);
            }
        }

        SendMessageW(tabs, CB_SETCURSEL, Array.IndexOf(Positions, values.Tabs), 0);

        row += RowHeight + RowGap;
        Check("Show the toolbar", ToolbarId, row, values.Toolbar);
        row += RowHeight + RowGap;
        Check("Reopen the tabs that were open last time", RestoreId, row, values.RestoreSession);

        int top = ButtonsTop;
        Add("BUTTON", "Edit file...", BS_PUSHBUTTON | WS_TABSTOP, EditFileId, Margin, top, ButtonWidth, RowHeight);
        int right = ClientWidth - Margin;
        Add("BUTTON", "Apply", BS_PUSHBUTTON | WS_TABSTOP, ApplyId, right - ButtonWidth, top, ButtonWidth, RowHeight);
        Add("BUTTON", "Cancel", BS_PUSHBUTTON | WS_TABSTOP, IDCANCEL, right - 2 * ButtonWidth - 6, top, ButtonWidth, RowHeight);
        Add("BUTTON", "OK", BS_DEFPUSHBUTTON | WS_TABSTOP, IDOK, right - 3 * ButtonWidth - 12, top, ButtonWidth, RowHeight);

        // The first control to type into, as a dialog would.
        SetFocus(GetDlgItem(_hwnd, ChooseFontId));
    }

    private static void Label(string text, int top) => Add("STATIC", text, SS_LEFT | SS_CENTERIMAGE, 0, Margin, top, LabelWidth, RowHeight);

    /// <summary>
    /// Adds a whole number setting: a label, a box with up and down arrows kept within its range,
    /// and a note after it saying what it's in.
    /// </summary>
    private static void Number(string label, string note, int id, int top, int value, int min, int max)
    {
        const int boxWidth = 64;
        Label(label, top);
        Add("EDIT", value.ToString(CultureInfo.InvariantCulture), ES_RIGHT | ES_AUTOHSCROLL | WS_TABSTOP, id, FieldLeft, top, boxWidth, RowHeight, WS_EX_CLIENTEDGE);

        // Made straight after its box, so it takes the box as its buddy and sits at its right edge.
        nint arrows = Add("msctls_updown32", null, UDS_AUTOBUDDY | UDS_SETBUDDYINT | UDS_ALIGNRIGHT | UDS_ARROWKEYS | UDS_NOTHOUSANDS, id + 1, 0, 0, 0, 0);
        SendMessageW(arrows, UDM_SETRANGE32, min, max);
        SendMessageW(arrows, UDM_SETPOS32, 0, value);

        Add("STATIC", note, SS_LEFT | SS_CENTERIMAGE | SS_ENDELLIPSIS, 0, FieldLeft + boxWidth + 8, top, ClientWidth - FieldLeft - boxWidth - 8 - Margin, RowHeight);
    }

    private static void Check(string text, int id, int top, bool ticked)
    {
        nint box = Add("BUTTON", text, BS_AUTOCHECKBOX | WS_TABSTOP, id, Margin, top, ClientWidth - 2 * Margin, RowHeight);
        SendMessageW(box, BM_SETCHECK, ticked ? (nint)BST_CHECKED : 0, 0);
    }

    /// <summary>
    /// Adds a control, in the window's font.
    /// </summary>
    /// <returns>The control's window</returns>
    private static nint Add(string kind, string? text, uint style, int id, int x, int y, int width, int height, uint exStyle = 0)
    {
        nint control;
        fixed (char* className = kind)
        fixed (char* caption = text)
        {
            control = CreateWindowExW(exStyle, className, text is null ? null : caption, WS_CHILD | WS_VISIBLE | style,
                Scale(x), Scale(y), Scale(width), Scale(height), _hwnd, id, GetModuleHandleW(null), null);
        }

        SendMessageW(control, WM_SETFONT, _font, 0);
        return control;
    }

    [UnmanagedCallersOnly]
    private static nint Proc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_COMMAND when HiWord(wParam) == (int)BN_CLICKED || lParam == 0:
                switch (LoWord(wParam))
                {
                    case IDOK:
                        if (Apply()) Close();
                        return 0;
                    case IDCANCEL:
                        Close();
                        return 0;
                    case ApplyId:
                        Apply();
                        return 0;
                    case ChooseFontId:
                        PickFont();
                        return 0;
                    case EditFileId:
                        Close();
                        _editFile();
                        return 0;
                }

                break;
            case WM_CLOSE:
                Close();
                return 0;
            case WM_CTLCOLORSTATIC:
            case WM_CTLCOLORBTN:
                // Labels and tick boxes on the window's own background, rather than grey patches.
                SetBkMode(wParam, TRANSPARENT);
                return GetSysColorBrush(COLOR_WINDOW);
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Asks for a font with Windows' font dialog, starting from the one chosen so far.
    /// </summary>
    private static void PickFont()
    {
        var logFont = new LOGFONTW { lfHeight = -(int)Math.Round(_fontSize * _dpi / 72), lfWeight = 400 };
        _fontName.AsSpan(0, Math.Min(_fontName.Length, 31)).CopyTo(new Span<char>(logFont.lfFaceName, 32));

        var choose = new CHOOSEFONTW
        {
            lStructSize = (uint)sizeof(CHOOSEFONTW),
            hwndOwner = _hwnd,
            lpLogFont = &logFont,
            iPointSize = (int)Math.Round(_fontSize * 10),
            Flags = CF_SCREENFONTS | CF_INITTOLOGFONTSTRUCT | CF_LIMITSIZE | CF_NOVERTFONTS | CF_NOSCRIPTSEL,
            nSizeMin = 6,
            nSizeMax = 72,
        };
        if (ChooseFontW(&choose) == 0) return;

        _fontName = new string(logFont.lfFaceName);
        _fontSize = Math.Clamp(choose.iPointSize / 10.0, 6, 72);
        fixed (char* text = FontLabel())
        {
            SetWindowTextW(GetDlgItem(_hwnd, FontNameId), text);
        }
    }

    private static string FontLabel() => $"{_fontName}, {_fontSize.ToString("0.#", CultureInfo.InvariantCulture)} pt";

    /// <summary>
    /// Writes the settings that have changed to the file, and has the window take them in.
    /// </summary>
    /// <returns>False if something typed couldn't be used, or the file couldn't be written, which it's said</returns>
    private static bool Apply()
    {
        var current = _workspace.Settings.Values;
        if (!Whole(SpacingId, "Line spacing", -10, 40, out int spacing)
            || !Whole(OffsetId, "Text offset", -10, 40, out int offset)
            || !Whole(TabWidthId, "Tab width", 1, 16, out int tabWidth))
        {
            return false;
        }

        int tabs = (int)SendMessageW(GetDlgItem(_hwnd, TabsId), CB_GETCURSEL, 0, 0);
        var wanted = current with
        {
            Font = _fontName,
            FontSize = _fontSize,
            LineSpacing = spacing,
            TextOffset = offset,
            TabWidth = tabWidth,
            Tabs = tabs >= 0 && tabs < Positions.Length ? Positions[tabs] : current.Tabs,
            Toolbar = Ticked(ToolbarId),
            RestoreSession = Ticked(RestoreId),
        };

        var changes = Settings.Changes(current, wanted);
        if (changes.Count == 0) return true;

        if (_workspace.Settings.SetValues(changes) is { } error)
        {
            Tell($"Can't save the settings to {_workspace.Settings.Path}\n\n{error}");
            return false;
        }

        _applied();
        return true;
    }

    /// <summary>
    /// Reads a whole number box, saying what's wrong and going back to it if it isn't one in range.
    /// </summary>
    private static bool Whole(int id, string name, int min, int max, out int value)
    {
        int failed = 0;
        value = (int)SendMessageW(GetDlgItem(_hwnd, id + 1), UDM_GETPOS32, 0, (nint)(&failed));
        if (failed == 0) return true;

        Tell($"{name} has to be a whole number from {min} to {max}.");
        nint box = GetDlgItem(_hwnd, id);
        SendMessageW(_hwnd, WM_NEXTDLGCTL, box, 1);
        return false;
    }

    private static bool Ticked(int id) => SendMessageW(GetDlgItem(_hwnd, id), BM_GETCHECK, 0, 0) == BST_CHECKED;

    private static void Tell(string message)
    {
        fixed (char* text = message)
        fixed (char* caption = "Lostek")
        {
            MessageBoxW(_hwnd, text, caption, MB_ICONERROR);
        }
    }

    /// <summary>
    /// Closes the window, giving the main window back the keyboard and mouse first, so it's the one
    /// that comes to the front.
    /// </summary>
    private static void Close()
    {
        if (!_open && _hwnd == 0) return;

        _open = false;
        EnableWindow(_owner, 1);
        if (_hwnd != 0) DestroyWindow(_hwnd);
        _hwnd = 0;
        SetForegroundWindow(_owner);
    }

    private static int Scale(int pixels) => (int)(pixels * _dpi / 96);
}
