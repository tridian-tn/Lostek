using Text = System.Text.Encoding;

namespace Lostek.Tests;

public sealed class LogFileTests : IDisposable
{
    private readonly List<string> _paths = [];

    public void Dispose()
    {
        foreach (string path in _paths) File.Delete(path);
    }

    [Fact]
    public void Utf8_WalksLinesBothWays()
    {
        using var file = Open(Text.UTF8.GetBytes("one\ntwo\nthree\n"));

        Assert.Equal(TextEncoding.Utf8, file.Encoding);
        Assert.Equal(4, file.LinesForward(0, 1));
        Assert.Equal(8, file.LinesForward(0, 2));
        Assert.Equal(-1, file.LinesForward(8, 1));
        Assert.Equal(4, file.LinesBack(8, 1));
        Assert.Equal(0, file.LinesBack(8, 5));
        Assert.Equal(4, file.LineStartAt(6));
        Assert.Equal(4, file.TailStart(2));
    }

    [Fact]
    public void Utf8_LastLineWithoutNewlineIsStillALine()
    {
        using var file = Open(Text.UTF8.GetBytes("one\ntwo"));

        Assert.Equal(4, file.LinesForward(0, 1));
        Assert.Equal(-1, file.LinesForward(4, 1));
        Assert.Equal(4, file.TailStart(1));
    }

    [Fact]
    public void Utf16LittleEndian_WithBom_WalksLinesInWholeCharacters()
    {
        using var file = Open([0xFF, 0xFE, .. Text.Unicode.GetBytes("one\ntwo\nthree\n")]);

        // The BOM belongs to the first line, so lines start at 0, 10 and 18.
        Assert.Equal(TextEncoding.Utf16LittleEndian, file.Encoding);
        Assert.Equal(10, file.LinesForward(0, 1));
        Assert.Equal(18, file.LinesForward(10, 1));
        Assert.Equal(-1, file.LinesForward(18, 1));
        Assert.Equal(10, file.LinesBack(18, 1));
        Assert.Equal(10, file.LineStartAt(13));
        Assert.Equal(18, file.TailStart(1));
    }

    [Fact]
    public void Utf16BigEndian_WithBom_WalksLinesInWholeCharacters()
    {
        using var file = Open([0xFE, 0xFF, .. Text.BigEndianUnicode.GetBytes("one\ntwo\nthree\n")]);

        Assert.Equal(TextEncoding.Utf16BigEndian, file.Encoding);
        Assert.Equal(10, file.LinesForward(0, 1));
        Assert.Equal(10, file.LinesBack(18, 1));
        Assert.Equal(18, file.TailStart(1));
    }

    [Fact]
    public void Utf16LittleEndian_WithoutBom_IsDetectedFromItsZeroBytes()
    {
        using var file = Open(Text.Unicode.GetBytes("2026-12-09 [INFO ] started\r\n2026-12-09 [WARN ] slow\r\n"));

        Assert.Equal(TextEncoding.Utf16LittleEndian, file.Encoding);
    }

    [Fact]
    public void Utf16BigEndian_WithoutBom_IsDetectedFromItsZeroBytes()
    {
        using var file = Open(Text.BigEndianUnicode.GetBytes("2026-12-09 [INFO ] started\r\n2026-12-09 [WARN ] slow\r\n"));

        Assert.Equal(TextEncoding.Utf16BigEndian, file.Encoding);
    }

    [Fact]
    public void Utf16_CharacterWithA0x0AByteIsNotANewline()
    {
        // U+010A is 0A 01 in UTF-16 LE: a byte-level search would split the line there.
        using var file = Open([0xFF, 0xFE, .. Text.Unicode.GetBytes("Ċx\ny\n")]);

        Assert.Equal(8, file.LinesForward(0, 1));
        Assert.Equal(8, file.TailStart(1));
        Assert.Equal(0, file.LinesBack(8, 1));
    }

    [Fact]
    public void TrailingNulls_AreNotPartOfTheText()
    {
        using var file = Open([.. Text.UTF8.GetBytes("one\ntwo\n"), .. new byte[100_000]]);

        Assert.Equal(8, file.Length);
        Assert.Equal(4, file.TailStart(1));
        Assert.Equal(-1, file.LinesForward(4, 1));
    }

