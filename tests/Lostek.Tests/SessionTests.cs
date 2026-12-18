namespace Lostek.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lostek-session-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void ChosenEncodings_AreSavedWithTheirTabs()
    {
        var state = new SessionState([@"C:\logs\a.log", @"C:\logs\b.log", @"C:\logs\c.log"], 1, [null, TextEncoding.Utf16LittleEndian, TextEncoding.Utf8]);

        string text = Session.Format(state);
        var read = Session.Parse(text);

        Assert.Contains("tab = C:\\logs\\b.log\r\nencoding = utf-16le\r\n", text);
        Assert.Equal(state, read);
        Assert.Equal([null, TextEncoding.Utf16LittleEndian, TextEncoding.Utf8], Enumerable.Range(0, 3).Select(read.EncodingOf));
    }

    [Fact]
    public void ASessionWithoutEncodings_IsWrittenAsBefore()
    {
        string text = Session.Format(new SessionState([@"C:\logs\a.log"], 0));

        Assert.DoesNotContain("encoding", text);
        Assert.Null(Session.Parse(text).Encodings);
    }

    [Fact]
    public void Sessions_DifferingOnlyInEncoding_AreNotEqual()
    {
        var auto = new SessionState([@"C:\logs\a.log"], 0);

        Assert.NotEqual(auto, auto with { Encodings = [TextEncoding.Utf16BigEndian] });
        Assert.Equal(auto, auto with { Encodings = [null] });
    }

    [Fact]
    public void AnUnknownEncoding_IsTakenAsWorkedOut()
    {
        var read = Session.Parse("tab = C:\\a.log\nencoding = ebcdic\nactive = 0\n");

        Assert.Null(read.EncodingOf(0));
    }

    [Fact]
    public void Groups_AreSavedWithTheirTabs_AndCollapsedOnesAfter()
    {
        var state = new SessionState([@"C:\logs\a.log", @"C:\logs\b.log", @"C:\logs\c.log"], 0, Groups: ["MyProject", "MyProject", null], Collapsed: ["MyProject"]);

        string text = Session.Format(state);
        var read = Session.Parse(text);

        Assert.Contains("tab = C:\\logs\\b.log\r\ngroup = MyProject\r\ntab = C:\\logs\\c.log\r\ncollapsed = MyProject\r\n", text);
        Assert.Equal(state, read);
        Assert.True(read.IsCollapsed("myproject"));
    }

    [Fact]
    public void ASessionWithoutGroups_IsWrittenAsBefore()
    {
        string text = Session.Format(new SessionState([@"C:\logs\a.log"], 0));

        Assert.DoesNotContain("group", text);
        Assert.Null(Session.Parse(text).Groups);
    }

    [Fact]
    public void Sessions_DifferingOnlyInGroups_AreNotEqual()
    {
        var plain = new SessionState([@"C:\logs\a.log"], 0);

        Assert.NotEqual(plain, plain with { Groups = ["G"] });
        Assert.NotEqual(plain with { Groups = ["G"] }, plain with { Groups = ["G"], Collapsed = ["G"] });
        Assert.Equal(plain, plain with { Groups = [null] });
    }

    [Fact]
    public void Parse_ACollapsedGroupWithNoTabs_IsDropped()
    {
        var read = Session.Parse("tab = C:\\a.log\ncollapsed = Gone\n");

        Assert.Null(read.Collapsed);
    }

    [Fact]
    public void Format_ThenParse_GivesTheSameSession()
    {
        var state = new SessionState([@"C:\logs\app.log", @"D:\some folder\web server.log"], 1);

        Assert.Equal(state, Session.Parse(Session.Format(state)));
    }

    [Fact]
    public void Format_WritesOneTabPerLineThenTheActiveOne()
    {
        string text = Session.Format(new SessionState([@"C:\a.log", @"C:\b.log"], 0));

        Assert.EndsWith("tab = C:\\a.log\r\ntab = C:\\b.log\r\nactive = 0\r\n", text);
    }

    [Fact]
    public void Parse_NoTabs_IsEmpty()
    {
        Assert.Same(SessionState.Empty, Session.Parse("# nothing open\r\n\r\nactive = 0\r\n"));
    }

    [Theory]
    [InlineData("tab = C:\\a.log\ntab = C:\\b.log\nactive = 7\n")]
    [InlineData("tab = C:\\a.log\ntab = C:\\b.log\nactive = lots\n")]
    [InlineData("tab = C:\\a.log\ntab = C:\\b.log\n")]
    public void Parse_AnActiveTabThatsMissingOrOutOfRange_FallsBackToTheLast(string text)
    {
        Assert.Equal(1, Session.Parse(text).Active);
    }

    [Fact]
    public void Parse_SkipsLinesItDoesntKnow()
    {
        var state = Session.Parse("tab = C:\\a.log\nwindow = maximised\nnonsense\ntab =\n");

        Assert.Equal([@"C:\a.log"], state.Paths);
    }

    [Fact]
    public void Save_ThenLoad_RoundTripsThroughTheFile()
    {
        string path = Path.Combine(_folder, Session.FileName);
        var state = new SessionState([@"C:\a.log"], 0);

        Session.Save(path, state);

        Assert.Equal(state, Session.Load(path));
    }

    [Fact]
    public void Save_TheSameSessionAgain_LeavesTheFileAlone()
    {
        string path = Path.Combine(_folder, Session.FileName);
        var state = new SessionState([@"C:\a.log", @"C:\b.log"], 1);
        Session.Save(path, state);
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Session.Save(path, new SessionState([@"C:\A.LOG", @"C:\b.log"], 1));

        Assert.Equal(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void Save_Always_WritesEvenWhenUnchanged()
    {
        // A named session saved again on purpose may have been deleted in the meantime.
        string path = Path.Combine(_folder, "work.txt");
        var state = new SessionState([@"C:\a.log"], 0);
        Session.Save(path, state);
        File.Delete(path);

        Session.Save(path, state, always: true);

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Load_OneFile_DoesntStopAnotherBeingSaved()
    {
        // Loading a named session mustn't make the automatic one look as if it's already saved.
        string named = Path.Combine(_folder, "work.txt");
        string automatic = Path.Combine(_folder, Session.FileName);
        var state = new SessionState([@"C:\a.log"], 0);
        Session.Save(named, state, always: true);
        Session.Load(named);

        Session.Save(automatic, state);

        Assert.True(File.Exists(automatic));
    }

    [Fact]
    public void Save_ReportsWhyItCouldntWrite()
    {
        string blocker = Path.Combine(_folder, "blocker");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(blocker, "a file where a folder needs to be");

        string? error = Session.Save(Path.Combine(blocker, "work.txt"), new SessionState([@"C:\a.log"], 0), always: true);

        Assert.NotNull(error);
    }

    [Fact]
    public void Named_ListsTheTextFilesByName()
    {
        Directory.CreateDirectory(_folder);
        foreach (string name in new[] { "web servers.txt", "Api.txt", "notes.md", "batch jobs.txt" }) File.WriteAllText(Path.Combine(_folder, name), "");

        var sessions = Session.Named(_folder);

        Assert.Equal(["Api", "batch jobs", "web servers"], sessions.Select(session => session.Name));
        Assert.Equal(Path.Combine(_folder, "Api.txt"), sessions[0].Path);
    }

    [Fact]
    public void Named_NoFolder_IsNone()
    {
        Assert.Empty(Session.Named(Path.Combine(_folder, "not-there")));
    }

    [Fact]
    public void Load_NoFile_IsEmpty()
    {
        Assert.Same(SessionState.Empty, Session.Load(Path.Combine(_folder, "nothing-here.txt")));
    }
}
