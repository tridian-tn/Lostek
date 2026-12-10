namespace Lostek.Tests;

public class OpenDialogPathsTests
{
    [Fact]
    public void OneFile_IsItsFullPath()
    {
        Assert.Equal([@"C:\logs\app.log"], OpenDialogPaths.Parse("C:\\logs\\app.log\0\0"));
    }

    [Fact]
    public void SeveralFiles_AreTheFolderThenEachName()
    {
        var paths = OpenDialogPaths.Parse("C:\\logs\0app.log\0web.log\0\0");

        Assert.Equal([@"C:\logs\app.log", @"C:\logs\web.log"], paths);
    }

    [Fact]
    public void StopsAtTheDoubleNull_IgnoringWhatsAfterIt()
    {
        Assert.Equal([@"C:\a.log"], OpenDialogPaths.Parse("C:\\a.log\0\0junk\0"));
    }

    [Fact]
    public void Nothing_IsNoFiles()
    {
        Assert.Empty(OpenDialogPaths.Parse("\0"));
    }
}
