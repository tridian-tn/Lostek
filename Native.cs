using System.Runtime.InteropServices;

namespace Lostek;

/// <summary>
/// Hand-written Win32 bindings. Every signature is blittable, so with runtime marshalling
/// disabled these compile straight to native calls under NativeAOT.
/// </summary>
internal static unsafe class Native
{
    // Window styles and creation
    public const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    public const uint WS_VSCROLL = 0x00200000, WS_HSCROLL = 0x00100000;
    public const uint WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
    public const uint WS_EX_ACCEPTFILES = 0x00000010;
    public const int CW_USEDEFAULT = unchecked((int)0x80000000);
    public const int SW_SHOWNORMAL = 1, SW_SHOWMAXIMIZED = 3;
    public const uint STARTF_USESHOWWINDOW = 0x1, WPF_RESTORETOMAXIMIZED = 0x2;
    public const int SW_SHOWDEFAULT = 10;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public static readonly nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;
    public static readonly char* IDC_ARROW = (char*)32512;
    public static readonly char* IDC_HAND = (char*)32649;
    public static readonly char* IDC_APPSTARTING = (char*)32650;
    public static readonly char* IDC_SIZENS = (char*)32645;
    public static readonly char* IDC_WAIT = (char*)32514;

    // Messages
    public const uint WM_CREATE = 0x0001;
    public const uint WM_DESTROY = 0x0002;
    public const uint WM_MOVE = 0x0003;
    public const uint WM_SIZE = 0x0005;
    public const uint SIZE_RESTORED = 0, SIZE_MINIMIZED = 1, SIZE_MAXIMIZED = 2;
    public const uint WM_ENDSESSION = 0x0016;
    public const uint WM_EXITSIZEMOVE = 0x0232;
    public const uint WM_SETFOCUS = 0x0007;
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_MBUTTONUP = 0x0208;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_MOUSELEAVE = 0x02A3;
    public const uint WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_CONTEXTMENU = 0x007B, WM_CAPTURECHANGED = 0x0215;
    public const uint WM_SETCURSOR = 0x0020, WM_RBUTTONDOWN = 0x0204;
    public const int HTCLIENT = 1, MK_SHIFT = 0x0004;
    public const uint WM_CHAR = 0x0102, WM_SETFONT = 0x0030, EM_SETSEL = 0x00B1, EM_LIMITTEXT = 0x00C5, EN_CHANGE = 0x0300, ES_AUTOHSCROLL = 0x0080;
    public const int GWLP_WNDPROC = -4, SW_HIDE = 0, SW_SHOW = 5;
    public const uint CS_DBLCLKS = 0x0008, TPM_RIGHTBUTTON = 0x0002, TPM_BOTTOMALIGN = 0x0020, TPM_NONOTIFY = 0x0080, TPM_RETURNCMD = 0x0100, GMEM_MOVEABLE = 0x0002, CF_UNICODETEXT = 13;
    public const uint TME_LEAVE = 0x2;
    public const int PS_SOLID = 0;
    public const uint WM_PAINT = 0x000F;
    public const uint WM_ERASEBKGND = 0x0014;
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_TIMER = 0x0113;
    public const uint WM_HSCROLL = 0x0114;
    public const uint WM_VSCROLL = 0x0115;
    public const uint WM_MOUSEWHEEL = 0x020A;
    public const uint WM_MOUSEHWHEEL = 0x020E;
    public const uint WM_DROPFILES = 0x0233;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_SYSKEYDOWN = 0x0104;
    public const uint WM_SYSCHAR = 0x0106;
    public const uint WM_COMMAND = 0x0111;
    public const uint WM_INITMENUPOPUP = 0x0117;
    public const uint WM_APP = 0x8000;
    public const uint WM_COPYDATA = 0x004A;
    public const uint SMTO_BLOCK = 0x1, SMTO_ABORTIFHUNG = 0x2;
    public const int ERROR_ALREADY_EXISTS = 183, SW_RESTORE = 9;
    public const uint WAIT_OBJECT_0 = 0x0, WAIT_ABANDONED = 0x80;

