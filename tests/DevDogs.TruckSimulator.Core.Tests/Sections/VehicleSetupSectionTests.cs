using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Tests.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

public class VehicleSetupSectionTests
{
    private const string Peterbilt = "vehicle.peterbilt.579";
    private const string Kenworth = "vehicle.kenworth.w900";
    private const string CrownVictoria = "vehicle.ford.victoria_06";
    private const string Mustang = "vehicle.ford.mustang_67";
    private const string Scania = "vehicle.scania.s_2016";

    private static readonly DateTime _now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeSectionHost _host = new();
    private readonly List<string> _log = [];
    private readonly PluginSettings _settings = new() { SteeringLockEnabled = true };
    private readonly FakeSteeringLockClient _base = new(1800);
    private readonly SteeringLockApplier _applier;
    private readonly FakeAzom _azom = new(ForceFeedbackValues.TruckDefaults());
    private readonly ForceFeedbackApplier _forceFeedback;
    private readonly VehicleSetupSection _section;

    public VehicleSetupSectionTests()
    {
        Action<string> log = line => { lock (_log) { _log.Add(line); } };
        _applier = new SteeringLockApplier(_base, log, TimeSpan.Zero, TimeSpan.Zero);
        _forceFeedback = new ForceFeedbackApplier(_azom, log, TimeSpan.Zero);
        _section = new VehicleSetupSection(_settings, _applier, _forceFeedback, log);
        _section.Register(_host);
    }

    private static TruckTelemetry Driving(
        string id,
        TruckGame game) => new() { Game = game, Truck = new TruckState { Id = id } };

    private void Drive(
        string id,
        TruckGame game = TruckGame.Ats)
    {
        _section.Update(Driving(id, game), _now, _host);
        Settle();
    }

    private void StopGame()
    {
        _section.GameStopped(_host);
        Settle();
    }

    private void Settle()
    {
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();
        _forceFeedback.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();
    }

    [Fact]
    public void Register_DeclaresPropertiesAndActions()
    {
        _host.Defaults.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
        _host.Defaults.Should().Contain(VehicleSetupSection.Target, 0);
        _host.Defaults.Should().Contain(VehicleSetupSection.Applied, 0);
        _host.Actions.Keys.Should().BeEquivalentTo(VehicleSetupSection.SetTruckSteeringLock, VehicleSetupSection.SetCarSteeringLock);
    }

    [Fact]
    public void NewSettings_AreOffWithTheOwnersLocks()
    {
        var settings = new PluginSettings();

        settings.SteeringLockEnabled.Should().BeFalse();
        settings.WheelEts2Trucks.LockDegrees.Should().Be(1800);
        settings.WheelAtsTrucks.LockDegrees.Should().Be(1800);
        settings.WheelAtsCars.LockDegrees.Should().Be(1080);
        settings.WheelAtsCarList.Should().Be(VehicleClassifier.DefaultCars);
    }

