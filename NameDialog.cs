using System.Runtime.InteropServices;
using static Lostek.Native;

namespace Lostek;

/// <summary>
/// A small window that asks for a name, as for a new tab group or to rename one.
/// </summary>
internal static unsafe class NameDialog
{
    private const int NameId = 10;
    private const int Margin = 12;
    private const int RowHeight = 23;
    private const int ButtonWidth = 80;
    private const int ClientWidth = 320;
    private const int MaxName = 100;

    private static readonly DialogFrame Frame = new();
    private static string? _answer;

    /// <summary>
    /// Asks for a name, and returns once the window's closed.
    /// </summary>
    /// <param name="owner">The main window, disabled while this is open</param>
    /// <param name="title">The window's title</param>
    /// <param name="prompt">What's being asked for, over the box</param>
    /// <param name="initial">The name the box starts with, selected to type over</param>
    /// <returns>The name, trimmed; null if it was cancelled or left empty</returns>
    public static string? Ask(nint owner, string title, string prompt, string initial)
    {
        if (Frame.IsOpen) return null;

        _answer = null;
        int height = Margin + RowHeight + 4 + RowHeight + 16 + RowHeight + Margin;
        if (!Frame.Create(owner, "Lostek.Name", &Proc, title, ClientWidth, height)) return null;

        int row = Margin;
        Frame.Add("STATIC", prompt, SS_LEFT | SS_CENTERIMAGE | SS_ENDELLIPSIS, 0, Margin, row, ClientWidth - 2 * Margin, RowHeight);
        row += RowHeight + 4;
        nint box = Frame.Add("EDIT", initial, ES_AUTOHSCROLL | WS_TABSTOP, NameId, Margin, row, ClientWidth - 2 * Margin, RowHeight, WS_EX_CLIENTEDGE);
        SendMessageW(box, EM_LIMITTEXT, MaxName, 0);
        row += RowHeight + 16;
        int right = ClientWidth - Margin;
        Frame.Add("BUTTON", Strings.ButtonCancel, BS_PUSHBUTTON | WS_TABSTOP, IDCANCEL, right - ButtonWidth, row, ButtonWidth, RowHeight);
        Frame.Add("BUTTON", Strings.ButtonOK, BS_DEFPUSHBUTTON | WS_TABSTOP, IDOK, right - 2 * ButtonWidth - 6, row, ButtonWidth, RowHeight);
        Frame.Focus(NameId);

        Frame.Run();
        return _answer;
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
            case WM_COMMAND when HiWord(wParam) == (int)BN_CLICKED || lParam == 0:
                switch (LoWord(wParam))
                {
                    case IDOK:
                        string name = Text().Trim();
                        _answer = name.Length > 0 ? name : null;
                        Frame.Close();
                        return 0;
                    case IDCANCEL:
                        Frame.Close();
                        return 0;
                }

                break;
            case WM_CLOSE:
                Frame.Close();
                return 0;
            case WM_CTLCOLORSTATIC:
            case WM_CTLCOLORBTN:
                return DialogFrame.Background(wParam);
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Reads the whole of the box. The limit on its length only stops typing, so a name it started
    /// with that's longer still has to be read in full, or OK on an unchanged name would cut it short.
    /// </summary>
    /// <returns>The box's text</returns>
    private static string Text()
    {
        nint box = Frame.Item(NameId);
        int length = GetWindowTextLengthW(box);
        if (length == 0) return "";

        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            return new string(p, 0, GetWindowTextW(box, p, buffer.Length));
        }
    }
}
