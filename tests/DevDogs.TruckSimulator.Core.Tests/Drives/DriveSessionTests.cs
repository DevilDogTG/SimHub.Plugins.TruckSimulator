using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveSessionTests
{
    [Fact]
    public void Add_WholeDrive_WritesTheTwoFilesOfTheFormat()
    {
        using var drive = new SimulatedDrive
        {
            Trailers = [SimulatedDrive.Box],
            Cargo = new DriveCargo("Example goods", 18000, true),
        };

        drive.Drive(90);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var info = drive.InfoFiles().Should().ContainSingle().Subject;
        Path.GetRelativePath(drive.Root, info).Should().Be(
            Path.Combine("ETS2", "Test Driver", "vehicle.example.longhaul", "20261224-183000Z.json"));
        var lines = drive.Lines(info);
        lines[0].Should().Be(DriveColumns.Header);
        lines.Should().HaveCount(1 + (90 * DriveRecorder.RowsPerSecond));
        lines[1].Should().StartWith("0,ETS2,72,");
        SimulatedDrive.Numbers(lines, DriveColumns.Time).Should().BeInAscendingOrder().And.EndWith([89.95]);

        var details = drive.Infos().Single();
        details.Format.Should().Be("ddtruck-drive");
        details.Version.Should().Be(1);
        details.PluginVersion.Should().Be("9.9.9-test");
        details.Game.Should().Be("ETS2");
        details.GameVersion.Should().Be("1.62.4.2");
        details.Profile.Should().BeEquivalentTo(new DriveInfoProfile { Name = "Test Driver", Storage = "steam" });
        details.StartedAt.Should().Be(SimulatedDrive.Start);
        details.EndedAt.Should().BeCloseTo(SimulatedDrive.Start.AddSeconds(90), TimeSpan.FromSeconds(1));
        details.EndReason.Should().Be("game-closed");
        details.Complete.Should().BeTrue();
        details.Rows.Should().Be(1800);
        details.DrivingSeconds.Should().BeApproximately(90, 0.1);
        details.DistanceKm.Should().BeApproximately(1.8, 0.01);
        details.TopSpeedKmh.Should().Be(72);
        details.Truck!.Id.Should().Be("vehicle.example.longhaul"); // a drive always has its truck
        details.Truck.Wheels!.Powered.Should().Equal(false, false, true, true, false, false); // written above
        details.Truck.ForwardRatios.Should().Equal(11.32, 1);
        details.Truck.RetarderSteps.Should().Be(5);
        details.Trailers.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new DriveInfoTrailer { Time = 0, Number = 1, Id = "trailer.example.box", Brand = "Example", BodyType = "curtainside", ChainType = "single", WheelCount = 6 });
        details.Cargo.Should().ContainSingle().Which.MassKg.Should().Be(18000);
        details.Mods.Should().ContainSingle().Which.Version.Should().Be("1.2");
        details.GameOptions.Should().Contain("g_abs", "1").And.Contain("g_truck_stability", null).And.HaveCount(11);
        details.Jumps.Should().BeEmpty();
        details.SizeBytes.Should().Be(new FileInfo(DriveFolders.DataPath(info)).Length);
    }

    [Fact]
    public void Add_LessThanAMinute_LeavesNoFileAndNoFolder()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(59);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        Directory.Exists(drive.Root).Should().BeFalse();
        drive.Session.HasDrive.Should().BeFalse();
    }

    [Fact]
    public void Add_MinuteOfWaitingInAPause_IsNotAMinuteOfDriving()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(30).Pause(300).Drive(20);

        drive.InfoFiles().Should().BeEmpty();
        drive.Session.Status(drive.Clock).Stage.Should().Be(DriveStage.Starting);
        drive.Session.Status(drive.Clock).DrivingSeconds.Should().BeApproximately(50, 0.2);
    }

    [Fact]
    public void Tick_Pause_StaysOneDriveWithoutRowsAndWithoutAJump()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(70).Pause(3000).Drive(10);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.Rows.Should().Be(80 * DriveRecorder.RowsPerSecond);
        details.DrivingSeconds.Should().BeApproximately(80, 0.2);
        details.Jumps.Should().BeEmpty();
        details.EndedAt.Should().BeCloseTo(SimulatedDrive.Start.AddSeconds(3080), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Tick_LongLoadingScreenThenAnotherPlace_StaysOneDriveWithAJump()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(70).Silence(120);
        drive.X += 80_000;
        drive.Drive(10);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.Jumps.Should().ContainSingle().Which.Should().BeApproximately(190, 0.2);
        details.DistanceKm.Should().BeApproximately(1.6, 0.01);
    }

    [Fact]
    public void Add_TeleportWithoutAPause_IsAJump()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65);
        drive.X += 60;
        drive.Drive(5);

        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Infos().Single().Jumps.Should().ContainSingle().Which.Should().BeApproximately(65, 0.1);
    }

    [Fact]
    public void Add_SaveLoadedOnTheSameSpot_IsAJump()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65).Pause(10);
        drive.GameTimestamp = 1_000_000;
        drive.Drive(5);

        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Infos().Single().Jumps.Should().ContainSingle();
    }

    [Theory]
    [InlineData(130)]
    [InlineData(10)]
    public void Add_FastDrivingAndSlowUpdates_IsNoJump(double speed)
    {
        using var drive = new SimulatedDrive { SpeedKmh = speed };

        drive.Drive(65);
        drive.Clock += 0.4;
        drive.Y -= speed / 3.6 * 0.4;
        drive.Drive(5);

        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Infos().Single().Jumps.Should().BeEmpty();
    }

    [Fact]
    public void Tick_GameGone_EndsTheDriveAtItsLastRow()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65);
        drive.GameRuns = false;
        drive.Silence(10);

        drive.Session.HasDrive.Should().BeFalse();
        var details = drive.Infos().Single();
        details.EndReason.Should().Be("game-closed");
        details.EndedAt.Should().BeCloseTo(SimulatedDrive.Start.AddSeconds(65), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Tick_GameRunsButSendsNothing_EndsTheDriveAfterTenMinutes()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65).Silence(590);
        drive.Session.HasDrive.Should().BeTrue();
        drive.Silence(15);

        drive.Session.HasDrive.Should().BeFalse();
        drive.Infos().Single().EndReason.Should().Be("no-data");
    }

    [Fact]
    public void Add_OtherTruck_StartsANewDriveInItsOwnFolder()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65);
        drive.Truck = SimulatedDrive.Longhaul with { Id = "vehicle.example.city" };
        drive.Drive(65);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Select(details => (details.Truck?.Id, details.EndReason)).Should().BeEquivalentTo(
        [
            ("vehicle.example.longhaul", "truck-changed"),
            ("vehicle.example.city", "game-closed"),
        ]);
        drive.InfoFiles().Select(path => Path.GetFileName(Path.GetDirectoryName(path)))
            .Should().BeEquivalentTo("vehicle.example.longhaul", "vehicle.example.city");
    }

    [Fact]
    public void Add_OtherAxleAfterTheWorkshop_StartsANewDriveAtOnce()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65).Pause(30);
        drive.Truck = SimulatedDrive.Longhaul with { DifferentialRatio = 3.08f };
        drive.Drive(65);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Select(details => (details.Truck?.DifferentialRatio, details.Rows)).Should().Equal((2.59, 1300), (3.08, 1300));
    }

    [Fact]
    public void Add_TruckValuesWrongForAMoment_StaysOneDrive()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65);
        drive.Truck = SimulatedDrive.Longhaul with { WheelCount = 0, WheelRadius = [] };
        drive.Drive(5);
        drive.Truck = SimulatedDrive.Longhaul with { DifferentialRatio = 0 };
        drive.Drive(1);
        drive.Truck = SimulatedDrive.Longhaul with { };
        drive.Drive(5);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Should().ContainSingle().Which.Truck!.DifferentialRatio.Should().Be(2.59); // a drive always has its truck
    }

    [Fact]
    public void Add_OtherProfile_StartsANewDrive()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65);
        drive.Profile = new DriveProfile("Second: Driver", ProfileStorage.Local, null);
        drive.Drive(65);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Select(details => (details.Profile?.Name, details.Profile?.Storage, details.EndReason)).Should().BeEquivalentTo(
        [
            ("Test Driver", "steam", "profile-changed"),
            ("Second: Driver", "local", "game-closed"),
        ]);
        Directory.Exists(Path.Combine(drive.Root, "ETS2", "Second_ Driver")).Should().BeTrue();
    }

    [Fact]
    public void Add_ProfileKnownAMomentLater_BelongsToTheDrive()
    {
        using var drive = new SimulatedDrive { Profile = null };

        drive.Drive(5);
        drive.Profile = SimulatedDrive.Profile1 with { Storage = ProfileStorage.Unknown };
        drive.Drive(5);
        drive.Profile = SimulatedDrive.Profile1;
        drive.Drive(30);
        drive.Profile = null;
        drive.Drive(30);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Should().ContainSingle().Which.Profile.Should().BeEquivalentTo(
            new DriveInfoProfile { Name = "Test Driver", Storage = "steam" });
    }

    [Fact]
    public void Add_ProfileNeverKnown_GoesToUnknown()
    {
        using var drive = new SimulatedDrive { Profile = null, Game = TruckGame.Ats };

        drive.Drive(65);

        Directory.Exists(Path.Combine(drive.Root, "ATS", "unknown", "vehicle.example.longhaul")).Should().BeTrue();
        drive.Infos().Single().Profile.Should().BeEquivalentTo(new DriveInfoProfile());
    }

    [Fact]
    public void Add_NewDriveAsked_EndsOneAndStartsAnother()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(65);
        drive.StartsNewDrive = true;
        drive.Drive(65);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Select(details => details.EndReason).Should().Equal("new-drive", "game-closed");
        SimulatedDrive.Numbers(drive.Lines(drive.InfoFiles()[1]), DriveColumns.Time)[0].Should().Be(0);
    }

    [Fact]
    public void Add_TwoDrivesInTheSameSecond_KeepBoth()
    {
        using var drive = new SimulatedDrive();
        Directory.CreateDirectory(Path.Combine(drive.Root, "ETS2", "Test Driver", "vehicle.example.longhaul"));
        File.WriteAllText(Path.Combine(drive.Root, "ETS2", "Test Driver", "vehicle.example.longhaul", "20261224-183000Z.csv.gz"), "mine");

        drive.Drive(65);

        drive.InfoFiles().Should().ContainSingle().Which.Should().EndWith("20261224-183001Z.json");
        File.ReadAllText(Path.Combine(drive.Root, "ETS2", "Test Driver", "vehicle.example.longhaul", "20261224-183000Z.csv.gz")).Should().Be("mine");
    }

    [Fact]
    public void Add_WhileRecording_TheInformationSaysNotComplete()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(100);

        var details = drive.Infos().Single();
        details.Complete.Should().BeFalse();
        details.EndReason.Should().BeNull();
        details.Rows.Should().BeInRange(60 * 20, 100 * 20);
    }

    [Fact]
    public void Add_TrailerAndCargoChange_AreListedWithTheirTime()
    {
        using var drive = new SimulatedDrive();

        drive.Drive(10);
        drive.Trailers = [SimulatedDrive.Box, SimulatedDrive.Box with { Number = 2 }];
        drive.Cargo = new DriveCargo("Example goods", 18000, false);
        drive.Drive(10);
        drive.Cargo = new DriveCargo("Example goods", 18000, true);
        drive.Drive(30);
        drive.Trailers = [];
        drive.Cargo = null;
        drive.Drive(20);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var details = drive.Infos().Single();
        details.Trailers.Select(trailer => (trailer.Number, trailer.Time)).Should().Equal((1, 10), (2, 10));
        details.Cargo.Select(cargo => (cargo.Time, cargo.Name, cargo.Loaded)).Should().Equal(
            (10, "Example goods", false), (20, "Example goods", true), (50, null, false));
    }

    [Fact]
    public void Add_NoTruckYet_StartsNoDrive()
    {
        using var drive = new SimulatedDrive { Truck = SimulatedDrive.Longhaul with { Id = "" } };

        drive.Drive(2);

        drive.Session.HasDrive.Should().BeFalse();
    }

    [Fact]
    public void Add_FolderCannotBeMade_FailsQuietlyAndTriesAgainLater()
    {
        using var file = new TemporaryFile();
        var root = file.Path;
        using var drive = new SimulatedDrive(options => options with { Root = () => root });

        drive.Drive(65);

        drive.Session.HasDrive.Should().BeFalse();
        drive.Session.Status(drive.Clock).Stage.Should().Be(DriveStage.Failed);
        drive.Session.Status(drive.Clock).Error.Should().NotBeNullOrEmpty();

        drive.Clock += 300;
        drive.AfterPause = true;
        root = drive.Root;
        drive.Drive(65);

        drive.Session.Status(drive.Clock).Stage.Should().Be(DriveStage.Recording);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(0)]
    public void Add_OptionChangedInADrive_StartsANewDriveWithTheNewValue(double pause)
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);

        drive.SetOption("g_brake_intensity", "0.64");
        drive.Pause(pause).Drive(65);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var (before, after) = (drive.Infos()[0], drive.Infos()[1]);
        before.EndReason.Should().Be("options-changed");
        before.GameOptions!["g_brake_intensity"].Should().Be("1.00"); // always written
        before.GameOptionsAtEnd.Should().BeNull("every row ran with the old value");
        before.Rows.Should().BeInRange(65 * DriveRecorder.RowsPerSecond, 66 * DriveRecorder.RowsPerSecond);
        after.GameOptions!["g_brake_intensity"].Should().Be("0.64"); // always written
        (before.Rows + after.Rows).Should().Be(130 * DriveRecorder.RowsPerSecond, "no row is lost between them");
    }

    [Fact]
    public void Add_OptionChangedInTheFirstMinute_IsNotTakenForTheWholeDrive()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(30);
        drive.SetOption("g_abs", "0");

        drive.Pause(5).Drive(70);

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.GameOptions!["g_abs"].Should().Be("0"); // always written
        details.StartedAt.Should().BeAfter(SimulatedDrive.Start.AddSeconds(30));
    }

    [Fact]
    public void Add_OptionAndProfileObjectChangedInTheFirstMinute_IsNotTakenForTheRowsBefore()
    {
        // The same profile named again after a loading screen is a new object.
        using var drive = new SimulatedDrive();
        drive.Drive(40);
        drive.SetOption("g_brake_intensity", "0.64");
        drive.Silence(40);

        drive.Profile = SimulatedDrive.Profile1 with { };
        drive.Drive(70);

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.Rows.Should().BeLessThanOrEqualTo(70 * DriveRecorder.RowsPerSecond);
        details.GameOptions!["g_brake_intensity"].Should().Be("0.64"); // always written
    }

    [Theory]
    [InlineData("other_mod", "1.2")]
    [InlineData("example_mod", "1.3")]
    public void Add_OtherModsAfterALoadingScreen_StartsANewDrive(
        string file,
        string version)
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65).Silence(40);

        drive.Setup = drive.Setup with { Mods = [new DriveInfoMod { File = file, Name = "Example mod", Version = version }] };
        drive.Drive(65);

        drive.Infos().Should().HaveCount(2);
        drive.Infos()[0].EndReason.Should().Be("mods-changed");
        drive.Infos()[0].Mods!.Single().Version.Should().Be("1.2"); // known in this test
        drive.Infos()[1].Mods!.Single().File.Should().Be(file); // known in this test
    }

    [Fact]
    public void Add_SetupNotReadableForAWhile_StaysOneDrive()
    {
        using var drive = new SimulatedDrive();
        var known = drive.Setup;
        drive.Drive(65);

        drive.Setup = DriveSetup.Unknown;
        drive.Pause(5).Drive(20);
        drive.Setup = known;
        drive.Pause(5).Drive(20);

        drive.InfoFiles().Should().ContainSingle();
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Infos().Single().GameOptions!["g_brake_intensity"].Should().Be("1.00"); // always written
    }

    [Fact]
    public void Add_ModVersionLoggedAMomentLater_IsFilledIn()
    {
        using var drive = new SimulatedDrive();
        var known = drive.Setup;
        drive.Setup = known with { GameVersion = null, Mods = [new DriveInfoMod { File = "example_mod", Name = "Example mod" }] };
        drive.Drive(65);

        drive.Setup = known;
        drive.Drive(40);

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.GameVersion.Should().Be("1.62.4.2");
        details.Mods!.Single().Version.Should().Be("1.2"); // known in this test
    }

    [Fact]
    public void Tick_GameWritesAnOptionOnlyAsItCloses_TheDriveSaysSo()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);

        drive.SetOption("g_brake_intensity", "0.64");
        drive.GameRuns = false;
        drive.Silence(10);

        var details = drive.Infos().Single();
        details.EndReason.Should().Be("game-closed");
        details.GameOptions!["g_brake_intensity"].Should().Be("1.00"); // always written
        details.GameOptionsAtEnd.Should().BeEquivalentTo(new Dictionary<string, string> { ["g_brake_intensity"] = "0.64" });
        DriveList.ChangedOptions(details).Should().Be("g_brake_intensity 0.64, was 1.00");
    }

    [Fact]
    public void Add_ProfileKnownAMomentLater_TakesItsOptions()
    {
        using var drive = new SimulatedDrive(options => options with
        {
            Setup = (_, profile, _) => new DriveSetup(null, null, new Dictionary<string, string?> { ["g_abs"] = profile is null ? null : "1" }),
        });
        drive.Profile = null;
        drive.Drive(5);

        drive.Profile = SimulatedDrive.Profile1;
        drive.Drive(65);

        var details = drive.Infos().Should().ContainSingle().Subject;
        details.StartedAt.Should().BeCloseTo(SimulatedDrive.Start, TimeSpan.FromSeconds(1));
        details.GameOptions!["g_abs"].Should().Be("1"); // always written
    }

    [Fact]
    public void Add_OtherSurfaceNames_EachDriveHasItsOwn()
    {
        using var drive = new SimulatedDrive { Substances = ["", "road", "dirt"] };
        drive.Drive(65);
        drive.Substances = ["", "ice", "road"];
        drive.Truck = SimulatedDrive.Longhaul with { Id = "vehicle.example.city" };
        drive.Drive(65);

        drive.Infos().Select(details => details.Substances).Should().BeEquivalentTo(
            new[] { new[] { "", "road", "dirt" }, ["", "ice", "road"] },
            options => options.WithoutStrictOrdering());
    }

    [Fact]
    public void End_WritingFails_TheNextDriveStartsAtOnce()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);
        var first = drive.InfoFiles().Single();
        using (new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            drive.Session.End(DriveEnds.NewDrive, drive.Clock);
        }

        drive.Session.HasDrive.Should().BeFalse();
        drive.Session.HasWork.Should().BeTrue();
        drive.Session.Status(drive.Clock).Stage.Should().Be(DriveStage.Waiting);

        drive.Pause(6);

        drive.Session.HasWork.Should().BeFalse();
        drive.Infos().Single().EndReason.Should().Be("new-drive");
    }

    [Fact]
    public void Add_InformationFileInUseAtATruckChange_RecordsTheNextTruckAndClosesTheFirstLater()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(65);
        var first = drive.InfoFiles().Single();
        using (new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            drive.Truck = SimulatedDrive.Longhaul with { Id = "vehicle.example.city" };
            drive.Drive(65);

            drive.Session.Status(drive.Clock).Stage.Should().Be(DriveStage.Recording);
            drive.InfoFiles().Should().HaveCount(2);
        }

        drive.Drive(20);

        var details = DriveInfoFile.Read(first)!; // a drive of this format
        details.Complete.Should().BeTrue();
        details.EndReason.Should().Be("truck-changed");
        details.Rows.Should().Be(65 * DriveRecorder.RowsPerSecond);
        details.Rows.Should().Be(drive.Lines(first).Length - 1);
    }

    [Fact]
    public void Add_ModsCannotBeRead_KeepsTheDrive()
    {
        using var drive = new SimulatedDrive(options => options with { Setup = (_, _, _) => throw new InvalidOperationException("no mods") });

        drive.Drive(65);

        var details = drive.Infos().Single();
        details.Mods.Should().BeNull();
        details.GameOptions.Should().HaveCount(11).And.OnlyContain(option => option.Value == null);
    }

    [Fact]
    public void Add_FolderChangedInADrive_TheDriveStaysWhereItStarted()
    {
        var root = "";
        using var drive = new SimulatedDrive(options => options with { Root = () => root });
        root = drive.Root;

        drive.Drive(30);
        root = Path.Combine(drive.Root, "other");
        drive.Drive(35);
        drive.StartsNewDrive = true;
        drive.Drive(65);

        Directory.GetFiles(Path.Combine(drive.Root, "ETS2"), "*.json", SearchOption.AllDirectories).Should().ContainSingle();
        Directory.GetFiles(Path.Combine(root, "ETS2"), "*.json", SearchOption.AllDirectories).Should().ContainSingle();
    }

    /// <summary>A file where a folder is asked for, so making the folder fails.</summary>
    private sealed class TemporaryFile : IDisposable
    {
        public string Path { get; } = System.IO.Path.GetTempFileName();

        public void Dispose() => File.Delete(Path);
    }
}
