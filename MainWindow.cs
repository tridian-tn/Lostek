using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// The main window and its tabs. It's two windows: the frame, which has the menu and draws the tab
/// strip, and a child view window with the scroll bar, where the tab on show draws its text. That
/// keeps the scroll bar beside the text rather than beside the tabs.
/// </summary>
internal static unsafe class MainWindow
{
    private const nuint PollTimerId = 1;
    private const nuint DragTimerId = 2;
    private const uint DragMilliseconds = 50;

    /// <summary>
    /// The most text a copy takes. Ctrl+A on a 2 GB log would otherwise try to put it all on the
    /// clipboard.
    /// </summary>
    private const int MaxCopyChars = 16 * 1024 * 1024;
    private const uint PollMilliseconds = 250;
    private const int VK_OEM_COMMA = 0xBC;
    private const uint HintFore = 0x808080;
    private const uint ViewBack = 0xFFFFFF;

    private static readonly Workspace Workspace = new();
    private static readonly List<LogView> Tabs = [];

    /// <summary>
    /// The tab groups that are collapsed, whose tabs the strip leaves out.
    /// </summary>
    private static readonly HashSet<string> Collapsed = new(TabGroups.Names);
    private static readonly TabStrip Strip = new();
    private static readonly Toolbar Bar = new();

    private static nint _frame;
    private static nint _view;
    private static int _active = -1;
    private static string? _title;

    // A selection being dragged: where the mouse is, which may be outside the view while it
    // scrolls the text along.
    private static bool _dragging;
    private static int _dragX;
    private static int _dragY;

    // Where the window is when it isn't maximised or minimised, and whether it's maximised, as
    // saved to state.txt. Nothing's saved until it's been shown in its starting place.
    private static RECT _normalPlace;
    private static bool _maximised;
    private static bool _shown;

    // What line widths were last measured with, so a settings change that alters none of it
    // leaves the tabs' sideways scrolling alone.
    private static (string Font, double Size, int TabWidth, uint Dpi) _measuredWith;

    /// <summary>
    /// Whether this run was started with files to open. If so, it's a one-off: the saved session
    /// isn't reopened, and isn't overwritten by these tabs either.
    /// </summary>
    private static bool _startedWithFiles;

    /// <summary>
    /// Whether the saved session's being reopened, during which there's nothing new to save.
    /// </summary>
    private static bool _restoring;

    private static LogView? Active => _active >= 0 ? Tabs[_active] : null;

    /// <summary>
    /// Gets whether the tab on show is following its file's end, for the menu's tick.
    /// </summary>
    public static bool Following => Active?.Following ?? false;

    public static bool Wrapping => Workspace.State.Wrap;

    public static bool HasTabs => Tabs.Count > 0;

    /// <summary>
    /// Gets whether there's something to copy: rows in the filter pane if the keyboard's there,
    /// and the log's selection otherwise.
    /// </summary>
    public static bool HasSelection => FilterPane.HasFocus ? FilterPane.HasChosenRows : Active?.HasSelection ?? false;

    public static bool Filtering => FilterPane.Visible;

    /// <summary>
    /// Gets the encoding chosen by hand for the tab on show, for the menu's tick; null when it's
    /// worked out from the file, or there's no tab.
    /// </summary>
    public static TextEncoding? ChosenEncoding => Active?.ChosenEncoding;

    /// <summary>
    /// Reads the tab on show's file in a given encoding, or goes back to working it out. A search
    /// or filter on it starts again, so it reads the file the same way.
    /// </summary>
    /// <param name="encoding">The encoding; null to work it out from the file</param>
    public static void ChooseEncoding(TextEncoding? encoding)
    {
        if (Active is not { } tab || tab.ChosenEncoding == encoding) return;

        tab.ChooseEncoding(encoding);
        FindBar.TabChanged();
        FilterPane.TabChanged();
        SaveSession();
    }

    /// <summary>
    /// Creates the windows, opens the files named on the command line or else reopens the last
    /// session's tabs, and runs until the window closes.
    /// </summary>
    /// <param name="args">The command line: files to open, each in a tab</param>
    /// <returns>The exit code</returns>
    public static int Run(string[] args)
    {
        // Another Lostek on the same settings takes the files and comes to the front instead.
        if (Workspace.Settings.Values.SingleInstance && SingleInstance.HandOff(args, ConfigFile.Folder)) return 0;

        // Before anything's drawn or any menu made, so it's all in the one language.
        Language.Use(Language.Choose(Workspace.Settings.Values.Language, Language.FromWindows()));
        nint instance = GetModuleHandleW(null);

        // The SDK embeds the ApplicationIcon under the same id Windows uses for its default
        // application icon, so this finds ours.
        nint icon = LoadIconW(instance, (char*)IDI_APPLICATION);
        nint arrow = LoadCursorW(0, IDC_ARROW);

        fixed (char* frameClass = "Lostek.Main")
        fixed (char* viewClass = "Lostek.View")
        fixed (char* title = "Lostek")
        {
            var frame = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &FrameProc,
                hInstance = instance,
                hIcon = icon,
                hIconSm = icon,
                hCursor = arrow,
                lpszClassName = frameClass,
            };
            var view = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = CS_DBLCLKS,
                lpfnWndProc = &ViewProc,
                hInstance = instance,
                hCursor = arrow,
                lpszClassName = viewClass,
            };
            if (RegisterClassExW(&frame) == 0 || RegisterClassExW(&view) == 0) return 1;

            // Made where it's going straight away, so it starts at that monitor's DPI.
            var place = StartPlace();
            _frame = CreateWindowExW(WS_EX_ACCEPTFILES, frameClass, title, WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN,
                place?.X ?? CW_USEDEFAULT, place?.Y ?? CW_USEDEFAULT, place?.Width ?? CW_USEDEFAULT, place?.Height ?? CW_USEDEFAULT,
                0, 0, instance, null);
            if (_frame == 0) return 1;
            RememberNormalPlace(_frame);

