using Xunit;

namespace Screenshot.Tests;

public sealed class UpdateManagerTests
{
    [Fact]
    public void FormatVersion_FormatsThreeOrFourPartVersionsCleanly()
    {
        Assert.Equal("v1.6.0", UpdateManager.FormatVersion(new Version(1, 6, 0, 0)));
        Assert.Equal("v1.6.0", UpdateManager.FormatVersion(new Version(1, 6, 0)));
        Assert.Equal("v2.1.3.4", UpdateManager.FormatVersion(new Version(2, 1, 3, 4)));
    }

    [Theory]
    [InlineData("v1.7.0", true, "1.7.0.0")]
    [InlineData("V2.0.1", true, "2.0.1.0")]
    [InlineData("1.6.5", true, "1.6.5.0")]
    [InlineData("v1.8.0-beta.1", true, "1.8.0.0")]
    [InlineData("not-a-version", false, null)]
    [InlineData("", false, null)]
    [InlineData(null, false, null)]
    public void TryParseReleaseVersion_ParsesValidTagsAndRejectsInvalid(string? tag, bool expectedOk, string? expectedVersion)
    {
        bool ok = UpdateManager.TryParseReleaseVersion(tag, out var parsed);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
            Assert.Equal(Version.Parse(expectedVersion!), parsed);
        else
            Assert.Null(parsed);
    }

    [Fact]
    public void IsNewerVersion_ComparesNormalizedVersionsAccurately()
    {
        Assert.True(UpdateManager.IsNewerVersion(new Version(1, 7, 0), new Version(1, 6, 0, 0)));
        Assert.True(UpdateManager.IsNewerVersion(new Version(2, 0, 0), new Version(1, 9, 9, 0)));
        Assert.False(UpdateManager.IsNewerVersion(new Version(1, 6, 0), new Version(1, 6, 0, 0)));
        Assert.False(UpdateManager.IsNewerVersion(new Version(1, 5, 9), new Version(1, 6, 0, 0)));
    }

    [Fact]
    public void ParseGitHubReleaseJson_DetectsNewerUpToDateAndInvalid()
    {
        var current = new Version(1, 6, 0, 0);

        string newerJson = """{"tag_name":"v1.7.0","html_url":"https://github.com/Jin2017GitHub01/Screenshot/releases/tag/v1.7.0"}""";
        var newer = UpdateManager.ParseGitHubReleaseJson(newerJson, current);
        Assert.Equal(UpdateState.UpdateAvailable, newer.State);
        Assert.Equal(new Version(1, 7, 0, 0), newer.LatestVersion);
        Assert.Contains("v1.7.0", newer.ReleaseUrl);

        string sameJson = """{"tag_name":"v1.6.0","html_url":"https://github.com/Jin2017GitHub01/Screenshot/releases/tag/v1.6.0"}""";
        var same = UpdateManager.ParseGitHubReleaseJson(sameJson, current);
        Assert.Equal(UpdateState.UpToDate, same.State);

        string invalidJson = """{"tag_name":"nightly"}""";
        var invalid = UpdateManager.ParseGitHubReleaseJson(invalidJson, current);
        Assert.Equal(UpdateState.StoreCheckRequired, invalid.State);
    }

    [Fact]
    public void CurrentVersion_ReturnsValidVersion()
    {
        var v = UpdateManager.CurrentVersion;
        Assert.NotNull(v);
        Assert.True(v.Major >= 1);
        Assert.StartsWith("v", UpdateManager.FormatVersion(v));
    }
}
