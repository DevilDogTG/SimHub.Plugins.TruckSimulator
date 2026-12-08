using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class PluginReleasesTests
{
    [Fact]
    public void ChannelUrl_IsThePluginsChannelFileInThePackagesRepo()
    {
        PluginReleases.ChannelUrl.ToString().Should().Be(
            "https://raw.githubusercontent.com/DevilDogTG/Packages.DevDogs.TruckSimulator/main/products/trucksimulator/channel.json");
    }

    [Fact]
    public void PackageUrl_IsTheZipOfTheVersionsRelease()
    {
        PluginReleases.PackageUrl(SemVer("1.11.0-dev.1")).ToString().Should().Be(
            "https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0-dev.1/DevDogs.TruckSimulator-1.11.0-dev.1.zip");
    }

    [Fact]
    public void FromChannel_Stable_ReadsTheStableEntry()
    {
        var zip = ReleaseZip();

        var release = PluginReleases.FromChannel(StableChannel("1.11.0", zip), UpdateChannel.Stable)!;

        release.Version.ToString().Should().Be("1.11.0");
        release.IsPreRelease.Should().BeFalse();
        release.PageUrl!.ToString().Should().Be("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/tag/trucksimulator-v1.11.0");
        release.Package!.Name.Should().Be("DevDogs.TruckSimulator-1.11.0.zip");
        release.Package.DownloadUrl.Should().Be(PluginReleases.PackageUrl(SemVer("1.11.0")));
        release.Package.Size.Should().Be(zip.Length);
        release.Package.Sha256.Should().Be(Sha256(zip));
        release.NoPackageReason.Should().BeNull();
        UpdatePackage.CannotInstallReason(release).Should().BeNull();
    }

    [Fact]
    public void FromChannel_StableChannel_IgnoresBeta()
    {
        var json = ChannelJson(Entry("1.10.0"), Entry("1.11.0-dev.1"));

        PluginReleases.FromChannel(json, UpdateChannel.Stable)!.Version.ToString().Should().Be("1.10.0");
    }

    [Fact]
    public void FromChannel_StableChannel_IgnoresAPreReleaseInTheStableEntry()
    {
        var json = ChannelJson(Entry("1.11.0-dev.1"));

        PluginReleases.FromChannel(json, UpdateChannel.Stable).Should().BeNull();
    }

    [Theory]
    [InlineData("1.10.0", "1.11.0-dev.2", "1.11.0-dev.2")]
    [InlineData("1.11.0", "1.11.0-dev.2", "1.11.0")]
    [InlineData(null, "1.11.0-dev.1", "1.11.0-dev.1")]
    [InlineData("1.10.0", null, "1.10.0")]
    public void FromChannel_PreReleaseChannel_TakesTheHigherEntry(string? stable, string? beta, string expected)
    {
        var json = ChannelJson(stable is null ? null : Entry(stable), beta is null ? null : Entry(beta));

        var release = PluginReleases.FromChannel(json, UpdateChannel.PreRelease)!;

        release.Version.ToString().Should().Be(expected);
        release.IsPreRelease.Should().Be(release.Version.IsPreRelease);
    }

    [Theory]
    [InlineData(UpdateChannel.Stable)]
    [InlineData(UpdateChannel.PreRelease)]
    public void FromChannel_NoEntries_IsNothing(UpdateChannel channel)
    {
        PluginReleases.FromChannel(ChannelJson(null), channel).Should().BeNull();
    }

    [Fact]
    public void FromChannel_AnotherFileNameInTheRelease_CannotBeInstalled()
    {
        var url = "https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0/Other.zip";

        var release = PluginReleases.FromChannel(ChannelJson(Entry("1.11.0", url: url)), UpdateChannel.Stable)!;

        release.Package.Should().BeNull();
        UpdatePackage.CannotInstallReason(release).Should().Be("the channel points to a download that is not DevDogs.TruckSimulator-1.11.0.zip");
        release.PageUrl.Should().NotBeNull("the notice links the release page for a manual install");
    }

    [Theory]
    [InlineData("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.10.0/DevDogs.TruckSimulator-1.11.0.zip")]
    [InlineData("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/navigationdash-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip")]
    [InlineData("https://github.com/DevilDogTG/SimHub.Plugins.TruckSimulator/releases/download/v1.11.0/DevDogs.TruckSimulator-1.11.0.zip")]
    [InlineData("http://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip")]
    [InlineData("https://example.com/DevDogs.TruckSimulator-1.11.0.zip")]
    public void FromChannel_DownloadOutsideTheVersionsRelease_CannotBeInstalled(string url)
    {
        var release = PluginReleases.FromChannel(ChannelJson(Entry("1.11.0", url: url)), UpdateChannel.Stable)!;

        release.Package.Should().BeNull();
        UpdatePackage.CannotInstallReason(release).Should().Be("the channel points to a download outside the product's releases");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-hash")]
    public void FromChannel_NoChecksum_CannotBeInstalled(string? sha256)
    {
        var release = PluginReleases.FromChannel(ChannelJson(Entry("1.11.0", sha256: sha256)), UpdateChannel.Stable)!;

        release.Package.Should().BeNull();
        UpdatePackage.CannotInstallReason(release).Should().Be("the channel gives no checksum for the download");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(UpdatePackage.MaxDownloadSize + 1)]
    public void FromChannel_UnexpectedSize_CannotBeInstalled(long size)
    {
        var release = PluginReleases.FromChannel(ChannelJson(Entry("1.11.0", size: size)), UpdateChannel.Stable)!;

        UpdatePackage.CannotInstallReason(release).Should().Be("the channel gives an unexpected size for the download");
    }

    [Theory]
    [InlineData("1.11")]
    [InlineData("latest")]
    [InlineData("")]
    public void FromChannel_StableEntryWithoutAUsableVersion_Throws(string version)
    {
        var stable = Entry("1.11.0");
        stable["version"] = version;

        var parse = () => PluginReleases.FromChannel(ChannelJson(stable), UpdateChannel.Stable);

        parse.Should().Throw<UpdateException>().WithMessage("the update channel has an entry without a usable version");
    }

    [Fact]
    public void FromChannel_BetaEntryWithoutAUsableVersion_FailsOnlyThePreReleaseChannel()
    {
        var beta = Entry("1.11.0-dev.1");
        beta["version"] = "1.11-dev";
        var json = ChannelJson(Entry("1.10.0"), beta);

        PluginReleases.FromChannel(json, UpdateChannel.Stable)!.Version.ToString().Should().Be("1.10.0");
        var preRelease = () => PluginReleases.FromChannel(json, UpdateChannel.PreRelease);
        preRelease.Should().Throw<UpdateException>().WithMessage("the update channel has an entry without a usable version");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://example.com/notes")]
    public void FromChannel_NoReleasePageInThePackagesRepo_LinksTheVersionsReleasePage(string? notes)
    {
        var entry = Entry("1.11.0");
        if (notes is null)
        {
            entry.Remove("notes");
        }
        else
        {
            entry["notes"] = notes;
        }

        var release = PluginReleases.FromChannel(ChannelJson(entry), UpdateChannel.Stable)!;

        release.PageUrl!.ToString().Should().Be("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/tag/trucksimulator-v1.11.0");
    }

    [Fact]
    public void FromChannel_AnotherProductsChannel_Throws()
    {
        var parse = () => PluginReleases.FromChannel(ChannelJson(Entry("1.11.0"), product: "navigationdash"), UpdateChannel.Stable);

        parse.Should().Throw<UpdateException>().WithMessage("the update channel is not trucksimulator's");
    }

    [Fact]
    public void FromChannel_NewerSchema_Throws()
    {
        var parse = () => PluginReleases.FromChannel(ChannelJson(Entry("1.11.0"), schema: 2), UpdateChannel.Stable);

        parse.Should().Throw<UpdateException>().WithMessage("the update channel uses a newer format than this version reads");
    }

    [Fact]
    public void FromChannel_NotJson_Throws()
    {
        var parse = () => PluginReleases.FromChannel("<html>rate limited</html>", UpdateChannel.Stable);

        parse.Should().Throw<UpdateException>().WithMessage("the update channel is damaged");
    }
}
