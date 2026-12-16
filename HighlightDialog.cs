using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// The Highlighting window. The rules are listed down the left in order, each row drawn as the
/// lines it matches will look in the log. The chosen rule's details are on the right: what it
/// looks for and how, its colours as swatches, its style as B, I, U and S toggles, and a preview
/// of two sample lines with the rule applied. It changes the rules in the file's own layout, so
/// the comments in highlight.txt stay put.
/// </summary>
internal static unsafe class HighlightDialog
{
    private const int RulesId = 10;
    private const int AddId = 11;
    private const int DeleteId = 12;
    private const int UpId = 13;
    private const int DownId = 14;
    private const int ForeId = 20;
    private const int ForePickId = 21;
    private const int BackId = 22;
    private const int BackPickId = 23;
    private const int TextId = 30;
    private const int MatchCaseId = 40;
    private const int InvertId = 41;
    private const int BoldId = 42;
    private const int ItalicId = 43;
    private const int UnderlineId = 44;
    private const int StrikeoutId = 45;
    private const int RegexId = 46;
    private const int EditFileId = 50;
    private const int ApplyId = 51;
    private const int PreviewId = 60;
    private const int RulesLabelId = 70;
    private const int LookForLabelId = 71;
    private const int ForeLabelId = 72;
    private const int BackLabelId = 73;
    private const int StyleLabelId = 74;
    private const int PreviewLabelId = 75;

    // The layout, in pixels at 96 DPI: the rules on the left, the chosen rule on the right. They
    // share the width, but the right pane never gets less than it needs for its colour rows.
    private const int Margin = 12;
    private const int Gap = 18;
    private const int RowHeight = 23;
    private const int ButtonWidth = 80;
    private const int StartWidth = 1184;
    private const int StartHeight = 400;
    private const int LeastWidth = 600;
    private const int LeastHeight = 360;

    // The label column beside the colours and style, measured from its labels when the window
    // opens, and the narrowest the right pane can be for everything in it to fit.
    private static int _labelWidth = 86;
    private static int _leastRightWidth = 300;

    // How far in Regular expression sits, beside Match case, measured as the window opens.
    private static int _secondColumn = 140;

    /// <summary>
    /// The colours in the lists: black to white through seven greys, which suit quietening the
    /// lines that don't matter; the basic colours, by their usual web names, and the deep red
    /// the default rules use for fatal errors; and pale ones that suit a background. Default
    /// comes before them, and Custom after, for a colour picked with the colour dialog.
    /// </summary>
    private static readonly (string Name, uint Colour)[] Palette =
    [
        (Strings.ColourBlack, Rgb(0x000000)), (Grey(1), Rgb(0x202020)), (Grey(2), Rgb(0x404040)), (Grey(3), Rgb(0x606060)), (Grey(4), Rgb(0x808080)),
        (Grey(5), Rgb(0xA0A0A0)), (Grey(6), Rgb(0xC0C0C0)), (Grey(7), Rgb(0xE0E0E0)), (Strings.ColourWhite, Rgb(0xFFFFFF)),
        (Strings.ColourMaroon, Rgb(0x800000)), (Strings.ColourDeepRed, Rgb(0xC02020)), (Strings.ColourRed, Rgb(0xFF0000)),
        (Strings.ColourOlive, Rgb(0x808000)), (Strings.ColourYellow, Rgb(0xFFFF00)), (Strings.ColourGreen, Rgb(0x008000)), (Strings.ColourLime, Rgb(0x00FF00)),
        (Strings.ColourTeal, Rgb(0x008080)), (Strings.ColourCyan, Rgb(0x00FFFF)), (Strings.ColourNavy, Rgb(0x000080)), (Strings.ColourBlue, Rgb(0x0000FF)),
        (Strings.ColourPurple, Rgb(0x800080)), (Strings.ColourMagenta, Rgb(0xFF00FF)),
        (Strings.ColourPaleRed, Rgb(0xFFC8C8)), (Strings.ColourPaleYellow, Rgb(0xFFF0AA)), (Strings.ColourPaleGreen, Rgb(0xC8F0C8)), (Strings.ColourPaleBlue, Rgb(0xC8DCFF)),
    ];

    // Custom comes after Default and the list's colours.
    private static int CustomIndex => Palette.Length + 1;

