using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Tests.Updates;
using static DevDogs.TruckSimulator.Core.Tests.AddOns.DashboardTestData;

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
        static DashboardBackup Zip(long size) => new("x.zip", DateTime.MinValue, size);

        DashboardBackups.Summary([]).Should().Be("None");
        DashboardBackups.Summary([Zip(674_000)]).Should().Be("1 zip, 659 KB");
        DashboardBackups.Summary([.. Enumerable.Repeat(Zip(686_000), 7)]).Should().Be("7 zips, 4.6 MB");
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
        var gone = new DashboardBackup("a.zip", DateTime.MinValue, 1);
        var cancelled = new DashboardBackup("b.zip", DateTime.MinValue, 1);

        var result = DashboardBackups.Delete(
            [gone, cancelled],
            path => throw (path == "a.zip" ? new FileNotFoundException("gone") : (Exception)new OperationCanceledException("cancelled")));

        result.Should().Be(new DashboardBackupsDeleted(1, 1, "b.zip: cancelled"));
    }
}
