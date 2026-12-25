using System.Diagnostics;
using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.Sections;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveRecorderTests
{
    [Fact]
    public void Rent_SwitchedOff_GivesNoRow()
    {
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add);

        recorder.Rent(1).Should().BeNull();
        recorder.IsRecording.Should().BeFalse();
        recorder.Status.Stage.Should().Be(DriveStage.Off);
    }

    [Theory]
    [InlineData(60, 20)]
    [InlineData(50, 20)]
    [InlineData(100, 20)]
    [InlineData(20, 20)]
    [InlineData(10, 10)]
    public void Rent_AnyUpdateRate_GivesAtMostTwentyRowsASecond(
        int updatesPerSecond,
        int expected)
    {
        var clock = 100.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, clock: () => clock) { Enabled = true };

        var rows = Enumerable.Range(1, updatesPerSecond * 30).Count(update =>
        {
            clock = 100 + (update / (double)updatesPerSecond);
            return Give(recorder, recorder.Rent((ulong)update));
        });

        rows.Should().BeInRange((expected * 30) - 5, (expected * 30) + 1);
    }

    [Fact]
    public void Rent_GameClockStandsStill_GivesNoRow()
    {
        var clock = 100.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, clock: () => clock) { Enabled = true };
        Give(recorder, recorder.Rent(7)).Should().BeTrue();

        clock = 101;

        recorder.Rent(7).Should().BeNull();
        Give(recorder, recorder.Rent(8)).Should().BeTrue();
    }

    [Fact]
    public void Rent_DiskStands_DropsAndCountsInsteadOfWaiting()
    {
        var clock = 100.0;
        using var disk = new ManualResetEventSlim();
        using var drive = new SimulatedDrive(options => options with { Root = () => Blocked(disk) });
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 10, clock: () => clock) { Enabled = true };
        Func<int, bool> update = i =>
        {
            clock = 100 + (i * 0.05);
            return Give(recorder, recorder.Rent((ulong)i));
        };

        var watch = Stopwatch.StartNew();
        var given = Enumerable.Range(1, 60).Count(update);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
        given.Should().Be(10);

        disk.Set();
        Wait(() => recorder.Status.Rows == 10);
        update(61).Should().BeTrue();
        Wait(() => recorder.Status.Rows == 11);
        recorder.Status.Dropped.Should().Be(50);
    }

    [Fact]
    public void Dispose_DriveRunning_WritesWhatWaitsAndCloses()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };

        Send(recorder, drive, 1300, value => clock = value);
        recorder.Dispose();

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.Rows.Should().Be(1300);
        details.EndReason.Should().Be("simhub-closed");
        details.Complete.Should().BeTrue();
        recorder.Rent(ulong.MaxValue).Should().BeNull();
    }

    [Fact]
    public void Enabled_SwitchedOffInADrive_EndsIt()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };
        Send(recorder, drive, 1300, value => clock = value);

        recorder.Enabled = false;

        // Not by reading the file again and again: that would be in the way of writing it.
        Wait(() => recorder.Status.Stage == DriveStage.Off && !drive.Session.HasWork);
        drive.Infos().Single().EndReason.Should().Be("switched-off");
    }

    [Fact]
    public void Enabled_SwitchedOffWhileTheInformationFileIsInUse_IsFinishedLater()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive(options => options with { InUseSeconds = 0 });
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };
        Send(recorder, drive, 1300, value => clock = value);
        Wait(() => drive.InfoFiles().Length == 1);
        using (new FileStream(drive.InfoFiles()[0], FileMode.Open, FileAccess.Read, FileShare.None))
        {
            recorder.Enabled = false;
            Wait(() => recorder.Status.Stage == DriveStage.Off && drive.Session.HasWork && !drive.Session.HasDrive);
        }

        Wait(() => !drive.Session.HasWork);

        drive.Infos().Single().EndReason.Should().Be("switched-off");
    }

    [Fact]
    public void Dispose_AnEndedDriveStillWaitsForItsFile_IsFinishedAtOnce()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive(options => options with { InUseSeconds = 1000 });
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };
        Send(recorder, drive, 1300, value => clock = value);
        Wait(() => drive.InfoFiles().Length == 1);
        using (new FileStream(drive.InfoFiles()[0], FileMode.Open, FileAccess.Read, FileShare.None))
        {
            recorder.Enabled = false;
            Wait(() => drive.Session.HasWork && !drive.Session.HasDrive);
        }

        recorder.Dispose();

        drive.Infos().Single().EndReason.Should().Be("switched-off");
    }

    [Fact]
    public void StartNewDrive_InADrive_EndsItAtTheNextRow()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };
        Send(recorder, drive, 1300, value => clock = value);

        recorder.StartNewDrive();
        Send(recorder, drive, 1300, value => clock = value);
        recorder.Dispose();

        drive.Infos().Select(details => (details.EndReason, details.Rows)).Should().Equal(("new-drive", 1300), ("simhub-closed", 1300));
    }

    [Fact]
    public void MarkMoment_BetweenRows_BelongsToTheDriveOfItsTime()
    {
        var clock = 1000.0;
        var root = Directory.CreateTempSubdirectory("ddtruck-marks-").FullName;
        using var disk = new ManualResetEventSlim();
        using var drive = new SimulatedDrive(options => options with { Root = () => Blocked(disk) is null ? "" : root });
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };

        // The recorder's thread stands: every row and mark waits and must be put in order.
        Send(recorder, drive, 1300, value => clock = value);
        recorder.MarkMoment();
        recorder.StartNewDrive();
        Send(recorder, drive, 700, value => clock = value);
        recorder.MarkMoment();
        Send(recorder, drive, 600, value => clock = value);
        disk.Set();
        Wait(() => recorder.Status.Rows == 1300);
        recorder.Dispose();

        var drives = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Order().Select(path => DriveInfoFile.Read(path)!).ToList(); // ours
        Directory.Delete(root, recursive: true);
        drives.Select(details => details.Marks.Count).Should().Equal(1, 1);
        drives[0].Marks[0].Should().BeApproximately(1299 * 0.05, 0.1);
        drives[1].Marks[0].Should().BeApproximately(699 * 0.05, 0.1);
    }

    [Fact]
    public void MarkMoment_InAPause_IsWrittenWithoutARow()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock) { Enabled = true };
        Send(recorder, drive, 1300, value => clock = value);
        Wait(() => drive.InfoFiles().Length == 1);

        clock += 20;
        recorder.MarkMoment();

        Wait(() => recorder.Status.Marks == 1);
        drive.Infos().Single().Marks.Should().ContainSingle().Which.Should().BeApproximately((1299 * 0.05) + 20, 0.1);
    }

    [Fact]
    public void MarkMoment_SwitchedOff_IsForgotten()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, capacity: 5000, clock: () => clock);

        recorder.MarkMoment();
        recorder.Enabled = true;
        Send(recorder, drive, 1300, value => clock = value);
        recorder.Dispose();

        drive.Infos().Single().Marks.Should().BeEmpty();
        drive.Log.Should().NotContain(line => line.Contains("mark"), "it never came to the session");
    }

    [Fact]
    public void Submit_AfterAPause_MarksTheNextRowOnly()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, clock: () => clock) { Enabled = true };
        Give(recorder, recorder.Rent(1));

        recorder.Contact(running: true, paused: true);
        recorder.Contact(running: true, paused: false);
        clock += 5;
        var after = recorder.Rent(2)!; // due: five seconds later
        recorder.Submit(after);
        var marked = after.AfterPause;

        marked.Should().BeTrue();
    }

    [Fact]
    public void Rent_DrivingAlong_MakesNoGarbageOnSimHubsThread()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive(options => options with { ShortestDrive = double.MaxValue });
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, clock: () => clock) { Enabled = true };
        Send(recorder, drive, 700, value => clock = value, wait: true);

        // As many rows as the updates below could need at once: how fast the other thread gives them back does not matter then.
        var made = Enumerable.Range(1, 300).Select(i =>
        {
            clock += 0.05;
            return recorder.Rent((ulong)(500_000 + i))!; // one step of the rows' rate has passed
        }).ToList();
        made.ForEach(recorder.Return);
        var truck = SimulatedDrive.Longhaul;
        float[] suspension = [0.01f, 0.02f, 0.03f, 0.04f, 0.05f, 0.06f];

        var before = GC.GetAllocatedBytesForCurrentThread();
        Updates(recorder, 200, i => clock = 2000 + (i * 0.05), truck, suspension);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // A row made for each update would be 4 KB.
        (allocated / 200).Should().BeLessThan(500);
    }

    [Fact]
    public void Refresh_DriveStartsAndEnds_SetsThePropertyOnce()
    {
        var clock = 1000.0;
        using var drive = new SimulatedDrive();
        using var recorder = new DriveRecorder(drive.Session, drive.Log.Add, clock: () => clock) { Enabled = true };
        var section = new DriveHistorySection(recorder);
        var host = new Host();
        section.Register(host);
        section.Refresh(host);
        Send(recorder, drive, 40, value => clock = value);
        Wait(() => recorder.IsRecording);

        section.Refresh(host);
        section.Refresh(host);
        recorder.Enabled = false;
        Wait(() => !recorder.IsRecording);
        section.Refresh(host);

        host.Properties.Should().Equal("DriveHistory.Recording");
        host.Values.Should().Equal(true, false);
        host.Actions.Should().Equal("StartNewDrive", "MarkMoment");
    }

    private static void Updates(
        DriveRecorder recorder,
        int count,
        Action<int> step,
        DriveTruck truck,
        float[] suspension)
    {
        for (var i = 1; i <= count; i++)
        {
            step(i);
            recorder.Contact(running: true, paused: false);
            if (recorder.Rent((ulong)(1_000_000 + i)) is { } row)
            {
                row.Truck = truck;
                row.Set(DriveColumns.SpeedKmh, 72);
                row.Set(DriveColumns.MotorBrake, true);
                row.SetWheels(DriveColumns.TruckSuspension, suspension, 6);
                recorder.Submit(row);
            }

            Thread.Sleep(1);
        }
    }

    private static void Send(
        DriveRecorder recorder,
        SimulatedDrive drive,
        int rows,
        Action<double> setClock,
        bool wait = false)
    {
        for (var i = 0; i < rows; i++)
        {
            var from = drive.NextRow();
            setClock(drive.Clock);
            recorder.Contact(running: true, paused: false);
            var row = recorder.Rent(drive.GameTimestamp)!; // one step of the rows' rate has passed
            (row.Utc, row.Game, row.Profile, row.Truck) = (from.Utc, from.Game, from.Profile, from.Truck);
            row.Set(DriveColumns.SpeedKmh, from.Number(DriveColumns.SpeedKmh));
            row.Set(DriveColumns.X, from.Number(DriveColumns.X));
            row.Set(DriveColumns.Y, from.Number(DriveColumns.Y));
            row.Set(DriveColumns.Z, from.Number(DriveColumns.Z));
            recorder.Submit(row);
            if (wait && i % 100 == 99)
            {
                Thread.Sleep(20);
            }
        }
    }

    private static bool Give(
        DriveRecorder recorder,
        DriveRow? row)
    {
        if (row is null)
        {
            return false;
        }

        row.Truck = SimulatedDrive.Longhaul;
        recorder.Submit(row);
        return true;
    }

    private static string Blocked(ManualResetEventSlim disk)
    {
        disk.Wait();
        return Path.GetTempPath();
    }

    private static void Wait(Func<bool> until) =>
        SpinWait.SpinUntil(until, TimeSpan.FromSeconds(10)).Should().BeTrue("the recorder's thread should get there");

    private sealed class Host : ISectionHost, ISectionOutput
    {
        public List<string> Properties { get; } = [];

        public List<string> Actions { get; } = [];

        public List<object> Values { get; } = [];

        public void AddProperty<T>(
            string name,
            T defaultValue)
            where T : notnull => Properties.Add(name);

        public void AddEvent(string name)
        {
        }

        public void AddAction(
            string name,
            Action<ISectionOutput> body) => Actions.Add(name);

        public void SetProperty(
            string name,
            object value) => Values.Add(value);

        public void TriggerEvent(string name)
        {
        }
    }
}