    /// <summary>
    /// Colours worth having to hand in the colour dialog's custom row: pale ones that suit a
    /// background, and strong ones that suit text.
    /// </summary>
    private static readonly uint[] Suggested =
    [
        0xFFC8C8, 0xFFF0AA, 0xC8F0C8, 0xC8DCFF, 0xF0D2F0, 0xE6E6E6, 0xFFDCB4, 0xC8F0F0,
        0xC02020, 0xB46400, 0x008000, 0x0050C8, 0x800080, 0x808080, 0x000000, 0xFFFFFF,
    ];

    private static readonly DialogFrame Frame = new();

    private static string Grey(int shade) => string.Format(Strings.ColourGrey, shade);

    // The colour dialog's custom colours, kept while Lostek's open.
    private static readonly uint[] CustomColours = Suggested.Select(Rgb).ToArray();

    // The UI font in each style, for the B, I, U and S toggles.
    private static readonly nint[] StyleFonts = new nint[4];

    private static Workspace _workspace = null!;
    private static Action _applied = null!;
    private static Action _editFile = null!;
    private static HighlightDocument _document = new();
    private static int _selected = -1;

    // Set while the controls are being filled in from a rule, so their change notices don't
    // write back into it.
    private static bool _loading;

    /// <summary>
    /// Shows the window over the main one, and returns once it's closed.
    /// </summary>
    /// <param name="owner">The main window, disabled while this is open</param>
    /// <param name="workspace">Where the rules are</param>
    /// <param name="applied">Called once new rules have been written and read back, to draw with them</param>
    /// <param name="editFile">Opens highlight.txt in a text editor, for the Edit file button</param>
    public static void Show(nint owner, Workspace workspace, Action applied, Action editFile)
    {
        if (Frame.IsOpen) return;

        _workspace = workspace;
        _applied = applied;
        _editFile = editFile;
        _document = workspace.Rules.ReadDocument();
        _selected = _document.Entries.Count > 0 ? 0 : -1;
        _labelWidth = Math.Max(60, DialogFrame.Widest(Strings.HighlightTextColour, Strings.HighlightBackground, Strings.HighlightStyle) + 10);
        _secondColumn = DialogFrame.Widest(Strings.MatchCase, Strings.HighlightInvertMatch) + 24 + 16;
        _leastRightWidth = Math.Max(_labelWidth + 176 + 30, Math.Max(DialogFrame.Widest(Strings.HighlightLookFor), _secondColumn + DialogFrame.Widest(Strings.HighlightRegex) + 24));
        int leastWidth = Math.Max(LeastWidth, 2 * Margin + Gap + 240 + _leastRightWidth);
        if (!Frame.Create(owner, "Lostek.Highlighting", &Proc, Strings.HighlightTitle, Math.Max(StartWidth, leastWidth), StartHeight, (leastWidth, LeastHeight))) return;

        MakeStyleFonts();
        AddControls();
        Layout();
        FillRules();
        Load();
        Frame.Run();

        foreach (nint font in StyleFonts) DeleteObject(font);
        Array.Clear(StyleFonts);
    }

