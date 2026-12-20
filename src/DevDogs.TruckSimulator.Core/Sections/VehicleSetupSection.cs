using System;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// Sets up a MOZA wheel base for the vehicle the player drives (docs/adr/ADR-0016): the truck or car steering lock,
/// through the PitHouse-compatible UDP control, and the truck or car force feedback set, through AZOM's step actions.
/// A car is a vehicle in the car list (the ATS Road Trip cars unless changed); any other is a truck. Each part has its own
/// setting, off by default. A part is asked for when the vehicle's class or its settings change, never per update, and
/// the truck values are put back when the game stops, when its setting is turned off and when SimHub closes
/// (<see cref="Close"/>).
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
    private string _vehicleId = "";
    private VehicleClass _class = VehicleClass.Unknown;
    private int? _lockAsked;
    private ForceFeedbackValues? _forceFeedbackAsked;
    private bool _lockActive;
    private bool _forceFeedbackActive;
    private volatile VehicleSetupState _state = VehicleSetupState.None;

    /// <summary>Gets what the section knows now, for tools on other threads (the wheel data).</summary>
    public VehicleSetupState State => _state;

    /// <summary>Gets the base's lock as last read or written; <see langword="null"/> when not known.</summary>
    public int? LockApplied => steeringLock.Current;

    /// <summary>Gets the truck lock from the settings, within <see cref="MinimumDegrees"/>..<see cref="MaximumDegrees"/>.</summary>
    public int TruckDegrees => Clamp(settings.SteeringLockTruckDegrees);

    /// <summary>Gets the car lock from the settings, within <see cref="MinimumDegrees"/>..<see cref="MaximumDegrees"/>.</summary>
    public int CarDegrees => Clamp(settings.SteeringLockCarDegrees);

    /// <summary>
    /// Keeps a lock within what the UDP control accepts.
    /// </summary>
    /// <param name="degrees">The lock asked for.</param>
    /// <returns>The lock within <see cref="MinimumDegrees"/>..<see cref="MaximumDegrees"/>.</returns>
    public static int Clamp(int degrees) => Math.Max(MinimumDegrees, Math.Min(MaximumDegrees, degrees));

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        host.AddProperty(VehicleClassProperty, "");
        host.AddProperty(Target, 0);
        host.AddProperty(Applied, 0);
        host.AddAction(SetTruckSteeringLock, _ => SetLockNow(TruckDegrees, SetTruckSteeringLock));
        host.AddAction(SetCarSteeringLock, _ => SetLockNow(CarDegrees, SetCarSteeringLock));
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
        var id = telemetry.Truck.Id ?? "";
        var found = _classifier.Classify(id, settings.SteeringLockCars);
        if (found != VehicleClass.Unknown && (found != _class || !string.Equals(id, _vehicleId, StringComparison.Ordinal)))
        {
            if (found != _class)
            {
                log($"{id} is a {Name(found)}");
            }

            _class = found;
            _vehicleId = id;
        }

        if (_class != VehicleClass.Unknown)
        {
            var reason = $"{_vehicleId} ({Name(_class)})";
            if (lockOn)
            {
                var wanted = _class == VehicleClass.Car ? CarDegrees : TruckDegrees;
                if (wanted != _lockAsked)
                {
                    _lockAsked = wanted;
                    steeringLock.Request(wanted, reason);
                }
            }

            if (forceFeedbackOn)
            {
                var wanted = (_class == VehicleClass.Car ? settings.CarForceFeedback : settings.TruckForceFeedback).Copy();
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
    /// Puts the truck values back once the game has stopped. Call on every update without a running game; only the first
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
    /// Puts the truck values back at once where this plugin changed them, and stops. For when SimHub closes.
    /// </summary>
    public void Close()
    {
        steeringLock.Close(TruckDegrees, "SimHub is closing");
        forceFeedback.Close(settings.TruckForceFeedback.Copy(), "SimHub is closing");
    }

    private static string Name(VehicleClass vehicleClass) => vehicleClass == VehicleClass.Car ? "car" : "truck";

    private void SetLockNow(
        int degrees,
        string action)
    {
        if (!settings.SteeringLockEnabled)
        {
            log($"{action}: steering lock per vehicle is off in the plugin's settings; nothing set");
            return;
        }

        steeringLock.Request(degrees, action);
    }

    private void DeactivateLock(string reason)
    {
        if (!_lockActive)
        {
            return;
        }

        _lockActive = false;
        _lockAsked = null;
        steeringLock.Restore(TruckDegrees, reason);
    }

    private void DeactivateForceFeedback(string reason)
    {
        if (!_forceFeedbackActive)
        {
            return;
        }

        _forceFeedbackActive = false;
        _forceFeedbackAsked = null;
        forceFeedback.Restore(settings.TruckForceFeedback.Copy(), reason);
    }

    private void ForgetVehicle()
    {
        _class = VehicleClass.Unknown;
        _vehicleId = "";
    }

    private void Publish(ISectionOutput output)
    {
        var known = (_lockActive || _forceFeedbackActive) && _class != VehicleClass.Unknown;
        var target = known && _lockActive ? (_class == VehicleClass.Car ? CarDegrees : TruckDegrees) : 0;
        output.SetProperty(VehicleClassProperty, known ? _class.ToString() : "");
        output.SetProperty(Target, target);
        output.SetProperty(Applied, steeringLock.Current ?? 0);

        var state = _state;
        var vehicleClass = known ? _class : VehicleClass.Unknown;
        var forceFeedbackClass = known && _forceFeedbackActive ? _class : VehicleClass.Unknown;
        if (state.Class != vehicleClass || state.LockTarget != target || state.ForceFeedbackClass != forceFeedbackClass
            || !string.Equals(state.VehicleId, _vehicleId, StringComparison.Ordinal))
        {
            _state = new VehicleSetupState(_vehicleId, vehicleClass, target, forceFeedbackClass);
        }
    }
}
