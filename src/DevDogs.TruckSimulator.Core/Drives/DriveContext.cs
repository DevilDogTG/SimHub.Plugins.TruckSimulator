using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.TruckSimulator.Core.GameConfig;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// The game profile a drive belongs to.
/// </summary>
/// <param name="Name">The name the game shows.</param>
/// <param name="Storage">Where the profile is stored.</param>
/// <param name="Folder">The profile's folder, or <see langword="null"/> when it was not found.</param>
public sealed record DriveProfile(
    string Name,
    ProfileStorage Storage,
    string? Folder)
{
    /// <summary>
    /// Whether another reading names the same profile: the watcher makes a new object after every loading screen, and learns the
    /// storage and the folder a moment later than the name.
    /// </summary>
    /// <param name="other">The other reading.</param>
    /// <returns><see langword="true"/> when nothing known of one speaks against the other.</returns>
    public bool IsSame(DriveProfile other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal)
        && (Storage == other.Storage || Storage == ProfileStorage.Unknown || other.Storage == ProfileStorage.Unknown);

    /// <summary>
    /// Whether another reading has the same folder, or one of the two is not known.
    /// </summary>
    /// <param name="other">The other reading.</param>
    /// <returns><see langword="true"/> when the folders are not known to differ.</returns>
    public bool IsSameFolder(DriveProfile other) =>
        Folder is null || other.Folder is null || string.Equals(Folder, other.Folder, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The truck of a drive: what does not change while it drives.
/// </summary>
public sealed record DriveTruck
{
    /// <summary>Gets the game's id, for example <c>vehicle.scania.r_2016</c>.</summary>
    public string Id { get; init; } = "";

    /// <summary>Gets the brand's name.</summary>
    public string Brand { get; init; } = "";

    /// <summary>Gets the model's name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Gets the number of wheels.</summary>
    public int WheelCount { get; init; }

    /// <summary>Gets each wheel's radius, in metres.</summary>
    public IReadOnlyList<float> WheelRadius { get; init; } = [];

    /// <summary>Gets whether each wheel is driven.</summary>
    public IReadOnlyList<bool> WheelPowered { get; init; } = [];

    /// <summary>Gets whether each wheel steers.</summary>
    public IReadOnlyList<bool> WheelSteerable { get; init; } = [];

    /// <summary>Gets whether each wheel can be lifted.</summary>
    public IReadOnlyList<bool> WheelLiftable { get; init; } = [];

    /// <summary>Gets the forward gears' ratios.</summary>
    public IReadOnlyList<float> ForwardRatios { get; init; } = [];

    /// <summary>Gets the reverse gears' ratios.</summary>
    public IReadOnlyList<float> ReverseRatios { get; init; } = [];

    /// <summary>Gets the axle's ratio.</summary>
    public float DifferentialRatio { get; init; }

    /// <summary>Gets the number of retarder steps; 0 without a retarder.</summary>
    public int RetarderSteps { get; init; }

    /// <summary>Gets the engine's top speed, rpm.</summary>
    public float RpmMax { get; init; }

    /// <summary>
    /// Gets the licence plate, empty when not known. It tells two trucks of one model apart, and is never written to a file.
    /// </summary>
    public string LicensePlate { get; init; } = "";

    /// <summary>
    /// Gets a value indicating whether the game has filled the truck's values: while it loads a truck they can be empty.
    /// </summary>
    public bool IsComplete => WheelCount > 0 && RpmMax > 0;

    /// <summary>
    /// Whether another reading of the same truck has the same wheels, gearbox, axle, retarder and engine, so the values
    /// recorded for it still hold.
    /// </summary>
    /// <param name="other">The other reading.</param>
    /// <returns><see langword="true"/> when nothing was changed.</returns>
    public bool SameParts(DriveTruck other) =>
        WheelCount == other.WheelCount
        && RetarderSteps == other.RetarderSteps
        && Near(RpmMax, other.RpmMax)
        && Near(DifferentialRatio, other.DifferentialRatio)
        && Near(WheelRadius, other.WheelRadius)
        && Near(ForwardRatios, other.ForwardRatios)
        && Near(ReverseRatios, other.ReverseRatios)
        && WheelPowered.SequenceEqual(other.WheelPowered)
        && WheelSteerable.SequenceEqual(other.WheelSteerable)
        && WheelLiftable.SequenceEqual(other.WheelLiftable);

    private static bool Near(
        float a,
        float b) => Math.Abs(a - b) < 0.0005f;

    private static bool Near(
        IReadOnlyList<float> a,
        IReadOnlyList<float> b) => a.Count == b.Count && a.Zip(b, Near).All(same => same);
}

/// <summary>
/// A trailer coupled to the truck.
/// </summary>
/// <param name="Number">Its place behind the truck, from 1.</param>
/// <param name="Id">The game's id.</param>
/// <param name="Brand">The brand's name.</param>
/// <param name="BodyType">The game's body type, for example <c>curtainside</c>.</param>
/// <param name="ChainType">The game's chain type, for example <c>single</c> or <c>double</c>.</param>
/// <param name="WheelCount">The number of wheels.</param>
public sealed record DriveTrailer(
    int Number,
    string Id,
    string Brand,
    string BodyType,
    string ChainType,
    int WheelCount);

/// <summary>
/// The cargo of the job.
/// </summary>
/// <param name="Name">The name the game shows.</param>
/// <param name="MassKg">Its mass, in kg.</param>
/// <param name="Loaded">Whether it is loaded.</param>
public sealed record DriveCargo(
    string Name,
    double MassKg,
    bool? Loaded);

/// <summary>
/// How worn a truck is, 0 (not at all) to 1. The game gives one value for all the wheels.
/// </summary>
/// <param name="Engine">The engine.</param>
/// <param name="Transmission">The gearbox.</param>
/// <param name="Cab">The cab.</param>
/// <param name="Chassis">The chassis.</param>
/// <param name="Wheels">The wheels, their average.</param>
public sealed record DriveTruckWear(
    [property: JsonProperty("engine")] double? Engine,
    [property: JsonProperty("transmission")] double? Transmission,
    [property: JsonProperty("cab")] double? Cab,
    [property: JsonProperty("chassis")] double? Chassis,
    [property: JsonProperty("wheels")] double? Wheels);

/// <summary>
/// How worn a trailer is and how damaged its cargo, 0 (not at all) to 1.
/// </summary>
/// <param name="Body">The body.</param>
/// <param name="Chassis">The chassis.</param>
/// <param name="Wheels">The wheels, their average.</param>
/// <param name="Cargo">The cargo's damage.</param>
public sealed record DriveTrailerWear(
    [property: JsonProperty("body")] double? Body,
    [property: JsonProperty("chassis")] double? Chassis,
    [property: JsonProperty("wheels")] double? Wheels,
    [property: JsonProperty("cargo")] double? Cargo);

/// <summary>
/// The wear read at one moment.
/// </summary>
/// <param name="Truck">The truck's, or <see langword="null"/> when not known.</param>
/// <param name="Trailers">Each coupled trailer's, by its <see cref="DriveTrailer.Number"/>.</param>
public sealed record DriveWear(
    DriveTruckWear? Truck,
    IReadOnlyList<(int Number, DriveTrailerWear Wear)> Trailers);