    /// <summary>
    /// Makes the controls, which <see cref="Layout"/> then puts in place.
    /// </summary>
    private static void AddControls()
    {
        Frame.Add("STATIC", Strings.HighlightRules, SS_LEFT | SS_ENDELLIPSIS, RulesLabelId, 0, 0, 0, 0);
        Frame.Add("LISTBOX", null, LBS_OWNERDRAWFIXED | LBS_NOTIFY | LBS_NOINTEGRALHEIGHT | WS_VSCROLL | WS_TABSTOP, RulesId, 0, 0, 0, 0, WS_EX_CLIENTEDGE);
        Frame.Add("BUTTON", Strings.HighlightNewRule, BS_PUSHBUTTON | WS_TABSTOP, AddId, 0, 0, 0, 0);
        Frame.Add("BUTTON", Strings.HighlightRemove, BS_PUSHBUTTON | WS_TABSTOP, DeleteId, 0, 0, 0, 0);
        Frame.Add("BUTTON", "▲", BS_PUSHBUTTON | WS_TABSTOP, UpId, 0, 0, 0, 0);
        Frame.Add("BUTTON", "▼", BS_PUSHBUTTON | WS_TABSTOP, DownId, 0, 0, 0, 0);

        Frame.Add("STATIC", Strings.HighlightLookFor, SS_LEFT, LookForLabelId, 0, 0, 0, 0);
        Frame.Add("EDIT", null, ES_AUTOHSCROLL | WS_TABSTOP, TextId, 0, 0, 0, 0, WS_EX_CLIENTEDGE);
        Frame.Add("BUTTON", Strings.MatchCase, BS_AUTOCHECKBOX | WS_TABSTOP, MatchCaseId, 0, 0, 0, 0);
        Frame.Add("BUTTON", Strings.HighlightRegex, BS_AUTOCHECKBOX | WS_TABSTOP, RegexId, 0, 0, 0, 0);
        Frame.Add("BUTTON", Strings.HighlightInvertMatch, BS_AUTOCHECKBOX | WS_TABSTOP, InvertId, 0, 0, 0, 0);

        // Each colour: a list of colours drawn as swatches, and ... for any colour at all.
        foreach (var (label, text, list, pick) in new[] { (ForeLabelId, Strings.HighlightTextColour, ForeId, ForePickId), (BackLabelId, Strings.HighlightBackground, BackId, BackPickId) })
        {
            Frame.Add("STATIC", text, SS_LEFT | SS_CENTERIMAGE, label, 0, 0, 0, 0);
            nint colours = Frame.Add("COMBOBOX", null, CBS_DROPDOWNLIST | CBS_OWNERDRAWFIXED | WS_VSCROLL | WS_TABSTOP, list, 0, 0, 0, 0);
            for (int i = 0; i <= CustomIndex; i++) SendMessageW(colours, CB_ADDSTRING, 0, 0);
            Frame.Add("BUTTON", "...", BS_PUSHBUTTON | WS_TABSTOP, pick, 0, 0, 0, 0);
        }

        // The style, as toggles each drawn in its own style.
        Frame.Add("STATIC", Strings.HighlightStyle, SS_LEFT | SS_CENTERIMAGE, StyleLabelId, 0, 0, 0, 0);
        foreach (var (id, letter, index) in new[] { (BoldId, Strings.StyleBold, 0), (ItalicId, Strings.StyleItalic, 1), (UnderlineId, Strings.StyleUnderline, 2), (StrikeoutId, Strings.StyleStrikethrough, 3) })
        {
            nint toggle = Frame.Add("BUTTON", letter, BS_AUTOCHECKBOX | BS_PUSHLIKE | WS_TABSTOP, id, 0, 0, 0, 0);
            SendMessageW(toggle, WM_SETFONT, StyleFonts[index], 0);
        }

        Frame.Add("STATIC", Strings.HighlightPreview, SS_LEFT, PreviewLabelId, 0, 0, 0, 0);
        Frame.Add("STATIC", null, SS_OWNERDRAW, PreviewId, 0, 0, 0, 0);

        Frame.Add("BUTTON", Strings.ButtonEditFile, BS_PUSHBUTTON | WS_TABSTOP, EditFileId, 0, 0, 0, 0);
        Frame.Add("BUTTON", Strings.ButtonOK, BS_DEFPUSHBUTTON | WS_TABSTOP, IDOK, 0, 0, 0, 0);
        Frame.Add("BUTTON", Strings.ButtonCancel, BS_PUSHBUTTON | WS_TABSTOP, IDCANCEL, 0, 0, 0, 0);
        Frame.Add("BUTTON", Strings.ButtonApply, BS_PUSHBUTTON | WS_TABSTOP, ApplyId, 0, 0, 0, 0);

        SetFocus(Frame.Item(RulesId));
    }

