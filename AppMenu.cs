using static Lostek.Native;

namespace Lostek;

/// <summary>
/// Lostek's own entries in the window's system menu (right-click the title bar, or Alt+Space).
/// There's no menu bar to keep the view uncluttered, so this is where the occasional things live.
/// </summary>
internal static unsafe class AppMenu
{
    /// <summary>
    /// Posted by the update check's thread when it has an answer.
    /// </summary>
    public const uint WM_UPDATE_CHECKED = WM_APP + 1;

    // The low four bits of a WM_SYSCOMMAND id belong to Windows, so these are multiples of 16.
    private const uint EditRulesId = 0x10;
    private const uint CheckUpdatesId = 0x20;
    private const uint AboutId = 0x30;

    private static UpdateResult? _result;
    private static int _checking;

    public static void Add(nint hwnd)
    {
        nint menu = GetSystemMenu(hwnd, 0);
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        Append(menu, EditRulesId, "Edit highlight rules\tCtrl+H");
        Append(menu, CheckUpdatesId, "Check for updates...");
        Append(menu, AboutId, "About Lostek");
    }

    /// <summary>
    /// Handles a choice from the system menu, if it was one of ours.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    /// <param name="command">The WM_SYSCOMMAND wParam</param>
    /// <param name="view">The view, for the highlight rules</param>
    /// <returns>True if it was ours</returns>
    public static bool OnSysCommand(nint hwnd, nint command, LogView view)
    {
        switch ((uint)command & 0xFFF0)
        {
            case EditRulesId:
                view.EditRules();
                return true;
            case CheckUpdatesId:
                StartUpdateCheck(hwnd);
                return true;
            case AboutId:
                Show(hwnd, $"Lostek {UpdateResult.Tag(UpdateCheck.Running)}\n\nA small, fast log tailer for Windows.\n\nhttps://github.com/{UpdateCheck.Repository}", MB_ICONINFORMATION);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Shows what the update check found, and opens the release page if the user wants it.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    public static void OnUpdateChecked(nint hwnd)
    {
        var result = Interlocked.Exchange(ref _result, null);
        if (result is null) return;

        var advice = result.Advise(UpdateCheck.Running);
        if (advice.OpenUrl is null)
        {
            Show(hwnd, advice.Message, MB_ICONINFORMATION);
            return;
        }

        if (Show(hwnd, advice.Message, MB_ICONINFORMATION | MB_YESNO) != IDYES) return;

        fixed (char* verb = "open")
        fixed (char* url = advice.OpenUrl)
        {
            ShellExecuteW(hwnd, verb, url, null, null, SW_SHOWNORMAL);
        }
    }

    /// <summary>
    /// Runs the check on a background thread, because a slow network would otherwise freeze the
    /// window. A second click while one's running is ignored.
    /// </summary>
    private static void StartUpdateCheck(nint hwnd)
    {
        if (Interlocked.Exchange(ref _checking, 1) == 1) return;

        var thread = new Thread(() =>
        {
            Volatile.Write(ref _result, UpdateCheck.Fetch());
            Volatile.Write(ref _checking, 0);
            PostMessageW(hwnd, WM_UPDATE_CHECKED, 0, 0);
        })
        {
            IsBackground = true,
            Name = "Update check",
        };
        thread.Start();
    }

    private static void Append(nint menu, uint id, string text)
    {
        fixed (char* p = text)
        {
            AppendMenuW(menu, MF_STRING, id, p);
        }
    }

    private static int Show(nint hwnd, string text, uint flags)
    {
        fixed (char* p = text)
        fixed (char* caption = "Lostek")
        {
            return MessageBoxW(hwnd, p, caption, flags);
        }
    }
}
