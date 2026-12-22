using System;
using System.Threading;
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
    private AirTank? _driven;

    /// <summary>
    /// Gets the truck model driven at the last update and its published tank, for the plugin page's table; <see langword="null"/>
    /// when the vehicle has no air or no id. Safe to read from any thread.
    /// </summary>
    public AirTank? Driven => Volatile.Read(ref _driven);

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
        var tankMax = hasAir ? memory.TankMax(game, id) : AirTankMemory.DefaultPsi(game);
        output.SetProperty(TankMax, tankMax);
        output.SetProperty(HasAir, hasAir);
        Remember(game, hasAir ? AirTankMemory.Model(id) : "", tankMax);
    }

    private void Remember(
        TruckGame game,
        string model,
        double tankMax)
    {
        var driven = Volatile.Read(ref _driven);
        if (game == TruckGame.Unknown || model.Length == 0)
        {
            Volatile.Write(ref _driven, null);
        }
        else if (driven is null || driven.Game != game || !string.Equals(driven.Model, model, StringComparison.Ordinal) || driven.Psi != tankMax)
        {
            Volatile.Write(ref _driven, new AirTank(game, model, tankMax));
        }
    }
}
