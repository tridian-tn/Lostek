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
    private const uint CloseTabId = 102;
    private const uint SaveSessionId = 103;
    private const uint BrowseSessionsId = 104;
    private const uint ExportId = 105;
    private const uint ExportSettingsId = 106;
    private const uint ImportSettingsId = 107;
    private const uint ResetSettingsId = 108;
    private const uint CopyId = 150;
    private const uint SelectAllId = 151;
    private const uint FindId = 152;
    private const uint FindNextId = 153;
    private const uint FindPreviousId = 154;
    private const uint SaveSearchId = 155;
    private const uint EditSearchesId = 156;

    // The saved searches' entries, one per search, from here up.
    private const uint FirstSearchId = 2000;
    private const int MostSearches = 200;

    // The Open session submenu's entries, one per saved session, from here up.
    private const uint FirstSessionId = 1000;
    private const int MostSessions = 100;
    private const uint FollowId = 200;
    private const uint GoTopId = 201;
    private const uint HighlightingId = 202;
    private const uint SettingsId = 208;
    private const uint WrapId = 204;
    private const uint NextTabId = 205;
    private const uint PreviousTabId = 206;
    private const uint FilterId = 207;
    private const uint FilterSearchesId = 209;

    // View > Encoding: worked out, then each encoding in TextEncoding's order.
    private const uint DetectEncodingId = 210;
    private const uint FirstEncodingId = 211;

    // Tab groups: for a tab, from its right-click menu or View > Tab group, or a group's heading.
    private const uint NewGroupId = 220;
    private const uint RemoveFromGroupId = 221;
    private const uint CollapseGroupId = 222;
    private const uint RenameGroupId = 223;
    private const uint UngroupId = 224;
    private const uint CloseGroupId = 225;
    private const uint CloseMenuTabId = 226;

    // The Add to group submenu's entries, one per group, from here up.
    private const uint FirstGroupId = 3000;
    private const int MostGroups = 100;

    // View > Tab group > Expand group's entries, one per collapsed group, from here up.
    private const uint FirstExpandId = 3200;
    private const uint CheckUpdatesId = 300;
    private const uint AboutId = 301;

    private static nint _fileMenu;
    private static nint _editMenu;
    private static nint _sessionsMenu;
    private static nint _searchesMenu;
    private static SavedSearch[] _searches = [];
    private static List<(string Name, string Path)> _sessions = [];
    private static nint _viewMenu;
    private static nint _encodingMenu;
    private static nint _groupMenu;

    // What the tab group items act on: the tab whose menu it is, or the tab on show for the View
    // menu, and the group whose heading it is, or that tab's group.
    private static LogView? _menuTab;
    private static string? _menuGroup;
    private static List<string> _groups = [];
    private static List<string> _collapsed = [];
    private static UpdateResult? _result;
    private static int _checking;

    public static void Add(nint hwnd)
    {
        _fileMenu = CreatePopupMenu();
        Append(_fileMenu, OpenId, Strings.MenuOpen);
        Append(_fileMenu, CloseTabId, Strings.MenuCloseTab);
        AppendMenuW(_fileMenu, MF_SEPARATOR, 0, null);
        _sessionsMenu = CreatePopupMenu();
        AppendPopup(_fileMenu, _sessionsMenu, Strings.MenuOpenSession);
        Append(_fileMenu, SaveSessionId, Strings.MenuSaveSessionAs);
        AppendMenuW(_fileMenu, MF_SEPARATOR, 0, null);
        Append(_fileMenu, ExportId, Strings.MenuExportFilterResults);
        AppendMenuW(_fileMenu, MF_SEPARATOR, 0, null);
        Append(_fileMenu, ExportSettingsId, Strings.MenuExportSettings);
        Append(_fileMenu, ImportSettingsId, Strings.MenuImportSettings);
        Append(_fileMenu, ResetSettingsId, Strings.MenuResetSettings);
        AppendMenuW(_fileMenu, MF_SEPARATOR, 0, null);
        Append(_fileMenu, ExitId, Strings.MenuExit);

        _viewMenu = CreatePopupMenu();
        Append(_viewMenu, FollowId, Strings.MenuFollowTail);
        Append(_viewMenu, GoTopId, Strings.MenuGoToTop);
        AppendMenuW(_viewMenu, MF_SEPARATOR, 0, null);
        Append(_viewMenu, NextTabId, Strings.MenuNextTab);
        Append(_viewMenu, PreviousTabId, Strings.MenuPreviousTab);
        _groupMenu = CreatePopupMenu();
        AppendPopup(_viewMenu, _groupMenu, Strings.MenuTabGroup);
        AppendMenuW(_viewMenu, MF_SEPARATOR, 0, null);
        Append(_viewMenu, WrapId, Strings.MenuWrap);
        Append(_viewMenu, FilterId, Strings.MenuFilterPane);
        Append(_viewMenu, FilterSearchesId, Strings.MenuFilterSearches);
        _encodingMenu = CreatePopupMenu();
        Append(_encodingMenu, DetectEncodingId, Strings.MenuDetectEncoding);
        AppendMenuW(_encodingMenu, MF_SEPARATOR, 0, null);
        foreach (var encoding in Enum.GetValues<TextEncoding>()) Append(_encodingMenu, FirstEncodingId + (uint)encoding, TextEncodings.Label(encoding));
        AppendPopup(_viewMenu, _encodingMenu, Strings.MenuEncoding);
        AppendMenuW(_viewMenu, MF_SEPARATOR, 0, null);
        Append(_viewMenu, HighlightingId, Strings.MenuHighlighting);
        Append(_viewMenu, SettingsId, Strings.MenuSettings);

        _editMenu = CreatePopupMenu();
        AddEditItems(_editMenu);
        AppendMenuW(_editMenu, MF_SEPARATOR, 0, null);
        Append(_editMenu, FindId, Strings.MenuFind);
        Append(_editMenu, FindNextId, Strings.MenuFindNext);
        Append(_editMenu, FindPreviousId, Strings.MenuFindPrevious);
        _searchesMenu = CreatePopupMenu();
        AppendPopup(_editMenu, _searchesMenu, Strings.MenuSavedSearches);

        nint help = CreatePopupMenu();
        Append(help, CheckUpdatesId, Strings.MenuCheckForUpdates);
        AppendMenuW(help, MF_SEPARATOR, 0, null);
        Append(help, AboutId, Strings.MenuAbout);

        nint bar = CreateMenu();
        AppendPopup(bar, _fileMenu, Strings.MenuFile);
        AppendPopup(bar, _editMenu, Strings.MenuEdit);
        AppendPopup(bar, _viewMenu, Strings.MenuView);
        AppendPopup(bar, help, Strings.MenuHelp);
        SetMenu(hwnd, bar);
    }

    /// <summary>
    /// Brings a menu up to date just before it opens, so Follow tail and Wrap long lines are
    /// ticked only while they're on.
    /// </summary>
    /// <param name="menu">The menu about to open</param>
    public static void OnInitMenuPopup(nint menu)
    {
        uint tabItems = MainWindow.HasTabs ? MF_ENABLED : MF_GRAYED;
        if (menu == _fileMenu)
        {
            EnableMenuItem(menu, CloseTabId, tabItems);
            EnableMenuItem(menu, SaveSessionId, tabItems);
            EnableMenuItem(menu, ExportId, FilterPane.CanExport ? MF_ENABLED : MF_GRAYED);
        }

        if (menu == _sessionsMenu) FillSessions();
        if (menu == _groupMenu) FillGroupMenu();
        if (menu == _searchesMenu) FillSearches(menu);
        if (menu == _encodingMenu)
        {
            var chosen = MainWindow.ChosenEncoding;
            CheckMenuItem(menu, DetectEncodingId, chosen is null ? MF_CHECKED : MF_UNCHECKED);
            EnableMenuItem(menu, DetectEncodingId, tabItems);
            foreach (var encoding in Enum.GetValues<TextEncoding>())
            {
                CheckMenuItem(menu, FirstEncodingId + (uint)encoding, chosen == encoding ? MF_CHECKED : MF_UNCHECKED);
                EnableMenuItem(menu, FirstEncodingId + (uint)encoding, tabItems);
            }
        }

        if (menu == _editMenu) EnableEditItems(menu);
        if (menu != _viewMenu) return;

        CheckMenuItem(menu, FollowId, MainWindow.Following ? MF_CHECKED : MF_UNCHECKED);
        CheckMenuItem(menu, WrapId, MainWindow.Wrapping ? MF_CHECKED : MF_UNCHECKED);
        CheckMenuItem(menu, FilterId, MainWindow.Filtering ? MF_CHECKED : MF_UNCHECKED);
        foreach (uint id in (ReadOnlySpan<uint>)[FollowId, GoTopId, NextTabId, PreviousTabId]) EnableMenuItem(menu, id, tabItems);
    }

    /// <summary>
    /// Handles a menu choice, if it was one of ours.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    /// <param name="id">The chosen item's id</param>
    /// <returns>True if it was ours</returns>
    public static bool OnCommand(nint hwnd, uint id)
    {
        switch (id)
        {
            case OpenId: MainWindow.ShowOpenDialog(); return true;
            case CloseTabId: MainWindow.CloseActive(); return true;
            case SaveSessionId: MainWindow.SaveSessionAs(); return true;
            case BrowseSessionsId: MainWindow.BrowseSessions(); return true;
            case ExportId: MainWindow.ExportFilterResults(); return true;
            case ExportSettingsId: MainWindow.ExportSettings(); return true;
            case ImportSettingsId: MainWindow.ImportSettings(); return true;
            case ResetSettingsId: MainWindow.ResetSettings(); return true;
            case CopyId: MainWindow.Copy(); return true;
            case SelectAllId: MainWindow.SelectAll(); return true;
            case FindId: FindBar.Open(); return true;
            case FindNextId: FindBar.Find(forward: true); return true;
            case FindPreviousId: FindBar.Find(forward: false); return true;
            case SaveSearchId: MainWindow.SaveSearch(); return true;
            case EditSearchesId: MainWindow.EditSearches(); return true;
            case >= FirstSearchId when id - FirstSearchId < _searches.Length:
                FindBar.Use(_searches[(int)(id - FirstSearchId)]);
                return true;
            case >= FirstSessionId when id - FirstSessionId < _sessions.Count:
                MainWindow.LoadSession(_sessions[(int)(id - FirstSessionId)].Path);
                return true;
            case ExitId: PostMessageW(hwnd, WM_CLOSE, 0, 0); return true;
            case FollowId: MainWindow.ToggleFollow(); return true;
            case GoTopId: MainWindow.GoTop(); return true;
            case WrapId: MainWindow.ToggleWrap(); return true;
            case FilterId: MainWindow.ToggleFilter(); return true;
            case FilterSearchesId: FilterPane.ShowSearchesMenu(); return true;
            case DetectEncodingId: MainWindow.ChooseEncoding(null); return true;
            case >= FirstEncodingId and < FirstEncodingId + 3: MainWindow.ChooseEncoding((TextEncoding)(id - FirstEncodingId)); return true;
            case >= FirstGroupId when id - FirstGroupId < _groups.Count:
                if (_menuTab is { } joining) MainWindow.SetGroup(joining, _groups[(int)(id - FirstGroupId)]);
                return true;
            case >= FirstExpandId when id - FirstExpandId < _collapsed.Count:
                MainWindow.ToggleCollapsed(_collapsed[(int)(id - FirstExpandId)]);
                return true;
            case NewGroupId:
                if (_menuTab is { } starting) MainWindow.NewGroup(starting);
                return true;
            case RemoveFromGroupId:
                if (_menuTab is { } leaving) MainWindow.SetGroup(leaving, null);
                return true;
            case CloseMenuTabId:
                if (_menuTab is { } closing) MainWindow.Close(closing);
                return true;
            case CollapseGroupId:
                if (_menuGroup is { } collapsing) MainWindow.ToggleCollapsed(collapsing);
                return true;
            case RenameGroupId:
                if (_menuGroup is { } renaming) MainWindow.RenameGroup(renaming);
                return true;
            case UngroupId:
                if (_menuGroup is { } ungrouping) MainWindow.Ungroup(ungrouping);
                return true;
            case CloseGroupId:
                if (_menuGroup is { } closingGroup) MainWindow.CloseGroup(closingGroup);
                return true;
            case NextTabId: MainWindow.Cycle(1); return true;
            case PreviousTabId: MainWindow.Cycle(-1); return true;
            case HighlightingId: MainWindow.ShowHighlighting(); return true;
            case SettingsId: MainWindow.ShowSettings(); return true;
            case CheckUpdatesId: StartUpdateCheck(hwnd); return true;
            case AboutId:
                Show(hwnd, string.Format(Strings.AboutText, UpdateResult.Tag(UpdateCheck.Running), $"https://github.com/{UpdateCheck.Repository}"), MB_ICONINFORMATION);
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

    /// <summary>
    /// Makes the menu that right-clicking the text shows. The caller shows it and then destroys it.
    /// </summary>
    /// <param name="export">Add Export filter results, for the filter pane's menu</param>
    /// <returns>The menu</returns>
    public static nint CreateContextMenu(bool export = false)
    {
        nint menu = CreatePopupMenu();
        AddEditItems(menu);
        EnableEditItems(menu);
        if (export)
        {
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            Append(menu, FilterSearchesId, Strings.MenuFilterSearches);
            Append(menu, ExportId, Strings.MenuExportFilterResults);
            EnableMenuItem(menu, ExportId, FilterPane.CanExport ? MF_ENABLED : MF_GRAYED);
        }

        return menu;
    }

    /// <summary>
    /// Makes the menu that right-clicking a tab shows: its group items, then Close tab. The caller
    /// shows it and then destroys it.
    /// </summary>
    /// <param name="tab">The tab that was right-clicked</param>
    /// <returns>The menu</returns>
    public static nint CreateTabMenu(LogView tab)
    {
        nint menu = CreatePopupMenu();
        AddTabGroupItems(menu, tab);
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        Append(menu, CloseMenuTabId, Strings.MenuCloseThisTab);
        return menu;
    }

    /// <summary>
    /// Makes the menu that right-clicking a group's heading shows. The caller shows it and then destroys it.
    /// </summary>
    /// <param name="group">The group</param>
    /// <returns>The menu</returns>
    public static nint CreateGroupMenu(string group)
    {
        _menuGroup = group;
        nint menu = CreatePopupMenu();
        Append(menu, CollapseGroupId, MainWindow.IsCollapsed(group) ? Strings.MenuExpandGroup : Strings.MenuCollapseGroup);
        Append(menu, RenameGroupId, Strings.MenuRenameGroup);
        Append(menu, UngroupId, Strings.MenuUngroup);
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        Append(menu, CloseGroupId, Strings.MenuCloseGroup);
        return menu;
    }

    /// <summary>
    /// Fills View > Tab group for the tab on show, afresh each time it opens: Add to group and
    /// Remove from group; Collapse group for the group it's in, and Expand group listing every
    /// collapsed group; then Rename group, Ungroup and Close the group's tabs for its group. Headings
    /// can't have the keyboard, and Ctrl+Tab passes over a collapsed group's tabs, so this menu is
    /// how to do from the keyboard what a heading's right-click menu does.
    /// </summary>
    private static void FillGroupMenu()
    {
        // Deleted rather than removed, so the Add to group submenu made last time goes with it.
        while (GetMenuItemCount(_groupMenu) > 0) DeleteMenu(_groupMenu, 0, MF_BYPOSITION);

        var tab = MainWindow.ActiveTab;
        AddTabGroupItems(_groupMenu, tab);
        _menuGroup = tab?.Group;
        AppendMenuW(_groupMenu, MF_SEPARATOR, 0, null);
        Append(_groupMenu, CollapseGroupId, Strings.MenuCollapseGroup);
        CheckMenuItem(_groupMenu, CollapseGroupId, _menuGroup is { } group && MainWindow.IsCollapsed(group) ? MF_CHECKED : MF_UNCHECKED);
        EnableMenuItem(_groupMenu, CollapseGroupId, _menuGroup is null ? MF_GRAYED : MF_ENABLED);

        _collapsed = MainWindow.GroupNames.Where(MainWindow.IsCollapsed).Take(MostGroups).ToList();
        nint expand = CreatePopupMenu();
        for (int i = 0; i < _collapsed.Count; i++) Append(expand, FirstExpandId + (uint)i, _collapsed[i].Replace("&", "&&"));
        AppendPopup(_groupMenu, expand, Strings.MenuExpandGroup);
        EnableMenuItem(_groupMenu, (uint)(GetMenuItemCount(_groupMenu) - 1), MF_BYPOSITION | (_collapsed.Count == 0 ? MF_GRAYED : MF_ENABLED));

        AppendMenuW(_groupMenu, MF_SEPARATOR, 0, null);
        Append(_groupMenu, RenameGroupId, Strings.MenuRenameGroup);
        Append(_groupMenu, UngroupId, Strings.MenuUngroup);
        Append(_groupMenu, CloseGroupId, Strings.MenuCloseGroup);
        foreach (uint id in (ReadOnlySpan<uint>)[RenameGroupId, UngroupId, CloseGroupId]) EnableMenuItem(_groupMenu, id, _menuGroup is null ? MF_GRAYED : MF_ENABLED);
    }

    /// <summary>
    /// Adds a tab's group items to a menu: Add to group, listing the groups there are with the
    /// tab's own ticked, then New group; and Remove from group.
    /// </summary>
    /// <param name="menu">The menu</param>
    /// <param name="tab">The tab they act on; null for none, which greys them out</param>
    private static void AddTabGroupItems(nint menu, LogView? tab)
    {
        _menuTab = tab;
        _groups = MainWindow.GroupNames.Take(MostGroups).ToList();

        nint groups = CreatePopupMenu();
        for (int i = 0; i < _groups.Count; i++)
        {
            uint id = FirstGroupId + (uint)i;
            Append(groups, id, _groups[i].Replace("&", "&&"));
            if (tab?.Group is { } current && TabGroups.Names.Equals(current, _groups[i])) CheckMenuItem(groups, id, MF_CHECKED);
        }

        if (_groups.Count > 0) AppendMenuW(groups, MF_SEPARATOR, 0, null);
        Append(groups, NewGroupId, Strings.MenuNewGroup);

        AppendPopup(menu, groups, Strings.MenuAddToGroup);
        Append(menu, RemoveFromGroupId, Strings.MenuRemoveFromGroup);

        int count = GetMenuItemCount(menu);
        EnableMenuItem(menu, (uint)(count - 2), MF_BYPOSITION | (tab is null ? MF_GRAYED : MF_ENABLED));
        EnableMenuItem(menu, RemoveFromGroupId, tab?.Group is null ? MF_GRAYED : MF_ENABLED);
    }

    private static void AddEditItems(nint menu)
    {
        Append(menu, CopyId, Strings.MenuCopy);
        Append(menu, SelectAllId, Strings.MenuSelectAll);
    }

    private static void EnableEditItems(nint menu)
    {
        uint tabItems = MainWindow.HasTabs ? MF_ENABLED : MF_GRAYED;
        EnableMenuItem(menu, CopyId, MainWindow.HasSelection ? MF_ENABLED : MF_GRAYED);
        EnableMenuItem(menu, SelectAllId, tabItems);
        foreach (uint id in (ReadOnlySpan<uint>)[FindId, FindNextId, FindPreviousId]) EnableMenuItem(menu, id, tabItems);
    }

    /// <summary>
    /// Shows the saved searches as a menu of their own, for the Find bar's Saved button.
    /// </summary>
    /// <param name="hwnd">The main window, which gets the choice</param>
    /// <param name="x">Where the menu's left goes, on the screen</param>
    /// <param name="y">Where the menu's bottom goes, on the screen</param>
    public static void ShowSavedSearches(nint hwnd, int x, int y)
    {
        nint menu = CreatePopupMenu();
        FillSearches(menu);
        TrackPopupMenu(menu, TPM_BOTTOMALIGN, x, y, 0, hwnd, null);
        DestroyMenu(menu);
    }

    /// <summary>
    /// Lists the saved searches in a menu, read afresh each time it opens, with the one being
    /// searched for ticked, and then Save this search and Edit saved searches.
    /// </summary>
    private static void FillSearches(nint menu)
    {
        while (GetMenuItemCount(menu) > 0) RemoveMenu(menu, 0, MF_BYPOSITION);

        MainWindow.ReloadSearches();
        _searches = MainWindow.SavedSearches.Take(MostSearches).ToArray();
        var current = FindBar.CurrentSearch;
        for (int i = 0; i < _searches.Length; i++)
        {
            uint id = FirstSearchId + (uint)i;
            Append(menu, id, _searches[i].Name.Replace("&", "&&"));
            if (current is { } search && search.SameSearchAs(_searches[i])) CheckMenuItem(menu, id, MF_CHECKED);
        }

        if (_searches.Length == 0)
        {
            fixed (char* text = Strings.MenuNoSavedSearches)
            {
                AppendMenuW(menu, MF_STRING | MF_GRAYED, 0, text);
            }
        }

        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        Append(menu, SaveSearchId, Strings.MenuSaveThisSearch);
        Append(menu, EditSearchesId, Strings.MenuEditSavedSearches);
        EnableMenuItem(menu, SaveSearchId, current is null ? MF_GRAYED : MF_ENABLED);
    }

    /// <summary>
    /// Lists the saved sessions in the Open session submenu, read afresh each time it opens so a
    /// session saved, renamed or deleted since shows up as it is now.
    /// </summary>
    private static void FillSessions()
    {
        while (GetMenuItemCount(_sessionsMenu) > 0) RemoveMenu(_sessionsMenu, 0, MF_BYPOSITION);

        _sessions = Session.Named(Session.NamedFolder).Take(MostSessions).ToList();
        for (int i = 0; i < _sessions.Count; i++)
        {
            // An & in a name would otherwise underline the next letter rather than show.
            Append(_sessionsMenu, FirstSessionId + (uint)i, _sessions[i].Name.Replace("&", "&&"));
        }

        if (_sessions.Count == 0)
        {
            fixed (char* text = Strings.MenuNoSavedSessions)
            {
                AppendMenuW(_sessionsMenu, MF_STRING | MF_GRAYED, 0, text);
            }
        }

        AppendMenuW(_sessionsMenu, MF_SEPARATOR, 0, null);
        Append(_sessionsMenu, BrowseSessionsId, Strings.MenuBrowse);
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