    /// <summary>
    /// Puts the controls in place for the window's size. The two panes share the width, the right
    /// one taking at least what its controls need; the list of rules and the preview take whatever
    /// height there is, and the buttons stay at the edges.
    /// </summary>
    private static void Layout()
    {
        if (Frame.Hwnd == 0) return;

        var (width, height) = Frame.ClientSize();
        int buttonsTop = height - Margin - RowHeight;
        int rightWidth = Math.Max(_leastRightWidth, (width - 2 * Margin - Gap) / 2);
        int paneWidth = width - 2 * Margin - Gap - rightWidth;
        int right = Margin + paneWidth + Gap;

        // The rules, and what can be done to the list.
        int listTop = Margin + 20;
        int listBottom = buttonsTop - 14 - RowHeight - 6;
        Frame.Place(RulesLabelId, Margin, Margin, paneWidth, 18);
        Frame.Place(RulesId, Margin, listTop, paneWidth, listBottom - listTop);
        int top = listBottom + 6;
        Frame.Place(AddId, Margin, top, 82, RowHeight);
        Frame.Place(DeleteId, Margin + 88, top, 72, RowHeight);
        Frame.Place(UpId, Margin + paneWidth - 2 * 32 - 4, top, 32, RowHeight);
        Frame.Place(DownId, Margin + paneWidth - 32, top, 32, RowHeight);

        // The chosen rule: what it looks for, and how.
        top = Margin;
        Frame.Place(LookForLabelId, right, top, rightWidth, 18);
        Frame.Place(TextId, right, top + 18, rightWidth, RowHeight);
        top += 18 + RowHeight + 6;
        Frame.Place(MatchCaseId, right, top, _secondColumn, 20);
        Frame.Place(RegexId, right + _secondColumn, top, rightWidth - _secondColumn, 20);
        Frame.Place(InvertId, right, top + 22, rightWidth, 20);

        top += 22 + 20 + 14;
        foreach (var (label, list, pick) in new[] { (ForeLabelId, ForeId, ForePickId), (BackLabelId, BackId, BackPickId) })
        {
            // A drop-down list's height is how far it drops.
            Frame.Place(label, right, top, _labelWidth, RowHeight);
            Frame.Place(list, right + _labelWidth, top, 170, RowHeight * 20);
            Frame.Place(pick, right + _labelWidth + 176, top, 30, RowHeight);
            top += RowHeight + 8;
        }

        top += 4;
        Frame.Place(StyleLabelId, right, top, _labelWidth, 26);
        int x = right + _labelWidth;
        foreach (int id in (ReadOnlySpan<int>)[BoldId, ItalicId, UnderlineId, StrikeoutId])
        {
            Frame.Place(id, x, top, 30, 26);
            x += 34;
        }

        // How it looks, on a line with the text and one without, in whatever room's left.
        top += 26 + 14;
        Frame.Place(PreviewLabelId, right, top, rightWidth, 18);
        Frame.Place(PreviewId, right, top + 18, rightWidth, Math.Max(40, buttonsTop - 14 - (top + 18)));

        int edge = width - Margin;
        Frame.Place(EditFileId, Margin, buttonsTop, ButtonWidth, RowHeight);
        Frame.Place(ApplyId, edge - ButtonWidth, buttonsTop, ButtonWidth, RowHeight);
        Frame.Place(IDCANCEL, edge - 2 * ButtonWidth - 6, buttonsTop, ButtonWidth, RowHeight);
        Frame.Place(IDOK, edge - 3 * ButtonWidth - 12, buttonsTop, ButtonWidth, RowHeight);
    }

    /// <summary>
    /// Makes the UI font bold, italic, underlined and struck through, so each style toggle shows
    /// its own style.
    /// </summary>
    private static void MakeStyleFonts()
    {
        fixed (char* face = "Segoe UI")
        {
            for (int i = 0; i < StyleFonts.Length; i++)
            {
                StyleFonts[i] = CreateFontW(-Frame.Scale(13), 0, 0, 0, i == 0 ? 700 : 400, i == 1 ? 1u : 0u, i == 2 ? 1u : 0u, i == 3 ? 1u : 0u,
                    DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, face);
            }
        }
    }

