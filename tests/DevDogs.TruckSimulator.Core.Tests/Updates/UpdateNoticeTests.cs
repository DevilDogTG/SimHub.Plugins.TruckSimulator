using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class UpdateNoticeTests
{
    private static readonly ReleaseInfo Release160 = GitHubReleases.Parse(ReleaseJson("v1.6.0"))!;

    [Theory]
    [InlineData(UpdateStage.Idle)]
    [InlineData(UpdateStage.Checking)]
    [InlineData(UpdateStage.UpToDate)]
    [InlineData(UpdateStage.CheckFailed)]
    public void Text_AutomaticCheckWithoutNews_IsNothing(UpdateStage stage)
    {
        UpdateNotice.Text(Status(stage, manual: false, error: "offline")).Should().BeNull();
    }

    [Fact]
    public void Text_ManualCheckUpToDate_SaysSo()
    {
        UpdateNotice.Text(Status(UpdateStage.UpToDate, manual: true)).Should().Be("You have the latest version (1.5.0).");
    }

    [Fact]
    public void Text_ManualCheckFailed_GivesTheReason()
    {
        UpdateNotice.Text(Status(UpdateStage.CheckFailed, manual: true, error: "GitHub did not answer in time"))
            .Should().Be("Could not check for updates: GitHub did not answer in time.");
    }

    [Fact]
    public void Text_Available_NamesTheVersion()
    {
        UpdateNotice.Text(Status(UpdateStage.Available, release: Release160)).Should().Be("Version 1.6.0 is available.");
    }

    [Fact]
    public void Text_NewMajorVersion_WarnsAboutDashboards()
    {
        var release = GitHubReleases.Parse(ReleaseJson("v2.0.0"))!;

        UpdateNotice.Text(Status(UpdateStage.Available, release: release)).Should().Be(
            "Version 2.0.0 is available. It renames or removes properties, so dashboards made for this version may need changes.");
    }

    [Fact]
    public void Text_AvailableButNotInstallable_PointsToTheReleasePage()
    {
        var release = GitHubReleases.Parse(ReleaseJson("v1.6.0", digest: null))!;

        UpdateNotice.Text(Status(UpdateStage.Available, release: release)).Should().Be(
            "Version 1.6.0 is available. It cannot be installed from here (GitHub gave no checksum for the download): download it from the release page.");
    }

    [Fact]
    public void Text_Installed_AsksForARestart()
    {
        UpdateNotice.Text(Status(UpdateStage.Installed, release: Release160))
            .Should().Be("Version 1.6.0 is installed. Restart SimHub to start using it.");
    }

    [Fact]
    public void Text_InstallFailed_EndsWithOneFullStop()
    {
        UpdateNotice.Text(Status(UpdateStage.InstallFailed, release: Release160, error: "could not write. Install the release by hand."))
            .Should().Be("Could not install version 1.6.0: could not write. Install the release by hand.");
    }

    private static UpdateStatus Status(UpdateStage stage, bool manual = false, ReleaseInfo? release = null, string? error = null) =>
        new(stage, SemVer("1.5.0"), release, error, manual);
}
