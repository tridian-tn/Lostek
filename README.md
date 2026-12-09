# Lostek

A small, fast log tailer for Windows: a single native exe built with C# NativeAOT and a hand-written Win32 window.

Lostek is Cornish for "big-tailed".

It never loads the file. The view's position is a byte offset and the scroll bar maps onto bytes, so it never counts lines. That keeps memory flat (about 4 MB private) whatever the file's size.

## Use

`Lostek.exe <file>`, drag a file onto the window, or press Ctrl+O.

- Up/Down, PgUp/PgDn, mouse wheel, Home/End
- End (or scrolling to the bottom) follows the tail; scrolling up stops following
- Ctrl+H opens the highlight rules, `%APPDATA%\Lostek\highlight.txt`, in your .txt editor; saving it applies the change straight away
- Copes with the file being truncated, or renamed and recreated (log rotation), and never locks it
- Reads UTF-8, ANSI and UTF-16 (either byte order, with or without a byte-order mark); the title bar says when it's UTF-16
- Ignores the run of nulls at the end of files that are made bigger in advance (IIS logs, for one), and shows text as it's written over them

## Highlight rules

One rule per line: background, foreground, then the text to look for. Colours are `RRGGBB` hex, or `-` for the normal colour. The text matches anywhere in the line, ignoring case, and can contain spaces. The first matching rule wins, and `#` starts a comment.

```
FFC8C8  -       error
C02020  FFFFFF  fatal
FFF0AA  -       warn
```

If a line can't be read as a rule, the title bar says so.

## Build

```
dotnet publish Lostek.csproj -c Release -r win-x64 -o publish
dotnet test Lostek.slnx
```

Needs the .NET 10 SDK and the Visual Studio C++ build tools. If the link step says `'vswhere.exe' is not recognized`, put `C:\Program Files (x86)\Microsoft Visual Studio\Installer` on PATH.
