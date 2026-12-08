using System.Net;
using System.Text;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Tests.Updates;
using DevDogs.TruckSimulator.Core.Updates;
using Newtonsoft.Json.Linq;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.AddOns;

public class NavigationDashInstallTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Uri ChannelUrl =
        new("https://raw.githubusercontent.com/DevilDogTG/Packages.DevDogs.TruckSimulator/main/products/navigationdash/channel.json");

    private static byte[] NavZip() => Zip(NavigationDashInstall.AllowedFiles.ToArray());

    private static string Url(string version) =>
        $"https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/navigationdash-v{version}/DevDogs.TruckSimulator.NavigationDash-{version}.zip";

    private static JObject Entry(string version, byte[]? zip = null, string? url = null)
    {
        zip ??= NavZip();
        return new JObject
        {
            ["version"] = version,
            ["tag"] = "navigationdash-v" + version,
            ["url"] = url ?? Url(version),
            ["sha256"] = Sha256(zip),
            ["size"] = zip.Length,
            ["notes"] = $"https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/tag/navigationdash-v{version}",
        };
    }

    private static string Channel(JObject? stable, JObject? beta = null, string product = "navigationdash", int schema = 1) =>
        new JObject
        {
            ["schema"] = schema,
            ["product"] = product,
            ["stable"] = stable ?? (JToken)JValue.CreateNull(),
            ["beta"] = beta ?? (JToken)JValue.CreateNull(),
        }.ToString();

    /// <summary>A SimHub folder with this plugin's DLL only.</summary>
    private static TempFolder SimHubFolder()
    {
        var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, UpdatePackage.PluginDll), "base");
        return folder;
    }

    private static AddOn Registered(string id) => new(id, "Navigation Dash", "1.19.0", (Func<object>)(() => new object()), new object());

    [Fact]
    public void Presence_RegisteredAddOn_IsRunning()
    {
        using var folder = SimHubFolder();

        NavigationDashInstall.Presence([Registered("navigationdash")], folder.Path).Should().Be(NavigationDashPresence.Running);
        NavigationDashInstall.Presence([Registered("navigationdash.reports")], folder.Path).Should().Be(NavigationDashPresence.Running);
    }

    [Fact]
    public void Presence_DllWithoutEntry_IsDisabled()
    {
        using var folder = SimHubFolder();
        File.WriteAllText(Path.Combine(folder.Path, NavigationDashInstall.PluginDll), "nav");

        NavigationDashInstall.Presence([Registered("other")], folder.Path).Should().Be(NavigationDashPresence.Disabled);
    }

    [Fact]
    public void Presence_NoDll_IsMissing()
    {
        using var folder = SimHubFolder();

        NavigationDashInstall.Presence([Registered("navigationdashx")], folder.Path).Should().Be(NavigationDashPresence.Missing);
    }

    [Theory]
    [InlineData(UpdateChannel.Stable, "1.19.0")]
    [InlineData(UpdateChannel.PreRelease, "1.20.0-dev.1")]
    public void Channel_ChoosesByTheChannel(UpdateChannel channel, string expected)
    {
        var releases = PackageChannel.Parse(Channel(Entry("1.19.0"), Entry("1.20.0-dev.1")), "navigationdash");

        PackageChannel.Choose(releases, channel)!.Version.ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData("https://example.com/x.zip")]
    [InlineData("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/trucksimulator-v1.19.0/x.zip")]
    [InlineData("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/navigationdash-v1.19.0/%2e%2e/%2e%2e/x.zip")]
    [InlineData("https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/navigationdash-v1.19.0/sub/x.zip")]
    public void Channel_DownloadElsewhere_CannotBeInstalled(string url)
    {
        var release = PackageChannel.Parse(Channel(Entry("1.19.0", url: url)), "navigationdash").Stable!;

        release.DownloadUrl.Should().BeNull();
        release.CannotInstallReason.Should().Contain("outside");
    }

    [Fact]
    public void Channel_OtherProductOrNewerSchema_IsRefused()
    {
        FluentActions.Invoking(() => PackageChannel.Parse(Channel(Entry("1.19.0"), product: "trucksimulator"), "navigationdash"))
            .Should().Throw<UpdateException>();
        FluentActions.Invoking(() => PackageChannel.Parse(Channel(Entry("1.19.0"), schema: 2), "navigationdash"))
            .Should().Throw<UpdateException>().WithMessage("*newer format*");
    }

    [Fact]
    public void Read_ReleaseZip_ReturnsTheSixFiles()
    {
        NavigationDashInstall.Read(NavZip()).Select(f => f.Name).Should().Equal(NavigationDashInstall.AllowedFiles);
    }

    [Theory]
    [InlineData("DevDogs.TruckSimulator.dll")]
    [InlineData("sub/DevDogs.TruckSimulator.NavigationDash.dll")]
    public void Read_OtherEntry_IsRefused(string extra)
    {
        var zip = Zip([.. NavigationDashInstall.AllowedFiles, extra]);

        FluentActions.Invoking(() => NavigationDashInstall.Read(zip)).Should().Throw<UpdateException>().WithMessage("*does not install*");
    }

    [Fact]
    public void Read_WithoutTheBuilder_IsRefused()
    {
        var zip = Zip(NavigationDashInstall.AllowedFiles.Where(f => !f.EndsWith(".exe", StringComparison.Ordinal)).ToArray());

        FluentActions.Invoking(() => NavigationDashInstall.Read(zip)).Should().Throw<UpdateException>().WithMessage("*PackBuilder*");
    }

    [Fact]
    public void InstallFresh_WritesEveryFile()
    {
        using var folder = SimHubFolder();

        NavigationDashInstall.InstallFresh(folder.Path, NavigationDashInstall.Read(NavZip()), 42);

        folder.Names().Should().BeEquivalentTo([UpdatePackage.PluginDll, .. NavigationDashInstall.AllowedFiles]);
        folder.Read(NavigationDashInstall.PluginDll).Should().Be("new " + NavigationDashInstall.PluginDll);
    }

    [Fact]
    public void InstallFresh_AnyFileThere_IsRefused()
    {
        using var folder = SimHubFolder();
        File.WriteAllText(Path.Combine(folder.Path, "DevDogs.TruckSimulator.NavigationDash.LICENSE.txt"), "old");

        FluentActions.Invoking(() => NavigationDashInstall.InstallFresh(folder.Path, NavigationDashInstall.Read(NavZip()), 42))
            .Should().Throw<UpdateException>().WithMessage("*already in the SimHub folder*");
        folder.Names().Should().HaveCount(2);
    }

    [Fact]
    public void InstallFresh_NotThisPluginsFolder_IsRefused()
    {
        using var folder = new TempFolder();

        FluentActions.Invoking(() => NavigationDashInstall.InstallFresh(folder.Path, NavigationDashInstall.Read(NavZip()), 42))
            .Should().Throw<UpdateException>();
        folder.Names().Should().BeEmpty();
    }

    [Fact]
    public void InstallFresh_FailureHalfway_RemovesWhatItWrote()
    {
        using var folder = SimHubFolder();
        var blocked = Path.Combine(folder.Path, "DevDogs.TruckSimulator.NavigationDash.GameFiles.dll.42.update-new");
        Directory.CreateDirectory(blocked); // a folder under the temporary name: writing that file fails

        FluentActions.Invoking(() => NavigationDashInstall.InstallFresh(folder.Path, NavigationDashInstall.Read(NavZip()), 42))
            .Should().Throw<UpdateException>();
        Directory.Delete(blocked);
        folder.Names().Should().Equal(UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task Installer_InstallsTheChannelsRelease()
    {
        using var folder = SimHubFolder();
        var zip = NavZip();
        var http = new FakeHttp(r => r.RequestUri == ChannelUrl ? FakeHttp.Json(Channel(Entry("1.19.0", zip))) : FakeHttp.Bytes(zip));
        var installer = new NavigationDashInstaller(new HttpClient(http), folder.Path, SemVer("1.10.0"), () => 42);

        await installer.InstallAsync(UpdateChannel.Stable, Ct);

        installer.Status.Stage.Should().Be(AddOnInstallStage.Installed);
        installer.Status.Release!.Version.ToString().Should().Be("1.19.0");
        folder.Names().Should().Contain(NavigationDashInstall.PluginDll);
        http.Requests.Select(r => r.RequestUri!.ToString()).Should().Equal(ChannelUrl.ToString(), Url("1.19.0"));
        http.Requests[0].Headers.UserAgent.ToString().Should().Be("DevDogs.TruckSimulator/1.10.0");
    }

    [Fact]
    public async Task Installer_DownloadNotMatchingTheChannel_Fails()
    {
        using var folder = SimHubFolder();
        var http = new FakeHttp(r => r.RequestUri == ChannelUrl ? FakeHttp.Json(Channel(Entry("1.19.0"))) : FakeHttp.Bytes(Encoding.UTF8.GetBytes("other")));
        var installer = new NavigationDashInstaller(new HttpClient(http), folder.Path, SemVer("1.10.0"), () => 42);

        await installer.InstallAsync(UpdateChannel.Stable, Ct);

        installer.Status.Stage.Should().Be(AddOnInstallStage.Failed);
        folder.Names().Should().Equal(UpdatePackage.PluginDll);
    }

    [Fact]
    public async Task Installer_NothingPublished_Fails()
    {
        using var folder = SimHubFolder();
        var http = new FakeHttp(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var installer = new NavigationDashInstaller(new HttpClient(http), folder.Path, SemVer("1.10.0"), () => 42);

        await installer.InstallAsync(UpdateChannel.Stable, Ct);

        installer.Status.Stage.Should().Be(AddOnInstallStage.Failed);
        installer.Status.Error.Should().Contain("no release");
    }

    [Fact]
    public async Task Installer_OnceInstalled_DoesNothingMore()
    {
        using var folder = SimHubFolder();
        var zip = NavZip();
        var http = new FakeHttp(r => r.RequestUri == ChannelUrl ? FakeHttp.Json(Channel(Entry("1.19.0", zip))) : FakeHttp.Bytes(zip));
        var installer = new NavigationDashInstaller(new HttpClient(http), folder.Path, SemVer("1.10.0"), () => 42);
        await installer.InstallAsync(UpdateChannel.Stable, Ct);

        await installer.InstallAsync(UpdateChannel.Stable, Ct);

        http.Requests.Should().HaveCount(2);
        installer.Status.Stage.Should().Be(AddOnInstallStage.Installed);
    }
}
