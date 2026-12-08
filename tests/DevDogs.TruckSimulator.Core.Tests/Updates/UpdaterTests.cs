using System.Net;
using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class UpdaterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string ChannelUrl = "https://raw.githubusercontent.com/DevilDogTG/Packages.DevDogs.TruckSimulator/main/products/trucksimulator/channel.json";

    [Fact]
    public async Task CheckAsync_NewerRelease_IsAvailable()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.10.0", _ => FakeHttp.Json(StableChannel("1.11.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.11.0");
        updater.Status.IsBreaking.Should().BeFalse();
        updater.Status.CannotInstallReason.Should().BeNull();
        var request = http.Requests.Single();
        request.RequestUri!.ToString().Should().Be(ChannelUrl);
        request.Headers.UserAgent.ToString().Should().Be("DevDogs.TruckSimulator/1.10.0");
        request.Headers.Contains("X-GitHub-Api-Version").Should().BeFalse("the channel is a plain file, not the GitHub API");
    }

    [Fact]
    public async Task CheckAsync_NewMajorVersion_IsBreaking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => FakeHttp.Json(StableChannel("2.0.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.IsBreaking.Should().BeTrue();
    }

    [Theory]
    [InlineData("1.10.0", "1.10.0")]
    [InlineData("1.11.0-dev.1", "1.10.0")]
    [InlineData("1.11.0", "1.10.0")]
    public async Task CheckAsync_NothingNewer_IsUpToDate(string installed, string stable)
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, installed, _ => FakeHttp.Json(StableChannel(stable)));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        updater.Status.Release.Should().BeNull();
        updater.Status.Manual.Should().BeTrue();
    }

    [Fact]
    public async Task CheckAsync_DevBuildOfTheRelease_OffersTheRelease()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.11.0-dev.2", _ => FakeHttp.Json(StableChannel("1.11.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
    }

    [Fact]
    public async Task CheckAsync_ChannelWithoutEntries_IsUpToDate()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => FakeHttp.Json(ChannelJson(null)));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
    }

    [Fact]
    public async Task CheckAsync_ChannelFileMissing_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("the update channel was not found");
    }

    [Fact]
    public async Task CheckAsync_DamagedChannelFile_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => FakeHttp.Json("<html>not json</html>"));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("the update channel is damaged");
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData((HttpStatusCode)429)]
    public async Task CheckAsync_RateLimited_FailsWithAMessage(HttpStatusCode code)
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => new HttpResponseMessage(code));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().StartWith("GitHub refused the request");
    }

    [Fact]
    public async Task CheckAsync_NoNetwork_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => throw new HttpRequestException("No such host is known."));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("could not reach GitHub (No such host is known.)");
    }

    [Fact]
    public async Task CheckAsync_UnexpectedException_FailsInsteadOfStayingChecking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => throw new InvalidOperationException("broken handler"));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("InvalidOperationException: broken handler");
    }

    [Fact]
    public async Task CheckAsync_RaisesStatusChangedForCheckingAndResult()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => FakeHttp.Json(StableChannel("1.11.0")));
        var stages = new List<UpdateStage>();
        updater.StatusChanged += (_, _) => stages.Add(updater.Status.Stage);

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        stages.Should().Equal(UpdateStage.Checking, UpdateStage.Available);
    }

    [Fact]
    public async Task InstallAsync_AvailableRelease_ReplacesThePluginFiles()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var (updater, http) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(StableChannel("1.11.0", zip))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        folder.Read(UpdatePackage.PluginDll).Should().Be("new " + UpdatePackage.PluginDll);
        http.Requests.Last().RequestUri!.ToString().Should().Be(
            "https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip");
    }

    [Theory]
    [InlineData("https://GitHub.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip")]
    [InlineData("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/x/../trucksimulator-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip")]
    public async Task InstallAsync_ChannelSpellsTheAddressDifferently_DownloadsFromTheCanonicalAddress(string url)
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var (updater, http) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(ChannelJson(Entry("1.11.0", zip, url: url)))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        http.Requests.Last().RequestUri!.OriginalString.Should().Be(
            "https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip");
    }

    [Fact]
    public async Task CheckAsync_EntryWithoutAUsableVersion_FailsInsteadOfUpToDate()
    {
        using var folder = PluginFolder();
        var stable = Entry("1.11.0");
        stable["version"] = "1.11";
        var (updater, _) = Create(folder, "1.10.0", _ => FakeHttp.Json(ChannelJson(stable)));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("the update channel has an entry without a usable version");
    }

    [Fact]
    public async Task InstallAsync_UnexpectedException_FailsInsteadOfStayingInstalling()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(StableChannel("1.11.0"))
            : throw new InvalidOperationException("broken handler"));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task InstallAsync_DownloadNotMatchingTheChannel_FailsAndLeavesTheFiles()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var other = Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll);
        var (updater, _) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(StableChannel("1.11.0", zip))
            : FakeHttp.Bytes(other));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        updater.Status.Error.Should().StartWith("the download has");
        updater.Status.Release.Should().NotBeNull("the release stays offered for another try");
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task InstallAsync_SameSizeOtherContent_FailsTheChecksum()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var other = (byte[])zip.Clone();
        other[^1] ^= 0xFF;
        var (updater, _) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(StableChannel("1.11.0", zip))
            : FakeHttp.Bytes(other));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        updater.Status.Error.Should().Be("the download does not match the channel's checksum");
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task InstallAsync_ReleaseThatCannotBeInstalled_DoesNotDownload()
    {
        using var folder = PluginFolder();
        var url = "https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.11.0/Other.zip";
        var (updater, http) = Create(folder, "1.10.0", _ => FakeHttp.Json(ChannelJson(Entry("1.11.0", url: url))));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.CannotInstallReason.Should().Be("the channel points to a download that is not DevDogs.TruckSimulator-1.11.0.zip");
        http.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task InstallAsync_NothingAvailable_DoesNothing()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.10.0", _ => FakeHttp.Json(StableChannel("1.10.0")));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        http.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task CheckAsync_AfterInstall_DoesNothing()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var (updater, http) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(StableChannel("1.11.0", zip))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);
        await updater.InstallAsync(Ct);

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        http.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task CheckAsync_PreReleaseChannel_OffersTheBetaWhenItIsHigher()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.10.0", _ => FakeHttp.Json(ChannelJson(Entry("1.10.0"), Entry("1.11.0-dev.2"))));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.11.0-dev.2");
        updater.Status.Release.IsPreRelease.Should().BeTrue();
        updater.Status.Channel.Should().Be(UpdateChannel.PreRelease);
        http.Requests.Single().RequestUri!.ToString().Should().Be(ChannelUrl);
    }

    [Fact]
    public async Task CheckAsync_PreReleaseChannel_OffersTheReleaseThatFollowsThePreRelease()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.11.0-dev.2", _ => FakeHttp.Json(ChannelJson(Entry("1.11.0"), Entry("1.11.0-dev.2"))));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.11.0");
        updater.Status.Release.IsPreRelease.Should().BeFalse();
    }

    [Fact]
    public async Task CheckAsync_StableChannelOnAPreRelease_DoesNotGoBack()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.11.0-dev.2", _ => FakeHttp.Json(ChannelJson(Entry("1.10.0"), Entry("1.11.0-dev.2"))));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        updater.Status.Channel.Should().Be(UpdateChannel.Stable);
    }

    [Fact]
    public async Task CheckAsync_StableChannel_IgnoresAPreReleaseInTheStableEntry()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.10.0", _ => FakeHttp.Json(StableChannel("1.11.0-dev.1")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
    }

    [Fact]
    public async Task CheckAsync_ChannelChanged_NextCheckUsesTheNewChannel()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.10.0", _ => FakeHttp.Json(ChannelJson(Entry("1.10.0"), Entry("1.11.0-dev.1"))));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);
        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.11.0-dev.1");
        http.Requests.Select(r => r.RequestUri!.ToString()).Should().Equal(ChannelUrl, ChannelUrl);
    }

    [Fact]
    public async Task InstallAsync_PreRelease_InstallsItsZip()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var (updater, http) = Create(folder, "1.10.0", r => IsChannel(r)
            ? FakeHttp.Json(ChannelJson(Entry("1.10.0"), Entry("1.11.0-dev.1", zip)))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        folder.Read(UpdatePackage.PluginDll).Should().Be("new " + UpdatePackage.PluginDll);
        http.Requests.Last().RequestUri!.ToString().Should().EndWith(
            "/releases/download/trucksimulator-v1.11.0-dev.1/DevDogs.TruckSimulator-1.11.0-dev.1.zip");
    }

    private static bool IsChannel(HttpRequestMessage request) => request.RequestUri!.Host == "raw.githubusercontent.com";

    private static (Updater Updater, FakeHttp Http) Create(TempFolder folder, string installed, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var http = new FakeHttp(answer);
        return (new Updater(new HttpClient(http), PluginReleases.ChannelUrl, SemVer(installed), folder.Path, () => 638_000_000_000_000_000), http);
    }
}
