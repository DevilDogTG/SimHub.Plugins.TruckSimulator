using System.Diagnostics;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public sealed class DriveStoreTests : IDisposable
{
    private readonly SimulatedDrive _drive = new();
    private readonly List<string> _recycled = [];
    private readonly DriveStore _store;
    private string? _running;

    public DriveStoreTests()
    {
        _store = new DriveStore(() => _running, Recycle, _drive.Log.Add);
    }

    public void Dispose() => _drive.Dispose();

    [Fact]
    public void List_NoFolder_IsEmpty()
    {
        _store.List(_drive.Root).Should().BeEmpty();
        _store.List("").Should().BeEmpty();
    }

    [Fact]
    public void List_Drives_AreNewestFirstWithBothFilesSize()
    {
        TwoDrives();

        var drives = _store.List(_drive.Root);

        drives.Select(drive => drive.TruckId).Should().Equal("vehicle.example.city", "vehicle.example.longhaul");
        drives.Should().OnlyContain(drive =>
            drive.SizeBytes == new FileInfo(drive.InfoPath).Length + new FileInfo(DriveFolders.DataPath(drive.InfoPath)).Length);
        drives.Should().OnlyContain(drive => drive.Profile == "Test Driver");
    }

    [Fact]
    public void List_ForeignFiles_AreNotDrives()
    {
        var drives = TwoDrives();
        var folder = Path.GetDirectoryName(drives[0])!; // a file always has a folder
        File.WriteAllText(Path.Combine(folder, "notes.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "20200101-000000Z.json"), "{ \"format\": \"something\", \"version\": 1 }");
        File.WriteAllText(Path.Combine(folder, "20200101-000001Z.json"), "not json");
        File.WriteAllText(Path.Combine(_drive.Root, "20200101-000000Z.json"), File.ReadAllText(drives[0]));

        _store.List(_drive.Root).Should().HaveCount(2);
    }

    [Fact]
    public void List_NoteChanged_ShowsTheNewOne()
    {
        var drives = TwoDrives();
        _store.List(_drive.Root);

        DriveInfoFile.SetNote(drives[0], "stiffer springs");
        File.SetLastWriteTimeUtc(drives[0], DateTime.UtcNow.AddSeconds(5));

        _store.List(_drive.Root).Should().ContainSingle(drive => drive.Info.Note == "stiffer springs");
    }

    [Fact]
    public void Delete_PickedDrives_MovesBothFilesOfEachAndNothingElse()
    {
        var drives = TwoDrives();
        var note = Path.Combine(Path.GetDirectoryName(drives[0])!, "my notes.txt"); // a file always has a folder
        File.WriteAllText(note, "keep me");
        var size = Size(drives[0]);

        var deletion = _store.Delete(_drive.Root, [drives[0]]);

        _recycled.Should().Equal(DriveFolders.DataPath(drives[0]), drives[0]);
        deletion.Deleted.Should().Equal(drives[0]);
        deletion.Bytes.Should().Be(size);
        deletion.Kept.Should().BeEmpty();
        File.Exists(note).Should().BeTrue();
        _store.List(_drive.Root).Should().ContainSingle();
    }

    [Fact]
    public void Delete_LockedDrive_IsKeptUntilUnlocked()
    {
        var drives = TwoDrives();
        DriveInfoFile.SetLocked(drives[0], true);

        var deletion = _store.Delete(_drive.Root, drives);

        deletion.Deleted.Should().Equal(drives[1]);
        deletion.Kept.Should().Equal((drives[0], "locked"));
        File.Exists(DriveFolders.DataPath(drives[0])).Should().BeTrue();

        DriveInfoFile.SetLocked(drives[0], false);
        _store.Delete(_drive.Root, [drives[0]]).Deleted.Should().Equal(drives[0]);
    }

    [Fact]
    public void Delete_DriveBeingRecorded_IsKept()
    {
        _drive.Drive(65);
        var info = _drive.InfoFiles().Single();
        _running = info.ToUpperInvariant();

        _store.Delete(_drive.Root, [info]).Kept.Should().Equal((info, "still being recorded"));
        _running = null;
        _store.Delete(_drive.Root, [info]).Kept.Should().Equal((info, "still being recorded"));

        _recycled.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{ \"format\": \"something\", \"version\": 1, \"complete\": true }", "not a drive of this plugin")]
    [InlineData("{ \"complete\": true }", "not a drive of this plugin")]
    [InlineData("[]", "not a drive of this plugin")]
    [InlineData("", "not a drive of this plugin")]
    [InlineData("{ \"format\": \"ddtruck-drive\", \"version\": 1 }", "still being recorded")]
    public void Delete_FileWithADrivesNameButNotADrive_IsKept(
        string json,
        string reason)
    {
        var drives = TwoDrives();
        var foreign = Path.Combine(Path.GetDirectoryName(drives[0])!, "20200101-000000Z.json"); // a file always has a folder
        File.WriteAllText(foreign, json);

        _store.Delete(_drive.Root, [foreign]).Kept.Should().Equal((foreign, reason));

        _recycled.Should().BeEmpty();
        File.ReadAllText(foreign).Should().Be(json);
    }

    [Fact]
    public void Delete_DataFileOfAnotherProgram_KeepsBothFiles()
    {
        var drives = TwoDrives();
        File.WriteAllText(DriveFolders.DataPath(drives[0]), "a table of something else, with this drive's name on it");

        _store.Delete(_drive.Root, [drives[0]]).Kept.Should().Equal((drives[0], "its data file is not one of this plugin"));

        _recycled.Should().BeEmpty();
    }

    [Fact]
    public void Delete_DriveOutsideTheFolder_IsKept()
    {
        var drives = TwoDrives();
        using var other = new SimulatedDrive();

        var deletion = _store.Delete(other.Root, [drives[0], Path.Combine(_drive.Root, "ETS2"), _drive.Root, ""]);

        deletion.Deleted.Should().BeEmpty();
        deletion.Kept.Should().HaveCount(4).And.OnlyContain(kept => kept.Reason == "not in the drive history's folder");
        _recycled.Should().BeEmpty();
    }

    [Fact]
    public void Delete_FolderIsALink_IsKept()
    {
        var drives = TwoDrives();
        var folder = Path.GetDirectoryName(drives[0])!; // a file always has a folder
        var elsewhere = Path.Combine(_drive.Root, "elsewhere");
        Directory.Move(folder, elsewhere);
        Link(folder, elsewhere);
        File.Exists(drives[0]).Should().BeTrue("the link leads to the drive");

        _store.List(_drive.Root).Should().ContainSingle();
        _store.Delete(_drive.Root, [drives[0]]).Kept.Should().Equal((drives[0], "a link to another place"));

        _recycled.Should().BeEmpty();
        Directory.Delete(folder); // the link only: the clean-up cannot delete through it
    }

    [Fact]
    public void Delete_RecycleBinRefuses_SaysSoAndGoesOn()
    {
        var drives = TwoDrives();
        var store = new DriveStore(() => null, path => Refuse(path, drives[0]), _drive.Log.Add);

        var deletion = store.Delete(_drive.Root, drives);

        deletion.Kept.Should().Equal((drives[0], "in use"));
        deletion.Deleted.Should().Equal(drives[1]);
    }

    [Fact]
    public void Delete_AlreadyGone_IsKeptOut()
    {
        var drives = TwoDrives();
        _store.Delete(_drive.Root, [drives[0]]);

        _store.Delete(_drive.Root, [drives[0]]).Kept.Should().Equal((drives[0], "not there any more"));
    }

    [Fact]
    public void CloseUnfinished_CrashedDrive_IsClosedOnceAndCanBeDeleted()
    {
        _drive.Drive(100);
        var copy = Crashed();

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(1);
        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(0);

        var details = DriveInfoFile.Read(copy)!; // a drive of this format
        details.Complete.Should().BeTrue();
        details.EndReason.Should().Be("interrupted");
        _store.Delete(_drive.Root, [copy]).Deleted.Should().Equal(copy);
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("empty")]
    [InlineData("half")]
    [InlineData("missing")]
    public void CloseUnfinished_InformationLostInAPowerCut_IsRebuiltFromTheDataFile(string damage)
    {
        _drive.Drive(100);
        var copy = Crashed();
        var text = File.ReadAllText(copy);
        switch (damage)
        {
            case "zeros": File.WriteAllBytes(copy, new byte[text.Length]); break;
            case "empty": File.WriteAllText(copy, ""); break;
            case "half": File.WriteAllText(copy, text[..(text.Length / 2)]); break;
            default: File.Delete(copy); break;
        }

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(1);

        var rows = SimulatedDrive.LinesOf(DriveFolders.DataPath(copy)).Length - 1;
        var entry = _store.List(_drive.Root).Should().ContainSingle(drive => drive.InfoPath == copy).Subject;
        entry.Info.Complete.Should().BeTrue();
        entry.Info.EndReason.Should().Be("interrupted");
        entry.Info.Rows.Should().Be(rows).And.BeGreaterThan(1500);
        entry.Info.Game.Should().Be("ETS2");
        entry.Info.StartedAt.Should().Be(SimulatedDrive.Start);
        entry.Info.EndedAt.Should().BeCloseTo(SimulatedDrive.Start.AddSeconds(rows * SimulatedDrive.Step), TimeSpan.FromSeconds(1));
        entry.Info.TopSpeedKmh.Should().Be(72);
        entry.Profile.Should().Be("Test Driver");
        entry.TruckId.Should().Be(SimulatedDrive.Longhaul.Id);
        entry.Info.Mods.Should().BeNull("nobody knows them any more");
        _drive.Log.Should().Contain(line => line.Contains(copy, StringComparison.Ordinal));
        File.Exists(copy + ".damaged").Should().Be(damage == "half", "only a file with something in it is worth keeping");
        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(0);
    }

    [Fact]
    public void CloseUnfinished_NothingLeftOfADrive_IsNamedInTheLogAndLeft()
    {
        _drive.Drive(100);
        var copy = Crashed();
        File.WriteAllBytes(copy, new byte[500]);
        File.WriteAllBytes(DriveFolders.DataPath(copy), new byte[5000]);

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(0);

        _drive.Log.Should().ContainSingle(line => line.Contains("damaged") && line.Contains(copy, StringComparison.Ordinal));
        new FileInfo(copy).Length.Should().Be(500);
        new FileInfo(DriveFolders.DataPath(copy)).Length.Should().Be(5000);
    }

    [Fact]
    public void CloseUnfinished_NewInformationNotPutInPlaceYet_IsTakenWithItsMods()
    {
        _drive.Drive(100);
        var copy = Crashed();
        File.Move(copy, copy + ".tmp");

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(1);

        DriveInfoFile.Read(copy)!.Mods.Should().ContainSingle(); // made again just now
        File.Exists(copy + ".tmp").Should().BeFalse();
    }

    [Fact]
    public void CloseUnfinished_OnlyTheRepairedDataFileIsLeft_MakesTheDriveAgain()
    {
        _drive.Drive(100);
        var copy = Crashed();
        File.Delete(copy);
        File.Move(DriveFolders.DataPath(copy), DriveFolders.DataPath(copy) + ".tmp");

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(1);

        DriveInfoFile.Read(copy)!.Rows.Should().BeGreaterThan(70 * DriveRecorder.RowsPerSecond); // made again just now
        File.Exists(DriveFolders.DataPath(copy)).Should().BeTrue();
    }

    [Fact]
    public void CloseUnfinished_InformationOfAClosedDriveNotInPlaceYet_KeepsWhyItEnded()
    {
        var drives = TwoDrives();
        File.Move(drives[0], drives[0] + ".tmp");

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start.AddDays(1)).Should().Be(1);

        DriveInfoFile.Read(drives[0])!.EndReason.Should().Be("truck-changed"); // made again just now
    }

    [Fact]
    public void Delete_DriveWithDamagedCopies_TakesThemAlong()
    {
        var drives = TwoDrives();
        string[] copies = [DriveFolders.DataPath(drives[0]) + ".damaged", drives[0] + ".damaged"];
        foreach (var copy in copies)
        {
            File.WriteAllBytes(copy, new byte[100_000]);
        }

        _store.List(_drive.Root).Single(drive => drive.InfoPath == drives[0]).SizeBytes.Should().BeGreaterThan(100_000);
        _store.Delete(_drive.Root, [drives[0]]).Deleted.Should().Equal(drives[0]);

        _recycled.Should().Contain(copies).And.HaveCount(4);
        _recycled[^1].Should().Be(drives[0], "without it the others would belong to nothing");
    }

    [Fact]
    public void CloseUnfinished_StartedInThisSession_IsLeft()
    {
        _drive.Drive(65);
        Crashed();

        _store.CloseUnfinished(_drive.Root, SimulatedDrive.Start).Should().Be(0);

        _drive.Infos().Should().OnlyContain(details => !details.Complete);
    }

    private string[] TwoDrives()
    {
        _drive.Drive(65);
        _drive.Truck = SimulatedDrive.Longhaul with { Id = "vehicle.example.city" };
        _drive.Drive(65);
        _drive.Session.End(DriveEnds.GameClosed, _drive.Clock);
        return [.. _drive.InfoFiles().OrderBy(path => DriveInfoFile.Read(path)!.StartedAt)]; // every file here is one of ours
    }

    private string Crashed()
    {
        var info = _drive.InfoFiles().Single();
        var folder = Directory.CreateDirectory(Path.Combine(_drive.Root, "ETS2", "Test Driver", "vehicle.example.crashed")).FullName;
        var copy = Path.Combine(folder, Path.GetFileName(info));
        File.Copy(info, copy);
        using var from = new FileStream(DriveFolders.DataPath(info), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var to = new FileStream(DriveFolders.DataPath(copy), FileMode.Create);
        from.CopyTo(to);
        to.SetLength(to.Length - 100);
        return copy;
    }

    private void Recycle(string path)
    {
        File.Delete(path);
        _recycled.Add(path);
    }

    private static void Refuse(
        string path,
        string refused)
    {
        if (path == DriveFolders.DataPath(refused))
        {
            throw new IOException("in use");
        }

        File.Delete(path);
    }

    private static long Size(string infoPath) =>
        new FileInfo(infoPath).Length + new FileInfo(DriveFolders.DataPath(infoPath)).Length;

    // A junction on Windows: a symbolic link needs a right most accounts do not have.
    private static void Link(
        string link,
        string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var command = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        command.WaitForExit();
    }
}