    [UnmanagedCallersOnly]
    private static nint Proc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            return OnMessage(hwnd, msg, wParam, lParam);
        }
        catch (Exception e)
        {
            Unexpected.Report(e);
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static nint OnMessage(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_COMMAND:
                OnCommand(LoWord(wParam), (uint)HiWord(wParam));
                return 0;
            case WM_MEASUREITEM:
                var measure = (MEASUREITEMSTRUCT*)lParam;
                measure->itemHeight = (uint)(measure->CtlID == RulesId ? _workspace.LineHeight + Frame.Scale(6) : Frame.Scale(18));
                return 1;
            case WM_DRAWITEM:
                var draw = (DRAWITEMSTRUCT*)lParam;
                switch ((int)draw->CtlID)
                {
                    case RulesId: DrawRule(draw); break;
                    case ForeId or BackId: DrawColour(draw); break;
                    case PreviewId: DrawPreview(draw); break;
                }

                return 1;
            case WM_SIZE:
                Layout();
                return 0;
            case WM_GETMINMAXINFO:
                Frame.Limit(lParam);
                return 0;
            case WM_CLOSE:
                Frame.Close();
                return 0;
            case WM_CTLCOLORSTATIC:
            case WM_CTLCOLORBTN:
                return DialogFrame.Background(wParam);
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void OnCommand(int id, uint code)
    {
        switch (id)
        {
            case IDOK when code == BN_CLICKED:
                if (Save()) Frame.Close();
                break;
            case IDCANCEL when code == BN_CLICKED:
                Frame.Close();
                break;
            case ApplyId when code == BN_CLICKED:
                Save();
                break;
            case EditFileId when code == BN_CLICKED:
                Frame.Close();
                _editFile();
                break;
            case RulesId when code == LBN_SELCHANGE:
                _selected = (int)SendMessageW(Frame.Item(RulesId), LB_GETCURSEL, 0, 0);
                Load();
                break;
            case AddId when code == BN_CLICKED:
                AddRule();
                break;
            case DeleteId when code == BN_CLICKED:
                DeleteRule();
                break;
            case UpId when code == BN_CLICKED:
                MoveRule(-1);
                break;
            case DownId when code == BN_CLICKED:
                MoveRule(1);
                break;
            case ForeId or BackId when code == CBN_SELCHANGE:
                ColourPicked(id);
                break;
            case ForePickId or BackPickId when code == BN_CLICKED:
                PickColour(id == ForePickId ? ForeId : BackId);
                break;
            case TextId when code == EN_CHANGE:
                Change(rule => rule with { Needle = GetText(Frame.Item(TextId)) });
                break;
            case MatchCaseId or RegexId or InvertId or BoldId or ItalicId or UnderlineId or StrikeoutId when code == BN_CLICKED:
                Change(rule => rule with
                {
                    MatchCase = Ticked(MatchCaseId),
                    IsRegex = Ticked(RegexId),
                    Invert = Ticked(InvertId),
                    Bold = Ticked(BoldId),
                    Italic = Ticked(ItalicId),
                    Underline = Ticked(UnderlineId),
                    Strikeout = Ticked(StrikeoutId),
                });
                break;
        }
    }

    /// <summary>
    /// Fills the list with the rules, keeping the chosen one chosen.
    /// </summary>
    private static void FillRules()
    {
        nint list = Frame.Item(RulesId);
        SendMessageW(list, LB_RESETCONTENT, 0, 0);
        foreach (var _ in _document.Entries) SendMessageW(list, LB_ADDSTRING, 0, 0);
        SendMessageW(list, LB_SETCURSEL, _selected, 0);
    }

    /// <summary>
    /// Fills the controls on the right from the chosen rule, or empties and disables them when
    /// there's none.
    /// </summary>
    private static void Load()
    {
        _loading = true;
        bool any = Chosen is not null;
        var rule = Chosen ?? default;

        foreach (int id in (ReadOnlySpan<int>)[DeleteId, UpId, DownId, ForeId, ForePickId, BackId, BackPickId, TextId, MatchCaseId, RegexId, InvertId, BoldId, ItalicId, UnderlineId, StrikeoutId])
        {
            EnableWindow(Frame.Item(id), any ? 1 : 0);
        }

        if (any)
        {
            EnableWindow(Frame.Item(UpId), _selected > 0 ? 1 : 0);
            EnableWindow(Frame.Item(DownId), _selected < _document.Entries.Count - 1 ? 1 : 0);
        }

        SetText(Frame.Item(TextId), rule.Needle ?? "");
        Tick(MatchCaseId, rule.MatchCase);
        Tick(RegexId, rule.IsRegex);
        Tick(InvertId, rule.Invert);
        Tick(BoldId, rule.Bold);
        Tick(ItalicId, rule.Italic);
        Tick(UnderlineId, rule.Underline);
        Tick(StrikeoutId, rule.Strikeout);
        ShowColour(ForeId, rule.Fore);
        ShowColour(BackId, rule.Back);
        _loading = false;
        Redraw();
    }

    private static HighlightRule? Chosen => _selected >= 0 && _selected < _document.Entries.Count ? _document.Entries[_selected].Rule : null;

    /// <summary>
    /// Changes the chosen rule, and draws it again: in the list, its swatches, and the preview.
    /// </summary>
    private static void Change(Func<HighlightRule, HighlightRule> change)
    {
        if (_loading || Chosen is null) return;

        var entry = _document.Entries[_selected];
        entry.Change(change(entry.Rule));
        Redraw();
    }

    private static void Redraw()
    {
        foreach (int id in (ReadOnlySpan<int>)[RulesId, ForeId, BackId, PreviewId]) InvalidateRect(Frame.Item(id), null, 0);
    }

    /// <summary>
    /// Adds a rule after the chosen one, a copy of it, what it looks for included: the cursor goes
    /// straight to Look for with that selected, so it can be changed a little or typed over. It's
    /// not kept unless it's changed. With none chosen, it's pale red, like the first of the
    /// defaults, and looks for nothing yet.
    /// </summary>
    private static void AddRule()
    {
        var entry = Chosen is { } chosen ? HighlightEntry.CopyOf(chosen) : new HighlightEntry(new HighlightRule("", null, Rgb(0xFFC8C8)));
        int at = _selected >= 0 ? _selected + 1 : _document.Entries.Count;
        _document.Entries.Insert(at, entry);
        _selected = at;
        FillRules();
        Load();
        Frame.Focus(TextId);
    }

    private static void DeleteRule()
    {
        if (Chosen is null) return;

        _document.Entries.RemoveAt(_selected);
        _selected = Math.Min(_selected, _document.Entries.Count - 1);
        FillRules();
        Load();
    }

    /// <summary>
    /// Moves the chosen rule up or down one, which matters because the first rule that matches wins.
    /// </summary>
    private static void MoveRule(int step)
    {
        int to = _selected + step;
        if (Chosen is null || to < 0 || to >= _document.Entries.Count) return;

        (_document.Entries[_selected], _document.Entries[to]) = (_document.Entries[to], _document.Entries[_selected]);
        _selected = to;
        FillRules();
        Load();
    }

    /// <summary>
    /// Takes a colour picked from a list: Default, one of the list's, or Custom, which opens the
    /// colour dialog as ... does.
    /// </summary>
    private static void ColourPicked(int id)
    {
        if (_loading) return;

        int index = (int)SendMessageW(Frame.Item(id), CB_GETCURSEL, 0, 0);
        if (index == CustomIndex)
        {
            PickColour(id);
            return;
        }

        uint? colour = index <= 0 ? null : Palette[index - 1].Colour;
        Change(rule => id == ForeId ? rule with { Fore = colour } : rule with { Back = colour });
    }

    /// <summary>
    /// Asks for any colour with Windows' colour dialog, starting from the rule's, with some
    /// suggestions in its custom colours. The list then shows it: as one of its own colours if
    /// it's one, and as Custom if not.
    /// </summary>
    /// <param name="id">The colour's list</param>
    private static void PickColour(int id)
    {
        if (Chosen is not { } rule) return;

        bool fore = id == ForeId;
        uint? current = fore ? rule.Fore : rule.Back;
        fixed (uint* custom = CustomColours)
        {
            var choose = new CHOOSECOLORW
            {
                lStructSize = (uint)sizeof(CHOOSECOLORW),
                hwndOwner = Frame.Hwnd,
                rgbResult = current ?? (fore ? 0x000000u : 0xFFFFFFu),
                lpCustColors = custom,
                Flags = CC_RGBINIT | CC_FULLOPEN,
            };
            if (ChooseColorW(&choose) != 0)
            {
                uint colour = choose.rgbResult;
                Change(r => fore ? r with { Fore = colour } : r with { Back = colour });
            }
        }

        // Whether one was picked or not, the list shows what the rule has.
        rule = Chosen ?? rule;
        _loading = true;
        ShowColour(id, fore ? rule.Fore : rule.Back);
        _loading = false;
    }

    /// <summary>
    /// Shows a colour in its list: Default, one of the list's colours, or Custom for any other.
    /// </summary>
    private static void ShowColour(int id, uint? colour)
    {
        int index = colour is not { } c ? 0 : Array.FindIndex(Palette, entry => entry.Colour == c) + 1;
        if (index == 0 && colour is not null) index = CustomIndex;
        SendMessageW(Frame.Item(id), CB_SETCURSEL, index, 0);
    }

    /// <summary>
    /// Writes the rules to the file, leaving out any that were added but given nothing to look
    /// for, or copied and never changed, and has the window draw with them. A rule whose regular expression is broken stops
    /// it: that rule's chosen, and what's wrong is said.
    /// </summary>
    /// <returns>False if the rules weren't written, which it's said</returns>
    private static bool Save()
    {
        bool dropped = _document.Entries.RemoveAll(entry => !entry.IsWorthKeeping) > 0;
        if (dropped)
        {
            _selected = Math.Min(_selected, _document.Entries.Count - 1);
            FillRules();
            Load();
        }

        int broken = _document.Entries.FindIndex(entry => entry.Rule.PatternError is not null);
        if (broken >= 0)
        {
            _selected = broken;
            FillRules();
            Load();
            Frame.Tell(string.Format(Strings.HighlightBadPattern, _document.Entries[broken].Rule.PatternError));
            Frame.Focus(TextId);
            return false;
        }

        if (_workspace.Rules.Save(_document) is { } error)
        {
            Frame.Tell(string.Format(Strings.CantSaveRules, _workspace.Rules.Path, error));
            return false;
        }

        _applied();
        return true;
    }

    /// <summary>
    /// Draws a rule in the list as the lines it matches will look in the log: its colours and
    /// style right across the row, in the log's font. The chosen one gets a bar down its left edge
    /// and an outline, rather than the usual selection colour, which would hide its own.
    /// </summary>
    private static void DrawRule(DRAWITEMSTRUCT* draw)
    {
        if (draw->itemID >= (uint)_document.Entries.Count) return;

        var entry = _document.Entries[(int)draw->itemID];
        var rule = entry.Rule;
        nint dc = draw->hDC;
        var b = draw->rcItem;
        bool selected = (draw->itemState & ODS_SELECTED) != 0;

        Chrome.Fill(dc, b.left, b.top, b.right, b.bottom, rule.Back ?? 0xFFFFFF);
        // A rule that's new, empty or an unchanged copy, is greyed, and says it's new.
        string text = rule.Needle.Length == 0 ? Strings.HighlightNewRuleHint
            : entry.IsUneditedCopy ? string.Format(Strings.HighlightNewRuleCopy, Describe(rule))
            : Describe(rule);
        uint colour = !entry.IsWorthKeeping ? 0x808080 : rule.Fore ?? 0x000000;
        nint old = SelectObject(dc, _workspace.FontFor(rule.Style));
        SetBkMode(dc, TRANSPARENT);
        int bar = Frame.Scale(4);
        Chrome.Label(dc, text, b.left + bar + Frame.Scale(6), b.top, b.right - Frame.Scale(4), b.bottom, colour);
        SelectObject(dc, old);

        // A line between rules, so ones with the same background don't run together.
        Chrome.Fill(dc, b.left, b.bottom - 1, b.right, b.bottom, 0xE0E0E0);
        if (selected)
        {
            Chrome.Fill(dc, b.left, b.top, b.left + bar, b.bottom, Chrome.Accent);
            Chrome.Outline(dc, b.left, b.top, b.right, b.bottom, Chrome.Accent);
        }
    }

    /// <summary>
    /// Says what a rule looks for, for the list: its text, quoted if it has spaces at either end,
    /// and how it's matched if not plainly: (Aa) for matching case, and (.*) for a regular expression.
    /// </summary>
    private static string Describe(HighlightRule rule)
    {
        string text = char.IsWhiteSpace(rule.Needle[0]) || char.IsWhiteSpace(rule.Needle[^1]) ? $"\"{rule.Needle}\"" : rule.Needle;
        if (rule.Invert) text = string.Format(Strings.HighlightNot, text);
        if (rule.MatchCase) text += "  (Aa)";
        return rule.IsRegex ? $"{text}  (.*)" : text;
    }

    /// <summary>
    /// Draws an entry in a colour list: a swatch and its name. Default shows the log's own colour,
    /// and Custom the rule's colour when it's one of its own.
    /// </summary>
    private static void DrawColour(DRAWITEMSTRUCT* draw)
    {
        int index = (int)draw->itemID;
        if (index < 0) return;

        nint dc = draw->hDC;
        var b = draw->rcItem;
        bool selected = (draw->itemState & ODS_SELECTED) != 0 && (draw->itemState & ODS_COMBOBOXEDIT) == 0;
        bool enabled = (draw->itemState & ODS_DISABLED) == 0;
        Chrome.Fill(dc, b.left, b.top, b.right, b.bottom, GetSysColor(selected ? COLOR_HIGHLIGHT : COLOR_WINDOW));

        bool fore = draw->CtlID == ForeId;
        uint? colour;
        string name;
        if (index == 0)
        {
            (colour, name) = (fore ? 0x000000u : 0xFFFFFFu, Strings.ColourDefault);
        }
        else if (index < CustomIndex)
        {
            (colour, name) = (Palette[index - 1].Colour, Palette[index - 1].Name);
        }
        else
        {
            uint? own = Chosen is { } rule ? (fore ? rule.Fore : rule.Back) : null;
            bool isOwn = own is { } c && !Array.Exists(Palette, entry => entry.Colour == c);
            (colour, name) = isOwn ? (own, string.Format(Strings.ColourCustom, HighlightRule.Colour(own))) : (null, Strings.ColourCustomPick);
        }

        int pad = Frame.Scale(3);
        int swatch = (b.bottom - b.top - 2 * pad) * 2;
        if (colour is { } fill && enabled)
        {
            Chrome.Fill(dc, b.left + pad, b.top + pad, b.left + pad + swatch, b.bottom - pad, fill);
            Chrome.Outline(dc, b.left + pad, b.top + pad, b.left + pad + swatch, b.bottom - pad, 0x808080);
        }

        nint old = SelectObject(dc, Frame.Font);
        SetBkMode(dc, TRANSPARENT);
        uint text = GetSysColor(!enabled ? COLOR_GRAYTEXT : selected ? COLOR_HIGHLIGHTTEXT : COLOR_WINDOWTEXT);
        Chrome.Label(dc, name, b.left + pad + swatch + Frame.Scale(6), b.top, b.right, b.bottom, text);
        SelectObject(dc, old);
    }

    /// <summary>
    /// Draws two sample lines with the chosen rule applied, as the log would: one with what it
    /// looks for, and one without, so an inverted rule shows which it colours. A regular
    /// expression can't be put in a line, so the first stands for any line it matches; and if it's
    /// broken, what's wrong with it is shown instead.
    /// </summary>
    private static void DrawPreview(DRAWITEMSTRUCT* draw)
    {
        nint dc = draw->hDC;
        var b = draw->rcItem;
        Chrome.Fill(dc, b.left, b.top, b.right, b.bottom, 0xFFFFFF);
        Chrome.Outline(dc, b.left, b.top, b.right, b.bottom, 0xA0A0A0);
        if (Chosen is not { } rule || rule.Needle.Length == 0) return;

        int lineHeight = _workspace.LineHeight + Frame.Scale(2);
        int y = b.top + Frame.Scale(6);
        nint old = SelectObject(dc, Frame.Font);
        SetBkMode(dc, TRANSPARENT);
        if (rule.PatternError is { } error)
        {
            Chrome.Label(dc, error, b.left + Frame.Scale(6), y, b.right - Frame.Scale(4), y + lineHeight, 0x0000C0);
            SelectObject(dc, old);
            return;
        }

        string[] lines = [rule.IsRegex ? Strings.HighlightPreviewRegexMatch : string.Format(Strings.HighlightPreviewMatch, rule.Needle), Strings.HighlightPreviewOther];
        SelectObject(dc, _workspace.Font);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            bool matches = rule.IsRegex ? (i == 0) != rule.Invert : rule.Matches(line);
            if (matches) Chrome.Fill(dc, b.left + 1, y, b.right - 1, y + lineHeight, rule.Back ?? 0xFFFFFF);
            SelectObject(dc, matches ? _workspace.FontFor(rule.Style) : _workspace.Font);
            Chrome.Label(dc, line, b.left + Frame.Scale(6), y, b.right - Frame.Scale(4), y + lineHeight, matches ? rule.Fore ?? 0x000000 : 0x000000);
            y += lineHeight;
        }

        SelectObject(dc, old);
    }

    private static bool Ticked(int id) => SendMessageW(Frame.Item(id), BM_GETCHECK, 0, 0) == BST_CHECKED;

    private static void Tick(int id, bool ticked) => SendMessageW(Frame.Item(id), BM_SETCHECK, ticked ? (nint)BST_CHECKED : 0, 0);

    private static string GetText(nint control)
    {
        int length = GetWindowTextLengthW(control);
        if (length == 0) return "";

        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            return new string(p, 0, GetWindowTextW(control, p, buffer.Length));
        }
    }

    private static void SetText(nint control, string text)
    {
        fixed (char* p = text)
        {
            SetWindowTextW(control, p);
        }
    }

    /// <summary>
    /// Turns RRGGBB, as colours are usually written, into a COLORREF.
    /// </summary>
    private static uint Rgb(uint rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | (rgb >> 16);
}
