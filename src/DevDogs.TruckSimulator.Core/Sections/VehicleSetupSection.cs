using System;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// Sets up a MOZA wheel base for the vehicle the player drives (docs/adr/ADR-0016): the steering lock, through the
/// PitHouse-compatible UDP control, and the force feedback, through AZOM's step actions, from the set for the game and
/// the vehicle: ETS2 trucks, ATS trucks or ATS cars. An ATS car is a vehicle in the ATS car list (the Road Trip cars unless
/// changed); any other vehicle is a truck, and every ETS2 vehicle is. Each part has its own setting, off by default. A part
/// is asked for when the game, the vehicle's class or its set change, never per update, and the last game's truck values
/// are put back when the game stops, when its setting is turned off and when SimHub closes (<see cref="Close"/>).
/// </summary>
/// <param name="settings">Supplies the settings.</param>
/// <param name="steeringLock">Writes the steering lock.</param>
/// <param name="forceFeedback">Sets the force feedback.</param>
/// <param name="log">Receives a line when the vehicle's class changes.</param>
public sealed class VehicleSetupSection(
    PluginSettings settings,
    SteeringLockApplier steeringLock,
    ForceFeedbackApplier forceFeedback,
    Action<string> log) : ITelemetrySection
{
    /// <summary>Property: what the player drives, <c>Truck</c> or <c>Car</c>; empty when both parts are off or not known yet.</summary>
    public const string VehicleClassProperty = "SteeringLock.VehicleClass";

    /// <summary>Property: the steering lock for the vehicle driven, in degrees lock to lock; 0 when off or not known yet.</summary>
    public const string Target = "SteeringLock.Target";

    /// <summary>Property: the wheel base's lock as last read or written, in degrees; 0 when not known.</summary>
    public const string Applied = "SteeringLock.Applied";

    /// <summary>Action: sets the truck lock now; the next change of vehicle class sets the lock for that class.</summary>
    public const string SetTruckSteeringLock = "SetTruckSteeringLock";

    /// <summary>Action: sets the car lock now; the next change of vehicle class sets the lock for that class.</summary>
    public const string SetCarSteeringLock = "SetCarSteeringLock";

    /// <summary>The lowest lock written, in degrees (AZOM's lowest).</summary>
    public const int MinimumDegrees = 90;

    /// <summary>The highest lock written, in degrees (AZOM's highest).</summary>
    public const int MaximumDegrees = 2000;

    private readonly VehicleClassifier _classifier = new();
    private volatile TruckGame _game = TruckGame.Unknown;
    private string _vehicleId = "";
    private VehicleClass _class = VehicleClass.Unknown;
    private int? _lockAsked;
    private ForceFeedbackValues? _forceFeedbackAsked;
    private bool _lockActive;
    private bool _forceFeedbackActive;
    private volatile VehicleSetupState _state = VehicleSetupState.None;

    /// <summary>Gets what the section knows now, for tools on other threads (the wheel data, the plugin page).</summary>
    public VehicleSetupState State => _state;

    /// <summary>Gets the base's lock as last read or written; <see langword="null"/> when not known.</summary>
    public int? LockApplied => steeringLock.Current;

    /// <summary>
    /// Keeps a lock within what the UDP control accepts.
    /// </summary>
    /// <param name="degrees">The lock asked for.</param>
    /// <returns>The lock within <see cref="MinimumDegrees"/>..<see cref="MaximumDegrees"/>.</returns>
    public static int Clamp(int degrees) => Math.Max(MinimumDegrees, Math.Min(MaximumDegrees, degrees));

    /// <summary>
    /// Picks the settings' set for a game and a vehicle class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="game">The game.</param>
    /// <param name="vehicleClass">What the vehicle is.</param>
    /// <returns>The set; <see langword="null"/> for an unknown game or class, and for cars in ETS2.</returns>
    public static WheelSet? SetFor(
        PluginSettings settings,
        TruckGame game,
        VehicleClass vehicleClass) => (game, vehicleClass) switch
    {
        (TruckGame.Ets2, VehicleClass.Truck) => settings.WheelEts2Trucks,
        (TruckGame.Ats, VehicleClass.Truck) => settings.WheelAtsTrucks,
        (TruckGame.Ats, VehicleClass.Car) => settings.WheelAtsCars,
        _ => null,
    };

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        host.AddProperty(VehicleClassProperty, "");
        host.AddProperty(Target, 0);
        host.AddProperty(Applied, 0);
        host.AddAction(SetTruckSteeringLock, _ => SetLockNow(VehicleClass.Truck, SetTruckSteeringLock));
        host.AddAction(SetCarSteeringLock, _ => SetLockNow(VehicleClass.Car, SetCarSteeringLock));
    }

    /// <summary>
    /// Works out the vehicle's class and asks for its lock and force feedback when what is wanted changed.
    /// </summary>
    /// <inheritdoc />
    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        var lockOn = settings.SteeringLockEnabled;
        var forceFeedbackOn = settings.ForceFeedbackEnabled;
        if (!lockOn)
        {
            DeactivateLock("steering lock per vehicle turned off");
        }

        if (!forceFeedbackOn)
        {
            DeactivateForceFeedback("force feedback per vehicle turned off");
        }

        if (!lockOn && !forceFeedbackOn)
        {
            ForgetVehicle();
            Publish(output);
            return;
        }

        _lockActive |= lockOn;
        _forceFeedbackActive |= forceFeedbackOn;
        if (telemetry.Game != TruckGame.Unknown && telemetry.Game != _game)
        {
            _game = telemetry.Game;
            ForgetVehicle();
        }

        var id = telemetry.Truck.Id ?? "";
        var found = _game == TruckGame.Unknown
            ? VehicleClass.Unknown
            : _classifier.Classify(id, _game == TruckGame.Ats ? settings.WheelAtsCarList : "");
        if (found != VehicleClass.Unknown && (found != _class || !string.Equals(id, _vehicleId, StringComparison.Ordinal)))
        {
            if (found != _class)
            {
                log($"{id} is a {Name(found)} ({_game})");
            }

            _class = found;
            _vehicleId = id;
        }

        if (SetFor(settings, _game, _class) is { } set)
        {
            var reason = $"{_vehicleId} ({Name(_class)}, {_game})";
            if (lockOn)
            {
                var wanted = Clamp(set.LockDegrees);
                if (wanted != _lockAsked)
                {
                    _lockAsked = wanted;
                    steeringLock.Request(wanted, reason);
                }
            }

            if (forceFeedbackOn)
            {
                var wanted = set.ForceFeedback.Copy();
                if (wanted != _forceFeedbackAsked)
                {
                    _forceFeedbackAsked = wanted;
                    forceFeedback.Request(wanted, reason);
                }
            }
        }

        Publish(output);
    }

    /// <summary>
    /// Puts the game's truck values back once it has stopped. Call on every update without a running game; only the first
    /// after a game does anything.
    /// </summary>
    /// <param name="output">Receives the properties.</param>
    public void GameStopped(ISectionOutput output)
    {
        if (!_lockActive && !_forceFeedbackActive)
        {
            return;
        }

        DeactivateLock("the game stopped");
        DeactivateForceFeedback("the game stopped");
        ForgetVehicle();
        Publish(output);
    }

    /// <summary>
    /// Puts the last game's truck values back at once where this plugin changed them, and stops. For when SimHub closes.
    /// </summary>
    public void Close()
    {
        var trucks = SetFor(settings, _game, VehicleClass.Truck);
        steeringLock.Close(trucks is null ? null : Clamp(trucks.LockDegrees), "SimHub is closing");
        forceFeedback.Close(trucks?.ForceFeedback.Copy(), "SimHub is closing");
    }

    private static string Name(VehicleClass vehicleClass) => vehicleClass == VehicleClass.Car ? "car" : "truck";

    private void SetLockNow(
        VehicleClass vehicleClass,
        string action)
    {
        if (!settings.SteeringLockEnabled)
        {
            log($"{action}: steering lock per vehicle is off in the plugin's settings; nothing set");
            return;
        }

        var game = _game;
        if (SetFor(settings, game, vehicleClass) is not { } set)
        {
            log(game == TruckGame.Unknown
                ? $"{action}: no game has run yet; nothing set"
                : $"{action}: {game} has no {Name(vehicleClass)} lock; nothing set");
            return;
        }

        steeringLock.Request(Clamp(set.LockDegrees), action);
    }

    private void DeactivateLock(string reason)
    {
        if (!_lockActive)
        {
            return;
        }

        _lockActive = false;
        _lockAsked = null;
        if (SetFor(settings, _game, VehicleClass.Truck) is { } trucks)
        {
            steeringLock.Restore(Clamp(trucks.LockDegrees), reason);
        }
    }

    private void DeactivateForceFeedback(string reason)
    {
        if (!_forceFeedbackActive)
        {
            return;
        }

        _forceFeedbackActive = false;
        _forceFeedbackAsked = null;
        if (SetFor(settings, _game, VehicleClass.Truck) is { } trucks)
        {
            forceFeedback.Restore(trucks.ForceFeedback.Copy(), reason);
        }
    }

    private void ForgetVehicle()
    {
        _class = VehicleClass.Unknown;
        _vehicleId = "";
    }

    private void Publish(ISectionOutput output)
    {
        var set = _lockActive || _forceFeedbackActive ? SetFor(settings, _game, _class) : null;
        var known = set is not null;
        var target = set is not null && _lockActive ? Clamp(set.LockDegrees) : 0;
        output.SetProperty(VehicleClassProperty, known ? _class.ToString() : "");
        output.SetProperty(Target, target);
        output.SetProperty(Applied, steeringLock.Current ?? 0);

        var state = _state;
        var vehicleClass = known ? _class : VehicleClass.Unknown;
        var forceFeedbackClass = known && _forceFeedbackActive ? _class : VehicleClass.Unknown;
        var game = known ? _game : TruckGame.Unknown;
        if (state.Class != vehicleClass || state.LockTarget != target || state.ForceFeedbackClass != forceFeedbackClass
            || state.Game != game || !string.Equals(state.VehicleId, _vehicleId, StringComparison.Ordinal))
        {
            _state = new VehicleSetupState(_vehicleId, vehicleClass, target, forceFeedbackClass, game);
        }
    }
}