    [Fact]
    public void TrailingNulls_DontCutTheLastUtf16CharacterInHalf()
    {
        // "b\n" ends in 0A 00, whose zero byte mustn't be mistaken for padding.
        using var file = Open([0xFF, 0xFE, .. Text.Unicode.GetBytes("a\nb\n"), .. new byte[1000]]);

        Assert.Equal(10, file.Length);
        Assert.Equal(6, file.TailStart(1));
    }

    [Fact]
    public void TextWrittenOverPadding_IsPickedUpWithoutTheFileGrowing()
    {
        string path = Create([.. Text.UTF8.GetBytes("one\ntwo\n"), .. new byte[200_000]]);
        using var file = new LogFile(path);

        WriteAt(path, 8, Text.UTF8.GetBytes("three\n"));
        file.Refresh();

        Assert.Equal(14, file.Length);
        Assert.Equal(8, file.TailStart(1));
    }

    [Fact]
    public void TextWrittenPastAChunkOfPadding_IsPickedUp()
    {
        // More than one scan chunk's worth written in one go into the padding.
        string path = Create([.. Text.UTF8.GetBytes("one\n"), .. new byte[500_000]]);
        using var file = new LogFile(path);

        byte[] lines = Text.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0123456789abcdef\n", 10_000)));
        WriteAt(path, 4, lines);
        file.Refresh();

        Assert.Equal(4 + lines.Length, file.Length);
    }

    [Fact]
    public void Truncation_ShrinksTheLength()
    {
        string path = Create(Text.UTF8.GetBytes("one\ntwo\nthree\n"));
        using var file = new LogFile(path);

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            stream.SetLength(4);
        }

