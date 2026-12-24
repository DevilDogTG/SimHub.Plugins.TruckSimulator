using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveTextTests
{
    [Theory]
    [InlineData("Example", "Longhaul", "vehicle.x", "Example Longhaul")]
    [InlineData("Example", "Example Longhaul", "vehicle.x", "Example Longhaul")]
    [InlineData("", "Longhaul", "vehicle.x", "Longhaul")]
    [InlineData("Example", "", "vehicle.x", "vehicle.x")]
    [InlineData(null, null, null, "Unknown truck")]
    public void Truck_WhatIsKnown_NamesIt(
        string? brand,
        string? name,
        string? id,
        string expected)
    {
        DriveText.Truck(brand, name, id).Should().Be(expected);
    }

    [Theory]
    [InlineData(59, "0 min", "0:59")]
    [InlineData(725, "12 min", "12:05")]
    [InlineData(3909, "1 h 05 min", "1:05:09")]
    [InlineData(90000, "25 h 00 min", "25:00:00")]
    public void Length_Seconds_ReadsAsATime(
        double seconds,
        string length,
        string clock)
    {
        DriveText.Length(seconds).Should().Be(length);
        DriveText.Clock(seconds).Should().Be(clock);
    }

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(2048, "2 KB")]
    [InlineData(15_000_000, "14.3 MB")]
    [InlineData(3_221_225_472, "3.00 GB")]
    public void Size_Bytes_ReadsInTheFittingUnit(
        long bytes,
        string expected)
    {
        DriveText.Size(bytes).Should().Be(expected);
    }

    [Fact]
    public void Status_EachStage_SaysWhatHappens()
    {
        var drive = new DriveStatus(DriveStage.Recording)
        {
            Game = "ETS2",
            Profile = "Test Driver",
            Truck = "Example Longhaul",
            DrivingSeconds = 725,
            Metres = 14_260,
            Rows = 14500,
            Dropped = 2,
        };

        DriveText.Status(new DriveStatus(DriveStage.Off)).Should().Be("Off. No drive is recorded.");
        DriveText.Status(new DriveStatus(DriveStage.Waiting)).Should().StartWith("On. Waiting");
        DriveText.Status(new DriveStatus(DriveStage.Failed) { Error = "disk full" }).Should().EndWith("disk full");
        DriveText.Status(drive).Should().Be("Recording ETS2, Test Driver, Example Longhaul: 12:05, 14.3 km, 14500 rows, 2 dropped.");
        DriveText.Status(drive with { Paused = true }).Should().StartWith("Paused ETS2");
        DriveText.Status(drive with { Stage = DriveStage.Starting, Profile = null }).Should().StartWith("Started ETS2, unknown profile");
    }

    [Theory]
    [InlineData(null, "Not closed")]
    [InlineData(DriveEnds.GameClosed, "Game closed")]
    [InlineData(DriveEnds.Interrupted, "Cut off by a crash")]
    [InlineData(DriveEnds.OptionsChanged, "Game options changed")]
    [InlineData(DriveEnds.ModsChanged, "Mods changed")]
    [InlineData("something-new", "something-new")]
    public void End_Reason_IsReadable(
        string? reason,
        string expected)
    {
        DriveText.End(reason).Should().Be(expected);
    }
}
