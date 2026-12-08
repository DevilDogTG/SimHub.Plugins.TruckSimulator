using System.Net;
using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class UpdaterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string LatestUrl = "https://api.github.com/repos/DevilDogTG/SimHub.Plugins.TruckSimulator/releases/latest";

    [Fact]
    public async Task CheckAsync_NewerRelease_IsAvailable()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.5.0", _ => FakeHttp.Json(ReleaseJson("v1.6.0")));

        await updater.CheckAsync(manual: false, Ct);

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

        await updater.CheckAsync(manual: false, Ct);

        updater.Status.IsBreaking.Should().BeTrue();
    }

    [Theory]
    [InlineData("1.5.0", "v1.5.0")]
    [InlineData("1.6.0-dev.1", "v1.5.0")]
    public async Task CheckAsync_NothingNewer_IsUpToDate(string installed, string latest)
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, installed, _ => FakeHttp.Json(ReleaseJson(latest)));

        await updater.CheckAsync(manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        updater.Status.Release.Should().BeNull();
        updater.Status.Manual.Should().BeTrue();
    }

    [Fact]
    public async Task CheckAsync_DevBuildOfTheRelease_OffersTheRelease()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0-updatetest.1", _ => FakeHttp.Json(ReleaseJson("v1.5.0")));

        await updater.CheckAsync(manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
    }

    [Fact]
    public async Task CheckAsync_NoReleaseYet_IsUpToDate()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await updater.CheckAsync(manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
    }

    [Fact]
    public async Task CheckAsync_RateLimited_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        await updater.CheckAsync(manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().StartWith("GitHub refused the request");
    }

    [Fact]
    public async Task CheckAsync_NoNetwork_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => throw new HttpRequestException("No such host is known."));

        await updater.CheckAsync(manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("could not reach GitHub (No such host is known.)");
    }

    [Fact]
    public async Task CheckAsync_UnexpectedException_FailsInsteadOfStayingChecking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.5.0", _ => throw new InvalidOperationException("broken handler"));

        await updater.CheckAsync(manual: true, Ct);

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
        await updater.CheckAsync(manual: false, Ct);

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

        await updater.CheckAsync(manual: false, Ct);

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
        await updater.CheckAsync(manual: false, Ct);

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
        await updater.CheckAsync(manual: false, Ct);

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
        await updater.CheckAsync(manual: false, Ct);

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
        await updater.CheckAsync(manual: false, Ct);
        await updater.InstallAsync(Ct);

        await updater.CheckAsync(manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        http.Requests.Should().HaveCount(2);
    }

    private static (Updater Updater, FakeHttp Http) Create(TempFolder folder, string installed, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var http = new FakeHttp(answer);
        return (new Updater(new HttpClient(http), GitHubReleases.Repository, SemVer(installed), folder.Path, () => 638_000_000_000_000_000), http);
    }
}
