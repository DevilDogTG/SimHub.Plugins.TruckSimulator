using System;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// Sets a MOZA wheel base's steering lock for the vehicle the player drives: the truck lock in a truck, the car lock in
/// a car (an ATS Road Trip car, or any vehicle in the car list), through the PitHouse-compatible UDP control
/// (docs/adr/ADR-0016). Off unless the "Steering lock" setting is on. The lock is asked for when the vehicle's class
/// or the setting changes, never per update, and the truck lock is put back when the game stops, when the setting is
/// turned off and when SimHub closes (<see cref="Close"/>).
/// </summary>
/// <param name="settings">Supplies the steering lock settings.</param>
/// <param name="applier">Writes the lock to the wheel base.</param>
/// <param name="log">Receives a line when the vehicle's class changes.</param>
public sealed class SteeringLockSection(
    PluginSettings settings,
    SteeringLockApplier applier,
    Action<string> log) : ITelemetrySection
{
    /// <summary>Property: what the player drives, <c>Truck</c> or <c>Car</c>; empty when off or not known yet.</summary>
    public const string VehicleClassProperty = "SteeringLock.VehicleClass";

    /// <summary>Property: the lock for the vehicle driven, in degrees lock to lock; 0 when off or not known yet.</summary>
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
    private int? _asked;
    private bool _active;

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
        host.AddAction(SetTruckSteeringLock, _ => SetNow(TruckDegrees, SetTruckSteeringLock));
        host.AddAction(SetCarSteeringLock, _ => SetNow(CarDegrees, SetCarSteeringLock));
    }

    /// <summary>
    /// Works out the vehicle's class and asks for its lock when the lock wanted changed.
    /// </summary>
    /// <inheritdoc />
    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        if (!settings.SteeringLockEnabled)
        {
            Deactivate("steering lock per vehicle turned off");
            Publish(output);
            return;
        }

        _active = true;
        var id = telemetry.Truck.Id ?? "";
        var found = _classifier.Classify(id, settings.SteeringLockCars);
        if (found != VehicleClass.Unknown && (found != _class || !string.Equals(id, _vehicleId, StringComparison.Ordinal)))
        {
            if (found != _class)
            {
                log($"{id} is a {(found == VehicleClass.Car ? "car" : "truck")}");
            }

            _class = found;
            _vehicleId = id;
        }

        if (_class != VehicleClass.Unknown)
        {
            var wanted = _class == VehicleClass.Car ? CarDegrees : TruckDegrees;
            if (wanted != _asked)
            {
                _asked = wanted;
                applier.Request(wanted, $"{_vehicleId} ({(_class == VehicleClass.Car ? "car" : "truck")})");
            }
        }

        Publish(output);
    }

    /// <summary>
    /// Puts the truck lock back once the game has stopped. Call on every update without a running game; only the first
    /// after a game does anything.
    /// </summary>
    /// <param name="output">Receives the properties.</param>
    public void GameStopped(ISectionOutput output)
    {
        if (!_active)
        {
            return;
        }

        Deactivate("the game stopped");
        Publish(output);
    }

    /// <summary>
    /// Puts the truck lock back at once when this plugin has changed it, and stops writing. For when SimHub closes.
    /// </summary>
    public void Close() => applier.Close(TruckDegrees, "SimHub is closing");

    private void SetNow(
        int degrees,
        string action)
    {
        if (!settings.SteeringLockEnabled)
        {
            log($"{action}: steering lock per vehicle is off in the plugin's settings; nothing set");
            return;
        }

        applier.Request(degrees, action);
    }

    private void Deactivate(string reason)
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        _class = VehicleClass.Unknown;
        _vehicleId = "";
        _asked = null;
        applier.Restore(TruckDegrees, reason);
    }

    private void Publish(ISectionOutput output)
    {
        var known = _active && _class != VehicleClass.Unknown;
        output.SetProperty(VehicleClassProperty, known ? _class.ToString() : "");
        output.SetProperty(Target, known ? (_class == VehicleClass.Car ? CarDegrees : TruckDegrees) : 0);
        output.SetProperty(Applied, applier.Current ?? 0);
    }
}
