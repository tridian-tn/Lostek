# Lostek

A small, fast log tailer for Windows: a single native exe built with C# NativeAOT and a hand-written Win32 window.

Lostek is Cornish for "big-tailed".

It never loads the file. The view's position is a byte offset and the scroll bar maps onto bytes, so it never counts lines. That keeps memory flat (about 4 MB private) whatever the file's size.

## Install

From the [releases page](https://github.com/tridian-tn/Lostek/releases), either:

- `Lostek-<version>-setup.exe`: installs for you alone, under `%LOCALAPPDATA%\Programs\Lostek`, with no admin prompt
- `Lostek-<version>-portable.zip`: unzip anywhere and run `Lostek.exe`. Its highlight rules live in the `highlight.txt` beside it, so it leaves nothing behind on the machine.

Neither needs .NET installed.

## Use

`Lostek.exe <file>`, drag a file onto the window, or press Ctrl+O.

- Up/Down, PgUp/PgDn, mouse wheel, Home/End
- End (or scrolling to the bottom) follows the tail; scrolling up stops following
- Ctrl+H opens the highlight rules in your .txt editor; saving the file applies the change straight away
- Copes with the file being truncated, or renamed and recreated (log rotation), and never locks it
- Reads UTF-8, ANSI and UTF-16 (either byte order, with or without a byte-order mark); the title bar says when it's UTF-16
- Ignores the run of nulls at the end of files that are made bigger in advance (IIS logs, for one), and shows text as it's written over them

The menu bar has **File** (Open, Exit), **View** (Follow tail, Go to top, Edit highlight rules) and **Help** (Check for updates, About). The update check only runs when you ask, sends nothing about you, and offers to open the release page if there's a newer version.

## Highlight rules

They're in `highlight.txt`: beside `Lostek.exe` if there's one there, otherwise `%APPDATA%\Lostek\highlight.txt`, which is created with the defaults on first run.

One rule per line: background, foreground, then the text to look for. Colours are `RRGGBB` hex, or `-` for the normal colour. The text matches anywhere in the line, ignoring case, and can contain spaces. The first matching rule wins, and `#` starts a comment.

```
FFC8C8  -       error
C02020  FFFFFF  fatal
FFF0AA  -       warn
```

If a line can't be read as a rule, the title bar says so.

## Build

```
dotnet test Lostek.slnx
./packaging/build.ps1 -Version 0.1.0
```

The second builds both release artefacts into `artifacts/`. It needs the .NET 10 SDK, the Visual Studio C++ build tools (for NativeAOT) and, for the installer, [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`); without Inno Setup it builds the zip alone.

## Release

Push a tag such as `v0.1.0`. CI builds and tests it, packages both artefacts stamped with that version, and attaches them to a **draft** release for that tag. They're unsigned, so look them over, then publish the draft.

The icon is a placeholder, drawn by `tools/make-icon.ps1`.
