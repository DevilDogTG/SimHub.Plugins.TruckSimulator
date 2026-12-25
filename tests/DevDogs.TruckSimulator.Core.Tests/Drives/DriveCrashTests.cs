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
    [InlineData(5, "sure")] // nothing after the pause is in the file
    [InlineData(20, "likely")] // the information file is from before the rows after the pause
    [InlineData(45, "likely")]
    public void Close_CutOffAfterAWorkshop_IsNotSureOfTheLastRows(
        int seconds,
        string certainty)
    {
        using var drive = new SimulatedDrive { Truck = SimulatedDrive.Longhaul with { LicensePlate = "AB 123 CD" } };
        drive.Drive(100);
        drive.Save();
        drive.Drive(20).Pause(60).Drive(seconds);

        var details = DriveRepair.Close(Cut(drive, 0), DriveEnds.Interrupted);

        details!.Truck!.Parts!.Certainty.Should().Be(certainty); // saved in it
        details.Truck.Parts.Proven.Should().ContainSingle();
    }

    [Fact]
    public void Close_RowsWithTheNewPartsLost_IsNotSureOfThemAtTheEnd()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        var copy = Cut(drive, 0);
        var info = DriveInfoFile.Read(copy)!; // just written
        info.Truck!.PartsAtEnd = new DriveInfoParts { Certainty = DriveInfoParts.Sure, Proven = [[200, 300]] }; // always written
        DriveInfoFile.Write(copy, info);

        DriveRepair.Close(copy, DriveEnds.Interrupted)!.Truck!.PartsAtEnd!.Certainty.Should().Be("likely"); // as above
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
    public void Close_BlockDamagedInTheMiddle_KeepsEveryOtherBlock()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(200);
        var copy = Cut(drive, 0);
        var data = DriveFolders.DataPath(copy);
        var starts = BlockStarts(data);
        var lost = RowsAt(data, starts[2]);
        Flip(data, starts[2] + 400);
        var damaged = File.ReadAllBytes(data);
        var before = SimulatedDrive.LinesOf(DriveFolders.DataPath(drive.InfoFiles().First(path => path != copy)));

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        var lines = SimulatedDrive.LinesOf(data);
        details!.Rows.Should().Be(lines.Length - 1); // a drive of this format
        lost.Should().BeInRange(290, 310, "a block is 15 s");
        lines.Should().HaveCount(before.Length - lost);
        lines[0].Should().Be(DriveColumns.Header);
        lines[^1].Should().Be(before[^1]);
        details.SizeBytes.Should().Be(new FileInfo(data).Length);
        details.Jumps.Should().ContainSingle("the truck goes on 15 s further");
        File.ReadAllBytes(data + ".damaged").Should().Equal(damaged, "nothing is thrown away");
    }

    [Fact]
    public void Close_FirstBlockDamaged_KeepsTheOthersUnderTheColumnsNames()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(200);
        var copy = Cut(drive, 0);
        var data = DriveFolders.DataPath(copy);
        Flip(data, 400);

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        var lines = SimulatedDrive.LinesOf(data);
        lines[0].Should().Be(DriveColumns.Header);
        lines.Should().HaveCountGreaterThan(170 * DriveRecorder.RowsPerSecond);
        details!.Rows.Should().Be(lines.Length - 1); // a drive of this format
        details.TopSpeedKmh.Should().Be(72);
        File.Exists(data + ".damaged").Should().BeTrue();
    }

    [Fact]
    public void Close_OlderFileWithItsFirstBlockDamaged_GetsItsOwnColumnsNamesBack()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(200);
        var copy = Cut(drive, 0);
        var data = DriveFolders.DataPath(copy);
        AsWrittenByDev3(data);
        Flip(data, 400);

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        var lines = SimulatedDrive.LinesOf(data);
        lines[0].Should().Be(string.Join(",", DriveColumns.Header.Split(',').Take(149)));
        lines.Should().HaveCountGreaterThan(170 * DriveRecorder.RowsPerSecond).And.OnlyContain(line => line.Split(',').Length == 149);
        details!.Rows.Should().Be(lines.Length - 1); // a drive of this format
        details.TopSpeedKmh.Should().Be(72);
    }

    [Fact]
    public void Close_MarkedAndCutOff_KeepsTheMarksAndTheParts()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);
        drive.Save();
        drive.Drive(40);
        drive.Session.Mark(drive.Clock);
        var copy = Cut(drive, 0);

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        details!.Marks.Should().ContainSingle().Which.Should().BeApproximately(104.95, 0.01); // a drive of this format
        details.Truck!.Parts!.Certainty.Should().Be("sure"); // saved in it
    }

    [Fact]
    public void Close_OnlyTheEndDamaged_CutsItWithoutACopy()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        var copy = Cut(drive, 0);
        var data = DriveFolders.DataPath(copy);
        using (var file = new FileStream(data, FileMode.Open))
        {
            // A power cut: the last bytes never reached the disk.
            file.Position = file.Length - 200;
            file.Write(new byte[200]);
        }

        DriveRepair.Close(copy, DriveEnds.Interrupted);

        SimulatedDrive.LinesOf(data).Should().HaveCountGreaterThan(60 * DriveRecorder.RowsPerSecond);
        File.Exists(data + ".damaged").Should().BeFalse();
        File.Exists(data + ".tmp").Should().BeFalse();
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

    [Theory]
    [InlineData(".tmp")]
    [InlineData(".damaged")]
    public void Close_CutOffWhileTheRepairedFileWasPutInPlace_TakesItUp(string extension)
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        var copy = Cut(drive, 0);
        var data = DriveFolders.DataPath(copy);
        File.Move(data, data + extension);

        var details = DriveRepair.Close(copy, DriveEnds.Interrupted);

        details!.Rows.Should().BeGreaterThan(80 * DriveRecorder.RowsPerSecond); // a drive of this format
        SimulatedDrive.LinesOf(data).Should().HaveCount((int)details.Rows + 1);
        File.Exists(data + extension).Should().BeFalse();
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

    [Fact(SkipUnless = nameof(HasPython), Skip = "Python is not installed")]
    public void Python_FileRepairedInTheMiddle_ReadsToTheEnd()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(200);
        var copy = Cut(drive, 0);
        var data = DriveFolders.DataPath(copy);
        Flip(data, BlockStarts(data)[3] + 400);
        var script = Path.Combine(drive.Root, "read.py");
        File.WriteAllText(script, PythonReader.Replace("OSError", "OSError,__import__('zlib').error", StringComparison.Ordinal));

        var before = Python(script, data);
        var closed = DriveRepair.Close(copy, DriveEnds.Interrupted);
        var after = Python(script, data);

        before.Should().Contain("cut:");
        after.Should().NotContain("cut:");
        Rows(after).Should().Be(closed!.Rows + 1).And.BeGreaterThan(Rows(before)); // a drive of this format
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

    private static List<long> BlockStarts(string dataPath)
    {
        using var data = File.OpenRead(dataPath);
        var starts = new List<long>();
        for (long start = 0; DriveBlocks.Read(data) is not null; start = data.Position)
        {
            starts.Add(start);
        }

        return starts;
    }

    // The same rows without the columns that came later, in blocks as before.
    private static void AsWrittenByDev3(string dataPath)
    {
        var older = new MemoryStream();
        using (var data = File.OpenRead(dataPath))
        {
            while (DriveBlocks.Read(data) is { } block)
            {
                var lines = System.Text.Encoding.UTF8.GetString(block).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                var bytes = System.Text.Encoding.UTF8.GetBytes(string.Concat(lines.Select(line => string.Join(",", line.Split(',').Take(149)) + "\n")));
                DriveBlocks.Write(older, bytes, bytes.Length);
            }
        }

        File.WriteAllBytes(dataPath, older.ToArray());
    }

    private static int RowsAt(
        string dataPath,
        long start)
    {
        using var data = File.OpenRead(dataPath);
        data.Position = start;
        return DriveBlocks.Read(data)!.Count(value => value == '\n'); // a whole block starts there
    }

    private static void Flip(
        string path,
        long position)
    {
        var bytes = File.ReadAllBytes(path);
        bytes[position] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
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