    [Fact]
    public void Update_Off_NeverTouchesTheBase()
    {
        _settings.SteeringLockEnabled = false;

        Drive(Peterbilt);
        Drive(CrownVictoria);
        StopGame();
        _section.Close();

        _base.Reads.Should().Be(0);
        _base.Writes.Should().BeEmpty();
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 0);
    }

    [Fact]
    public void Update_Truck_AtTheTruckLock_OnlyReads()
    {
        Drive(Peterbilt);

        _base.Writes.Should().BeEmpty();
        _base.Reads.Should().Be(1);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Truck");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 1800);
    }

    [Fact]
    public void Update_Truck_BaseElsewhere_SetsTheTruckLock()
    {
        _base.BaseDegrees = 900;

        Drive(Peterbilt);

        _base.Writes.Should().Equal(1800);
    }

    [Fact]
    public void Update_TruckCarTruck_SwitchesTheLock()
    {
        Drive(Peterbilt);
        Drive(CrownVictoria);

        _base.Writes.Should().Equal(1080);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Car");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 1080);

        Drive(Peterbilt);
        Drive(Peterbilt); // the write runs in the background: Applied shows it from the next update

        _base.Writes.Should().Equal(1080, 1800);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Truck");
        _host.Properties.Should().Contain(VehicleSetupSection.Applied, 1800);
        _log.Should().Contain($"{CrownVictoria} is a car (Ats)");
    }

    [Fact]
    public void Update_EveryTick_AsksOnlyOnChange()
    {
        for (var i = 0; i < 100; i++)
        {
            Drive(CrownVictoria);
        }

        _base.Writes.Should().Equal(1080);
        _base.Reads.Should().Be(2); // the first update: read, write, read back
    }

    [Fact]
    public void Update_SameClass_AnotherVehicle_DoesNotAsk()
    {
        Drive(Peterbilt);
        Drive(Kenworth);
        Drive(CrownVictoria);
        Drive(Mustang);

        _base.Writes.Should().Equal(1080);
        _base.Reads.Should().Be(3);
    }

    [Fact]
    public void Update_NoVehicleId_KeepsTheClass()
    {
        Drive(CrownVictoria);
        Drive("");

        _base.Writes.Should().Equal(1080);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Car");
    }

    [Fact]
    public void Update_NoVehicleYet_AsksNothing()
    {
        Drive("");

        _base.Reads.Should().Be(0);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 0);
    }

    [Fact]
    public void Update_CarLockChangedInACar_SetsTheNewLock()
    {
        Drive(CrownVictoria);

        _settings.WheelAtsCars.LockDegrees = 900;
        Drive(CrownVictoria);

        _base.Writes.Should().Equal(1080, 900);
    }

    [Fact]
    public void Update_TruckLockChangedInACar_WritesNothing()
    {
        Drive(CrownVictoria);

        _settings.WheelAtsTrucks.LockDegrees = 1700;
        Drive(CrownVictoria);

        _base.Writes.Should().Equal(1080);
    }

    [Fact]
    public void Update_LocksOutOfRange_AreClamped()
    {
        _settings.WheelAtsCars.LockDegrees = 10;
        _settings.WheelAtsTrucks.LockDegrees = 5000;

        Drive(CrownVictoria);
        Drive(Peterbilt);

        _base.Writes.Should().Equal(90, 2000);
    }

    [Fact]
    public void Update_CarListChanged_AppliesOnTheNextUpdate()
    {
        Drive("vehicle.ford.ltl9000");
        _base.Writes.Should().BeEmpty();

        _settings.WheelAtsCarList = "ford";
        Drive("vehicle.ford.ltl9000");

        _base.Writes.Should().Equal(1080);
    }

    [Fact]
    public void GameStopped_InACar_PutsTheTruckLockBack()
    {
        Drive(CrownVictoria);

        StopGame();

        _base.Writes.Should().Equal(1080, 1800);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 0);
    }

    [Fact]
    public void GameStopped_EveryTick_PutsBackOnce()
    {
        Drive(CrownVictoria);

        for (var i = 0; i < 50; i++)
        {
            StopGame();
        }

        _base.Writes.Should().Equal(1080, 1800);
        _base.Reads.Should().Be(4); // the car's read and read back, then the truck's
    }

    [Fact]
    public void GameStopped_InATruck_WritesNothing()
    {
        Drive(Peterbilt);

        StopGame();

        _base.Writes.Should().BeEmpty();
    }

    [Fact]
    public void GameStopped_NextGameInACar_SetsTheCarLockAgain()
    {
        Drive(CrownVictoria);
        StopGame();

        Drive(CrownVictoria);

        _base.Writes.Should().Equal(1080, 1800, 1080);
    }

    [Fact]
    public void TurnedOffInACar_PutsTheTruckLockBack()
    {
        Drive(CrownVictoria);

        _settings.SteeringLockEnabled = false;
        Drive(CrownVictoria);
        Drive(CrownVictoria);

        _base.Writes.Should().Equal(1080, 1800);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
    }

    [Fact]
    public void Close_InACar_WritesTheTruckLock()
    {
        Drive(CrownVictoria);

        _section.Close();

        _base.Writes.Should().Equal(1080, 1800);
    }

    [Fact]
    public void Close_InATruck_WritesNothing()
    {
        Drive(Peterbilt);

        _section.Close();

        _base.Writes.Should().BeEmpty();
    }

    [Fact]
    public void SetCarAction_InATruck_HoldsUntilTheClassChanges()
    {
        Drive(Peterbilt);

        _host.RunAction(VehicleSetupSection.SetCarSteeringLock);
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();
        Drive(Peterbilt);
        Drive(Kenworth);

        _base.Writes.Should().Equal(1080);

        Drive(CrownVictoria); // the car lock already
        Drive(Peterbilt);

        _base.Writes.Should().Equal(1080, 1800);
    }

    [Fact]
    public void SetTruckAction_InACar_SetsTheTruckLock()
    {
        Drive(CrownVictoria);

        _host.RunAction(VehicleSetupSection.SetTruckSteeringLock);
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();

        _base.Writes.Should().Equal(1080, 1800);
    }

    [Fact]
    public void Actions_Off_DoNothing()
    {
        _settings.SteeringLockEnabled = false;

        _host.RunAction(VehicleSetupSection.SetCarSteeringLock);
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();

        _base.Reads.Should().Be(0);
        _base.Writes.Should().BeEmpty();
        _log.Should().ContainSingle(line => line.Contains("is off"));
    }

    [Fact]
    public void SetCarAction_ThenGameStopped_PutsTheTruckLockBack()
    {
        Drive(Peterbilt);
        _host.RunAction(VehicleSetupSection.SetCarSteeringLock);
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();

        StopGame();

        _base.Writes.Should().Equal(1080, 1800);
    }

    private void ForceFeedbackOnly()
    {
        _settings.SteeringLockEnabled = false;
        _settings.ForceFeedbackEnabled = true;
    }

    [Fact]
    public void ForceFeedback_TruckAtTheTruckSet_StepsNothing()
    {
        ForceFeedbackOnly();

        Drive(Peterbilt);

        _azom.Steps.Should().BeEmpty();
        _forceFeedback.Current.Should().Be(ForceFeedbackValues.TruckDefaults());
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Truck");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 0); // the lock is off
    }

    [Fact]
    public void ForceFeedback_TruckCarTruck_StepsOnlyWhatDiffers()
    {
        ForceFeedbackOnly();
        Drive(Peterbilt);

        Drive(CrownVictoria);

        _azom.Holds(ForceFeedbackValues.CarDefaults()).Should().BeTrue();
        _azom.Steps.Should().Equal("Damper++", "Damper+", "Friction+", "Spring++", "Spring++", "Spring++");

        Drive(Peterbilt);

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
        _azom.Steps.Should().HaveCount(12);
        _log.Should().Contain(line => line.Contains("force feedback Damper 35 -> 50, Friction 15 -> 20, Spring 0 -> 30"));
    }

    [Fact]
    public void ForceFeedback_EveryTick_AsksOnce()
    {
        ForceFeedbackOnly();

        for (var i = 0; i < 50; i++)
        {
            Drive(CrownVictoria);
        }

        _azom.Steps.Should().HaveCount(6);
    }

    [Fact]
    public void ForceFeedback_AfterACrashInACar_FirstTruckPutsTheTruckSetBack()
    {
        // SimHub stopped while in a car: AZOM saved its profile with the car values and puts them on the base at start.
        _azom.Set(ForceFeedbackValues.CarDefaults());
        ForceFeedbackOnly();

        Drive(Peterbilt);

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
    }

    [Fact]
    public void ForceFeedback_GameStoppedInACar_PutsTheTruckSetBack()
    {
        ForceFeedbackOnly();
        Drive(CrownVictoria);

        StopGame();

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
    }

    [Fact]
    public void ForceFeedback_GameStoppedInATruck_StepsNothing()
    {
        ForceFeedbackOnly();
        Drive(Peterbilt);

        StopGame();

        _azom.Steps.Should().BeEmpty();
    }

    [Fact]
    public void ForceFeedback_TurnedOffInACar_PutsTheTruckSetBack_TheLockStays()
    {
        _settings.ForceFeedbackEnabled = true;
        Drive(CrownVictoria);

        _settings.ForceFeedbackEnabled = false;
        Drive(CrownVictoria);

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
        _base.Writes.Should().Equal(1080);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Car");
    }

    [Fact]
    public void ForceFeedback_CloseInACar_PutsTheTruckSetBack()
    {
        ForceFeedbackOnly();
        Drive(CrownVictoria);

        _section.Close();

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
    }

    [Fact]
    public void ForceFeedback_CarSetEditedInACar_AppliesTheNewValue()
    {
        ForceFeedbackOnly();
        Drive(CrownVictoria);

        _settings.WheelAtsCars.ForceFeedback.Damper = 60;
        Drive(CrownVictoria);

        _azom["Damper"].Should().Be(60);
    }

    [Fact]
    public void ForceFeedback_AzomNotThere_StepsNothing()
    {
        ForceFeedbackOnly();
        _azom.Available = false;

        Drive(CrownVictoria);

        _azom.Steps.Should().BeEmpty();
        _log.Should().ContainSingle(line => line.Contains("AZOM is not running"));
    }

    [Fact]
    public void ForceFeedbackOnly_NeverTouchesTheLock()
    {
        ForceFeedbackOnly();

        Drive(CrownVictoria);
        StopGame();
        _section.Close();

        _base.Reads.Should().Be(0);
        _base.Writes.Should().BeEmpty();
    }

    [Fact]
    public void LockOnly_NeverTouchesTheForceFeedback()
    {
        Drive(CrownVictoria);
        StopGame();
        _section.Close();

        _azom.Steps.Should().BeEmpty();
    }

    [Fact]
    public void BothOn_CarSetsBoth()
    {
        _settings.ForceFeedbackEnabled = true;

        Drive(Peterbilt);
        Drive(CrownVictoria);

        _base.Writes.Should().Equal(1080);
        _azom.Holds(ForceFeedbackValues.CarDefaults()).Should().BeTrue();
    }

    [Fact]
    public void State_FollowsTheVehicleForTools()
    {
        _settings.ForceFeedbackEnabled = true;
        _section.State.Should().Be(VehicleSetupState.None);

        Drive(CrownVictoria);

        _section.State.Should().Be(new VehicleSetupState(CrownVictoria, VehicleClass.Car, 1080, VehicleClass.Car, TruckGame.Ats));
        _section.LockApplied.Should().Be(1080);

        StopGame();

        _section.State.Should().Be(VehicleSetupState.None);
    }

    [Fact]
    public void State_LockOnly_HasNoForceFeedbackSet()
    {
        Drive(Peterbilt);

        _section.State.Should().Be(new VehicleSetupState(Peterbilt, VehicleClass.Truck, 1800, VehicleClass.Unknown, TruckGame.Ats));
    }

    [Fact]
    public void Ets2_EveryVehicleIsATruck_TakesTheEts2Set()
    {
        _settings.WheelEts2Trucks.LockDegrees = 900;

        Drive(CrownVictoria, TruckGame.Ets2); // in the ATS car list, but ETS2 has no cars

        _base.Writes.Should().Equal(900);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "Truck");
        _host.Properties.Should().Contain(VehicleSetupSection.Target, 900);
        _section.State.Game.Should().Be(TruckGame.Ets2);
    }

    [Fact]
    public void GameChange_TakesTheOtherGamesTruckSet()
    {
        _settings.WheelEts2Trucks.LockDegrees = 900;

        Drive(Peterbilt);
        StopGame();
        Drive(Scania, TruckGame.Ets2);
        StopGame();
        Drive(Peterbilt);

        _base.Writes.Should().Equal(900, 1800);
    }

    [Fact]
    public void GameChange_WithoutAStop_TakesTheNewGamesSet()
    {
        _settings.WheelEts2Trucks.LockDegrees = 900;

        Drive(CrownVictoria);
        Drive(Scania, TruckGame.Ets2);

        _base.Writes.Should().Equal(1080, 900);
        _log.Should().Contain($"{Scania} is a truck (Ets2)");
    }

    [Fact]
    public void GameStopped_PutsTheGamesOwnTruckSetBack()
    {
        _settings.WheelEts2Trucks.LockDegrees = 900;
        _settings.WheelAtsTrucks.LockDegrees = 1600;

        Drive(Peterbilt);
        Drive(CrownVictoria);
        StopGame();

        _base.Writes.Should().Equal(1600, 1080, 1600);
    }

    [Fact]
    public void Close_AfterEts2_LeavesTheEts2TruckLock()
    {
        _settings.WheelEts2Trucks.LockDegrees = 900;
        Drive(Scania, TruckGame.Ets2);

        _section.Close();

        _base.Writes.Should().Equal(900);
    }

    [Fact]
    public void Update_UnknownGame_AsksNothing()
    {
        Drive(Peterbilt, TruckGame.Unknown);

        _base.Reads.Should().Be(0);
        _host.Properties.Should().Contain(VehicleSetupSection.VehicleClassProperty, "");
        _section.State.Should().Be(VehicleSetupState.None);
    }

    [Fact]
    public void SetCarAction_InEts2_SetsNothing()
    {
        Drive(Scania, TruckGame.Ets2);

        _host.RunAction(VehicleSetupSection.SetCarSteeringLock);
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();

        _base.Writes.Should().BeEmpty();
        _log.Should().Contain($"{VehicleSetupSection.SetCarSteeringLock}: Ets2 has no car lock; nothing set");
    }

    [Fact]
    public void Actions_BeforeAnyGame_SetNothing()
    {
        _host.RunAction(VehicleSetupSection.SetTruckSteeringLock);
        _applier.WaitIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();

        _base.Reads.Should().Be(0);
        _log.Should().Contain($"{VehicleSetupSection.SetTruckSteeringLock}: no game has run yet; nothing set");
    }

    [Fact]
    public void ForceFeedback_Ets2_TakesTheEts2Set()
    {
        ForceFeedbackOnly();
        _settings.WheelEts2Trucks.ForceFeedback.Damper = 50;

        Drive(Scania, TruckGame.Ets2);

        _azom["Damper"].Should().Be(50);
        _azom.Holds(ForceFeedbackValues.TruckDefaults() with { Damper = 50 }).Should().BeTrue();
    }

    [Fact]
    public void SetFor_PicksTheColumn()
    {
        VehicleSetupSection.SetFor(_settings, TruckGame.Ets2, VehicleClass.Truck).Should().BeSameAs(_settings.WheelEts2Trucks);
        VehicleSetupSection.SetFor(_settings, TruckGame.Ats, VehicleClass.Truck).Should().BeSameAs(_settings.WheelAtsTrucks);
        VehicleSetupSection.SetFor(_settings, TruckGame.Ats, VehicleClass.Car).Should().BeSameAs(_settings.WheelAtsCars);
        VehicleSetupSection.SetFor(_settings, TruckGame.Ets2, VehicleClass.Car).Should().BeNull();
        VehicleSetupSection.SetFor(_settings, TruckGame.Unknown, VehicleClass.Truck).Should().BeNull();
        VehicleSetupSection.SetFor(_settings, TruckGame.Ats, VehicleClass.Unknown).Should().BeNull();
    }
}
