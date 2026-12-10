using static Lostek.Native;

namespace Lostek;

/// <summary>
/// The window's menu bar: File, View and Help. The shortcuts shown beside the items are handled by
/// the view's own key handling, so they work the same with or without the menu.
/// </summary>
internal static unsafe class AppMenu
{
    /// <summary>
    /// Posted by the update check's thread when it has an answer.
    /// </summary>
    public const uint WM_UPDATE_CHECKED = WM_APP + 1;

    private const uint OpenId = 100;
    private const uint ExitId = 101;
    private const uint FollowId = 200;
    private const uint GoTopId = 201;
    private const uint EditRulesId = 202;
    private const uint EditSettingsId = 203;
    private const uint WrapId = 204;
    private const uint CheckUpdatesId = 300;
    private const uint AboutId = 301;

    private static nint _viewMenu;
    private static UpdateResult? _result;
    private static int _checking;

    public static void Add(nint hwnd)
    {
        nint file = CreatePopupMenu();
        Append(file, OpenId, "&Open...\tCtrl+O");
        AppendMenuW(file, MF_SEPARATOR, 0, null);
        Append(file, ExitId, "E&xit\tAlt+F4");

        _viewMenu = CreatePopupMenu();
        Append(_viewMenu, FollowId, "&Follow tail\tEnd");
        Append(_viewMenu, GoTopId, "Go to &top\tHome");
        AppendMenuW(_viewMenu, MF_SEPARATOR, 0, null);
        Append(_viewMenu, WrapId, "&Wrap long lines\tAlt+Z");
        AppendMenuW(_viewMenu, MF_SEPARATOR, 0, null);
        Append(_viewMenu, EditRulesId, "Edit &highlight rules...\tCtrl+H");
        Append(_viewMenu, EditSettingsId, "Edit &settings...\tCtrl+,");

        nint help = CreatePopupMenu();
        Append(help, CheckUpdatesId, "&Check for updates...");
        AppendMenuW(help, MF_SEPARATOR, 0, null);
        Append(help, AboutId, "&About Lostek");

        nint bar = CreateMenu();
        AppendPopup(bar, file, "&File");
        AppendPopup(bar, _viewMenu, "&View");
        AppendPopup(bar, help, "&Help");
        SetMenu(hwnd, bar);
    }

    /// <summary>
    /// Brings a menu up to date just before it opens, so Follow tail and Wrap long lines are
    /// ticked only while they're on.
    /// </summary>
    /// <param name="menu">The menu about to open</param>
    /// <param name="view">The view, for its state</param>
    public static void OnInitMenuPopup(nint menu, LogView view)
    {
        if (menu != _viewMenu) return;

        CheckMenuItem(menu, FollowId, view.Following ? MF_CHECKED : MF_UNCHECKED);
        CheckMenuItem(menu, WrapId, view.IsWrapping ? MF_CHECKED : MF_UNCHECKED);
    }

    /// <summary>
    /// Handles a menu choice, if it was one of ours.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    /// <param name="id">The chosen item's id</param>
    /// <param name="view">The view the choice acts on</param>
    /// <returns>True if it was ours</returns>
    public static bool OnCommand(nint hwnd, uint id, LogView view)
    {
        switch (id)
        {
            case OpenId: view.ShowOpenDialog(); return true;
            case ExitId: PostMessageW(hwnd, WM_CLOSE, 0, 0); return true;
            case FollowId: view.ToggleFollow(); return true;
            case GoTopId: view.GoTop(); return true;
            case WrapId: view.ToggleWrap(); return true;
            case EditRulesId: view.EditRules(); return true;
            case EditSettingsId: view.EditSettings(); return true;
            case CheckUpdatesId: StartUpdateCheck(hwnd); return true;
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

    private static void AppendPopup(nint bar, nint popup, string text)
    {
        fixed (char* p = text)
        {
            AppendMenuW(bar, MF_POPUP, (nuint)popup, p);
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