    // Menus
    public const uint MF_STRING = 0x0, MF_UNCHECKED = 0x0, MF_CHECKED = 0x8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    public const uint MF_ENABLED = 0x0, MF_GRAYED = 0x1, MF_BYPOSITION = 0x400;
    public const int IDI_APPLICATION = 32512;

    // Scroll bar
    public const int SB_HORZ = 0, SB_VERT = 1;
    public const int SB_LINEUP = 0, SB_LINEDOWN = 1, SB_PAGEUP = 2, SB_PAGEDOWN = 3;
    public const int SB_LINELEFT = 0, SB_LINERIGHT = 1, SB_PAGELEFT = 2, SB_PAGERIGHT = 3, SB_LEFT = 6, SB_RIGHT = 7;
    public const int SB_THUMBPOSITION = 4, SB_THUMBTRACK = 5, SB_TOP = 6, SB_BOTTOM = 7, SB_ENDSCROLL = 8;
    public const uint SIF_RANGE = 0x1, SIF_PAGE = 0x2, SIF_POS = 0x4, SIF_DISABLENOSCROLL = 0x8, SIF_TRACKPOS = 0x10;

    // Keys
    public const int VK_CONTROL = 0x11;
    public const int VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23, VK_HOME = 0x24;
    public const int VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;
    public const int VK_TAB = 0x09, VK_SHIFT = 0x10;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_RETURN = 0x0D, VK_F3 = 0x72;

    // GDI
    public const uint ETO_OPAQUE = 0x2, ETO_CLIPPED = 0x4;
    public const uint DT_LEFT = 0x0, DT_CENTER = 0x1, DT_VCENTER = 0x4, DT_SINGLELINE = 0x20, DT_NOPREFIX = 0x800, DT_END_ELLIPSIS = 0x8000;
    public const int TRANSPARENT = 1, NULL_PEN = 8, COLOR_BTNFACE = 15, COLOR_WINDOW = 5;

