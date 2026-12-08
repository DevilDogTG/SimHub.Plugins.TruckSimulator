using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class GitHubReleasesTests
{
    [Fact]
    public void Parse_Release_ReadsVersionPageAndZip()
    {
        var zip = ReleaseZip();

        var release = GitHubReleases.Parse(ReleaseJson("v1.6.0", zip))!;

        release.Version.ToString().Should().Be("1.6.0");
        release.PageUrl!.ToString().Should().Be("https://github.com/DevilDogTG/SimHub.Plugins.TruckSimulator/releases/tag/v1.6.0");
        release.Package!.Name.Should().Be("DevDogs.TruckSimulator-1.6.0.zip");
        release.Package.Size.Should().Be(zip.Length);
        release.Package.Sha256.Should().Be(Sha256(zip), "the digest is read in lower case");
        release.Package.DownloadUrl.ToString().Should().Be(
            "https://github.com/DevilDogTG/SimHub.Plugins.TruckSimulator/releases/download/v1.6.0/DevDogs.TruckSimulator-1.6.0.zip");
        UpdatePackage.CannotInstallReason(release).Should().BeNull();
        release.IsPreRelease.Should().BeFalse();
    }

    [Fact]
    public void Parse_PreReleaseTagGitHubDoesNotMark_IsNull()
    {
        GitHubReleases.Parse(ReleaseJson("v1.7.0-dev.1")).Should().BeNull("a dev build published as a release must not reach Stable users");
    }

    [Fact]
    public void ParseList_ReadsReleasesAndPreReleasesInGitHubsOrder()
    {
        var releases = GitHubReleases.ParseList(ReleasesJson(
            ReleaseJson("v1.7.0-dev.1", prerelease: true),
            ReleaseJson("v1.7.0-dev.2", prerelease: true, draft: true),
            ReleaseJson("latest"),
            ReleaseJson("v1.6.1")));

        releases.Select(r => r.Version.ToString()).Should().Equal("1.7.0-dev.1", "1.6.1");
        releases.Select(r => r.IsPreRelease).Should().Equal(true, false);
        releases[0].Package!.Name.Should().Be("DevDogs.TruckSimulator-1.7.0-dev.1.zip");
    }

    [Theory]
    [InlineData("v1.7.0", true, true)]
    [InlineData("v1.7.0-dev.1", false, true)]
    [InlineData("v1.7.0", false, false)]
    public void ParseList_PreRelease_MarkedByGitHubOrByTheTag(string tag, bool marked, bool expected)
    {
        GitHubReleases.ParseList(ReleasesJson(ReleaseJson(tag, prerelease: marked))).Single().IsPreRelease.Should().Be(expected);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("<html>rate limited</html>")]
    public void ParseList_NotAList_Throws(string json)
    {
        var parse = () => GitHubReleases.ParseList(json);

        parse.Should().Throw<UpdateException>();
    }

    [Fact]
    public void Highest_TakesTheHighestVersionWhateverTheOrder()
    {
        var releases = GitHubReleases.ParseList(ReleasesJson(
            ReleaseJson("v1.6.2"),
            ReleaseJson("v1.7.0-dev.10", prerelease: true),
            ReleaseJson("v1.7.0-dev.9", prerelease: true)));

        GitHubReleases.Highest(releases)!.Version.ToString().Should().Be("1.7.0-dev.10");
    }

    [Fact]
    public void Highest_NoReleases_IsNull()
    {
        GitHubReleases.Highest([]).Should().BeNull();
    }

    [Fact]
    public void Parse_Draft_IsNull()
    {
        GitHubReleases.Parse(ReleaseJson("v1.6.0", draft: true)).Should().BeNull();
    }

    [Fact]
    public void Parse_PreRelease_IsNull()
    {
        GitHubReleases.Parse(ReleaseJson("v1.6.0", prerelease: true)).Should().BeNull();
    }

    [Fact]
    public void Parse_TagNotAVersion_IsNull()
    {
        GitHubReleases.Parse(ReleaseJson("latest")).Should().BeNull();
    }

    [Fact]
    public void Parse_ZipOfAnotherVersion_IsNotThePackage()
    {
        var release = GitHubReleases.Parse(ReleaseJson("v1.6.0", assetName: "DevDogs.TruckSimulator-1.5.0.zip"))!;

        release.Package.Should().BeNull();
        UpdatePackage.CannotInstallReason(release).Should().Be("the release has no DevDogs.TruckSimulator-1.6.0.zip");
    }

    [Fact]
    public void Parse_DownloadNotOnGitHub_IsNotThePackage()
    {
        GitHubReleases.Parse(ReleaseJson("v1.6.0", downloadHost: "example.com"))!.Package.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("md5:0123")]
    [InlineData("sha256:abc")]
    public void Parse_NoUsableDigest_CannotBeInstalled(string? digest)
    {
        var release = GitHubReleases.Parse(ReleaseJson("v1.6.0", digest: digest))!;

        release.Package!.Sha256.Should().BeNull();
        UpdatePackage.CannotInstallReason(release).Should().Be("GitHub gave no checksum for the download");
    }

    [Fact]
    public void Parse_NotJson_Throws()
    {
        var parse = () => GitHubReleases.Parse("<html>rate limited</html>");

        parse.Should().Throw<UpdateException>();
    }
}
