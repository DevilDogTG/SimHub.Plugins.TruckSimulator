using System.Diagnostics;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

/// <summary>
/// A drive that SimHub never got to close: the files are taken as they are on disk in the middle of it.
/// </summary>
public class DriveCrashTests
{
    // Reads every whole line before the end, as the Vehicles project's reader does.
    private const string PythonReader =
        "import gzip,sys\n"
        + "n=0;last=''\n"
        + "try:\n"
        + "    with gzip.open(sys.argv[1],'rt',encoding='utf-8',newline='') as f:\n"
        + "        for line in f:\n"
        + "            if line.endswith('\\n'): n+=1; last=line\n"
        + "except (EOFError,OSError) as e: print('cut:',type(e).__name__)\n"
        + "print(n,last.split(',')[0])\n";

    public static bool HasPython { get; } = Python("-c", "print(1)")?.Trim() == "1";

    [Fact]
    public void Add_AnyMomentOfADrive_LosesLessThanThirtySecondsInACrash()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);

        var lost = Enumerable.Range(0, 60)
            .Select(_ => drive.Drive(1))
            .Select(_ => drive.Session.Status(drive.Clock).Rows - (drive.Lines(drive.InfoFiles()[0]).Length - 1))
            .ToList();

        lost.Max().Should().BeInRange(1, 16 * DriveRecorder.RowsPerSecond);
    }

    [Fact]
    public void Tick_PausedAfterDriving_WritesTheRestWhileWaiting()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(70).Pause(20);

        drive.Lines(drive.InfoFiles()[0]).Should().HaveCount(1 + (70 * DriveRecorder.RowsPerSecond));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    [InlineData(5000)]
    public void Close_FileCutInTheMiddle_KeepsTheWholeBlocksAndCountsThem(int missing)
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        var copy = Cut(drive, missing);

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        var lines = SimulatedDrive.LinesOf(DriveFolders.DataPath(copy));
        lines[0].Should().Be(DriveColumns.Header);
        lines.Should().HaveCountGreaterThan(30 * DriveRecorder.RowsPerSecond).And.OnlyContain(
            line => line.Split(',').Length == DriveColumns.All.Count);
        details.Should().NotBeNull();
        details!.Complete.Should().BeTrue(); // not null: asserted above
        details.EndReason.Should().Be("interrupted");
        details.Rows.Should().Be(lines.Length - 1);
        details.DrivingSeconds.Should().BeApproximately((lines.Length - 2) * SimulatedDrive.Step, 0.1);
        details.DistanceKm.Should().BeApproximately(details.DrivingSeconds * 0.02, 0.005);
        details.TopSpeedKmh.Should().Be(72);
        details.EndedAt.Should().BeCloseTo(SimulatedDrive.Start.AddSeconds(details.DrivingSeconds), TimeSpan.FromSeconds(1));
        details.SizeBytes.Should().Be(new FileInfo(DriveFolders.DataPath(copy)).Length);
        details.Mods.Should().ContainSingle();
    }

    [Fact]
    public void Close_JumpBeforeTheCut_IsKept()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65).Pause(60);
        drive.X += 5000;
        drive.Drive(40);
        var copy = Cut(drive, 0);

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        details!.Jumps.Should().ContainSingle().Which.Should().BeApproximately(125, 0.2); // a drive of this format
        details.DrivingSeconds.Should().BeLessThan(110);
    }

    [Fact]
    public void Close_DriveStillBeingRecorded_IsRefused()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);

        var close = () => DriveRepair.Close(drive.InfoFiles()[0], DriveEnds.Interrupted);

        close.Should().Throw<IOException>();
        drive.Infos().Single().Complete.Should().BeFalse();
    }

    [Fact]
    public void Close_DataFileMissing_ClosesTheInformationWithoutRows()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);
        var copy = Cut(drive, 0);
        File.Delete(DriveFolders.DataPath(copy));

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        details!.Rows.Should().Be(0); // a drive of this format
        details.Complete.Should().BeTrue();
    }

    [Fact]
    public void Close_DataFileOfAnotherProgram_IsLeftAsItIs()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);
        var copy = Cut(drive, 0);
        File.WriteAllText(DriveFolders.DataPath(copy), "something else entirely, longer than a block's header");

        DriveRepair.Close(copy, DriveEnds.Interrupted);

        File.ReadAllText(DriveFolders.DataPath(copy)).Should().StartWith("something else");
    }

    [Theory(SkipUnless = nameof(HasPython), Skip = "Python is not installed")]
    [InlineData(0)]
    [InlineData(700)]
    [InlineData(6000)]
    public void Python_FileCutInTheMiddle_ReadsEveryWholeBlock(int missing)
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        var copy = Cut(drive, missing);
        var script = Path.Combine(drive.Root, "read.py");
        File.WriteAllText(script, PythonReader);

        var before = Python(script, DriveFolders.DataPath(copy));
        var closed = DriveRepair.Close(copy, DriveEnds.Interrupted);
        var after = Python(script, DriveFolders.DataPath(copy));

        // As it was found: at least the whole blocks. Closed: exactly those, to the end without an error.
        Rows(before).Should().BeGreaterThanOrEqualTo(closed!.Rows + 1); // a drive of this format
        after.Should().NotContain("cut:");
        Rows(after).Should().Be(closed.Rows + 1);
    }

    // The drive's files as they are now, without their last bytes, in a folder beside it: what a crash leaves.
    private static string Cut(
        SimulatedDrive drive,
        int missing)
    {
        var info = drive.InfoFiles().Single();
        var folder = Directory.CreateDirectory(Path.Combine(drive.Root, "ETS2", "Test Driver", "crashed")).FullName;
        var copy = Path.Combine(folder, Path.GetFileName(info));
        File.Copy(info, copy);
        using var from = new FileStream(DriveFolders.DataPath(info), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var to = new FileStream(DriveFolders.DataPath(copy), FileMode.Create);
        from.CopyTo(to);
        to.SetLength(to.Length - missing);
        return copy;
    }

    private static long Rows(string? output) =>
        long.Parse(output!.Trim().Split('\n')[^1].Split(' ')[0]); // the script always prints its last line

    private static string? Python(params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("python") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            arguments.ToList().ForEach(start.ArgumentList.Add);
            using var python = Process.Start(start)!; // UseShellExecute is off: it starts or throws
            var output = python.StandardOutput.ReadToEnd();
            python.WaitForExit(30_000);
            return python.ExitCode == 0 ? output : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }
}