    // The Settings window: its frame, its controls, and their messages.
    public const uint MUI_LANGUAGE_NAME = 0x8;
    public const int LOCALE_NAME_MAX_LENGTH = 85;
    public const uint WS_THICKFRAME = 0x00040000, WS_MAXIMIZEBOX = 0x00010000, WM_GETMINMAXINFO = 0x0024, MONITOR_DEFAULTTONEAREST = 2, MDT_EFFECTIVE_DPI = 0;
    public const uint WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_TABSTOP = 0x00010000, WS_GROUP = 0x00020000, WS_POPUP = 0x80000000;
    public const uint WS_EX_DLGMODALFRAME = 0x0001, WS_EX_CLIENTEDGE = 0x0200, WS_EX_CONTROLPARENT = 0x00010000;
    public const uint BS_PUSHBUTTON = 0x0, BS_DEFPUSHBUTTON = 0x1, BS_AUTOCHECKBOX = 0x3, CBS_DROPDOWNLIST = 0x3, ES_RIGHT = 0x2;
    public const uint SS_LEFT = 0x0, SS_CENTERIMAGE = 0x200, SS_ENDELLIPSIS = 0x4000;
    public const uint UDS_SETBUDDYINT = 0x2, UDS_ALIGNRIGHT = 0x4, UDS_AUTOBUDDY = 0x10, UDS_ARROWKEYS = 0x20, UDS_NOTHOUSANDS = 0x80;
    public const uint BM_GETCHECK = 0x00F0, BM_SETCHECK = 0x00F1, BST_CHECKED = 1, BN_CLICKED = 0;
    public const uint CB_ADDSTRING = 0x0143, CB_GETCURSEL = 0x0147, CB_SETCURSEL = 0x014E;
    public const uint UDM_SETRANGE32 = 0x046F, UDM_SETPOS32 = 0x0471, UDM_GETPOS32 = 0x0472;
    public const uint WM_CTLCOLORSTATIC = 0x0138, WM_CTLCOLORBTN = 0x0135, WM_NEXTDLGCTL = 0x0028;
    public const int IDOK = 1, IDCANCEL = 2;
    public const uint ICC_STANDARD_CLASSES = 0x4000, ICC_UPDOWN_CLASS = 0x10;
    // The Highlighting window: owner-drawn lists of rules and colours, and the colour dialog.
    public const uint WM_DRAWITEM = 0x002B, WM_MEASUREITEM = 0x002C;
    public const uint LBS_NOTIFY = 0x1, LBS_OWNERDRAWFIXED = 0x10, LBS_NOINTEGRALHEIGHT = 0x100, CBS_OWNERDRAWFIXED = 0x10, WS_BORDER = 0x00800000;
    public const uint LB_ADDSTRING = 0x0180, LB_RESETCONTENT = 0x0184, LB_SETCURSEL = 0x0186, LB_GETCURSEL = 0x0188, LBN_SELCHANGE = 1;
    public const uint CB_RESETCONTENT = 0x014B, CBN_SELCHANGE = 1;
    public const uint ODS_SELECTED = 0x1, ODS_DISABLED = 0x4, ODS_FOCUS = 0x10, ODS_COMBOBOXEDIT = 0x1000;
    public const uint BS_OWNERDRAW = 0xB, BS_PUSHLIKE = 0x1000, SS_OWNERDRAW = 0xD;
    public const int COLOR_WINDOWTEXT = 8, COLOR_HIGHLIGHT = 13, COLOR_HIGHLIGHTTEXT = 14, COLOR_GRAYTEXT = 17;
    public const uint CC_RGBINIT = 0x1, CC_FULLOPEN = 0x2;
    public const uint CF_SCREENFONTS = 0x1, CF_INITTOLOGFONTSTRUCT = 0x40, CF_LIMITSIZE = 0x2000, CF_NOVERTFONTS = 0x01000000, CF_NOSCRIPTSEL = 0x00800000;
    public const uint DEFAULT_PITCH = 0, FF_SWISS = 0x20;
    public const uint SRCCOPY = 0x00CC0020;
    public const uint DEFAULT_CHARSET = 1, CLEARTYPE_QUALITY = 5, FIXED_PITCH = 1, FF_MODERN = 0x30;