        Assert.Equal(4, file.Refresh());
    }

    [Fact]
    public void EmptyFile_DetectsItsEncodingOnceTextArrives()
    {
        string path = Create([]);
        using var file = new LogFile(path);
        Assert.Equal(TextEncoding.Utf8, file.Encoding);

        WriteAt(path, 0, [0xFF, 0xFE, .. Text.Unicode.GetBytes("hello\n")]);
        file.Refresh();

        Assert.Equal(TextEncoding.Utf16LittleEndian, file.Encoding);
    }

    [Fact]
    public void DeletedFile_IsMissingUntilItComesBack()
    {
        string path = Create(Text.UTF8.GetBytes("one\n"));
        using var file = new LogFile(path);
        Assert.False(file.IsMissing);

        File.Delete(path);
        file.ReopenIfReplaced();
        Assert.True(file.IsMissing);

        File.WriteAllBytes(path, Text.UTF8.GetBytes("two\n"));
        file.ReopenIfReplaced();
        Assert.False(file.IsMissing);
    }

    [Fact]
    public void IndexOfNewline_ReportsByteOffsets()
    {
        using var file = Open([0xFF, 0xFE, .. Text.Unicode.GetBytes("ab\nc")]);

        Assert.Equal(6, file.IndexOfNewline([0xFF, 0xFE, .. Text.Unicode.GetBytes("ab\nc")]));
        Assert.Equal(-1, file.IndexOfNewline(Text.Unicode.GetBytes("abc")));
    }

    [Fact]
    public void AChosenEncoding_IsUsedWhateverTheFileLooksLike()
    {
        // UTF-16 with no byte-order mark and no ASCII, so no zero bytes to give it away.
        byte[] content = System.Text.Encoding.Unicode.GetBytes("日本語\n中文\n");
        using var detected = Open(content);
        Assert.Equal(TextEncoding.Utf8, detected.Encoding);

        using var chosen = new LogFile(Create(content), TextEncoding.Utf16LittleEndian);
        Assert.Equal(TextEncoding.Utf16LittleEndian, chosen.Encoding);
        Assert.Equal(8, chosen.TailStart(1));
    }

    [Fact]
    public void ChooseEncoding_SwitchesAndSwitchesBack()
    {
        // Odd length: as UTF-16 the last byte isn't a whole character.
        using var file = Open(System.Text.Encoding.UTF8.GetBytes("abc\ndefg\n"));
        Assert.Equal(9, file.Length);

        file.ChooseEncoding(TextEncoding.Utf16BigEndian);
        Assert.Equal((TextEncoding.Utf16BigEndian, (TextEncoding?)TextEncoding.Utf16BigEndian), (file.Encoding, file.ChosenEncoding));
        Assert.Equal(0, file.TailStart(1) % 2);

        file.ChooseEncoding(null);
        Assert.Equal((TextEncoding.Utf8, (TextEncoding?)null), (file.Encoding, file.ChosenEncoding));
        Assert.Equal(4, file.TailStart(1));
    }

    [Theory]
    [InlineData(TextEncoding.Utf8)]
    [InlineData(TextEncoding.Utf16LittleEndian)]
    [InlineData(TextEncoding.Utf16BigEndian)]
    internal void EncodingNames_ReadBack(TextEncoding encoding)
    {
        Assert.Equal(encoding, TextEncodings.Parse(TextEncodings.Name(encoding)));
    }

    [Fact]
    public void CarriageReturnLines_Utf8_WalksLinesBothWays()
    {
        using var file = Open(Text.UTF8.GetBytes("one\rtwo\rthree\r"));

        Assert.True(file.CarriageReturnLines);
        Assert.Equal(4, file.LinesForward(0, 1));
        Assert.Equal(8, file.LinesForward(0, 2));
        Assert.Equal(-1, file.LinesForward(8, 1));
        Assert.Equal(4, file.LinesBack(8, 1));
        Assert.Equal(4, file.LineStartAt(6));
        Assert.Equal(4, file.TailStart(2));
        Assert.Equal(3, file.CountNewlines(Text.UTF8.GetBytes("one\rtwo\rthree\r")));
    }

    [Fact]
    public void CarriageReturnLines_Utf16LittleEndian_WalksLinesInWholeCharacters()
    {
        using var file = Open([0xFF, 0xFE, .. Text.Unicode.GetBytes("one\rtwo\rthree\r")]);

        Assert.True(file.CarriageReturnLines);
        Assert.Equal(10, file.LinesForward(0, 1));
        Assert.Equal(18, file.LinesForward(10, 1));
        Assert.Equal(18, file.TailStart(1));
    }

    [Fact]
    public void CarriageReturnLines_Utf16BigEndian_WalksLinesInWholeCharacters()
    {
        using var file = Open([0xFE, 0xFF, .. Text.BigEndianUnicode.GetBytes("one\rtwo\rthree\r")]);

        Assert.True(file.CarriageReturnLines);
        Assert.Equal(10, file.LinesForward(0, 1));
        Assert.Equal(18, file.TailStart(1));
    }

    [Theory]
    [InlineData("one\r\ntwo\r\n")]
    [InlineData("one\ntwo\n")]
    [InlineData("one\rstray\ntwo\n")]
    [InlineData("no line end yet")]
    public void LineFeedLines_AreTheDefault(string text)
    {
        using var file = Open(Text.UTF8.GetBytes(text));

        Assert.False(file.CarriageReturnLines);
    }

    [Fact]
    public void ACarriageReturnAtTheEnd_WaitsForTheLineFeedThatMayFollow()
    {
        // A Windows line end caught half written: it mustn't settle on carriage returns.
        string path = Create(Text.UTF8.GetBytes("first line\r"));
        using var file = new LogFile(path);
        Assert.False(file.CarriageReturnLines);

        File.AppendAllText(path, "\nsecond line\r\n");
        file.Refresh();

        Assert.False(file.CarriageReturnLines);
        Assert.Equal(12, file.LinesForward(0, 1));
    }

    [Fact]
    public void AFileWithNoLineEndsYet_TakesCarriageReturnsWhenTheyCome()
    {
        string path = Create(Text.UTF8.GetBytes("first"));
        using var file = new LogFile(path);

        File.AppendAllText(path, " line\rsecond line\r");
        file.Refresh();

        Assert.True(file.CarriageReturnLines);
        Assert.Equal(11, file.LinesForward(0, 1));
    }

    [Fact]
    public void AFileCutBackAndWrittenPastItsOldLength_IsReadAfresh()
    {
        string path = Create(Text.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 40).Select(i => $"old line {i}\n"))));
        using var file = new LogFile(path);
        Assert.False(file.ReopenIfReplaced());

        // Truncated in place, then written to beyond where it was, all between two looks.
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            stream.SetLength(0);
            stream.Write(Text.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 60).Select(i => $"new line {i}\n"))));
        }

        Assert.True(file.ReopenIfReplaced());
        Assert.False(file.ReopenIfReplaced());
        Assert.Equal(11, file.LinesForward(0, 1));
    }

    [Fact]
    public void AFileThatOnlyGrows_IsNotReadAfresh()
    {
        string path = Create(Text.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 40).Select(i => $"line {i}\n"))));
        using var file = new LogFile(path);
        File.AppendAllText(path, "more\n");

        Assert.False(file.ReopenIfReplaced());
    }

    [Fact]
    public void AFileReplacedByOneWithOtherLineEnds_IsReadWithTheNewOnes()
    {
        string path = Create(Text.UTF8.GetBytes("one\rtwo\r"));
        using var file = new LogFile(path);
        Assert.True(file.CarriageReturnLines);

        File.Delete(path);
        File.WriteAllText(path, "three\nfour\n");
        Assert.True(file.ReopenIfReplaced());

        Assert.False(file.CarriageReturnLines);
        Assert.Equal(6, file.LinesForward(0, 1));
    }

    [Fact]
    public void AFileOfNullsMadeBigInAdvance_WaitsForTextBeforeSettlingItsLineEnds()
    {
        // Well over what's looked at, but all padding: there's nothing to go by yet.
        string path = Create(new byte[100_000]);
        using var file = new LogFile(path);
        Assert.Null(file.SettledCarriageReturnLines);

        WriteAt(path, 0, Text.UTF8.GetBytes("one\rtwo\r"));
        file.Refresh();

        Assert.True(file.CarriageReturnLines);
        Assert.Equal(4, file.LinesForward(0, 1));
    }

    [Fact]
    public void AHalfWrittenWindowsLineEnd_BeforePadding_IsntTakenForACarriageReturnLine()
    {
        string path = Create([.. Text.UTF8.GetBytes("first line\r"), .. new byte[100]]);
        using var file = new LogFile(path);
        Assert.False(file.CarriageReturnLines);

        WriteAt(path, 11, Text.UTF8.GetBytes("\nsecond line\r\n"));
        file.Refresh();

        Assert.False(file.CarriageReturnLines);
        Assert.Equal(12, file.LinesForward(0, 1));
    }

    [Fact]
    public void SettledCarriageReturnLines_IsNullUntilThereIsALineEnd()
    {
        using var waiting = Open(Text.UTF8.GetBytes("no line end yet"));
        using var settled = Open(Text.UTF8.GetBytes("one\rtwo\r"));

        Assert.Null(waiting.SettledCarriageReturnLines);
        Assert.True(settled.SettledCarriageReturnLines);
    }

    [Fact]
    public void AGivenLineEnd_IsUsed_BeforeTheFileShowsOne()
    {
        // As a search does with a tab's file, so the two split lines alike.
        using var file = new LogFile(Create(Text.UTF8.GetBytes("no line end yet")), carriageReturnLines: true);

        Assert.True(file.CarriageReturnLines);
        Assert.True(file.SettledCarriageReturnLines);
    }

    [Fact]
    public void AGivenLineEnd_IsWorkedOutAgain_WhenTheFileIsReplaced()
    {
        string path = Create(Text.UTF8.GetBytes("one\rtwo\r"));
        using var file = new LogFile(path, carriageReturnLines: true);

        File.Delete(path);
        File.WriteAllText(path, "three\nfour\n");
        Assert.True(file.ReopenIfReplaced());

        Assert.False(file.CarriageReturnLines);
    }

    [Fact]
    public void AGivenLineEnd_IsWorkedOutAgain_WhenTheFileIsCutShort()
    {
        string path = Create(Text.UTF8.GetBytes("one\rtwo\rthree\r"));
        using var file = new LogFile(path, carriageReturnLines: true);

        File.WriteAllText(path, "a\nb\n");
        file.Refresh();

        Assert.False(file.CarriageReturnLines);
    }

    private LogFile Open(byte[] content) => new(Create(content));

    private string Create(byte[] content)
    {
        string path = Path.GetTempFileName();
        _paths.Add(path);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static void WriteAt(string path, long offset, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = offset;
        stream.Write(bytes);
    }
}
