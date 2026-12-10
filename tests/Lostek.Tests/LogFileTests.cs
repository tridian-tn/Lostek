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
