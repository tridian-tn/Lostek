namespace Lostek.Tests;

public class UpdateCheckTests
{
    [Fact]
    public void Interpret_RedirectToATag_IsThatRelease()
    {
        var result = UpdateCheck.Interpret(302, "https://github.com/tridian-tn/Lostek/releases/tag/v1.4.2");

        Assert.Equal(new Version(1, 4, 2), result.Latest);
        Assert.Equal("https://github.com/tridian-tn/Lostek/releases/tag/v1.4.2", result.ReleaseUrl);
        Assert.True(result.Reached);
    }

    [Fact]
    public void Interpret_RedirectToTheReleasesList_MeansNoReleasesYet()
    {
        var result = UpdateCheck.Interpret(302, "https://github.com/tridian-tn/Lostek/releases");

        Assert.Same(UpdateResult.NoReleases, result);
    }

    [Theory]
    [InlineData(404, "https://github.com/tridian-tn/Lostek/releases/tag/v1.0.0")]
    [InlineData(200, null)]
    [InlineData(302, null)]
    [InlineData(302, "http://github.com/tridian-tn/Lostek/releases/tag/v1.0.0")]
    [InlineData(302, "https://evil.example/tridian-tn/Lostek/releases/tag/v1.0.0")]
    [InlineData(302, "https://user:pass@github.com/tridian-tn/Lostek/releases/tag/v1.0.0")]
    [InlineData(302, "https://github.com/someone-else/Lostek/releases/tag/v9.9.9")]
    [InlineData(302, "https://github.com/tridian-tn/Lostek/releases/tag/v2.0.0-beta.1")]
    [InlineData(302, "/tridian-tn/Lostek/releases/tag/v1.0.0")]
    public void Interpret_AnythingElse_IsUnknown(int status, string? location)
    {
        Assert.Same(UpdateResult.Unknown, UpdateCheck.Interpret(status, location));
    }

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("V1.2", "1.2.0")]
    [InlineData("1.2.3.4", "1.2.3")]
    [InlineData(" v0.9.0 ", "0.9.0")]
    public void ParseVersion_ReadsTags(string tag, string expected)
    {
        Assert.Equal(Version.Parse(expected), UpdateCheck.ParseVersion(tag));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v1")]
    [InlineData("v1.0.0-rc.1")]
    public void ParseVersion_RefusesWhatIsntAPlainVersion(string? tag)
    {
        Assert.Null(UpdateCheck.ParseVersion(tag));
    }

    [Fact]
    public void Advise_Newer_OffersTheReleasePage()
    {
        var advice = new UpdateResult(new Version(1, 1, 0), "https://github.com/tridian-tn/Lostek/releases/tag/v1.1.0", true)
            .Advise(new Version(1, 0, 0));

        Assert.Equal("https://github.com/tridian-tn/Lostek/releases/tag/v1.1.0", advice.OpenUrl);
        Assert.StartsWith("Lostek v1.1.0 is available. You have v1.0.0.", advice.Message);
    }

    [Fact]
    public void Advise_SameVersionWithAFourthPart_IsUpToDate()
    {
        // The assembly's version has four parts; the tag has three.
        var advice = new UpdateResult(new Version(1, 0, 0), null, true).Advise(new Version(1, 0, 0, 0));

        Assert.Null(advice.OpenUrl);
        Assert.Equal("Lostek v1.0.0 is the latest.", advice.Message);
    }

    [Fact]
    public void Advise_NoReleases_SaysSo()
    {
        var advice = UpdateResult.NoReleases.Advise(new Version(0, 0, 0));

        Assert.Null(advice.OpenUrl);
        Assert.Equal("There are no Lostek releases yet. Lostek v0.0.0 is what's running.", advice.Message);
    }

    [Fact]
    public void Advise_Unreachable_SaysSo()
    {
        var advice = UpdateResult.Unknown.Advise(new Version(1, 2, 0));

        Assert.Null(advice.OpenUrl);
        Assert.Equal("Couldn't reach the update check. Lostek v1.2.0 is what's running.", advice.Message);
    }
}
