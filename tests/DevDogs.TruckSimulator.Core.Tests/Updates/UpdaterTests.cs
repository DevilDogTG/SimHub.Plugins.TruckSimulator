using System.Net;
using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class UpdaterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string LatestUrl = "https://api.github.com/repos/DevilDogTG/SimHub.Plugins.TruckSimulator/releases/latest";

    private const string ReleasesUrl = "https://api.github.com/repos/DevilDogTG/SimHub.Plugins.TruckSimulator/releases?per_page=30";

    [Fact]
    public async Task CheckAsync_NewerRelease_IsAvailable()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.5.0", _ => FakeHttp.Json(ReleaseJson("v1.6.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.6.0");
        updater.Status.IsBreaking.Should().BeFalse();
        updater.Status.CannotInstallReason.Should().BeNull();
        var request = http.Requests.Single();
        request.RequestUri!.ToString().Should().Be(LatestUrl);
        request.Headers.UserAgent.ToString().Should().Be("DevDogs.TruckSimulator/1.5.0");
    }

    [Fact]
    public async Task CheckAsync_NewMajorVersion_IsBreaking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => FakeHttp.Json(ReleaseJson("v2.0.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.IsBreaking.Should().BeTrue();
    }

    [Theory]
    [InlineData("1.5.0", "v1.5.0")]
    [InlineData("1.6.0-dev.1", "v1.5.0")]
    public async Task CheckAsync_NothingNewer_IsUpToDate(string installed, string latest)
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, installed, _ => FakeHttp.Json(ReleaseJson(latest)));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        updater.Status.Release.Should().BeNull();
        updater.Status.Manual.Should().BeTrue();
    }

    [Fact]
    public async Task CheckAsync_DevBuildOfTheRelease_OffersTheRelease()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0-updatetest.1", _ => FakeHttp.Json(ReleaseJson("v1.5.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
    }

    [Fact]
    public async Task CheckAsync_NoReleaseYet_IsUpToDate()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
    }

    [Fact]
    public async Task CheckAsync_RateLimited_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().StartWith("GitHub refused the request");
    }

    [Fact]
    public async Task CheckAsync_NoNetwork_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => throw new HttpRequestException("No such host is known."));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("could not reach GitHub (No such host is known.)");
    }

    [Fact]
    public async Task CheckAsync_UnexpectedException_FailsInsteadOfStayingChecking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => throw new InvalidOperationException("broken handler"));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("InvalidOperationException: broken handler");
    }

    [Fact]
    public async Task InstallAsync_UnexpectedException_FailsInsteadOfStayingInstalling()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", r => r.RequestUri!.Host == "api.github.com"
            ? FakeHttp.Json(ReleaseJson("v1.6.0"))
            : throw new InvalidOperationException("broken handler"));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task CheckAsync_RaisesStatusChangedForCheckingAndResult()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => FakeHttp.Json(ReleaseJson("v1.6.0")));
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
        var (updater, http) = Create(folder, "1.5.0", r => r.RequestUri!.Host == "api.github.com"
            ? FakeHttp.Json(ReleaseJson("v1.6.0", zip))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        folder.Read(UpdatePackage.PluginDll).Should().Be("new " + UpdatePackage.PluginDll);
        http.Requests.Last().RequestUri!.ToString().Should().EndWith("/releases/download/v1.6.0/DevDogs.TruckSimulator-1.6.0.zip");
    }

    [Fact]
    public async Task InstallAsync_DownloadNotMatchingTheChecksum_FailsAndLeavesTheFiles()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var other = Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll);
        var (updater, _) = Create(folder, "1.5.0", r => r.RequestUri!.Host == "api.github.com"
            ? FakeHttp.Json(ReleaseJson("v1.6.0", zip))
            : FakeHttp.Bytes(other));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        updater.Status.Error.Should().StartWith("the download has");
        updater.Status.Release.Should().NotBeNull("the release stays offered for another try");
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task InstallAsync_NothingAvailable_DoesNothing()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.5.0", _ => FakeHttp.Json(ReleaseJson("v1.5.0")));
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
        var (updater, http) = Create(folder, "1.5.0", r => r.RequestUri!.Host == "api.github.com"
            ? FakeHttp.Json(ReleaseJson("v1.6.0", zip))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);
        await updater.InstallAsync(Ct);

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        http.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task CheckAsync_PreReleaseChannel_OffersTheHighestVersionNotTheNewest()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.6.1", _ => FakeHttp.Json(ReleasesJson(
            ReleaseJson("v1.6.2"),
            ReleaseJson("v1.7.0-dev.2", prerelease: true),
            ReleaseJson("v1.7.0-dev.1", prerelease: true),
            ReleaseJson("v1.6.1"))));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.7.0-dev.2");
        updater.Status.Release.IsPreRelease.Should().BeTrue();
        updater.Status.Channel.Should().Be(UpdateChannel.PreRelease);
        http.Requests.Single().RequestUri!.ToString().Should().Be(ReleasesUrl);
    }

    [Fact]
    public async Task CheckAsync_PreReleaseChannel_OffersTheReleaseThatFollowsThePreRelease()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.7.0-dev.2", _ => FakeHttp.Json(ReleasesJson(
            ReleaseJson("v1.7.0"),
            ReleaseJson("v1.7.0-dev.2", prerelease: true))));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.7.0");
        updater.Status.Release.IsPreRelease.Should().BeFalse();
    }

    [Fact]
    public async Task CheckAsync_PreReleaseChannel_SkipsDrafts()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.6.1", _ => FakeHttp.Json(ReleasesJson(
            ReleaseJson("v1.7.0-dev.3", prerelease: true, draft: true),
            ReleaseJson("v1.7.0-dev.2", prerelease: true))));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        updater.Status.Release!.Version.ToString().Should().Be("1.7.0-dev.2");
    }

    [Fact]
    public async Task CheckAsync_PreReleaseChannelWithoutReleases_IsUpToDate()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.6.1", _ => FakeHttp.Json("[]"));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
    }

    [Fact]
    public async Task CheckAsync_StableChannelOnAPreRelease_DoesNotGoBack()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.7.0-dev.2", _ => FakeHttp.Json(ReleaseJson("v1.6.1")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        updater.Status.Channel.Should().Be(UpdateChannel.Stable);
        http.Requests.Single().RequestUri!.ToString().Should().Be(LatestUrl);
    }

    [Fact]
    public async Task CheckAsync_StableChannel_IgnoresAPreReleaseTagGitHubDoesNotMark()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.6.1", _ => FakeHttp.Json(ReleaseJson("v1.7.0-dev.1")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
    }

    [Fact]
    public async Task CheckAsync_ChannelChanged_NextCheckUsesTheNewChannel()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.6.1", r => r.RequestUri!.AbsolutePath.EndsWith("/latest", StringComparison.Ordinal)
            ? FakeHttp.Json(ReleaseJson("v1.6.1"))
            : FakeHttp.Json(ReleasesJson(ReleaseJson("v1.7.0-dev.1", prerelease: true))));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.Release!.Version.ToString().Should().Be("1.7.0-dev.1");
        http.Requests.Select(r => r.RequestUri!.ToString()).Should().Equal(LatestUrl, ReleasesUrl);
    }

    [Fact]
    public async Task InstallAsync_PreRelease_InstallsItsZip()
    {
        using var folder = PluginFolder();
        var zip = ReleaseZip();
        var (updater, http) = Create(folder, "1.6.1", r => r.RequestUri!.Host == "api.github.com"
            ? FakeHttp.Json(ReleasesJson(ReleaseJson("v1.7.0-dev.1", zip, prerelease: true)))
            : FakeHttp.Bytes(zip));
        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        await updater.InstallAsync(Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        folder.Read(UpdatePackage.PluginDll).Should().Be("new " + UpdatePackage.PluginDll);
        http.Requests.Last().RequestUri!.ToString().Should().EndWith("/releases/download/v1.7.0-dev.1/DevDogs.TruckSimulator-1.7.0-dev.1.zip");
    }

    private static (Updater Updater, FakeHttp Http) Create(TempFolder folder, string installed, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var http = new FakeHttp(answer);
        return (new Updater(new HttpClient(http), GitHubReleases.Repository, SemVer(installed), folder.Path, () => 638_000_000_000_000_000), http);
    }
}