            _view = CreateWindowExW(WS_EX_ACCEPTFILES, viewClass, null, WS_CHILD | WS_VISIBLE | WS_VSCROLL | WS_HSCROLL,
                0, 0, 0, 0, _frame, 0, instance, null);
            if (_view == 0) return 1;
        }

        ShowSideScrollBar();

        Workspace.Dpi = GetDpiForWindow(_frame);
        Workspace.CreateFont();
        _measuredWith = LineWidths();
        Strip.SetDpi(Workspace.Dpi);
        Bar.SetDpi(Workspace.Dpi);
        FindBar.Create(_frame, instance, Workspace, () => Active, Layout, () => SetFocus(_view));
        FindBar.SetDpi(Workspace.Dpi);
        FilterPane.Create(_frame, instance, Workspace, () => Active, Layout, OnKey, () => SetFocus(_view));
        FilterPane.SetDpi(Workspace.Dpi);
        AppMenu.Add(_frame);

        // Ready before its own files open, so a later Lostek isn't left waiting while an error about
        // one of them is up; what it hands over waits until the window's shown.
        SingleInstance.Ready();
        _startedWithFiles = args.Length > 0;
        if (_startedWithFiles) Open(args);
        else if (Workspace.Settings.Values.RestoreSession) Restore();

        Layout();
        UpdateTitle();
        bool maximised = Workspace.State.Window is { Maximised: true };
        ShowWindow(_frame, WindowFit.ShowCommand(maximised, AskedShow()));

        // Started minimised, it still comes back maximised, as it was left.
        if (maximised && IsIconic(_frame) != 0) RestoreToMaximised();
        _maximised = IsIconic(_frame) != 0 ? maximised : IsZoomed(_frame) != 0;
        _shown = true;
        SetFocus(_view);
        SetTimer(_frame, PollTimerId, PollMilliseconds, 0);

        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        return (int)msg.wParam;
    }

    /// <summary>
    /// Opens files, each in a tab of its own, and shows the last. A file that's already open is
    /// switched to rather than opened twice.
    /// </summary>
    /// <param name="paths">The files to open</param>
    /// <param name="quiet">Skip a file that can't be opened rather than saying so, as when reopening a session</param>
    /// <returns>The files that couldn't be opened, each with why</returns>
    public static List<string> Open(IEnumerable<string> paths, bool quiet = false)
    {
        var failed = new List<string>();
        int show = -1;
        foreach (string path in paths)
        {
            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                failed.Add($"{path}: {ErrorText.Describe(e)}");
                if (!quiet) ShowError(string.Format(Strings.CantOpen, path, ErrorText.Describe(e)));
                continue;
            }

            int existing = Tabs.FindIndex(tab => tab.Path.Equals(full, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
            {
                show = existing;
                continue;
            }

            LogFile file;
            try
            {
                file = new LogFile(full);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add($"{full}: {ErrorText.Describe(e)}");
                if (!quiet) ShowError(string.Format(Strings.CantOpen, full, ErrorText.Describe(e)));
                continue;
            }

            Tabs.Add(new LogView(Workspace, _view, file, OnTabChanged));
            show = Tabs.Count - 1;
        }

        if (show < 0) return failed;
        Layout();
        Select(show);
        return failed;
    }

    public static void ShowOpenDialog()
    {
        // Room for a good many files picked at once: the dialog gives back the folder and then
        // each name, null-separated.
        const int size = 32 * 1024;
        char[] buffer = new char[size];

        fixed (char* path = buffer)
        fixed (char* filter = $"{Strings.FileTypeLogFiles} (*.log;*.txt)\0*.log;*.txt\0{Strings.FileTypeAllFiles} (*.*)\0*.*\0\0")
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = _frame,
                lpstrFilter = filter,
                lpstrFile = path,
                nMaxFile = size,
                Flags = OFN_EXPLORER | OFN_ALLOWMULTISELECT | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR,
            };
            if (GetOpenFileNameW(&ofn) == 0) return;
        }

        Open(OpenDialogPaths.Parse(buffer));
    }

    public static void CloseActive()
    {
        if (_active >= 0) Close(_active);
    }

    /// <summary>
    /// Closes a tab, as from its right-click menu.
    /// </summary>
    /// <param name="tab">The tab; nothing happens if it's been closed already</param>
    public static void Close(LogView tab)
    {
        int index = Tabs.IndexOf(tab);
        if (index >= 0) Close(index);
    }

    /// <summary>
    /// Gets the tab on show, for the menu's tab group items; null when there's none.
    /// </summary>
    public static LogView? ActiveTab => Active;

    /// <summary>
    /// Gets the tab groups there are, in the order they're in along the strip.
    /// </summary>
    public static List<string> GroupNames => TabGroups.Distinct(Tabs.Select(tab => tab.Group));

    public static bool IsCollapsed(string group) => Collapsed.Contains(group);

    /// <summary>
    /// Puts a tab in a group, or takes it out of the one it's in, moving it so each group's tabs
    /// stay together. Joining a collapsed group expands it, so the tab doesn't just disappear.
    /// </summary>
    /// <param name="tab">The tab; nothing happens if it's been closed</param>
    /// <param name="group">The group, which is started if there isn't one by that name; null for none</param>
    public static void SetGroup(LogView tab, string? group)
    {
        var active = Active;
        if (!TabGroups.Join(Tabs, tab, group, GroupOf, SetGroupOf)) return;

        _active = active is null ? -1 : Tabs.IndexOf(active);
        if (tab.Group is { } joined) Collapsed.Remove(joined);
        ForgetEmptyGroups();
        GroupsChanged();
    }

    /// <summary>
    /// Asks for a name and puts a tab in a group by it, which is a new one unless the name's taken.
    /// </summary>
    /// <param name="tab">The tab</param>
    public static void NewGroup(LogView tab)
    {
        // The file's folder is as good a guess as any, and it's selected to type over.
        string suggested = Path.GetFileName(Path.GetDirectoryName(tab.Path)) ?? "";
        if (NameDialog.Ask(_frame, Strings.NewGroupTitle, Strings.GroupNamePrompt, suggested) is { } name) SetGroup(tab, name);
    }

    /// <summary>
    /// Collapses a group, hiding its tabs behind its heading, or expands it again.
    /// </summary>
    /// <param name="group">The group</param>
    public static void ToggleCollapsed(string group)
    {
        if (!Collapsed.Remove(group)) Collapsed.Add(group);
        GroupsChanged();
    }

    /// <summary>
    /// Asks for a group's new name. Renaming it to another group's name puts its tabs in that group,
    /// which is collapsed if either of them was.
    /// </summary>
    /// <param name="group">The group</param>
    public static void RenameGroup(string group)
    {
        if (NameDialog.Ask(_frame, Strings.RenameGroupTitle, Strings.GroupNamePrompt, group) is not { } name || name == group) return;

        bool wasCollapsed = Collapsed.Remove(group);
        if (GroupNames.Find(other => !TabGroups.Names.Equals(other, group) && TabGroups.Names.Equals(other, name)) is { } existing)
        {
            var active = Active;
            TabGroups.Merge(Tabs, group, existing, GroupOf, SetGroupOf);
            _active = active is null ? -1 : Tabs.IndexOf(active);
            if (wasCollapsed) Collapsed.Add(existing);
        }
        else
        {
            foreach (var tab in Tabs.Where(tab => InGroup(tab, group))) tab.Group = name;
            if (wasCollapsed) Collapsed.Add(name);
        }

        GroupsChanged();
    }

    /// <summary>
    /// Takes every tab out of a group, leaving them where they are.
    /// </summary>
    /// <param name="group">The group</param>
    public static void Ungroup(string group)
    {
        foreach (var tab in Tabs.Where(tab => InGroup(tab, group))) tab.Group = null;
        Collapsed.Remove(group);
        GroupsChanged();
    }

    /// <summary>
    /// Closes every tab in a group.
    /// </summary>
    /// <param name="group">The group</param>
    public static void CloseGroup(string group) => CloseTabs(Tabs.Where(tab => InGroup(tab, group)).ToList());

    private static string? GroupOf(LogView tab) => tab.Group;

    private static void SetGroupOf(LogView tab, string? group) => tab.Group = group;

    private static bool InGroup(LogView tab, string group) => tab.Group is { } g && TabGroups.Names.Equals(g, group);

    /// <summary>
    /// Gets whether a tab's hidden, in a collapsed group.
    /// </summary>
    private static bool IsHidden(int index) => Tabs[index].Group is { } group && Collapsed.Contains(group);

    /// <summary>
    /// Puts each group's tabs back together, keeping the tab on show.
    /// </summary>
    /// <returns>Whether any tab moved</returns>
    private static bool Regather()
    {
        var active = Active;
        var order = TabGroups.Gather(Tabs.Select(tab => tab.Group).ToList());
        if (order.Select((tab, i) => tab == i).All(same => same)) return false;

        var gathered = order.Select(i => Tabs[i]).ToList();
        Tabs.Clear();
        Tabs.AddRange(gathered);
        _active = active is null ? -1 : Tabs.IndexOf(active);
        return true;
    }

    /// <summary>
    /// Forgets that a group was collapsed once it has no tabs left.
    /// </summary>
    private static void ForgetEmptyGroups() => Collapsed.RemoveWhere(group => !Tabs.Any(tab => InGroup(tab, group)));

    private static void GroupsChanged()
    {
        Layout();
        SaveSession();
    }

    /// <summary>
    /// Replaces the open tabs with a named session's. Any of its files that can't be opened are
    /// listed together afterwards, rather than in a box each.
    /// </summary>
    /// <param name="path">The session file</param>
    public static void LoadSession(string path)
    {
        if (!File.Exists(path))
        {
            ShowError(string.Format(Strings.NoSessionAt, path));
            return;
        }

        var session = Session.Load(path);
        if (session.Paths.Count == 0)
        {
            ShowError(string.Format(Strings.NoTabsInSession, path));
            return;
        }

        CloseAll();
        var failed = OpenSession(session, out _);
        SaveSession();

        if (failed.Count > 0) ShowError(string.Format(Strings.SessionFilesFailed, string.Join("\n", failed)));
    }

    /// <summary>
    /// Saves the open tabs as a named session, through the Save dialog. It opens on the sessions
    /// folder, which is where the Open session menu looks, but a session can be saved anywhere.
    /// </summary>
    public static void SaveSessionAs()
    {
        if (Tabs.Count == 0) return;
        if (PickSessionFile(save: true) is not { } path) return;

        if (Session.Save(path, CurrentSession(), always: true) is { } error) ShowError(string.Format(Strings.CantSaveSession, path, error));
    }

    /// <summary>
    /// Opens a named session picked with the Open dialog, for one saved somewhere other than the
    /// sessions folder.
    /// </summary>
    public static void BrowseSessions()
    {
        if (PickSessionFile(save: false) is { } path) LoadSession(path);
    }

    /// <summary>
    /// Shows the next tab along, or the previous, wrapping round at the ends.
    /// </summary>
    /// <param name="step">1 for the next, -1 for the previous</param>
    public static void Cycle(int step)
    {
        // Tabs hidden in a collapsed group are passed over.
        for (int i = 1; i < Tabs.Count; i++)
        {
            int index = ((_active + step * i) % Tabs.Count + Tabs.Count) % Tabs.Count;
            if (!IsHidden(index))
            {
                Select(index);
                return;
            }
        }
    }

    public static void ToggleFollow() => Active?.ToggleFollow();

    public static void GoTop() => Active?.GoTop();

    /// <summary>
    /// Turns wrapping on or off for every tab, and saves the choice in state.txt.
    /// </summary>
    public static void ToggleWrap()
    {
        Workspace.State.SetWrap(!Wrapping);
        ShowSideScrollBar();
        SettingsChanged();
    }

    /// <summary>
    /// Shows the view's sideways scroll bar with wrapping off, and hides it with wrapping on, when
    /// there's never anything to the side. It stays while wrapping's off, greyed out when every
    /// line fits, so the rows don't change shape as wider lines come and go.
    /// </summary>
    private static void ShowSideScrollBar()
    {
        ShowScrollBar(_view, SB_HORZ, Wrapping ? 0 : 1);
        if (Wrapping) return;

        var none = new SCROLLINFO { cbSize = (uint)sizeof(SCROLLINFO), fMask = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_DISABLENOSCROLL };
        SetScrollInfo(_view, SB_HORZ, &none, 1);
    }

    /// <summary>
    /// Shows the Highlighting window, which writes the rules to highlight.txt and has every tab
    /// draw with them as soon as OK or Apply is pressed.
    /// </summary>
    public static void ShowHighlighting() => HighlightDialog.Show(_frame, Workspace, RulesChanged, EditRules);

    /// <summary>
    /// Opens highlight.txt in the .txt editor, for the Highlighting window's Edit file button.
    /// </summary>
    private static void EditRules() => Edit(Workspace.Rules);

    /// <summary>
    /// Draws everything that shows highlighting again, once the rules have changed.
    /// </summary>
    private static void RulesChanged()
    {
        InvalidateRect(_view, null, 0);
        FilterPane.Redraw();
        UpdateTitle();
    }

    /// <summary>
    /// Opens or closes the filter pane. With nothing to filter by yet, the Find bar opens too,
    /// ready to type in.
    /// </summary>
    public static void ToggleFilter()
    {
        FilterPane.Toggle();
        if (FilterPane.NeedsPattern) FindBar.Open();
    }

    public static void SelectAll()
    {
        if (FilterPane.HasFocus) FilterPane.SelectAll();
        else Active?.SelectAll();
    }

    /// <summary>
    /// Copies the selection to the clipboard, as text: the rows chosen in the filter pane if the
    /// keyboard's there, and the log's selection otherwise.
    /// </summary>
    public static void Copy()
    {
        if (!HasSelection || Active is not { } tab) return;

        string? text = FilterPane.HasFocus ? FilterPane.SelectedText(MaxCopyChars) : tab.SelectedText(MaxCopyChars);
        if (text is null)
        {
            ShowError(string.Format(Strings.SelectionTooBig, MaxCopyChars / (1024 * 1024)));
            return;
        }

        if (!SetClipboardText(text)) ShowError(Strings.ClipboardBusy);
    }

    /// <summary>
    /// Opens settings.txt in the .txt editor, for the Settings window's Edit file button.
    /// </summary>
    private static void EditSettings() => Edit(Workspace.Settings);

    /// <summary>
    /// Shows the Settings window, which writes what's changed to settings.txt and has every tab
    /// take it in as soon as OK or Apply is pressed.
    /// </summary>
    public static void ShowSettings() => SettingsDialog.Show(_frame, Workspace, SettingsChanged, EditSettings);

    /// <summary>
    /// Saves the filter pane's lines to a file, picked with the Save dialog: the chosen rows if a
    /// run of them is chosen, and all of them otherwise. The dialog's file type says how: just the
    /// lines, or a tab-separated table with each line's number, arrival time and what any capture
    /// groups caught.
    /// </summary>
    public static void ExportFilterResults()
    {
        if (Active is not { } tab || FilterPane.ExportRows() is not { } rows) return;

        string title = rows.Chosen ? string.Format(Strings.ExportChosenLines, rows.Hits.Length) : Language.Plural(rows.Hits.Length, Strings.ExportAllLinesOne, Strings.ExportAllLinesOther);
        string suggested = Path.Combine(Path.GetDirectoryName(tab.Path) ?? "", FilterExport.SuggestedName(tab.Name, rows.Pattern, rows.Exclude) + ".log");
        if (PickExportFile(suggested, title) is not { } pick) return;

        // Creating the file empties it first, which would be the end of a log that's open here.
        if (Tabs.Any(open => open.Path.Equals(Path.GetFullPath(pick.Path), StringComparison.OrdinalIgnoreCase)))
        {
            ShowError(string.Format(Strings.ExportOntoOpenFile, pick.Path));
            return;
        }

        nint cursor = SetCursor(LoadCursorW(0, IDC_WAIT));
        try
        {
            // The table gets a byte-order mark, so a spreadsheet reads anything beyond ASCII properly.
            using var writer = new StreamWriter(pick.Path, append: false, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: pick.Table));
            FilterExport.Write(writer, rows.Hits, tab.LineText, pick.Table, rows.Columns);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError(string.Format(Strings.CantExport, pick.Path, ErrorText.Describe(e)));
        }
        finally
        {
            SetCursor(cursor);
        }
    }

    /// <summary>
    /// Saves the settings, highlight rules and saved searches together in one file, through the
    /// Save dialog, to share them or carry them to another PC.
    /// </summary>
    public static void ExportSettings()
    {
        string suggested = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Strings.SettingsExportFileName);
        if (ShowFileDialog(save: true, suggested, Strings.ExportSettingsTitle, SettingsFilter, out _) is not { } path) return;

        var files = ConfigFiles.Select(config => (Path.GetFileName(config.Path), config.CurrentText()));
        try
        {
            ConfigText.Write(path, SettingsBundle.Format(files, DateTime.Now));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError(string.Format(Strings.CantExportSettings, path, ErrorText.Describe(e)));
        }
    }

    /// <summary>
    /// Replaces the config files with those in an exported settings file, after asking. The ones
    /// replaced are kept as .bak files, and the new ones take effect straight away.
    /// </summary>
    public static void ImportSettings()
    {
        string start = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "*.txt");
        if (ShowFileDialog(save: false, start, Strings.ImportSettingsTitle, SettingsFilter, out _) is not { } path) return;

        Dictionary<string, string> files;
        try
        {
            if (ConfigText.Read(path, out var problem, ConfigText.MaxBytes * ConfigFile.Names.Count) is not { } read)
            {
                ShowError(problem is { TooBig: true } big ? string.Format(Strings.NotAnExportTooBig, path, big.Size) : string.Format(Strings.NotAnExportNotText, path));
                return;
            }

            files = SettingsBundle.Parse(read.Text, ConfigFile.Names);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError(string.Format(Strings.CantRead, path, ErrorText.Describe(e)));
            return;
        }

        if (files.Count == 0)
        {
            ShowError(string.Format(Strings.NotAnExport, path, string.Join(", ", ConfigFile.Names.Select(name => $"[{name}]"))));
            return;
        }

        string folder = ConfigFile.Folder;
        string names = string.Join(", ", ConfigFile.Names.Where(files.ContainsKey));
        if (Ask(string.Format(Strings.ConfirmImport, names, Path.GetFileName(path), folder)) != IDYES) return;

        if (SettingsBundle.Import(folder, files) is { } error) ShowError(string.Format(Strings.CantImport, folder, error));
        ConfigChanged();
    }

    /// <summary>
    /// Puts the settings, highlight rules and saved searches back to their defaults, after asking,
    /// keeping the ones there now as .bak files. It's the way back from a file that's been saved
    /// over, or edited into a muddle.
    /// </summary>
    public static void ResetSettings()
    {
        string folder = ConfigFile.Folder;
        if (Ask(string.Format(Strings.ConfirmReset, folder)) != IDYES) return;

        var defaults = ConfigFiles.ToDictionary(config => Path.GetFileName(config.Path), config => config.DefaultContents);
        if (SettingsBundle.Import(folder, defaults) is { } error) ShowError(string.Format(Strings.CantReset, folder, error));
        ConfigChanged();
    }

    /// <summary>
    /// Takes in config files that have just been written: new rules, settings and searches, and
    /// whatever the title says about them.
    /// </summary>
    private static void ConfigChanged()
    {
        if (Workspace.Rules.Reload()) InvalidateRect(_view, null, 0);
        if (Workspace.Settings.Reload()) SettingsChanged();
        if (Workspace.Searches.Reload()) FilterPane.SearchesChanged();
        FilterPane.Redraw();
        UpdateTitle();
    }

    public static IReadOnlyList<SavedSearch> SavedSearches => Workspace.Searches.Searches;

    /// <summary>
    /// Reads the saved searches file again if it's been edited, so a menu of them is up to date
    /// even between polls.
    /// </summary>
    /// <returns>True if it was read again</returns>
    public static bool ReloadSearches()
    {
        if (!Workspace.Searches.ReloadIfChanged()) return false;
        FilterPane.SearchesChanged();
        UpdateTitle();
        return true;
    }

    /// <summary>
    /// Adds the Find bar's search to the saved searches, named after its text: the file's there
    /// to rename it in.
    /// </summary>
    public static void SaveSearch()
    {
        if (FindBar.CurrentSearch is not { } search) return;
        if (Workspace.Searches.Add(search) is { } error) ShowError(string.Format(Strings.CantSaveSearch, Workspace.Searches.Path, error));
    }

    public static void EditSearches() => Edit(Workspace.Searches);

    [UnmanagedCallersOnly]
    private static nint FrameProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            return OnFrameMessage(hwnd, msg, wParam, lParam);
        }
        catch (Exception e)
        {
            Unexpected.Report(e);
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static nint OnFrameMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        // Another Lostek asking which settings this one's on, to hand it files; registered at
        // run time, so it can't be a case.
        if (msg == SingleInstance.FolderMessage && msg != 0) return (nint)SingleInstance.Answer;

        switch (msg)
        {
            case WM_SIZE:
                NoteSize(hwnd, (uint)wParam);
                Layout();
                return 0;
            case WM_MOVE:
                RememberNormalPlace(hwnd);
                return 0;
            case WM_EXITSIZEMOVE:
                SavePlace();
                return 0;
            case WM_ENDSESSION when wParam != 0:
                // Windows is shutting down or signing out, and won't send WM_DESTROY.
                SavePlace();
                return 0;
            case WM_PAINT:
                PaintFrame(hwnd);
                return 0;
            case WM_ERASEBKGND:
                // The toolbar and strip are painted in full, and the view covers the rest.
                return 1;
            case WM_SETFOCUS:
                SetFocus(_view);
                return 0;
            case WM_LBUTTONDOWN:
            {
                int button = Bar.HitTest(LoWord(lParam), HiWord(lParam));
                if (button >= 0)
                {
                    RunTool(Toolbar.CommandAt(button));
                    SetFocus(_view);
                    return 0;
                }

                var findItem = FindBar.HitTest(LoWord(lParam), HiWord(lParam));
                if (findItem != FindItem.None)
                {
                    FindBar.Click(findItem);
                    return 0;
                }

                var hit = Strip.HitTest(LoWord(lParam), HiWord(lParam));
                if (hit.IsHeading) ToggleCollapsed(hit.Group!);
                else if (hit.Tab >= 0 && hit.OnClose) Close(hit.Tab);
                else if (hit.Tab >= 0) Select(hit.Tab);
                SetFocus(_view);
                return 0;
            }

            case WM_MBUTTONUP:
            {
                var hit = Strip.HitTest(LoWord(lParam), HiWord(lParam));
                if (hit.Tab >= 0) Close(hit.Tab);
                return 0;
            }

            case WM_CONTEXTMENU when ShowStripMenu(hwnd, lParam):
                return 0;

            case WM_MOUSEMOVE:
                Hover(hwnd, Bar.HitTest(LoWord(lParam), HiWord(lParam)), FindBar.HitTest(LoWord(lParam), HiWord(lParam)));
                return 0;
            case WM_MOUSELEAVE:
                Hover(hwnd, -1, FindItem.None);
                return 0;
            case WM_TIMER:
                Poll();
                return 0;
            case WM_DROPFILES:
                Open(DroppedPaths(wParam));
                return 0;
            case WM_DPICHANGED:
                var suggested = (RECT*)lParam;
                SetWindowPos(hwnd, 0, suggested->left, suggested->top, suggested->right - suggested->left,
                    suggested->bottom - suggested->top, SWP_NOZORDER | SWP_NOACTIVATE);
                Workspace.Dpi = (uint)HiWord(wParam);
                Strip.SetDpi(Workspace.Dpi);
                Bar.SetDpi(Workspace.Dpi);
                FindBar.SetDpi(Workspace.Dpi);
                FilterPane.SetDpi(Workspace.Dpi);
                SettingsChanged();
                return 0;
            case WM_COMMAND when FindBar.IsTextChange(wParam, lParam):
                FindBar.OnTextChanged();
                return 0;
            case WM_COMMAND:
                if (AppMenu.OnCommand(hwnd, (uint)LoWord(wParam))) return 0;
                break;
            case FindBar.WM_FIND_DONE:
                FindBar.OnSearchDone(wParam);
                return 0;
            case FindBar.WM_FIND_PROGRESS:
                FindBar.OnProgress(wParam, lParam);
                return 0;
            case WM_INITMENUPOPUP:
                AppMenu.OnInitMenuPopup(wParam);
                return 0;
            case WM_COPYDATA when SingleInstance.Receive(hwnd, lParam):
                return 1;
            case SingleInstance.WM_OPEN_HANDED:
                ShowHanded(hwnd);
                OpenHanded(hwnd);
                return 0;
            case AppMenu.WM_UPDATE_CHECKED:
                AppMenu.OnUpdateChecked(hwnd);
                return 0;
            case WM_DESTROY:
                SavePlace();
                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Brings the window to the front for another Lostek that's just handed it files, back from
    /// being minimised if it was, with any dialog that's up in front of it. With no files, as when
    /// Lostek was just started again, that's all it does.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    private static void ShowHanded(nint hwnd)
    {
        if (!_shown) return;
        if (IsIconic(hwnd) != 0) ShowWindow(hwnd, SW_RESTORE);
        SetForegroundWindow(GetLastActivePopup(hwnd));
    }

    /// <summary>
    /// Opens the files other Lostek windows handed over, switching to the last. They're left
    /// waiting, for the poll timer to try again, until the window's shown and while a dialog's up,
    /// rather than opened underneath it.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    private static void OpenHanded(nint hwnd)
    {
        if (!_shown || !SingleInstance.HasHanded || IsWindowEnabled(hwnd) == 0) return;

        // Not minimised, or an error about a file that can't be opened would be hidden with it.
        if (IsIconic(hwnd) != 0) ShowWindow(hwnd, SW_RESTORE);
        while (SingleInstance.NextHanded() is { } paths)
        {
            if (paths.Length > 0) Open(paths);
        }
    }

    /// <summary>
    /// Works out where the window opens: where it was last time, fitted onto the monitor it's
    /// nearest, or wherever Windows puts it if it's not been saved.
    /// </summary>
    /// <returns>Its left, top, width and height; null to leave it to Windows</returns>
    private static (int X, int Y, int Width, int Height)? StartPlace()
    {
        if (Workspace.State.Window is not { } saved) return null;

        var rect = new RECT { left = saved.X, top = saved.Y, right = saved.X + saved.Width, bottom = saved.Y + saved.Height };
        nint monitor = MonitorFromRect(&rect, MONITOR_DEFAULTTONEAREST);
        if (WorkArea(monitor) is not { } work) return null;

        uint dpi, dpiY;
        if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, &dpi, &dpiY) != 0) dpi = saved.Dpi;
        return WindowFit.Fit(saved, dpi, work);
    }

    /// <summary>
    /// Gets how Lostek was asked to show its window, as by a shortcut's Run setting.
    /// </summary>
    /// <returns>The SW_ value; null if none was given</returns>
    private static int? AskedShow()
    {
        var info = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        GetStartupInfoW(&info);
        return (info.dwFlags & STARTF_USESHOWWINDOW) != 0 ? info.wShowWindow : null;
    }

    /// <summary>
    /// Has the minimised window maximise, rather than go back to its place, when it's restored.
    /// </summary>
    private static void RestoreToMaximised()
    {
        var placement = new WINDOWPLACEMENT { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (GetWindowPlacement(_frame, &placement) == 0) return;
        placement.flags |= WPF_RESTORETOMAXIMIZED;
        SetWindowPlacement(_frame, &placement);
    }

    /// <summary>
    /// Notes where the window is, while it's neither maximised nor minimised: the place it goes
    /// back to, and the one that's saved.
    /// </summary>
    /// <param name="hwnd">The main window, which may not be in <see cref="_frame"/> yet while it's being made</param>
    private static void RememberNormalPlace(nint hwnd)
    {
        if (IsZoomed(hwnd) != 0 || IsIconic(hwnd) != 0) return;
        RECT rect;
        if (GetWindowRect(hwnd, &rect) != 0) _normalPlace = rect;
    }

    /// <summary>
    /// Keeps up with the window being resized, maximised and restored, saving straight away
    /// when it's maximised or restored. A resize by dragging is saved when the drag ends.
    /// </summary>
    /// <param name="hwnd">The main window</param>
    /// <param name="kind">WM_SIZE's SIZE_ value</param>
    private static void NoteSize(nint hwnd, uint kind)
    {
        if (kind == SIZE_MINIMIZED) return;
        if (kind == SIZE_RESTORED) RememberNormalPlace(hwnd);

        bool maximised = kind == SIZE_MAXIMIZED;
        if (maximised == _maximised) return;
        _maximised = maximised;
        if (_shown) SavePlace();
    }

    /// <summary>
    /// Saves where the window is to state.txt, if it's changed: its place when it isn't
    /// maximised, and whether it is.
    /// </summary>
    private static void SavePlace()
    {
        var rect = _normalPlace;
        if (!_shown || rect.right <= rect.left || rect.bottom <= rect.top) return;

        nint monitor = MonitorFromRect(&rect, MONITOR_DEFAULTTONEAREST);
        var place = (X: rect.left, Y: rect.top, Width: rect.right - rect.left, Height: rect.bottom - rect.top);
        uint dpi = DpiOf(monitor);

        // Maximised and then moved to another monitor (Win+Shift+arrow), it's there that it'd go
        // back to its place, not where it was before.
        nint now = MonitorFromWindow(_frame, MONITOR_DEFAULTTONEAREST);
        if (_maximised && now != monitor && WorkArea(monitor) is { } from && WorkArea(now) is { } to)
        {
            uint toDpi = DpiOf(now);
            place = WindowFit.Carry(place, from, dpi, to, toDpi);
            dpi = toDpi;
        }

        Workspace.State.SetWindow(new WindowPlace(place.X, place.Y, place.Width, place.Height, dpi, _maximised));
    }

    /// <summary>
    /// Gets a monitor's work area: the screen less the taskbar.
    /// </summary>
    /// <param name="monitor">The monitor</param>
    /// <returns>The work area; null if it can't be had</returns>
    private static (int Left, int Top, int Right, int Bottom)? WorkArea(nint monitor)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (GetMonitorInfoW(monitor, &info) == 0) return null;
        return (info.rcWork.left, info.rcWork.top, info.rcWork.right, info.rcWork.bottom);
    }

    /// <summary>
    /// Gets a monitor's DPI, or the window's if it can't be had.
    /// </summary>
    /// <param name="monitor">The monitor</param>
    /// <returns>Its DPI</returns>
    private static uint DpiOf(nint monitor)
    {
        uint dpi, dpiY;
        return GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, &dpi, &dpiY) == 0 ? dpi : GetDpiForWindow(_frame);
    }

    [UnmanagedCallersOnly]
    private static nint ViewProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            return OnViewMessage(hwnd, msg, wParam, lParam);
        }
        catch (Exception e)
        {
            Unexpected.Report(e);
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static nint OnViewMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_PAINT:
                PaintView(hwnd);
                return 0;
            case WM_ERASEBKGND:
                // Paint covers every pixel, so erasing first would only add flicker.
                return 1;
            case WM_SIZE:
                Workspace.Width = LoWord(lParam);
                Workspace.Height = HiWord(lParam);
                Active?.Relayout();
                return 0;
            case WM_LBUTTONDOWN:
                SetFocus(hwnd);
                if (Active is { } tab)
                {
                    tab.StartSelection((short)LoWord(lParam), (short)HiWord(lParam), GetKeyState(VK_SHIFT) < 0);
                    _dragging = true;
                    SetCapture(hwnd);
                }

                return 0;
            case WM_LBUTTONDBLCLK:
                Active?.SelectWordAt((short)LoWord(lParam), (short)HiWord(lParam));
                return 0;
            case WM_MOUSEMOVE when _dragging:
                Drag(hwnd, (short)LoWord(lParam), (short)HiWord(lParam));
                return 0;
            case WM_LBUTTONUP:
                if (_dragging) ReleaseCapture();
                return 0;
            case WM_CAPTURECHANGED:
                // However the drag ended, whether by letting go or by something taking the mouse.
                _dragging = false;
                KillTimer(hwnd, DragTimerId);
                return 0;
            case WM_TIMER when wParam == (nint)DragTimerId:
                DragScroll();
                return 0;
            case WM_CONTEXTMENU:
                ShowContextMenu(hwnd, lParam);
                return 0;
            case WM_VSCROLL:
                Active?.OnScrollBar(LoWord(wParam));
                return 0;
            case WM_HSCROLL:
                Active?.OnSideScrollBar(LoWord(wParam));
                return 0;
            case WM_MOUSEWHEEL when (wParam & MK_SHIFT) != 0 && !Wrapping:
                // Shift and the wheel scroll sideways, as in a browser: down goes right. With
                // wrapping on there's nothing to the side, so they scroll up and down as before.
                Active?.OnSideWheel(-(short)HiWord(wParam));
                return 0;
            case WM_MOUSEWHEEL:
                Active?.OnWheel((short)HiWord(wParam));
                return 0;
            case WM_MOUSEHWHEEL:
                Active?.OnSideWheel((short)HiWord(wParam));
                return 0;
            case WM_KEYDOWN:
                if (OnKey((int)wParam)) return 0;
                break;
            case WM_SYSKEYDOWN when wParam == 'Z':
                ToggleWrap();
                return 0;
            case WM_SYSCHAR when wParam is 'z' or 'Z':
                // Swallowed: left to the default handler, Alt+Z would beep for a menu with no Z.
                return 0;
            case WM_DROPFILES:
                Open(DroppedPaths(wParam));
                return 0;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Follows the mouse while a selection's dragged. Past the edge of the view, a timer keeps
    /// scrolling the text along until the mouse comes back or lets go.
    /// </summary>
    private static void Drag(nint hwnd, int x, int y)
    {
        _dragX = x;
        _dragY = y;
        Active?.ExtendSelection(x, Math.Clamp(y, 0, Math.Max(0, Workspace.Height - 1)));

        bool outside = y < 0 || y >= Workspace.Height || (!Wrapping && (x < 0 || x >= Workspace.Width));
        if (outside) SetTimer(hwnd, DragTimerId, DragMilliseconds, 0);
        else KillTimer(hwnd, DragTimerId);
    }

    /// <summary>
    /// Scrolls a dragged selection along, faster the further the mouse is past the view's edge.
    /// </summary>
    private static void DragScroll()
    {
        if (Active is not { } tab) return;

        int rows = SideScroll.DragSteps(_dragY, Workspace.Height, Workspace.LineHeight);
        int pixels = Wrapping ? 0 : SideScroll.DragSteps(_dragX, Workspace.Width, Workspace.AverageCharWidth) * Workspace.AverageCharWidth;
        tab.DragScroll(rows, pixels);
        tab.ExtendSelection(_dragX, Math.Clamp(_dragY, 0, Math.Max(0, Workspace.Height - 1)));
    }

    /// <summary>
    /// Shows Copy and Select all at the mouse, or at the view's corner when the menu key was used.
    /// </summary>
    private static void ShowContextMenu(nint hwnd, nint lParam)
    {
        POINT at;
        if (lParam == -1)
        {
            at = new POINT { x = 0, y = 0 };
            ClientToScreen(hwnd, &at);
        }
        else
        {
            at = new POINT { x = (short)LoWord(lParam), y = (short)HiWord(lParam) };
        }

        nint menu = AppMenu.CreateContextMenu();
        TrackPopupMenu(menu, TPM_RIGHTBUTTON, at.x, at.y, 0, _frame, null);
        DestroyMenu(menu);
    }

    /// <summary>
    /// Shows a tab's menu, or a group heading's, when the strip's right-clicked.
    /// </summary>
    /// <param name="hwnd">The frame</param>
    /// <param name="lParam">Where the mouse is, on the screen; -1 when the menu key was used</param>
    /// <returns>Whether it was over a tab or heading, and the menu shown</returns>
    private static bool ShowStripMenu(nint hwnd, nint lParam)
    {
        // The menu key goes to the view, which has the keyboard, so there's no point to go by.
        if (lParam == -1) return false;

        var at = new POINT { x = (short)LoWord(lParam), y = (short)HiWord(lParam) };
        var client = at;
        ScreenToClient(hwnd, &client);
        var hit = Strip.HitTest(client.x, client.y);
        if (!hit.IsHeading && hit.Tab < 0) return false;

        nint menu = hit.IsHeading ? AppMenu.CreateGroupMenu(hit.Group!) : AppMenu.CreateTabMenu(Tabs[hit.Tab]);
        TrackPopupMenu(menu, TPM_RIGHTBUTTON, at.x, at.y, 0, _frame, null);
        DestroyMenu(menu);
        return true;
    }

    /// <summary>
    /// Puts text on the clipboard.
    /// </summary>
    /// <returns>False if the clipboard couldn't be had</returns>
    private static bool SetClipboardText(string text)
    {
        // Other programs open the clipboard for a moment whenever it changes (clipboard history,
        // for one), so a busy clipboard is worth a few more tries before giving up.
        bool opened = false;
        for (int attempt = 0; attempt < 10 && !opened; attempt++)
        {
            opened = OpenClipboard(_frame) != 0;
            if (!opened) Thread.Sleep(20);
        }

        if (!opened) return false;
        try
        {
            EmptyClipboard();
            nuint bytes = (nuint)((text.Length + 1) * sizeof(char));
            nint memory = GlobalAlloc(GMEM_MOVEABLE, bytes);
            if (memory == 0) return false;

            char* target = (char*)GlobalLock(memory);
            text.AsSpan().CopyTo(new Span<char>(target, text.Length));
            target[text.Length] = '\0';
            GlobalUnlock(memory);

            // The clipboard owns the memory once it's taken it; until then it's still ours to free.
            if (SetClipboardData(CF_UNICODETEXT, memory) != 0) return true;
            GlobalFree(memory);
            return false;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// Handles the keys that belong to the window rather than to one tab, then hands the rest to
    /// the tab on show.
    /// </summary>
    private static bool OnKey(int key)
    {
        bool control = GetKeyState(VK_CONTROL) < 0;
        bool shift = GetKeyState(VK_SHIFT) < 0;
        switch (key)
        {
            case 'O' when control: ShowOpenDialog(); return true;
            case 'W' when control: CloseActive(); return true;
            case 'H' when control: ShowHighlighting(); return true;
            case 'L' when control: ToggleFilter(); return true;
            case 'C' when control: Copy(); return true;
            case 'F' when control: FindBar.Open(); return true;
            case VK_F3: FindBar.Find(forward: !shift); return true;
            case 'A' when control: SelectAll(); return true;
            case VK_ESCAPE when Active is { HasSelection: true } tab: tab.ClearSelection(); return true;
            case VK_ESCAPE when FindBar.Visible: FindBar.Close(); return true;
            case VK_ESCAPE when Active is { HasLineMark: true } tab: tab.ClearSelection(); return true;
            case VK_OEM_COMMA when control: ShowSettings(); return true;
            case VK_TAB when control: Cycle(shift ? -1 : 1); return true;
            case VK_NEXT when control: Cycle(1); return true;
            case VK_PRIOR when control: Cycle(-1); return true;
            default: return Active?.OnKey(key) ?? false;
        }
    }

    /// <summary>
    /// Shows a tab.
    /// </summary>
    /// <param name="index">The tab</param>
    /// <param name="reveal">Expand its group if it's collapsed</param>
    private static void Select(int index, bool reveal = true)
    {
        if (reveal && Tabs[index].Group is { } group && Collapsed.Remove(group)) Layout();
        if (_active >= 0 && _active < Tabs.Count) Tabs[_active].IsActive = false;
        _active = index;
        Tabs[index].Activate();
        FindBar.TabChanged();
        FilterPane.TabChanged();
        UpdateTitle();
        InvalidateStrip();
        InvalidateToolbar();
        SaveSession();
    }

    /// <summary>
    /// Reopens the tabs that were open last time, showing the one that was on show. A file that's
    /// gone since is left out without a fuss.
    /// </summary>
    /// <remarks>
    /// A session that's been edited by hand may have a group's tabs apart, or its name in more than
    /// one case. Once they're tidied up, the session's saved again, so the file says what's shown.
    /// </remarks>
    private static void Restore()
    {
        OpenSession(Session.Load(Session.DefaultPath), out bool tidied);
        if (tidied) SaveSession();
    }

    /// <summary>
    /// Opens a session's tabs alongside any already open, and shows the one that was on show,
    /// without saving partway through.
    /// </summary>
    /// <param name="session">The session</param>
    /// <param name="tidied">Whether its groups had to be tidied up: tabs gathered together, or a name written alike</param>
    /// <returns>The files that couldn't be opened, each with why</returns>
    private static List<string> OpenSession(SessionState session, out bool tidied)
    {
        tidied = false;
        if (session.Paths.Count == 0) return [];

        _restoring = true;
        try
        {
            var failed = Open(session.Paths, quiet: true);
            for (int i = 0; i < session.Paths.Count; i++)
            {
                if (session.EncodingOf(i) is not { } encoding) continue;
                Tabs.Find(tab => tab.Path.Equals(Path.GetFullPath(session.Paths[i]), StringComparison.OrdinalIgnoreCase))?.ChooseEncoding(encoding);
            }

            tidied = ApplyGroups(session);
            string shown = session.Paths[session.Active];
            int index = Tabs.FindIndex(tab => tab.Path.Equals(shown, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) Select(index, reveal: false);
            return failed;
        }
        finally
        {
            _restoring = false;
        }
    }

    /// <summary>
    /// Puts a session's tabs in their groups, keeping each group's tabs together, and collapses the
    /// groups that were.
    /// </summary>
    /// <returns>Whether anything had to be tidied up: tabs gathered together, or a name written alike</returns>
    private static bool ApplyGroups(SessionState session)
    {
        if (session.Groups is null) return false;

        bool renamed = false;
        for (int i = 0; i < session.Paths.Count; i++)
        {
            if (session.GroupOf(i) is not { } group) continue;

            string full;
            try
            {
                full = Path.GetFullPath(session.Paths[i]);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            // Written in another case, it's still the same group, and takes the name as it's first written.
            if (Tabs.Find(tab => tab.Path.Equals(full, StringComparison.OrdinalIgnoreCase)) is { } found)
            {
                found.Group = GroupNames.Find(name => TabGroups.Names.Equals(name, group)) ?? group;
                renamed |= found.Group != group;
            }
        }

        bool moved = Regather();
        foreach (string group in TabGroups.Distinct(Tabs.Select(tab => tab.Group)))
        {
            if (session.IsCollapsed(group)) Collapsed.Add(group);
        }

        Layout();
        return renamed || moved;
    }

    private static SessionState CurrentSession() =>
        new(Tabs.Select(tab => tab.Path).ToList(), _active, Tabs.Any(tab => tab.ChosenEncoding is not null) ? Tabs.Select(tab => tab.ChosenEncoding).ToList() : null,
            Tabs.Any(tab => tab.Group is not null) ? Tabs.Select(tab => tab.Group).ToList() : null, Collapsed.Count > 0 ? [.. Collapsed.Order(TabGroups.Names)] : null);

    /// <summary>
    /// Asks for a session file with the Save or Open dialog, starting in the sessions folder.
    /// </summary>
    /// <param name="save">The Save dialog, which asks before replacing a file; otherwise the Open one</param>
    /// <returns>The file, or null if the dialog was cancelled</returns>
    private static string? PickSessionFile(bool save)
    {
        string folder = Session.NamedFolder;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The dialog starts somewhere else, which is no great loss.
        }

        // Windows ignores lpstrInitialDir once it remembers a folder this app last used, so the
        // starting point goes in the file name box as a full path: a suggested name in the sessions
        // folder for Save, and a pattern for the folder's sessions for Open.
        string start = save
            ? Path.Combine(folder, (Active is { } active ? Path.GetFileNameWithoutExtension(active.Name) : Strings.DefaultSessionName) + Session.Extension)
            : Path.Combine(folder, "*" + Session.Extension);

        return ShowFileDialog(save, start, save ? Strings.SaveSessionTitle : Strings.OpenSessionTitle, $"{Strings.FileTypeSessions} (*.txt)\0*.txt\0{Strings.FileTypeAllFiles} (*.*)\0*.*\0\0", out _);
    }

    /// <summary>
    /// Asks where to export to, with the Save dialog.
    /// </summary>
    /// <param name="suggested">The full path to start with</param>
    /// <param name="title">The dialog's title</param>
    /// <returns>The file, and whether to write a table rather than just the lines; null if the dialog was cancelled</returns>
    private static (string Path, bool Table)? PickExportFile(string suggested, string title)
    {
        string filter = $"{Strings.FileTypeLinesAsTheyAre} (*.log)\0*.log\0{Strings.FileTypeTable} (*.tsv)\0*.tsv\0{Strings.FileTypeAllFiles} (*.*)\0*.*\0\0";
        if (ShowFileDialog(save: true, suggested, title, filter, out uint type) is not { } picked) return null;

        bool table = type == 2 || Path.GetExtension(picked).Equals(".tsv", StringComparison.OrdinalIgnoreCase);
        return (picked, table);
    }

    /// <summary>
    /// Shows the Save or Open dialog for one file.
    /// </summary>
    /// <param name="save">The Save dialog, which asks before replacing a file; otherwise the Open one</param>
    /// <param name="start">What's in the file name box to begin with. Windows ignores the starting
    /// folder it's given once it remembers one this app last used, so a full path here is how to
    /// start somewhere in particular.</param>
    /// <param name="title">The dialog's title</param>
    /// <param name="filter">The file types, as pairs of null-terminated strings ending in another null</param>
    /// <param name="filterIndex">Which file type was picked, counting from 1</param>
    /// <returns>The file, or null if the dialog was cancelled</returns>
    private static string? ShowFileDialog(bool save, string start, string title, string filter, out uint filterIndex)
    {
        filterIndex = 0;
        const int size = 1024;
        char[] buffer = new char[size];
        start.AsSpan(0, Math.Min(start.Length, size - 1)).CopyTo(buffer);

        // The first file type's extension goes on a name typed without one.
        string extension = filter.Split('\0')[1].TrimStart('*', '.');
        fixed (char* path = buffer)
        fixed (char* types = filter)
        fixed (char* defaultExtension = extension)
        fixed (char* caption = title)
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = _frame,
                lpstrFilter = types,
                nFilterIndex = 1,
                lpstrFile = path,
                nMaxFile = size,
                lpstrDefExt = defaultExtension,
                lpstrTitle = caption,
                Flags = OFN_EXPLORER | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR | (save ? OFN_OVERWRITEPROMPT : OFN_FILEMUSTEXIST),
            };
            int picked = save ? GetSaveFileNameW(&ofn) : GetOpenFileNameW(&ofn);
            if (picked == 0) return null;

            filterIndex = ofn.nFilterIndex;
            return new string(path);
        }
    }

    /// <summary>
    /// Saves the open tabs as the session, if that's turned on and this isn't a run started with
    /// files of its own. Called whenever the tabs change, so it's up to date however Lostek ends.
    /// </summary>
    private static void SaveSession()
    {
        if (_startedWithFiles || _restoring || !Workspace.Settings.Values.RestoreSession) return;
        Session.Save(Session.DefaultPath, CurrentSession());
    }

    private static void Close(int index) => CloseTabs([Tabs[index]]);

    /// <summary>
    /// Closes some tabs together, then shows the tab that was on show if it's still open, or else
    /// the nearest to where they were that isn't hidden. Closing a group's tabs this way doesn't
    /// show each of them on the way.
    /// </summary>
    /// <param name="closing">The tabs, in order</param>
    private static void CloseTabs(IReadOnlyList<LogView> closing)
    {
        if (closing.Count == 0) return;

        var active = Active;
        int at = Tabs.IndexOf(closing[0]);
        foreach (var tab in closing)
        {
            tab.Dispose();
            Tabs.Remove(tab);
        }

        ForgetEmptyGroups();
        if (Tabs.Count == 0)
        {
            ShowNothing();
            SaveSession();
            return;
        }

        _active = active is null ? -1 : Tabs.IndexOf(active);
        Layout();
        int next = _active >= 0 ? _active : TabGroups.NearestShown(Enumerable.Range(0, Tabs.Count).Select(IsHidden).ToList(), at);
        Select(next, reveal: false);
    }

    /// <summary>
    /// Closes every tab, without saving the session on the way.
    /// </summary>
    private static void CloseAll()
    {
        foreach (var tab in Tabs) tab.Dispose();
        Tabs.Clear();
        Collapsed.Clear();
        ShowNothing();
    }

    /// <summary>
    /// Shows the empty window there is when no tabs are open.
    /// </summary>
    private static void ShowNothing()
    {
        _active = -1;
        FilterPane.TabChanged();
        var none = new SCROLLINFO { cbSize = (uint)sizeof(SCROLLINFO), fMask = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_DISABLENOSCROLL };
        SetScrollInfo(_view, SB_VERT, &none, 1);
        ShowSideScrollBar();
        Layout();
        UpdateTitle();
        InvalidateRect(_view, null, 0);
    }

    /// <summary>
    /// Called on the timer: reloads edited config files, and polls every tab, not just the one on
    /// show, so a background tab can say its file's changed.
    /// </summary>
    private static void Poll()
    {
        if (Workspace.Rules.ReloadIfChanged())
        {
            InvalidateRect(_view, null, 0);
            FilterPane.Redraw();
            UpdateTitle();
        }

        if (Workspace.Settings.ReloadIfChanged()) SettingsChanged();
        if (!ReloadSearches()) FilterPane.SearchesSettled();

        // A tab whose file goes missing, or comes back, gets a longer or shorter label.
        bool relabelled = false;
        foreach (var tab in Tabs)
        {
            bool wasMissing = tab.IsMissing;
            tab.Poll();
            relabelled |= tab.IsMissing != wasMissing;
        }

        if (relabelled) Layout();
        FilterPane.Wake();
        OpenHanded(_frame);
    }

    /// <summary>
    /// Gets what sets how wide a line's drawn: the font, its size, the tab width and the DPI.
    /// </summary>
    private static (string Font, double Size, int TabWidth, uint Dpi) LineWidths()
    {
        var values = Workspace.Settings.Values;
        return (values.Font, values.FontSize, values.TabWidth, Workspace.Dpi);
    }

    /// <summary>
    /// Takes in new settings: a new font, rows of a new shape in every tab, and perhaps the tabs on
    /// another side.
    /// </summary>
    private static void SettingsChanged()
    {
        Workspace.CreateFont();
        Layout();

        // Only a change to how wide the text is drawn means measuring lines again: doing it for
        // any setting would lose how far the tabs are scrolled sideways.
        var widths = LineWidths();
        bool remeasure = widths != _measuredWith;
        _measuredWith = widths;
        foreach (var tab in Tabs)
        {
            if (remeasure) tab.Remeasure();
            else tab.Relayout();
        }

        FilterPane.Redraw();
        UpdateTitle();
        InvalidateRect(_view, null, 0);

        // In case restoring the session, or keeping to one window, has just been turned on.
        SaveSession();
        if (Workspace.Settings.Values.SingleInstance) SingleInstance.Claim(ConfigFile.Folder);
    }

    /// <summary>
    /// Called by a tab when something about it has changed.
    /// </summary>
    private static void OnTabChanged(LogView tab)
    {
        if (!tab.IsActive)
        {
            InvalidateStrip();
            return;
        }

        // The tab on show may have started or stopped following, which the toolbar shows.
        UpdateTitle();
        InvalidateToolbar();
    }

    /// <summary>
    /// Does what a toolbar button's for.
    /// </summary>
    private static void RunTool(ToolCommand command)
    {
        switch (command)
        {
            case ToolCommand.Open: ShowOpenDialog(); break;
            case ToolCommand.Follow: ToggleFollow(); break;
            case ToolCommand.Wrap: ToggleWrap(); break;
            case ToolCommand.Highlighting: ShowHighlighting(); break;
        }
    }

    /// <summary>
    /// Says how each toolbar button should look: the toggles follow the tab on show and the
    /// settings, so they change when the state does, however it was changed.
    /// </summary>
    private static ToolState ToolStateOf(ToolCommand command) => command switch
    {
        ToolCommand.Follow => new ToolState(Following, HasTabs),
        ToolCommand.Wrap => new ToolState(Wrapping, true),
        _ => new ToolState(false, true),
    };

    /// <summary>
    /// Highlights the toolbar or Find bar button under the mouse, and asks to be told when the
    /// mouse leaves.
    /// </summary>
    private static void Hover(nint hwnd, int button, FindItem findItem)
    {
        if (button == Bar.Hovered && findItem == FindBar.Hovered) return;

        if (button != Bar.Hovered)
        {
            Bar.Hovered = button;
            InvalidateToolbar();
        }

        if (findItem != FindBar.Hovered)
        {
            FindBar.Hovered = findItem;
            var bounds = FindBar.Bounds;
            InvalidateRect(_frame, &bounds, 0);
        }

        if (button < 0 && findItem == FindItem.None) return;

        var track = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TME_LEAVE, hwndTrack = hwnd };
        TrackMouseEvent(&track);
    }

    /// <summary>
    /// Places the toolbar, the strip, the view and the filter pane under it. The strip only shows
    /// while there's a tab to show.
    /// </summary>
    private static void Layout()
    {
        RECT client;
        GetClientRect(_frame, &client);
        int top = Bar.Arrange(Workspace.Settings.Values.Toolbar, client.right);
        int find = FindBar.Arrange(client.right, client.bottom);
        Strip.Arrange(Tabs, Collapsed, Workspace.Settings.Values.Tabs, client.right, client.bottom - find, top);
        var findBounds = FindBar.Bounds;
        InvalidateRect(_frame, &findBounds, 0);

        var view = FilterPane.Arrange(Strip.ViewBounds);
        MoveWindow(_view, view.left, view.top, Math.Max(0, view.right - view.left), Math.Max(0, view.bottom - view.top), 1);
        InvalidateToolbar();
        InvalidateStrip();
    }

    private static void InvalidateStrip()
    {
        var bounds = Strip.Bounds;
        InvalidateRect(_frame, &bounds, 0);
    }

    private static void InvalidateToolbar()
    {
        var bounds = Bar.Bounds;
        InvalidateRect(_frame, &bounds, 0);
    }

    private static void PaintFrame(nint hwnd)
    {
        PAINTSTRUCT ps;
        nint screen = BeginPaint(hwnd, &ps);
        try
        {
            PaintPart(screen, Bar.Bounds, dc => Bar.Draw(dc, ToolStateOf));
            PaintPart(screen, Strip.Bounds, dc => Strip.Draw(dc, Tabs, _active, Collapsed));
            PaintPart(screen, FindBar.Bounds, FindBar.Draw);
        }
        finally
        {
            // Even if drawing failed, so the window isn't left asking to be painted, or holding the DC.
            EndPaint(hwnd, &ps);
        }
    }

    /// <summary>
    /// Draws one part of the frame into a bitmap and copies it across in one go, so it doesn't flicker.
    /// </summary>
    private static void PaintPart(nint screen, RECT bounds, Action<nint> draw)
    {
        int width = bounds.right - bounds.left;
        int height = bounds.bottom - bounds.top;
        if (width <= 0 || height <= 0) return;

        nint dc = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, width, height);
        nint old = SelectObject(dc, bitmap);
        try
        {
            draw(dc);
            BitBlt(screen, bounds.left, bounds.top, width, height, dc, 0, 0, SRCCOPY);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    private static void PaintView(nint hwnd)
    {
        PAINTSTRUCT ps;
        nint screen = BeginPaint(hwnd, &ps);

        // Draw into a bitmap and copy it across in one go, so a fast-moving log doesn't flicker.
        int width = Math.Max(1, Workspace.Width);
        int height = Math.Max(1, Workspace.Height);
        nint dc = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, width, height);
        nint oldBitmap = SelectObject(dc, bitmap);
        nint oldFont = SelectObject(dc, Workspace.Font);
        try
        {
            int y = Active?.Draw(dc) ?? DrawHint(dc);
            if (y < height)
            {
                SetBkColor(dc, ViewBack);
                var rest = new RECT { left = 0, top = y, right = width, bottom = height };
                ExtTextOutW(dc, 0, 0, ETO_OPAQUE, &rest, null, 0, null);
            }

            BitBlt(screen, 0, 0, width, height, dc, 0, 0, SRCCOPY);
        }
        finally
        {
            // Even if drawing failed, so nothing's leaked and the window isn't left asking to be painted.
            SelectObject(dc, oldFont);
            SelectObject(dc, oldBitmap);
            DeleteObject(bitmap);
            DeleteDC(dc);
            EndPaint(hwnd, &ps);
        }

        Active?.AfterPaint();
    }

    private static int DrawHint(nint dc)
    {
        SetTextColor(dc, HintFore);
        SetBkColor(dc, ViewBack);
        int lineHeight = Workspace.LineHeight;
        var rect = new RECT { left = 0, top = 0, right = Workspace.Width, bottom = lineHeight };
        string hint = Strings.DropHint;
        fixed (char* text = hint)
        {
            ExtTextOutW(dc, 4, Workspace.Settings.Values.TextOffset, ETO_OPAQUE | ETO_CLIPPED, &rect, text, (uint)hint.Length, null);
        }

        return lineHeight;
    }

    private static void UpdateTitle()
    {
        string title = Active is { } active ? $"{active.Title()} - Lostek" : "Lostek";
        if (Workspace.Problems() is { } problems) title = $"[{problems}] {title}";
        if (title == _title) return;

        _title = title;
        fixed (char* text = title)
        {
            SetWindowTextW(_frame, text);
        }
    }

    private static List<string> DroppedPaths(nint drop)
    {
        var paths = new List<string>();
        uint count = DragQueryFileW(drop, uint.MaxValue, null, 0);
        char* path = stackalloc char[1024];
        for (uint i = 0; i < count; i++)
        {
            uint length = DragQueryFileW(drop, i, path, 1024);
            if (length > 0) paths.Add(new string(path, 0, (int)length));
        }

        DragFinish(drop);
        return paths;
    }

    /// <summary>
    /// Opens a config file in whatever edits .txt files. Saving it is enough, because the poll
    /// notices and reloads it.
    /// </summary>
    private static void Edit(ConfigFile config)
    {
        fixed (char* verb = "open")
        fixed (char* file = config.Path)
        {
            ShellExecuteW(_frame, verb, file, null, null, SW_SHOWNORMAL);
        }
    }

    private static string SettingsFilter => $"{Strings.FileTypeSettings} (*.txt)\0*.txt\0{Strings.FileTypeAllFiles} (*.*)\0*.*\0\0";

    private static IEnumerable<ConfigFile> ConfigFiles => [Workspace.Settings, Workspace.Rules, Workspace.Searches];

    /// <summary>
    /// Asks Yes or No before something that replaces the user's files. No is the button Enter
    /// presses, so going ahead takes a deliberate choice.
    /// </summary>
    /// <param name="message">The question</param>
    /// <returns>IDYES or IDNO</returns>
    private static int Ask(string message)
    {
        fixed (char* text = message)
        fixed (char* caption = "Lostek")
        {
            return MessageBoxW(_frame, text, caption, MB_ICONQUESTION | MB_YESNO | MB_DEFBUTTON2);
        }
    }

    private static void ShowError(string message)
    {
        fixed (char* text = message)
        fixed (char* caption = "Lostek")
        {
            MessageBoxW(_frame, text, caption, MB_ICONERROR);
        }
    }
}
