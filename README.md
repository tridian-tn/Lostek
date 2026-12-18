# Lostek

A small, fast log tailer for Windows: a single native exe built with C# NativeAOT and a hand-written Win32 window.

Lostek is Cornish for "big-tailed".

It never loads the file. The view's position is a byte offset and the scroll bar maps onto bytes, so it never counts lines. That keeps memory flat (about 4 MB private) whatever the file's size.

## Install

From the [releases page](https://github.com/tridian-tn/Lostek/releases), either:

- `Lostek-<version>-setup.exe`: installs for you alone, under `%LOCALAPPDATA%\Programs\Lostek`, with no admin prompt
- `Lostek-<version>-portable.zip`: unzip anywhere and run `Lostek.exe`. Its settings and highlight rules live in the files beside it, so it leaves nothing behind on the machine.

Neither needs .NET installed.

The installer also offers **Open with Lostek** on every file's right-click menu in Explorer (on Windows 11, under **Show more options**), and lists Lostek under **Open with** for `.log` and `.txt` files. Untick it at install time if you'd rather not. Uninstalling takes it away again. It's for this user alone, like the rest of the install. The portable zip doesn't touch the registry at all.

To take it away and keep Lostek, run the installer again and untick it, which removes both. Or remove either one by hand, from PowerShell:

- **Open with Lostek** on the right-click menu:
  ```powershell
  reg delete "HKCU\Software\Classes\*\shell\Lostek" /f
  ```
- Lostek under **Open with**:
  ```powershell
  reg delete "HKCU\Software\Classes\Applications\Lostek.exe" /f
  ```

Removed by hand, they come back if a later version is installed with the box ticked, so untick it then.

## Use

`Lostek.exe <file> [<file> ...]`, drag files onto the window, or press Ctrl+O. Each file opens in a tab of its own; opening one that's already open just switches to it.

There's one Lostek window: opening a log with Lostek from Explorer, or starting it again with files, adds them as tabs to the window that's already open, and brings it to the front. Opening several from Explorer at once puts them all in the one window. A portable copy, which has its own settings, keeps to a window of its own, and so does Lostek run as administrator. Turn `single-instance` off, or untick it in Settings, for a new window each time.

- Every tab keeps watching its file. A background tab whose file changes gets an orange dot until you look at it, and one whose file has gone (deleted, or mid-rotation) says "(missing)"
- Ctrl+Tab and Ctrl+Shift+Tab (or Ctrl+PgDn and Ctrl+PgUp) move between tabs; Ctrl+W, middle-click or the × closes one
- Right-click a tab (or use **View → Tab group** for the tab on show) to put it in a named group, such as MyProject: **Add to group** lists the groups there are, and **New group** starts one. A group's tabs are kept together under a heading, indented beneath it down the side and on a tinted band along the top or bottom. Click the heading to collapse the group to just the heading, which says how many tabs it has, and again to expand it. The heading gets the orange dot when any of the group's files changes, so it still shows with the group collapsed. Right-click it to collapse or expand, rename or ungroup it, or close all its tabs. Ctrl+Tab passes over the tabs of a collapsed group, and **View → Tab group** has everything a heading's menu does, for the tab on show's group, with **Expand group** listing the collapsed groups, so it all works from the keyboard. Groups are kept in the session, named sessions included
- The tabs you have open are saved as you go, and reopened next time. Starting Lostek with files to open, when it isn't already open, is a one-off: it opens just those, and leaves the saved tabs alone
- **File → Save session as** saves the open tabs as a named session, and **File → Open session** lists them to switch back to. They're text files in a `sessions` folder beside the settings; rename or delete them in the Save or Open dialog, or in Explorer
- Up/Down, PgUp/PgDn, mouse wheel, Home/End
- With wrapping off, long lines run off the right of the window, and a scroll bar along the bottom scrolls across to them; so do Left/Right, Shift and the mouse wheel, a tilting wheel, and swiping sideways on a touchpad. Lostek never reads the whole file, so the scroll bar goes as far as the widest line it's shown so far. Find scrolls across to a match that's out of sight
- Ctrl+F opens the Find bar: plain text or regex, with or without matching case. It finds as you type, highlights every match on screen, and selects the current one. Enter or F3 finds the next match and Shift+Enter or Shift+F3 the previous, going round at the end of the file; a big file's searched in the background, with how far it's got shown as it goes
- Ctrl+L (or **Filter** on the Find bar) opens the filter pane under the log: every line that matches the Find bar's search, with its line number and, for lines that arrive while it's open, the time they came. Tick **Exclude** to list the lines that don't match instead. When it's filtering by a regular expression with capture groups, such as `(?<user>\w+) took (\d+) ms`, each group gets a column between the line number and the line, headed with its name or number, showing what it caught. To filter by several searches at once, tick saved searches in the pane's **Searches ▾** menu, or **View → Filter by saved searches** (it stays open as you tick, and marks any whose regular expression can't be used): it then lists the lines that match any ticked search and none of those saved with `exclude`, such as Errors and Warnings but not Heartbeats, whatever the Find bar's doing. Groups with the same name in several ticked searches share a column, while a group without a name gets one of its own, headed with its search's name and its number, such as `Timing 1`. A line's values come from the first ticked search with groups that matches it. **Untick all** goes back to the Find bar's search. Click a column's heading (Line, a capture group's, or Text) to sort the lines by it, smallest first; click again for largest first, and a third time to go back to the file's order. Numbers sort as numbers, and lines with nothing in that column go last. Line sorts newest first straight away. A big sort goes on in the background, and Esc stops it. New lines go into their place as they arrive. Copy and Export take the lines in the order they're shown. Click a line, or move through them with Up/Down, to show it in the log; Shift+click or Shift+Up/Down picks a run of them, Ctrl+A picks them all, and Ctrl+C (or right-click → Copy) copies them. **File → Export filter results** (or right-click → Export) saves the chosen lines, or all of them if none are chosen, to a file: either the lines as they are (`.log`), or a tab-separated table of line number, arrival time, any capture groups and line (`.tsv`) for a spreadsheet. Drag the pane's header to resize it. It keeps the latest 100,000 lines, so even a filter that lets most of a huge file through stays small
- Click a line and it's outlined, in blue or, on a dark line, white, to keep your place; Escape takes the outline away. Drag to select text (past the top or bottom and it scrolls along), Shift+click to extend, double-click for a word; Ctrl+C copies it as it is in the file, real tabs and all, and Ctrl+A selects everything. Right-click for Copy and Select all too. A copy is limited to 16 million characters
- End (or scrolling to the bottom) follows the tail; scrolling up stops following
- Alt+Z (or View → Wrap long lines, or the toolbar's Wrap) wraps long lines onto the next row, or stops wrapping them. Wrapped lines break after the last space that fits, or at the window's edge when there isn't one. The choice is kept in `state.txt`, which Lostek writes itself for what the menus and toolbar toggle, apart from the settings
- Lostek opens where it was last closed: the same size and place, maximised if it was, with the filter pane the height it was dragged to. If that monitor's been unplugged or the screen's got smaller, the window's moved onto the nearest monitor and cut down to fit. This is kept in `state.txt` too
- Ctrl+, opens the Settings window: the font (picked with Windows' font dialog), line spacing, text offset, tab width, which side the tabs go on, the toolbar and reopening the last tabs. OK or Apply takes effect straight away
- Ctrl+H opens the Highlight rules window, which can be resized. The rules are listed in order, each drawn as the lines it matches will look, with New rule (which starts as a copy of the chosen one, what it looks for included, and is only kept once it's changed), Remove, and ▲ and ▼ to move one. For the chosen rule there's what to look for, Match case, Regular expression and Invert match (a regular expression that can't be used is shown in the preview, and isn't saved); its text and background colours, from a list or any colour with **...** (shown as Custom); its style, with B, I, U and S for bold, italic, underline and strikethrough; and a preview. OK or Apply takes effect straight away
- Both windows' **Edit file** opens the file itself in your .txt editor; saving it applies the change straight away too
- Copes with the file being truncated, or renamed and recreated (log rotation), and never locks it
- Reads UTF-8, ANSI and UTF-16 (either byte order, with or without a byte-order mark); the title bar says when it's UTF-16. If it guesses wrong, **View → Encoding** sets a tab's encoding by hand, and the session remembers it
- Reads Windows (CR LF), Unix (LF) and old Mac (CR) line endings. A file whose lines end in a carriage return alone is split on those
- Ignores the run of nulls at the end of files that are made bigger in advance (IIS logs, for one), and shows text as it's written over them

The toolbar has **Open**, **Follow tail** and **Wrap** (ticked while they're on, so scrolling up unticks Follow tail) and **Highlighting**, which opens the Highlighting window. The menu bar has **File** (Open, Close tab, Open session, Save session as, Export filter results, Export settings, Import settings, Reset settings, Exit), **Edit** (Copy, Select all, Find, Find next, Find previous, Saved searches), **View** (Follow tail, Go to top, Next tab, Previous tab, Tab group, Wrap long lines, Filter pane, Encoding, Highlighting, Settings) and **Help** (Check for updates, About). The update check only runs when you ask, sends nothing about you, and offers to open the release page if there's a newer version.

## Settings, highlight rules and saved searches

All three are plain text files: `settings.txt`, `highlight.txt` and `searches.txt`. They live beside `Lostek.exe` if any of them is there and starts with Lostek's own heading, such as `# Lostek settings`, as the portable zip's do (a portable copy), and otherwise in `%APPDATA%\Lostek`, where they're created with the defaults on first run. A line that can't be read keeps its default, and the title bar says how many there are.

**File → Export settings** puts all three in one file, to share them or carry them to another PC, and **File → Import settings** reads one back. Importing asks first, and keeps the files it replaces beside them as `.bak`.

If one gets into a muddle, the title bar says which lines can't be read, by number. A file that's too big to be one (over 1 MB, like a log saved over it by mistake) or isn't text at all isn't read: it stays on its defaults, and the title bar says so. Delete a file and it's written out again with its defaults straight away; **File → Reset settings** does that for all three, keeping the old ones as `.bak`. They can be saved as UTF-8, ANSI or UTF-16, with or without a byte-order mark.

### Settings

**View → Settings** (Ctrl+,) sets these without editing the file, and writes just the lines it changes, so your comments stay. In the file, it's one setting per line, as `name = value`:

```
font = Consolas
font-size = 10
line-spacing = 0
text-offset = 0
tab-width = 4
tabs = top
restore-session = on
single-instance = on
toolbar = on
language = auto
```

`font-size` is in points (6 to 72, decimals allowed). `line-spacing` adds pixels between lines and can be negative, to fit more on screen. `text-offset` moves the text down within its line, to centre it again after changing the spacing. `tab-width` is in columns. `tabs` is `top`, `bottom`, `left` or `right`: along the top or bottom, tabs that don't fit in one row flow onto another; down either side, they make a column. `restore-session` is `on` or `off`; the tabs are kept in `session.txt`, beside the other files. `single-instance` is `on` or `off`: whether starting Lostek again puts its files in the window that's already open. `toolbar` is `on` or `off`. `language` is `auto`, which follows Windows' language and regional settings, or one Lostek has text for: `en-GB` or `en-US`. It takes effect when Lostek next starts.

### Translations

Lostek's text is in `Strings.resx`, in British English. A translation is a `Strings.<language>.resx` beside it, such as `Strings.fr.resx`, with a line for it in `Language.Available`; it only needs the strings that differ, and anything it leaves out stays in British English. The tests check that every translation's names and `{0}` placeholders match the British English.

### Highlight rules

**View → Highlighting** (Ctrl+H) edits these without touching the file by hand, and keeps the file's comments where they are. In the file, it's one rule per line: background, foreground, any options, then the text to look for. Colours are `RRGGBB` hex, or `-` for the normal colour. The options start with `+` and run together: `+case` matches case, which is otherwise ignored; `+regex` makes the text a regular expression, such as `took \d+ ms` or `^$` for blank lines; `+invert` colours the lines that don't contain the text (or don't match); and `+bold`, `+italic`, `+underline` and `+strike` draw the line in that style. The text matches anywhere in the line and can contain spaces; put it in `"quotes"` to keep spaces at its start or end. The first matching rule wins, and `#` starts a comment.

```
FFC8C8  -       error
C02020  FFFFFF  +bold fatal
FFF0AA  -       warn
-       808080  +case " at "
```

### Saved searches

One search per line: its options, then a name, a `|` and the text to look for. Without a name and a `|`, the text is its own name, so text with a `|` in it, like a regex with alternatives, needs a name. The options are `-` for none, or any of `case`, `regex` and `exclude` joined with `+`; `exclude` makes the filter pane list the lines that don't match.

```
regex    Errors | error|exception|fatal
-        warn
case+regex  Slow requests | took \d{4,} ms
```

Pick one with the Find bar's **Saved ▾** button or **Edit → Saved searches**, which tick the one you're on. **Save this search** there adds the Find bar's search, named after its text; rename it in the file.

## Build

```
dotnet test Lostek.slnx
./packaging/build.ps1 -Version 0.1.0
```

The second builds both release artefacts into `artifacts/`. It needs the .NET 10 SDK, the Visual Studio C++ build tools (for NativeAOT) and, for the installer, [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`); without Inno Setup it builds the zip alone.

## Release

Push a tag such as `v0.1.0`. CI builds and tests it, packages both artefacts stamped with that version, and attaches them to a **draft** release for that tag. They're unsigned, so look them over, then publish the draft. `SHA256SUMS.txt` beside them gives each one's SHA-256, to check a download against.

The icon is a placeholder, drawn by `tools/make-icon.ps1`.
