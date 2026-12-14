namespace Lostek.Tests;

public class SingleInstanceTests
{
    [Fact]
    public void Key_IsTheSameForTheSameFolder_HoweverItsWritten()
    {
        Assert.Equal(SingleInstance.Key(@"C:\Users\me\AppData\Roaming\Lostek"), SingleInstance.Key(@"c:\users\ME\appdata\roaming\lostek\"));
    }

    [Fact]
    public void Key_DiffersForAnotherFolder()
    {
        // A portable copy keeps to a window of its own.
        Assert.NotEqual(SingleInstance.Key(@"C:\Users\me\AppData\Roaming\Lostek"), SingleInstance.Key(@"D:\Tools\Lostek"));
    }

    [Fact]
    public void Key_DiffersWhenRunAsAdministrator()
    {
        // Windows won't let a Lostek that isn't send one that is its files.
        Assert.NotEqual(SingleInstance.Key(@"C:\Users\me\AppData\Roaming\Lostek"), SingleInstance.Key(@"C:\Users\me\AppData\Roaming\Lostek", elevated: true));
    }

    [Fact]
    public void FullPaths_AreMadeFull_AgainstTheFolderLostekWasStartedIn()
    {
        string[] paths = SingleInstance.FullPaths([@"logs\app.log", @"C:\elsewhere\b.log", @"..\c.log"], @"D:\work\site");

        Assert.Equal([@"D:\work\site\logs\app.log", @"C:\elsewhere\b.log", @"D:\work\c.log"], paths);
    }

    [Fact]
    public void FullPaths_PassOnOneThatIsntAPath_AsItIs()
    {
        Assert.Equal(["bad\0name"], SingleInstance.FullPaths(["bad\0name"], @"D:\work"));
    }

    [Fact]
    public void Pack_ThenUnpack_GivesThePathsBack()
    {
        string[] paths = [@"C:\logs\a b.log", @"\\server\share\c.log", @"D:\x;y,z.log"];

        Assert.Equal(paths, SingleInstance.Unpack(SingleInstance.Pack(paths)));
    }

    [Fact]
    public void Unpack_OfNoPaths_IsEmpty()
    {
        // Lostek started again with no files: it only brings the open window forward.
        Assert.Empty(SingleInstance.Unpack(SingleInstance.Pack([])));
    }
}
