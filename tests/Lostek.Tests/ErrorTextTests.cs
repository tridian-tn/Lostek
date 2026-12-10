namespace Lostek.Tests;

public class ErrorTextTests
{
    [Fact]
    public void Describe_AFileThatIsntThere()
    {
        var error = Assert.ThrowsAny<IOException>(() => File.OpenRead(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));

        Assert.Equal("It isn't there.", ErrorText.Describe(error));
    }

    [Fact]
    public void Describe_AFolderThatIsntThere()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "a.log");
        var error = Assert.ThrowsAny<IOException>(() => File.OpenRead(path));

        Assert.Equal("Its folder isn't there.", ErrorText.Describe(error));
    }

    [Fact]
    public void Describe_AFileAnotherProgramWontShare()
    {
        string path = Path.GetTempFileName();
        try
        {
            using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var error = Assert.ThrowsAny<IOException>(() => File.OpenRead(path));

            Assert.Equal("Another program has it open and won't share it.", ErrorText.Describe(error));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Describe_AccessDenied()
    {
        Assert.Equal("Access is denied.", ErrorText.Describe(new UnauthorizedAccessException()));
    }

    [Fact]
    public void Describe_SomethingElse_GivesTheWindowsErrorCode()
    {
        Assert.Equal("Windows error 0x8007001F.", ErrorText.Describe(new IOException("", unchecked((int)0x8007001F))));
    }
}
