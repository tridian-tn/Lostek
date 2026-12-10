using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Lostek.Native;

[assembly: DisableRuntimeMarshalling]

namespace Lostek;

internal static unsafe class Program
{
    private const nuint PollTimerId = 1;
    private const uint PollMilliseconds = 250;

    private static readonly LogView View = new();

    [STAThread]
    private static int Main(string[] args)
    {
        SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        nint instance = GetModuleHandleW(null);

        nint hwnd;
        fixed (char* className = "Lostek.Main")
        fixed (char* title = "Lostek")
        {
            // The SDK embeds the ApplicationIcon under the same id Windows uses for its default
            // application icon, so this finds ours.
            nint icon = LoadIconW(instance, (char*)IDI_APPLICATION);
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = instance,
                hIcon = icon,
                hIconSm = icon,
                hCursor = LoadCursorW(0, IDC_ARROW),
                lpszClassName = className,
            };
            if (RegisterClassExW(&wc) == 0) return 1;

            hwnd = CreateWindowExW(WS_EX_ACCEPTFILES, className, title, WS_OVERLAPPEDWINDOW | WS_VSCROLL,
                CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, 0, 0, instance, null);
        }

        if (hwnd == 0) return 1;

        AppMenu.Add(hwnd);
        if (args.Length > 0) View.Open(args[0]);
        ShowWindow(hwnd, SW_SHOWDEFAULT);
        SetTimer(hwnd, PollTimerId, PollMilliseconds, 0);

        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        return (int)msg.wParam;
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_CREATE:
                View.Attach(hwnd);
                return 0;
            case WM_PAINT:
                View.Paint();
                return 0;
            case WM_ERASEBKGND:
                // Paint covers every pixel, so erasing first would only add flicker.
                return 1;
            case WM_SIZE:
                View.Resize(LoWord(lParam), HiWord(lParam));
                return 0;
            case WM_TIMER:
                View.Poll();
                return 0;
            case WM_VSCROLL:
                View.OnScrollBar(LoWord(wParam));
                return 0;
            case WM_MOUSEWHEEL:
                View.OnWheel((short)HiWord(wParam));
                return 0;
            case WM_KEYDOWN:
                if (View.OnKey((int)wParam)) return 0;
                break;
            case WM_SYSKEYDOWN when wParam == 'Z':
                View.ToggleWrap();
                return 0;
            case WM_SYSCHAR when wParam is 'z' or 'Z':
                // Swallowed: left to the default handler, Alt+Z would beep for a menu with no Z.
                return 0;
            case WM_DROPFILES:
                View.OnDrop(wParam);
                return 0;
            case WM_DPICHANGED:
                var suggested = (RECT*)lParam;
                SetWindowPos(hwnd, 0, suggested->left, suggested->top, suggested->right - suggested->left,
                    suggested->bottom - suggested->top, SWP_NOZORDER | SWP_NOACTIVATE);
                View.OnDpiChanged((uint)HiWord(wParam));
                return 0;
            case WM_COMMAND:
                if (AppMenu.OnCommand(hwnd, (uint)LoWord(wParam), View)) return 0;
                break;
            case WM_INITMENUPOPUP:
                AppMenu.OnInitMenuPopup(wParam, View);
                return 0;
            case AppMenu.WM_UPDATE_CHECKED:
                AppMenu.OnUpdateChecked(hwnd);
                return 0;
            case WM_DESTROY:
                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }
}
