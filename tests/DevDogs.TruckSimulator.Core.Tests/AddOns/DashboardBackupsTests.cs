using System.Text;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Tests.Updates;
using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.AddOns.DashboardTestData;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.AddOns;

public class DashboardBackupsTests
{
    private static string Put(TempFolder simHub, string name, int size = 1000)
    {
        var path = Path.Combine(Templates(simHub), name);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    [Fact]
    public void Find_TakesOnlyTheDashboardsOwnCopies_NewestFirst()
    {
        using var simHub = SimHub();
        Put(simHub, "Trucker Information_20261217_213907.zip");
        Put(simHub, "Trucker Information_20261221_155102.zip");
        Put(simHub, "Trucker Information_20261221_155102_2.zip");
        Put(simHub, "trucker information_20261218_102628.ZIP");
        Put(simHub, "Truck Information Test_20260904_021151.zip");
        Put(simHub, "Ultimate ETS2 Dashboard_20260807_011700.zip");
        Put(simHub, "System Monitor_20261218_173330.zip");
        Put(simHub, "Trucker Information_20261221.zip");
        Put(simHub, "Trucker Information_20261321_155102.zip"); // no 13th month
        Put(simHub, "Trucker Information_20261221_155102.zipx");
        Put(simHub, "Trucker Information Old_20261221_155102.zip");
        Put(simHub, "Trucker Information.zip");
        Directory.CreateDirectory(Path.Combine(Templates(simHub), "Trucker Information_20261219_101626.zip"));
        Install(simHub, "2.6.1");

        var found = DashboardBackups.Find(Templates(simHub), Product);

        found.Select(backup => Path.GetFileName(backup.Path)).Should().Equal(
            "Trucker Information_20261221_155102_2.zip",
            "Trucker Information_20261221_155102.zip",
            "trucker information_20261218_102628.ZIP",
            "Trucker Information_20261217_213907.zip");
        found[1].Time.Should().Be(new DateTime(2026, 12, 21, 15, 51, 2));
        found[1].Size.Should().Be(1000);
    }

    [Fact]
    public void Find_NoFolder_FindsNothing()
    {
        using var simHub = SimHub();

        DashboardBackups.Find(Path.Combine(simHub.Path, "missing"), Product).Should().BeEmpty();
        DashboardBackups.Find(Templates(simHub), Product).Should().BeEmpty();
    }

    [Fact]
    public void Summary_CountsAndAddsTheSizes()
    {
        static DashboardBackup Backup(long size) => new("x.zip", DateTime.MinValue, size, null);

        DashboardBackups.Summary([]).Should().Be("None");
        DashboardBackups.Summary([Backup(674_000)]).Should().Be("1 backup, 659 KB");
        DashboardBackups.Summary([.. Enumerable.Repeat(Backup(686_000), 7)]).Should().Be("7 backups, 4.6 MB");
    }

    [Theory]
    [InlineData(0, "0 KB")]
    [InlineData(1, "1 KB")]
    [InlineData(1024, "1 KB")]
    [InlineData(1025, "2 KB")]
    [InlineData(1_342_177, "1.3 MB")]
    [InlineData(3_221_225_472, "3.0 GB")]
    public void Size_IsInExplorersUnits(
        long bytes,
        string text) =>
        DashboardBackups.Size(bytes).Should().Be(text);

    [Fact]
    public void Delete_DeletesEachCopy_TheInstalledDashboardStays()
    {
        using var simHub = SimHub();
        Install(simHub, "2.6.1");
        var older = Put(simHub, "Trucker Information_20261217_213907.zip");
        var newer = Put(simHub, "Trucker Information_20261221_155102.zip");
        var other = Put(simHub, "System Monitor_20261218_173330.zip");

        var result = DashboardBackups.Delete(DashboardBackups.Find(Templates(simHub), Product), File.Delete);

        result.Should().Be(new DashboardBackupsDeleted(2, 0, null));
        File.Exists(older).Should().BeFalse();
        File.Exists(newer).Should().BeFalse();
        File.Exists(other).Should().BeTrue();
        Directory.Exists(Installed(simHub)).Should().BeTrue();
        DashboardBackups.Find(Templates(simHub), Product).Should().BeEmpty();
    }

    [Fact]
    public void Delete_ACopyInUse_IsKept_TheOthersGo()
    {
        using var simHub = SimHub();
        var locked = Put(simHub, "Trucker Information_20261221_155102.zip");
        var free = Put(simHub, "Trucker Information_20261217_213907.zip");
        var deleted = new List<string>();

        var result = DashboardBackups.Delete(
            DashboardBackups.Find(Templates(simHub), Product),
            path =>
            {
                if (path == locked)
                {
                    throw new IOException("The file is in use.");
                }

                deleted.Add(path);
            });

        result.Deleted.Should().Be(1);
        result.Kept.Should().Be(1);
        result.Error.Should().Be("Trucker Information_20261221_155102.zip: The file is in use.");
        deleted.Should().Equal(free);
    }

    [Fact]
    public void Delete_GoneAlreadyOrCancelled()
    {
        var gone = new DashboardBackup("a.zip", DateTime.MinValue, 1, null);
        var cancelled = new DashboardBackup("b.zip", DateTime.MinValue, 1, null);

        var result = DashboardBackups.Delete(
            [gone, cancelled],
            path => throw (path == "a.zip" ? new FileNotFoundException("gone") : (Exception)new OperationCanceledException("cancelled")));

        result.Should().Be(new DashboardBackupsDeleted(1, 1, "b.zip: cancelled"));
    }

    private static readonly DateTime Now = new(2026, 12, 21, 16, 30, 0, DateTimeKind.Local);

    /// <summary>A backup as this plugin's and SimHub's own: the dashboard's files at the zip's root.</summary>
    private static byte[] BackupZip(string? version, params (string Name, byte[] Content)[] extra)
    {
        var entries = new List<(string Name, byte[] Content)> { ("Trucker Information.djson", Encoding.UTF8.GetBytes("djson " + version)) };
        if (version is not null)
        {
            entries.Add(("Trucker Information.djson.metadata", Metadata(version)));
        }

        entries.AddRange(extra);
        return Zip(entries.ToArray());
    }

    private static string PutBackup(TempFolder simHub, string name, byte[] zip)
    {
        var path = Path.Combine(Templates(simHub), name);
        File.WriteAllBytes(path, zip);
        return path;
    }

    private static DashboardUpdater Updater(TempFolder simHub) =>
        new(new HttpClient(new FakeHttp(_ => throw new InvalidOperationException("no network in a restore"))), Product, simHub.Path, SemVer("1.17.0"), () => 42, () => Now);

    [Fact]
    public void Find_ReadsTheVersionInEachBackup()
    {
        using var simHub = SimHub();
        PutBackup(simHub, "Trucker Information_20261221_155102.zip", BackupZip("2.6.1"));
        PutBackup(simHub, "Trucker Information_20261221_161242.zip", BackupZip("2.6.2-dev.1"));
        PutBackup(simHub, "Trucker Information_20261220_202322.zip", BackupZip(null));
        Put(simHub, "Trucker Information_20261217_213907.zip"); // not a zip

        var found = DashboardBackups.Find(Templates(simHub), Product);

        found.Select(backup => backup.Version?.ToString()).Should().Equal("2.6.2-dev.1", "2.6.1", null, null);
    }

    [Fact]
    public void When_IsTheSameInEveryLanguage() =>
        DashboardBackups.When(new DateTime(2026, 12, 21, 15, 51, 2)).Should().Be("21 Dec 2026 15:51");

    [Fact]
    public void ReadBackup_TakesTheFilesAtTheRoot()
    {
        var files = DashboardInstall.ReadBackup(
            BackupZip("2.6.1", ("_SHFonts/Font.ttf", [1, 2]), ("JavascriptExtensions/", [])),
            Product);

        files.Select(file => file.Name).Should().BeEquivalentTo(
            "Trucker Information.djson", "Trucker Information.djson.metadata", "_SHFonts/Font.ttf");
    }

    [Fact]
    public void ReadBackup_NoDashboardInIt_IsRefused()
    {
        var act = () => DashboardInstall.ReadBackup(Zip(("Trucker Information/Trucker Information.djson", [1])), Product);

        act.Should().Throw<UpdateException>().WithMessage("the backup has no Trucker Information.djson");
    }

    [Fact]
    public void ReadBackup_APathOutOfTheFolder_IsRefused()
    {
        var act = () => DashboardInstall.ReadBackup(BackupZip("2.6.1", ("../evil.txt", [1])), Product);

        act.Should().Throw<UpdateException>().WithMessage("*not a plain file name*");
    }

    [Fact]
    public void ReadBackup_Damaged_IsRefused()
    {
        var act = () => DashboardInstall.ReadBackup([1, 2, 3], Product);

        act.Should().Throw<UpdateException>().WithMessage("the backup is damaged");
    }

    [Fact]
    public void Restore_PutsTheBackupBack_TheInstalledOneIsKeptAsABackup()
    {
        using var simHub = SimHub();
        Install(simHub, "2.6.2");
        PutBackup(simHub, "Trucker Information_20261221_155102.zip", BackupZip("2.6.1", ("restored-only.txt", [7])));
        var updater = Updater(simHub);
        var backup = DashboardBackups.Find(Templates(simHub), Product).Single();

        updater.Restore(backup);

        updater.Status.Stage.Should().Be(UpdateStage.Installed);
        updater.Status.Restored.Should().Be(backup);
        updater.Presence().Version!.ToString().Should().Be("2.6.1");
        File.Exists(Path.Combine(Installed(simHub), "restored-only.txt")).Should().BeTrue();
        File.Exists(Path.Combine(Installed(simHub), "old-only.txt")).Should().BeFalse();
        File.Exists(backup.Path).Should().BeTrue(); // a restore keeps the backup it used

        var backups = DashboardBackups.Find(Templates(simHub), Product);
        backups.Select(b => b.Version?.ToString()).Should().Equal("2.6.2", "2.6.1");
        Path.GetFileName(updater.Status.Result!.Backup).Should().Be("Trucker Information_20261221_163000.zip");
        DashboardNotice.Text(updater.Status).Should().Be(
            "Version 2.6.1 is restored from the backup of 21 Dec 2026 15:51, and SimHub shows it already. The one you had is kept as a backup.");
        DashboardNotice.OnBar(updater.Status).Should().BeFalse();
    }

    [Fact]
    public void Restore_ADamagedBackup_LeavesTheDashboardAsItWas()
    {
        using var simHub = SimHub();
        Install(simHub, "2.6.2");
        PutBackup(simHub, "Trucker Information_20261221_155102.zip", [1, 2, 3]);
        var updater = Updater(simHub);

        updater.Restore(DashboardBackups.Find(Templates(simHub), Product).Single());

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        DashboardNotice.Text(updater.Status).Should().Be("Could not restore the backup of 21 Dec 2026 15:51: the backup is damaged.");
        updater.Presence().Version!.ToString().Should().Be("2.6.2");
        File.Exists(Path.Combine(Installed(simHub), "old-only.txt")).Should().BeTrue();
        DashboardBackups.Find(Templates(simHub), Product).Should().ContainSingle();
    }

    [Fact]
    public void Restore_ABackupNoLongerThere_Fails()
    {
        using var simHub = SimHub();
        Install(simHub, "2.6.2");
        var path = PutBackup(simHub, "Trucker Information_20261221_155102.zip", BackupZip("2.6.1"));
        var updater = Updater(simHub);
        var backup = DashboardBackups.Find(Templates(simHub), Product).Single();
        File.Delete(path);

        updater.Restore(backup);

        updater.Status.Stage.Should().Be(UpdateStage.InstallFailed);
        updater.Status.Error.Should().Be("Trucker Information_20261221_155102.zip is no longer in SimHub's DashTemplates folder");
    }

    [Fact]
    public void RestoreNotice_WhileRunning_AndForABackupWithoutAVersion()
    {
        var backup = new DashboardBackup("x.zip", new DateTime(2026, 12, 18, 10, 26, 28), 1, null);
        var status = new DashboardStatus(UpdateStage.Installing, DashboardPresence.Missing, null, null, true, UpdateChannel.Stable, null)
        {
            Restored = backup,
        };

        DashboardNotice.Text(status).Should().Be("Restoring the dashboard from the backup of 18 Dec 2026 10:26...");
        DashboardNotice.Text(status, "Trucker Information").Should().Be(
            "Restoring Trucker Information from the backup of 18 Dec 2026 10:26...");
        DashboardNotice.OnBar(status).Should().BeFalse();
    }
}
