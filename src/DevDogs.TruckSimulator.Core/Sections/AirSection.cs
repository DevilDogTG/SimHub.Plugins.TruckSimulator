using System;
using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// The air tank of the truck driven (docs/adr/ADR-0017): its full pressure as learned in play and kept across SimHub
/// restarts, else the game's own default tank, and whether the vehicle has air at all. The SCS telemetry has no tank
/// maximum, so a dashboard's air gauge can scale to <see cref="TankMax"/>.
/// </summary>
/// <param name="settings">Supplies the ATS car list (cars have no air).</param>
/// <param name="memory">The learned values, shared by every instance.</param>
public sealed class AirSection(
    PluginSettings settings,
    AirTankMemory memory) : ITelemetrySection
{
    /// <summary>Property: the truck model's full air pressure, in psi: learned in play, else the game's default tank. Never 0.</summary>
    public const string TankMax = "Air.TankMax";

    /// <summary>Property: the vehicle has an air system; false for an ATS car, true while the vehicle is unknown.</summary>
    public const string HasAir = "Air.HasAir";

    private readonly VehicleClassifier _classifier = new();
    private readonly AirTankLearner _learner = new(memory);

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        host.AddProperty(TankMax, AirTankMemory.Ets2DefaultPsi);
        host.AddProperty(HasAir, true);
    }

    /// <summary>
    /// Learns from the update's air pressure and publishes the truck's tank.
    /// </summary>
    /// <inheritdoc />
    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        var game = telemetry.Game;
        var id = telemetry.Truck.Id;
        var hasAir = !(game == TruckGame.Ats && _classifier.Classify(id, settings.WheelAtsCarList) == VehicleClass.Car);
        _learner.Observe(game, id, hasAir, telemetry.Truck.EngineEnabled, telemetry.Truck.AirPressure, telemetry.Sdk.Timestamp);
        output.SetProperty(TankMax, hasAir ? memory.TankMax(game, id) : AirTankMemory.DefaultPsi(game));
        output.SetProperty(HasAir, hasAir);
    }
}