    // Dialogs
    public const uint MB_ICONERROR = 0x10, MB_ICONQUESTION = 0x20, MB_ICONINFORMATION = 0x40, MB_YESNO = 0x4, MB_DEFBUTTON2 = 0x100;
    public const int IDYES = 6;
    public const uint OFN_NOCHANGEDIR = 0x8, OFN_PATHMUSTEXIST = 0x800, OFN_FILEMUSTEXIST = 0x1000, OFN_EXPLORER = 0x80000, OFN_ALLOWMULTISELECT = 0x200, OFN_OVERWRITEPROMPT = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    public struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct LOGFONTW
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        public fixed char lfFaceName[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CHOOSEFONTW
    {
        public uint lStructSize;
        public nint hwndOwner;
        public nint hDC;
        public LOGFONTW* lpLogFont;
        public int iPointSize;
        public uint Flags;
        public uint rgbColors;
        public nint lCustData;
        public nint lpfnHook;
        public char* lpTemplateName;
        public nint hInstance;
        public char* lpszStyle;
        public ushort nFontType;
        public ushort ___MISSING_ALIGNMENT__;
        public int nSizeMin;
        public int nSizeMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct COPYDATASTRUCT
    {
        public nuint dwData;
        public uint cbData;
        public void* lpData;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct STARTUPINFOW
    {
        public uint cb;
        public nint lpReserved, lpDesktop, lpTitle;
        public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public ushort wShowWindow, cbReserved2;
        public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public uint length, flags, showCmd;
        public POINT ptMinPosition, ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CHOOSECOLORW
    {
        public uint lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public uint rgbResult;
        public uint* lpCustColors;
        public uint Flags;
        public nint lCustData;
        public nint lpfnHook;
        public char* lpTemplateName;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DRAWITEMSTRUCT
    {
        public uint CtlType;
        public uint CtlID;
        public uint itemID;
        public uint itemAction;
        public uint itemState;
        public nint hwndItem;
        public nint hDC;
        public RECT rcItem;
        public nuint itemData;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MEASUREITEMSTRUCT
    {
        public uint CtlType;
        public uint CtlID;
        public uint itemID;
        public uint itemWidth;
        public uint itemHeight;
        public nuint itemData;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INITCOMMONCONTROLSEX
    {
        public uint dwSize;
        public uint dwICC;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    public struct TRACKMOUSEEVENT
    {
        public uint cbSize;
        public uint dwFlags;
        public nint hwndTrack;
        public uint dwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PAINTSTRUCT
    {
        public nint hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        public fixed byte rgbReserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SCROLLINFO
    {
        public uint cbSize;
        public uint fMask;
        public int nMin;
        public int nMax;
        public uint nPage;
        public int nPos;
        public int nTrackPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TEXTMETRICW
    {
        public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading;
        public int tmAveCharWidth, tmMaxCharWidth, tmWeight, tmOverhang;
        public int tmDigitizedAspectX, tmDigitizedAspectY;
        public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar;
        public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OPENFILENAMEW
    {
        public uint lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public char* lpstrFilter;
        public char* lpstrCustomFilter;
        public uint nMaxCustFilter;
        public uint nFilterIndex;
        public char* lpstrFile;
        public uint nMaxFile;
        public char* lpstrFileTitle;
        public uint nMaxFileTitle;
        public char* lpstrInitialDir;
        public char* lpstrTitle;
        public uint Flags;
        public ushort nFileOffset;
        public ushort nFileExtension;
        public char* lpstrDefExt;
        public nint lCustData;
        public nint lpfnHook;
        public char* lpTemplateName;
        public void* pvReserved;
        public uint dwReserved;
        public uint FlagsEx;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BY_HANDLE_FILE_INFORMATION
    {
        public uint dwFileAttributes;
        public uint ftCreationLow, ftCreationHigh;
        public uint ftLastAccessLow, ftLastAccessHigh;
        public uint ftLastWriteLow, ftLastWriteHigh;
        public uint dwVolumeSerialNumber;
        public uint nFileSizeHigh, nFileSizeLow;
        public uint nNumberOfLinks;
        public uint nFileIndexHigh, nFileIndexLow;
    }

    // user32
    [DllImport("user32", ExactSpelling = true)] public static extern ushort RegisterClassExW(WNDCLASSEXW* wc);
    [DllImport("user32", ExactSpelling = true)] public static extern nint CreateWindowExW(uint exStyle, char* className, char* windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, void* param);
    [DllImport("user32", ExactSpelling = true)] public static extern int ShowWindow(nint hwnd, int cmdShow);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetMessageW(MSG* msg, nint hwnd, uint min, uint max);
    [DllImport("user32", ExactSpelling = true)] public static extern int TranslateMessage(MSG* msg);
    [DllImport("user32", ExactSpelling = true)] public static extern nint DispatchMessageW(MSG* msg);
    [DllImport("user32", ExactSpelling = true)] public static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32", ExactSpelling = true)] public static extern void PostQuitMessage(int exitCode);
    [DllImport("user32", ExactSpelling = true)] public static extern nint BeginPaint(nint hwnd, PAINTSTRUCT* ps);
    [DllImport("user32", ExactSpelling = true)] public static extern int EndPaint(nint hwnd, PAINTSTRUCT* ps);
    [DllImport("user32", ExactSpelling = true)] public static extern int InvalidateRect(nint hwnd, RECT* rect, int erase);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetClientRect(nint hwnd, RECT* rect);
    [DllImport("user32", ExactSpelling = true)] public static extern int SetScrollInfo(nint hwnd, int bar, SCROLLINFO* si, int redraw);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetScrollInfo(nint hwnd, int bar, SCROLLINFO* si);
    [DllImport("user32", ExactSpelling = true)] public static extern int ShowScrollBar(nint hwnd, int bar, int show);
    [DllImport("user32", ExactSpelling = true)] public static extern nuint SetTimer(nint hwnd, nuint id, uint elapse, nint timerFunc);
    [DllImport("user32", ExactSpelling = true)] public static extern nint LoadCursorW(nint instance, char* name);
    [DllImport("user32", ExactSpelling = true)] public static extern int SetWindowTextW(nint hwnd, char* text);
    [DllImport("user32", ExactSpelling = true)] public static extern int SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern int MessageBoxW(nint hwnd, char* text, char* caption, uint type);
    [DllImport("user32", ExactSpelling = true)] public static extern short GetKeyState(int key);
    [DllImport("user32", ExactSpelling = true)] public static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern int SetProcessDpiAwarenessContext(nint context);
    [DllImport("user32", ExactSpelling = true)] public static extern nint LoadIconW(nint instance, char* name);
    [DllImport("user32", ExactSpelling = true)] public static extern nint CreateMenu();
    [DllImport("user32", ExactSpelling = true)] public static extern nint CreatePopupMenu();
    [DllImport("user32", ExactSpelling = true)] public static extern int SetMenu(nint hwnd, nint menu);
    [DllImport("user32", ExactSpelling = true)] public static extern uint CheckMenuItem(nint menu, uint id, uint check);
    [DllImport("user32", ExactSpelling = true)] public static extern int EnableMenuItem(nint menu, uint id, uint enable);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetMenuItemCount(nint menu);
    [DllImport("user32", ExactSpelling = true)] public static extern int RemoveMenu(nint menu, uint position, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern int DeleteMenu(nint menu, uint position, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern int MoveWindow(nint hwnd, int x, int y, int width, int height, int repaint);
    [DllImport("user32", ExactSpelling = true)] public static extern nint SetFocus(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern uint GetSysColor(int index);
    [DllImport("user32", ExactSpelling = true)] public static extern int DrawTextW(nint hdc, char* text, int count, RECT* rect, uint format);
    [DllImport("user32", ExactSpelling = true)] public static extern int TrackMouseEvent(TRACKMOUSEEVENT* track);
    [DllImport("user32", ExactSpelling = true)] public static extern nint SetCapture(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32", ExactSpelling = true)] public static extern nint CallWindowProcW(nint proc, nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32", ExactSpelling = true)] public static extern nint SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetWindowTextW(nint hwnd, char* text, int max);
    [DllImport("user32", ExactSpelling = true)] public static extern nint GetFocus();
    [DllImport("user32", ExactSpelling = true)] public static extern int ReleaseCapture();
    [DllImport("user32", ExactSpelling = true)] public static extern nint GetCapture();
    [DllImport("user32", ExactSpelling = true)] public static extern int KillTimer(nint hwnd, nuint id);
    [DllImport("user32", ExactSpelling = true)] public static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, RECT* rect);
    [DllImport("user32", ExactSpelling = true)] public static extern int DestroyMenu(nint menu);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetCursorPos(POINT* point);
    [DllImport("user32", ExactSpelling = true)] public static extern int ClientToScreen(nint hwnd, POINT* point);
    [DllImport("user32", ExactSpelling = true)] public static extern nint SetCursor(nint cursor);
    [DllImport("user32", ExactSpelling = true)] public static extern int ScreenToClient(nint hwnd, POINT* point);
    [DllImport("user32", ExactSpelling = true)] public static extern int OpenClipboard(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern int EmptyClipboard();
    [DllImport("user32", ExactSpelling = true)] public static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32", ExactSpelling = true)] public static extern int CloseClipboard();
    [DllImport("user32", ExactSpelling = true)] public static extern int AppendMenuW(nint menu, uint flags, nuint id, char* text);
    [DllImport("user32", ExactSpelling = true)] public static extern int PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    // gdi32
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, char* face);
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int DeleteObject(nint obj);
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint CreateCompatibleBitmap(nint hdc, int width, int height);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int DeleteDC(nint hdc);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int BitBlt(nint dest, int x, int y, int width, int height, nint src, int srcX, int srcY, uint rop);
    [DllImport("gdi32", ExactSpelling = true)] public static extern uint SetTextColor(nint hdc, uint color);
    [DllImport("gdi32", ExactSpelling = true)] public static extern uint SetBkColor(nint hdc, uint color);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int ExtTextOutW(nint hdc, int x, int y, uint options, RECT* rect, char* text, uint count, int* dx);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int GetTextMetricsW(nint hdc, TEXTMETRICW* tm);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int GetTextExtentExPointW(nint hdc, char* text, int count, int maxExtent, int* fit, int* dx, SIZE* size);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int GetTextExtentPoint32W(nint hdc, char* text, int count, SIZE* size);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int Ellipse(nint hdc, int left, int top, int right, int bottom);
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint GetStockObject(int index);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int SetBkMode(nint hdc, int mode);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int SetViewportOrgEx(nint hdc, int x, int y, POINT* old);
    [DllImport("gdi32", ExactSpelling = true)] public static extern nint CreatePen(int style, int width, uint color);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int Polyline(nint hdc, POINT* points, int count);

    // shell32 / comdlg32 / kernel32
    [DllImport("shell32", ExactSpelling = true)] public static extern uint DragQueryFileW(nint drop, uint index, char* file, uint size);
    [DllImport("shell32", ExactSpelling = true)] public static extern void DragFinish(nint drop);
    [DllImport("shell32", ExactSpelling = true)] public static extern nint ShellExecuteW(nint hwnd, char* verb, char* file, char* parameters, char* directory, int showCommand);
    [DllImport("comdlg32", ExactSpelling = true)] public static extern int GetOpenFileNameW(OPENFILENAMEW* ofn);
    [DllImport("comdlg32", ExactSpelling = true)] public static extern int ChooseFontW(CHOOSEFONTW* choose);
    [DllImport("comdlg32", ExactSpelling = true)] public static extern int ChooseColorW(CHOOSECOLORW* choose);
    [DllImport("comctl32", ExactSpelling = true)] public static extern int InitCommonControlsEx(INITCOMMONCONTROLSEX* init);
    [DllImport("user32", ExactSpelling = true)] public static extern int EnableWindow(nint hwnd, int enable);
    [DllImport("user32", ExactSpelling = true)] public static extern int IsDialogMessageW(nint dialog, MSG* msg);
    [DllImport("user32", ExactSpelling = true)] public static extern int DestroyWindow(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetWindowRect(nint hwnd, RECT* rect);
    [DllImport("user32", ExactSpelling = true)] public static extern int AdjustWindowRectExForDpi(RECT* rect, uint style, int menu, uint exStyle, uint dpi);
    [DllImport("user32", ExactSpelling = true)] public static extern nint GetDlgItem(nint dialog, int id);
    [DllImport("user32", ExactSpelling = true)] public static extern nint GetSysColorBrush(int index);
    [DllImport("user32", ExactSpelling = true)] public static extern int SetForegroundWindow(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern int AllowSetForegroundWindow(uint processId);
    [DllImport("user32", ExactSpelling = true)] public static extern uint GetWindowThreadProcessId(nint hwnd, uint* processId);
    [DllImport("user32", ExactSpelling = true)] public static extern uint RegisterWindowMessageW(char* name);
    [DllImport("user32", ExactSpelling = true)] public static extern nint FindWindowExW(nint parent, nint after, char* className, char* title);
    [DllImport("user32", ExactSpelling = true)] public static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, nint* result);
    [DllImport("user32", ExactSpelling = true)] public static extern int IsWindowEnabled(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern nint GetLastActivePopup(nint hwnd);
    [DllImport("kernel32", ExactSpelling = true)] public static extern nint CreateMutexW(void* attributes, int initialOwner, char* name);
    [DllImport("kernel32", ExactSpelling = true)] public static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32", ExactSpelling = true)] public static extern int CloseHandle(nint handle);
    [DllImport("shell32", ExactSpelling = true)] public static extern int IsUserAnAdmin();
    [DllImport("user32", ExactSpelling = true)] public static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern nint MonitorFromRect(RECT* rect, uint flags);
    [DllImport("shcore", ExactSpelling = true)] public static extern int GetDpiForMonitor(nint monitor, uint type, uint* dpiX, uint* dpiY);
    [DllImport("user32", ExactSpelling = true)] public static extern int IsZoomed(nint hwnd);
    [DllImport("user32", ExactSpelling = true)] public static extern int IsIconic(nint hwnd);
    [DllImport("kernel32", ExactSpelling = true)] public static extern int GetUserPreferredUILanguages(uint flags, uint* count, char* buffer, uint* size);
    [DllImport("kernel32", ExactSpelling = true)] public static extern int GetUserDefaultLocaleName(char* name, int size);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetMonitorInfoW(nint monitor, MONITORINFO* info);
    [DllImport("comdlg32", ExactSpelling = true)] public static extern int GetSaveFileNameW(OPENFILENAMEW* ofn);
    [DllImport("kernel32", ExactSpelling = true)] public static extern nint GetModuleHandleW(char* name);
    [DllImport("kernel32", ExactSpelling = true)] public static extern void GetStartupInfoW(STARTUPINFOW* info);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetWindowPlacement(nint hwnd, WINDOWPLACEMENT* placement);
    [DllImport("user32", ExactSpelling = true)] public static extern int SetWindowPlacement(nint hwnd, WINDOWPLACEMENT* placement);
    [DllImport("kernel32", ExactSpelling = true)] public static extern int GetFileInformationByHandle(nint file, BY_HANDLE_FILE_INFORMATION* info);
    [DllImport("kernel32", ExactSpelling = true)] public static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32", ExactSpelling = true)] public static extern void* GlobalLock(nint memory);
    [DllImport("kernel32", ExactSpelling = true)] public static extern int GlobalUnlock(nint memory);
    [DllImport("kernel32", ExactSpelling = true)] public static extern nint GlobalFree(nint memory);

    // winhttp
    public const uint WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY = 4;
    public const uint WINHTTP_FLAG_SECURE = 0x00800000;
    public const uint WINHTTP_OPTION_DISABLE_FEATURE = 63;
    public const uint WINHTTP_DISABLE_REDIRECTS = 0x2;
    public const uint WINHTTP_QUERY_STATUS_CODE = 19, WINHTTP_QUERY_LOCATION = 33, WINHTTP_QUERY_FLAG_NUMBER = 0x20000000;

    [DllImport("winhttp", ExactSpelling = true)] public static extern nint WinHttpOpen(char* agent, uint accessType, char* proxy, char* bypass, uint flags);
    [DllImport("winhttp", ExactSpelling = true)] public static extern int WinHttpSetTimeouts(nint handle, int resolve, int connect, int send, int receive);
    [DllImport("winhttp", ExactSpelling = true)] public static extern nint WinHttpConnect(nint session, char* server, ushort port, uint reserved);
    [DllImport("winhttp", ExactSpelling = true)] public static extern nint WinHttpOpenRequest(nint connect, char* verb, char* path, char* version, char* referrer, char** acceptTypes, uint flags);
    [DllImport("winhttp", ExactSpelling = true)] public static extern int WinHttpSetOption(nint handle, uint option, void* buffer, uint length);
    [DllImport("winhttp", ExactSpelling = true)] public static extern int WinHttpSendRequest(nint request, char* headers, uint headersLength, void* optional, uint optionalLength, uint totalLength, nuint context);
    [DllImport("winhttp", ExactSpelling = true)] public static extern int WinHttpReceiveResponse(nint request, void* reserved);
    [DllImport("winhttp", ExactSpelling = true)] public static extern int WinHttpQueryHeaders(nint request, uint infoLevel, char* name, void* buffer, uint* length, uint* index);
    [DllImport("winhttp", ExactSpelling = true)] public static extern int WinHttpCloseHandle(nint handle);

    public static int LoWord(nint value) => (int)(value & 0xFFFF);

    public static int HiWord(nint value) => (int)((value >> 16) & 0xFFFF);
}
