using System.Globalization;
using System.Text;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public sealed class DriveTripsTests : IDisposable
{
    private const string Header = "t,car,speed_kmh,x,y,z,truck_heading,later";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ddtruck-trips-" + Guid.NewGuid().ToString("N"));
    private readonly DriveTrips _trips = new();

    public DriveTripsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Find_RecordedDrive_IsFromItsFirstToItsLastPosition()
    {
        using var drive = new SimulatedDrive { Heading = 0.125 };
        var (startX, startY) = (drive.X, drive.Y);
        drive.Drive(100);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        var entry = new DriveStore(() => null, _ => { }, _ => { }).List(drive.Root).Single();

        var result = _trips.Find(entry);

        result.Problem.Should().BeNull();
        result.Trip!.StartX.Should().Be(startX); // not null: no problem
        result.Trip.StartY.Should().BeApproximately(startY - 1, 0.01); // the first row is one step on
        result.Trip.StartHeading.Should().Be(0.125);
        result.Trip.EndX.Should().Be(startX);
        result.Trip.EndY.Should().BeApproximately(startY - 2000, 0.01);
        result.Trip.Metres.Should().BeApproximately(2000, 5);
        result.Trip.IsPart.Should().BeFalse();
    }

    [Fact]
    public void Find_RecordedDriveWithAJump_IsItsLongestPart()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(70);
        drive.X += 5000;
        drive.Drive(100);
        drive.X += 5000;
        drive.Drive(60);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        var entry = new DriveStore(() => null, _ => { }, _ => { }).List(drive.Root).Single();

        var trip = _trips.Find(entry).Trip!; // not null: every part is over 1 km

        entry.Info.Jumps.Should().HaveCount(2);
        trip.IsPart.Should().BeTrue();
        trip.StartX.Should().Be(5500);
        trip.EndX.Should().Be(5500);
        trip.StartY.Should().BeApproximately(-2000 - 1401, 0.01);
        trip.EndY.Should().BeApproximately(-2000 - 3400, 0.01);
        trip.Metres.Should().BeApproximately(1999, 0.01);
    }

    [Fact]
    public void Find_JumpIntoTheLastAndLongestPart_IsThatPart()
    {
        var entry = Entry(
            km: 3.1,
            jumps: [2],
            Way(time: 0, seconds: 1, y: 0, heading: 0.25),
            Way(time: 2, seconds: 60, y: 90_000, heading: 0.5),
            Way(time: 63, seconds: 59, y: 91_525, heading: 0.75));

        var trip = _trips.Find(entry).Trip!; // not null: the last part is 3 km

        (trip.StartY, trip.StartHeading, trip.EndY, trip.Metres).Should().Be((90_000, 0.5, 93_000, 3000));
    }

    [Fact]
    public void Find_RowsLostWhileDriving_AreNotAJump()
    {
        var entry = Entry(
            km: 3.1,
            jumps: [2],
            Way(time: 0, seconds: 1, y: 0),
            Way(time: 2, seconds: 60, y: 90_000),
            Way(time: 65, seconds: 57, y: 91_575));

        var trip = _trips.Find(entry).Trip!; // not null: the last part is 3 km

        (trip.StartY, trip.EndY, trip.Metres, trip.IsPart).Should().Be((90_000, 93_000, 3000, true));
    }

    [Fact]
    public void Find_SaveLoadedOnTheSameSpot_IsTheWholeDrive()
    {
        var entry = Entry(km: 3, jumps: [40], Way(time: 0, seconds: 39, y: 0), Way(time: 40, seconds: 80, y: 980));

        var trip = _trips.Find(entry).Trip!; // not null: it is 3 km in one piece

        (trip.StartY, trip.EndY, trip.Metres, trip.IsPart).Should().Be((0, 2980, 2980, false));
    }

    [Fact]
    public void Find_JumpAtARowWithoutAPosition_SplitsAtTheNextOne()
    {
        var entry = Entry(
            km: 4,
            jumps: [61],
            Way(time: 0, seconds: 60, y: 0),
            "61,,0,0,0,0,0,\n",
            Way(time: 62, seconds: 100, y: 50_000));

        var trip = _trips.Find(entry).Trip!; // not null: the last part is 2.5 km

        (trip.StartY, trip.EndY, trip.Metres).Should().Be((50_000, 52_500, 2500));
    }

    [Fact]
    public void Find_LongestPartEndsWhereItStarted_IsTheLongestOneThatDoesNot()
    {
        var entry = Entry(
            km: 5.5,
            jumps: [130, 200],
            Loop(seconds: 120),
            Way(time: 130, seconds: 60, y: 50_000),
            Way(time: 200, seconds: 50, y: 90_000));

        var trip = _trips.Find(entry).Trip!; // not null: the second part is 1.5 km

        (trip.StartY, trip.EndY, trip.IsPart).Should().Be((50_000, 51_500, true));
    }

    [Fact]
    public void Find_EveryPartTooShortOrRound_SaysSo()
    {
        var entry = Entry(km: 3.5, jumps: [130], Loop(seconds: 120), Way(time: 130, seconds: 20, y: 50_000));

        _trips.Find(entry).Problem.Should().Match("*each part is under 1 km long or ended where it started*");
    }

    [Fact]
    public void Find_NoPositionAtTheEnds_TakesTheNearestRowWithOne()
    {
        var entry = Entry(
            km: 5,
            jumps: [],
            "0,\"a, b\",0,0,0,0,0,\n",
            "1,,0,,,,,\n2,,0,7,100,40,0.3,\n",
            "3,,60,7,3000,40,0.4,\n",
            "4,,60,7,5000,40,0.4,\n",
            "5,,0,0,0,0,0,\n",
            "6,,0,,,,,\n");

        var trip = _trips.Find(entry).Trip!; // not null: it has positions 5 km apart

        trip.Should().Be(new DriveTrip(7, 100, 0.3, 7, 5000, 5000, IsPart: false));
    }

    [Theory]
    [InlineData(0.9, 900, "*less than 1 km*")]
    [InlineData(5, 100, "*ended where it started*")]
    public void Find_NoWayToFind_SaysWhy(
        double km,
        double end,
        string problem)
    {
        var entry = Entry(km, jumps: [], Rows((0, 0, 0), (600, 0, end)));

        var result = _trips.Find(entry);

        result.Trip.Should().BeNull();
        result.Problem.Should().Match(problem);
    }

    [Fact]
    public void Find_NoLongPartBetweenJumps_SaysSo()
    {
        var entry = Entry(km: 1.95, jumps: [40], Way(time: 0, seconds: 39, y: 0), Way(time: 40, seconds: 39, y: 50_000));

        _trips.Find(entry).Problem.Should().Match("*no part of it is 1 km long without a jump*");
    }

    [Fact]
    public void Find_NoPositions_SaysSo()
    {
        var entry = Entry(km: 5, jumps: [], "0,,0,0,0,0,0,\n", "1,,0,,,,,\n");

        _trips.Find(entry).Problem.Should().Match("*no positions*");
    }

    [Fact]
    public void Find_NotFinished_SaysSo()
    {
        var entry = Entry(km: 5, jumps: [], Rows((0, 0, 0), (600, 0, 5000)));
        entry.Info.Complete = false;

        _trips.Find(entry).Problem.Should().Match("*not finished*");
    }

    [Fact]
    public void Find_NoDataFile_SaysSo()
    {
        var entry = Entry(km: 5, jumps: [], Rows((0, 0, 0), (600, 0, 5000)));
        File.Delete(DriveFolders.DataPath(entry.InfoPath));

        _trips.Find(entry).Problem.Should().Match("*missing*");
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void Find_DamagedBlock_SaysSoAndInventsNoEnd(
        bool jump,
        int block)
    {
        var entry = Entry(km: 5, jumps: jump ? [600] : [], Rows((0, 0, 0)), Rows((300, 0, 2500)), Rows((600, 0, 5000)));
        var path = DriveFolders.DataPath(entry.InfoPath);
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.AsSpan().IndexOf("\u001F"u8) + (block * NextBlock(bytes))] = 0;
        File.WriteAllBytes(path, bytes);

        _trips.Find(entry).Should().Be(new DriveTripResult(null, "Its data file is damaged."));
    }

    [Fact]
    public void Find_FileInUse_SaysWhyAndTriesAgainTheNextTime()
    {
        var entry = Entry(km: 5, jumps: [], Rows((0, 0, 0), (600, 0, 5000)));
        DriveTripResult inUse;
        using (new FileStream(DriveFolders.DataPath(entry.InfoPath), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            inUse = _trips.Find(entry);
        }

        inUse.Problem.Should().StartWith("Its data file cannot be read");
        _trips.Find(entry).Trip.Should().NotBeNull();
    }

    [Fact]
    public void Find_SameFileAgain_IsNotReadAgain()
    {
        var entry = Entry(km: 5, jumps: [], Rows((0, 0, 0), (600, 0, 5000)));
        var first = _trips.Find(entry);
        using var inUse = new FileStream(DriveFolders.DataPath(entry.InfoPath), FileMode.Open, FileAccess.Read, FileShare.None);

        var second = _trips.Find(entry);

        second.Should().BeSameAs(first);
    }

    [Fact]
    public void Find_FileChanged_IsReadAgain()
    {
        var entry = Entry(km: 5, jumps: [], Rows((0, 0, 0), (600, 0, 5000)));
        _trips.Find(entry);
        Entry(km: 5, jumps: [], Rows((0, 0, 0), (600, 0, 4000), (601, 0, 4001)));

        _trips.Find(entry).Trip!.EndY.Should().Be(4001); // not null: it has positions 4 km apart
    }

    [Fact]
    public void Rows_NoLineOfNames_AreTodaysColumns()
    {
        var cells = new string[DriveColumns.FirstCount];
        cells[DriveColumns.Time.Index] = "12.5";
        cells[DriveColumns.Car.Index] = "\"a, b\"";
        cells[DriveColumns.TruckHeading.Index] = "0.25";
        var numbers = new DriveNumbers(DriveColumns.TruckHeading, DriveColumns.Time, DriveColumns.X);

        var rows = numbers.Rows(Encoding.UTF8.GetBytes(string.Join(",", cells) + "\n")).Select(row => row.ToArray()).ToList();

        rows.Should().ContainSingle().Which.Should().Equal(0.25, 12.5, double.NaN);
    }

    private static int NextBlock(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        DriveBlocks.Skip(stream).Should().BeTrue();
        return (int)stream.Position;
    }

    private static string Rows(params (double Time, double Heading, double Y)[] rows) => string.Concat(rows.Select(row =>
        string.Format(CultureInfo.InvariantCulture, "{0},,90,7,{2},40,{1},\n", row.Time, row.Heading, row.Y)));

    // South at 90 km/h, a row a second.
    private static string Way(
        int time,
        int seconds,
        double y,
        double heading = 0) => Rows(Enumerable.Range(0, seconds + 1).Select(i => ((double)time + i, heading, y + (i * 25))).ToArray());

    // South for half the time and back to where it started, at 90 km/h.
    private static string Loop(int seconds) =>
        Rows(Enumerable.Range(0, seconds + 1).Select(i => ((double)i, 0.0, Math.Min(i, seconds - i) * 25.0)).ToArray());

    private DriveEntry Entry(
        double km,
        List<double> jumps,
        params string[] blocks)
    {
        var infoPath = Path.Combine(_folder, "20261224-183000Z.json");
        using var data = new FileStream(DriveFolders.DataPath(infoPath), FileMode.Create);
        foreach (var bytes in blocks.Select((block, i) => Encoding.UTF8.GetBytes(i == 0 ? Header + "\n" + block : block)))
        {
            DriveBlocks.Write(data, bytes, bytes.Length);
        }

        return new DriveEntry(infoPath, new DriveDetails { Complete = true, DistanceKm = km, Jumps = jumps }, 0);
    }
}
