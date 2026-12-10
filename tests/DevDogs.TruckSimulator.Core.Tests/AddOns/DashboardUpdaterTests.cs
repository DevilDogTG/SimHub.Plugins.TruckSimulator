using System.Net;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Tests.Updates;
using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.AddOns.DashboardTestData;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.AddOns;

public class DashboardUpdaterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTime Now = new(2026, 12, 10, 14, 5, 9, DateTimeKind.Local);

    /// <summary>Answers the channel with <paramref name="channel"/> and every package download from <paramref name="packages"/>.</summary>
    private static FakeHttp Http(string? channel, params (string Version, byte[] Package)[] packages) => new(request =>
    {
        if (request.RequestUri == ChannelUrl)
        {
            return channel is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : FakeHttp.Json(channel);
        }

        foreach (var (version, package) in packages)
        {
            if (request.RequestUri == new Uri(Url(version)))
            {
                return FakeHttp.Bytes(package);
            }
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    private static DashboardUpdater Updater(FakeHttp http, TempFolder simHub) =>
        new(new HttpClient(http), Product, simHub.Path, SemVer("1.14.0"), () => 42, () => Now);

    [Fact]
    public async Task Check_NotInstalled_OffersAFirstInstall()
    {
        using var simHub = SimHub();
        var updater = Updater(Http(Channel(DashEntry("2.4.0"))), simHub);

        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Available);
        updater.Status.IsFirstInstall.Should().BeTrue();
        updater.Status.Release!.Version.ToString().Should().Be("2.4.0");
    }

    [Theory]
    [InlineData("2.3.1", UpdateStage.Available)]
    [InlineData("2.4.0", UpdateStage.UpToDate)]
    [InlineData("2.5.0-dev.1", UpdateStage.UpToDate)]
    [InlineData(null, UpdateStage.Available)]
    public async Task Check_Installed_OffersOnlyANewerVersion(string? installed, UpdateStage expected)
    {
        using var simHub = SimHub();
        Install(simHub, installed);
        var updater = Updater(Http(Channel(DashEntry("2.4.0"))), simHub);

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(expected);
        updater.Status.IsFirstInstall.Should().BeFalse();
    }

    [Fact]
    public async Task Check_PreRelease_TakesTheBeta()
    {
        using var simHub = SimHub();
        Install(simHub, "2.4.0");
        var updater = Updater(Http(Channel(DashEntry("2.4.0"), DashEntry("2.5.0-dev.1"))), simHub);

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        updater.Status.Release!.Version.ToString().Should().Be("2.5.0-dev.1");
    }

    [Fact]
    public async Task Check_NoChannelYet_Fails()
    {
        using var simHub = SimHub();
        var updater = Updater(Http(null), simHub);

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.CheckFailed);
        updater.Status.Error.Should().Be("no release of Trucker Information is published yet");
    }

    [Fact]
    public async Task Check_Linked_ReadsNothing()
    {
        using var simHub = SimHub();
        using var source = new TempFolder();
        Junction(Installed(simHub), source.Path);
        var http = Http(Channel(DashEntry("2.4.0")));
        var updater = Updater(http, simHub);

        await updater.CheckAsync(UpdateChannel.Stable, manual: true, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.UpToDate);
        updater.Status.Presence.Kind.Should().Be(DashboardPresenceKind.Linked);
        http.Requests.Should().BeEmpty();
        Directory.Delete(Installed(simHub));
    }

    [Fact]
    public async Task Install_AfterACheck_InstallsTheOfferedRelease()
    {
        using var simHub = SimHub();
        Install(simHub, "2.3.0");
        var http = Http(Channel(DashEntry("2.4.0")), ("2.4.0", Package("2.4.0")));
        var updater = Updater(http, simHub);
        await updater.CheckAsync(UpdateChannel.Stable, manual: false, Ct);

        await updater.InstallAsync(UpdateChannel.Stable, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed, updater.Status.Error);
        updater.Status.Result!.Backup.Should().EndWith("Trucker Information_20261210_140509.zip");
        updater.Status.Result.FontsAdded.Should().HaveCount(2);
        updater.Presence().Version!.ToString().Should().Be("2.4.0");
        http.Requests.Select(r => r.RequestUri!.AbsoluteUri).Should().Equal(ChannelUrl.AbsoluteUri, Url("2.4.0"));
        http.Requests.Should().OnlyContain(r => r.Headers.UserAgent.ToString() == "DevDogs.TruckSimulator/1.14.0");
    }

    [Fact]
    public async Task Install_WithoutACheck_ReadsTheChannelFirst()
    {
        using var simHub = SimHub();
        var updater = Updater(Http(Channel(DashEntry("2.4.0")), ("2.4.0", Package("2.4.0"))), simHub);

        await updater.InstallAsync(UpdateChannel.Stable, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.Installed, updater.Status.Error);
        updater.Status.IsFirstInstall.Should().BeTrue();
        updater.Status.Result!.Backup.Should().BeNull();
        updater.Presence().Kind.Should().Be(DashboardPresenceKind.Installed);
    }

    [Fact]
    public async Task Install_DownloadNotMatchingTheChannel_FailsAndLeavesTheDashboard()
    {
        using var simHub = SimHub();
        Install(simHub, "2.3.0");
        var updater = Updater(Http(Channel(DashEntry("2.4.0")), ("2.4.0", Package("2.4.0", ("Trucker Information/x.js", [1])))), simHub);

        await updater.InstallAsync(UpdateChannel.Stable, Ct);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        updater.Status.Error.Should().Contain("bytes");
        updater.Presence().Version!.ToString().Should().Be("2.3.0");
    }

    [Fact]
    public async Task Install_ReleaseOfAnotherChannel_ReadsTheChannelAgain()
    {
        using var simHub = SimHub();
        Install(simHub, "2.4.0");
        var http = Http(Channel(DashEntry("2.4.0"), DashEntry("2.5.0-dev.1")), ("2.4.0", Package("2.4.0")), ("2.5.0-dev.1", Package("2.5.0-dev.1")));
        var updater = Updater(http, simHub);
        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false, Ct);

        await updater.InstallAsync(UpdateChannel.Stable, Ct);

        updater.Status.Release!.Version.ToString().Should().Be("2.4.0");
        http.Requests.Count(r => r.RequestUri == ChannelUrl).Should().Be(2);
    }

    [Fact]
    public void Notice_SaysWhatHappened()
    {
        var release = PackageChannel.Parse(Channel(DashEntry("2.5.0")), "truckerinformation").Stable;
        var installed = new DashboardPresence(DashboardPresenceKind.Installed, SemVer("2.4.0"));
        var status = new DashboardStatus(UpdateStage.Available, installed, release, null, false, UpdateChannel.Stable, null);

        DashboardNotice.Text(status).Should().Be("Version 2.5.0 is available.");
        DashboardNotice.Text(status, "Trucker Information").Should().Be("Trucker Information version 2.5.0 is available.");
        DashboardNotice.OnBar(status).Should().BeTrue();

        var first = status with { Presence = DashboardPresence.Missing };
        DashboardNotice.Text(first).Should().Be("Version 2.5.0 can be installed.");
        DashboardNotice.OnBar(first).Should().BeFalse();

        var done = status with
        {
            Stage = UpdateStage.Installed,
            Result = new DashboardInstallResult(@"C:\SimHub\DashTemplates\Trucker Information_20261210_140509.zip", ["DS-DIGI.TTF"], null),
        };
        DashboardNotice.Text(done).Should().Be(
            "Version 2.5.0 is installed, and SimHub shows it already. The copy you had is kept as Trucker Information_20261210_140509.zip "
            + "in SimHub's DashTemplates folder. Restart SimHub to load the fonts it added.");
        DashboardNotice.NeedsRestart(done).Should().BeTrue();

        var upToDate = status with { Stage = UpdateStage.UpToDate, Release = null };
        DashboardNotice.Text(upToDate).Should().BeNull();
        DashboardNotice.Text(upToDate with { Manual = true }).Should().Be("You have the latest version (2.4.0).");

        var failed = status with { Stage = UpdateStage.InstallFailed, Release = null, Error = "no release of Trucker Information is published yet" };
        DashboardNotice.Text(failed, "Trucker Information").Should().Be(
            "Could not install Trucker Information: no release of Trucker Information is published yet.");
    }

    [Fact]
    public void Notice_StaleResult_IsNotCurrent()
    {
        var release = PackageChannel.Parse(Channel(DashEntry("2.5.0")), "truckerinformation").Stable;
        var v24 = new DashboardPresence(DashboardPresenceKind.Installed, SemVer("2.4.0"));
        var v25 = new DashboardPresence(DashboardPresenceKind.Installed, SemVer("2.5.0"));
        var update = new DashboardStatus(UpdateStage.Available, v24, release, null, false, UpdateChannel.Stable, null);
        var first = update with { Presence = DashboardPresence.Missing };
        var upToDate = update with { Stage = UpdateStage.UpToDate, Release = null, Manual = true };

        DashboardNotice.IsCurrent(update, v24).Should().BeTrue();
        DashboardNotice.IsCurrent(update, v25).Should().BeFalse("the newer version is there now");
        DashboardNotice.IsCurrent(update, DashboardPresence.Missing).Should().BeFalse("the dashboard was removed");
        DashboardNotice.IsCurrent(first, DashboardPresence.Missing).Should().BeTrue();
        DashboardNotice.IsCurrent(first, v24).Should().BeFalse("it was installed by hand meanwhile");
        DashboardNotice.IsCurrent(upToDate, v24).Should().BeTrue();
        DashboardNotice.IsCurrent(upToDate, v25).Should().BeFalse();
    }
}
