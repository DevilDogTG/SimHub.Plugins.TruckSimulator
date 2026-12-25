using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Why a drive ended, as its information file says it.
/// </summary>
public static class DriveEnds
{
    /// <summary>The game closed.</summary>
    public const string GameClosed = "game-closed";

    /// <summary>The game still runs but sent nothing for a long time.</summary>
    public const string NoData = "no-data";

    /// <summary>Another game profile was loaded.</summary>
    public const string ProfileChanged = "profile-changed";

    /// <summary>Another truck, or the same one with other wheels, gearbox, axle, engine, cab, chassis or tyres.</summary>
    public const string TruckChanged = "truck-changed";

    /// <summary>A game option in <see cref="DriveSurroundings.OptionNames"/> has another value.</summary>
    public const string OptionsChanged = "options-changed";

    /// <summary>The profile runs with other mods, another load order or another version of a mod.</summary>
    public const string ModsChanged = "mods-changed";

    /// <summary>The player asked for a new drive.</summary>
    public const string NewDrive = "new-drive";

    /// <summary>The drive history was switched off.</summary>
    public const string SwitchedOff = "switched-off";

    /// <summary>SimHub closed, or loaded the plugin again.</summary>
    public const string SimHubClosed = "simhub-closed";

    /// <summary>The file could not be written any more.</summary>
    public const string WriteFailed = "write-failed";

    /// <summary>SimHub or the PC stopped in the middle; closed at the next start.</summary>
    public const string Interrupted = "interrupted";
}

/// <summary>
/// A drive's information file (docs/adr/ADR-0018), format 1. A value not known is <c>null</c>. Fields may be added, never
/// renamed or dropped: tools read them by name.
/// </summary>
public sealed class DriveDetails
{
    /// <summary>What <see cref="Format"/> says in a file of this format.</summary>
    public const string FormatName = "ddtruck-drive";

    /// <summary>The format's version written.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Gets or sets the format's name, <see cref="FormatName"/>.</summary>
    [JsonProperty("format")]
    public string? Format { get; set; }

    /// <summary>Gets or sets the format's version.</summary>
    [JsonProperty("version")]
    public int Version { get; set; }

    /// <summary>Gets or sets the plugin version that recorded the drive.</summary>
    [JsonProperty("pluginVersion")]
    public string? PluginVersion { get; set; }

    /// <summary>Gets or sets the game, <c>ETS2</c> or <c>ATS</c>.</summary>
    [JsonProperty("game")]
    public string? Game { get; set; }

    /// <summary>Gets or sets the game's version.</summary>
    [JsonProperty("gameVersion")]
    public string? GameVersion { get; set; }

    /// <summary>Gets or sets the profile.</summary>
    [JsonProperty("profile")]
    public DriveInfoProfile? Profile { get; set; }

    /// <summary>Gets or sets when the drive started, UTC.</summary>
    [JsonProperty("startedAt")]
    public DateTime? StartedAt { get; set; }

    /// <summary>Gets or sets when the last row was recorded, UTC.</summary>
    [JsonProperty("endedAt")]
    public DateTime? EndedAt { get; set; }

    /// <summary>Gets or sets why the drive ended, one of <see cref="DriveEnds"/>; <see langword="null"/> while it is recorded.</summary>
    [JsonProperty("endReason")]
    public string? EndReason { get; set; }

    /// <summary>Gets or sets a value indicating whether the drive is closed; not while it is recorded or after a crash.</summary>
    [JsonProperty("complete")]
    public bool Complete { get; set; }

    /// <summary>Gets or sets the rows in the data file.</summary>
    [JsonProperty("rows")]
    public long Rows { get; set; }

    /// <summary>Gets or sets the rows lost because the disk was too slow.</summary>
    [JsonProperty("dropped")]
    public long Dropped { get; set; }

    /// <summary>Gets or sets the seconds driven, without pauses.</summary>
    [JsonProperty("drivingSeconds")]
    public double DrivingSeconds { get; set; }

    /// <summary>Gets or sets the kilometres driven on the map, without jumps.</summary>
    [JsonProperty("distanceKm")]
    public double DistanceKm { get; set; }

    /// <summary>Gets or sets the top speed, km/h.</summary>
    [JsonProperty("topSpeedKmh")]
    public double TopSpeedKmh { get; set; }

    /// <summary>Gets or sets the truck.</summary>
    [JsonProperty("truck")]
    public DriveInfoTruck? Truck { get; set; }

    /// <summary>Gets or sets each trailer coupled, when it was.</summary>
    [JsonProperty("trailers")]
    public List<DriveInfoTrailer> Trailers { get; set; } = [];

    /// <summary>Gets or sets the job's cargo, each time it changed.</summary>
    [JsonProperty("cargo")]
    public List<DriveInfoCargo> Cargo { get; set; } = [];

    /// <summary>Gets or sets the profile's active mods, in the game's load order; <see langword="null"/> when they could not be read.</summary>
    [JsonProperty("mods")]
    public List<DriveInfoMod>? Mods { get; set; }

    /// <summary>Gets or sets the game options that change the physics, as the game's files write them.</summary>
    [JsonProperty("gameOptions")]
    public SortedDictionary<string, string?>? GameOptions { get; set; }

    /// <summary>
    /// Gets or sets the options that had another value when the drive ended, with that value: the game wrote them only then,
    /// so some of the rows may have run with it. <see langword="null"/> when there are none.
    /// </summary>
    [JsonProperty("gameOptionsAtEnd")]
    public SortedDictionary<string, string>? GameOptionsAtEnd { get; set; }

    /// <summary>Gets or sets the substances' names, for the index in the surface columns.</summary>
    [JsonProperty("substances")]
    public List<string>? Substances { get; set; }

    /// <summary>Gets or sets when the truck jumped: a save loaded, a teleport or a ferry, in the data file's clock.</summary>
    [JsonProperty("jumps")]
    public List<double> Jumps { get; set; } = [];

    /// <summary>Gets or sets the moments the player marked, in the data file's clock.</summary>
    [JsonProperty("marks")]
    public List<double> Marks { get; set; } = [];

    /// <summary>Gets or sets the player's note.</summary>
    [JsonProperty("note")]
    public string? Note { get; set; }

    /// <summary>Gets or sets a value indicating whether the drive is locked against deleting.</summary>
    [JsonProperty("locked")]
    public bool Locked { get; set; }

    /// <summary>Gets or sets the data file's size.</summary>
    [JsonProperty("sizeBytes")]
    public long SizeBytes { get; set; }
}

/// <summary>
/// The profile in a drive's information file.
/// </summary>
public sealed class DriveInfoProfile
{
    /// <summary>Gets or sets the exact name.</summary>
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets where it is stored: <c>steam</c> or <c>local</c>.</summary>
    [JsonProperty("storage")]
    public string? Storage { get; set; }
}

/// <summary>
/// The truck in a drive's information file.
/// </summary>
public sealed class DriveInfoTruck
{
    /// <summary>Gets or sets the game's id.</summary>
    [JsonProperty("id")]
    public string? Id { get; set; }

    /// <summary>Gets or sets the brand's name.</summary>
    [JsonProperty("brand")]
    public string? Brand { get; set; }

    /// <summary>Gets or sets the model's name.</summary>
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the wheels.</summary>
    [JsonProperty("wheels")]
    public DriveInfoWheels? Wheels { get; set; }

    /// <summary>Gets or sets the forward gears' ratios.</summary>
    [JsonProperty("forwardRatios")]
    public List<double>? ForwardRatios { get; set; }

    /// <summary>Gets or sets the reverse gears' ratios.</summary>
    [JsonProperty("reverseRatios")]
    public List<double>? ReverseRatios { get; set; }

    /// <summary>Gets or sets the axle's ratio.</summary>
    [JsonProperty("differentialRatio")]
    public double? DifferentialRatio { get; set; }

    /// <summary>Gets or sets the retarder's steps.</summary>
    [JsonProperty("retarderSteps")]
    public int? RetarderSteps { get; set; }

    /// <summary>Gets or sets the engine's top speed, rpm.</summary>
    [JsonProperty("rpmMax")]
    public double? RpmMax { get; set; }

    /// <summary>Gets or sets the parts, from one of the game's saves; <see langword="null"/> when no save is known to be of this truck.</summary>
    [JsonProperty("parts")]
    public DriveInfoParts? Parts { get; set; }

    /// <summary>
    /// Gets or sets the parts a later save has, when they are others: they were changed after <see cref="Parts"/> was saved and
    /// before this one, so some of the rows may have run with them. <see langword="null"/> when there are none.
    /// </summary>
    [JsonProperty("partsAtEnd")]
    public DriveInfoParts? PartsAtEnd { get; set; }

    /// <summary>Gets or sets the wear; <see langword="null"/> when SimHub does not give it.</summary>
    [JsonProperty("wear")]
    public DriveInfoWear<DriveTruckWear>? Wear { get; set; }
}

/// <summary>
/// A truck's parts in a drive's information file, each as the path of its definition in the game's files.
/// </summary>
public sealed class DriveInfoParts
{
    /// <summary>
    /// What <see cref="Certainty"/> says when saves prove the parts for every row of the drive; for the parts at its end, for its
    /// last row.
    /// </summary>
    public const string Sure = "sure";

    /// <summary>What <see cref="Certainty"/> says when the truck may have had others in some of the rows, or in all.</summary>
    public const string Likely = "likely";

    /// <summary>Gets or sets the chassis.</summary>
    [JsonProperty("chassis")]
    public string? Chassis { get; set; }

    /// <summary>Gets or sets the cab.</summary>
    [JsonProperty("cab")]
    public string? Cab { get; set; }

    /// <summary>Gets or sets the engine.</summary>
    [JsonProperty("engine")]
    public string? Engine { get; set; }

    /// <summary>Gets or sets the gearbox.</summary>
    [JsonProperty("transmission")]
    public string? Transmission { get; set; }

    /// <summary>Gets or sets the tyres, the front ones first.</summary>
    [JsonProperty("tyres")]
    public List<DriveInfoTyre> Tyres { get; set; } = [];

    /// <summary>Gets or sets how sure it is that the drive ran with them, <see cref="Sure"/> or <see cref="Likely"/>.</summary>
    [JsonProperty("certainty")]
    public string? Certainty { get; set; }

    /// <summary>
    /// Gets or sets the parts of the drive that surely ran with them, each as its first and last time in the data file's clock.
    /// </summary>
    [JsonProperty("proven")]
    public List<double[]> Proven { get; set; } = [];

    /// <summary>
    /// Gets or sets whether the save's licence plate is the one the game gave while driving; <see langword="null"/> when one
    /// of the two is not known. The plate itself is not written.
    /// </summary>
    [JsonProperty("plateMatches")]
    public bool? PlateMatches { get; set; }

    /// <summary>Gets or sets the save they are from.</summary>
    [JsonProperty("save")]
    public DriveInfoSave? Save { get; set; }
}

/// <summary>
/// The tyres of an axle in a drive's information file.
/// </summary>
public sealed class DriveInfoTyre
{
    /// <summary>Gets or sets their definition: <c>f_tire</c> in it for a front axle, <c>r_tire</c> for a rear one.</summary>
    [JsonProperty("path")]
    public string? Path { get; set; }

    /// <summary>Gets or sets the save's own number, two for each axle of a kind.</summary>
    [JsonProperty("offset")]
    public int Offset { get; set; }
}

/// <summary>
/// A game save in a drive's information file.
/// </summary>
public sealed class DriveInfoSave
{
    /// <summary>Gets or sets its folder, for example <c>autosave_drive_1</c>.</summary>
    [JsonProperty("slot")]
    public string? Slot { get; set; }

    /// <summary>Gets or sets when it was written, UTC.</summary>
    [JsonProperty("writtenAt")]
    public DateTime? WrittenAt { get; set; }

    /// <summary>Gets or sets the same in the data file's clock: negative before the drive.</summary>
    [JsonProperty("t")]
    public double Time { get; set; }

    /// <summary>Gets or sets the game's time in it, in minutes, as the data file's <c>game_time_min</c>.</summary>
    [JsonProperty("gameTimeMin")]
    public long? GameMinutes { get; set; }
}

/// <summary>
/// Wear at the start and at the end of a drive, 0 (none) to 1. A repair in the drive makes the end the smaller one.
/// </summary>
/// <typeparam name="T">What wears.</typeparam>
public sealed class DriveInfoWear<T>
    where T : class
{
    /// <summary>Gets or sets the wear at the start; for a trailer, when it was coupled.</summary>
    [JsonProperty("start")]
    public T? Start { get; set; }

    /// <summary>Gets or sets the last wear read; for a trailer, until it was uncoupled.</summary>
    [JsonProperty("end")]
    public T? End { get; set; }
}

/// <summary>
/// The truck's wheels in a drive's information file, in the game's wheel order.
/// </summary>
public sealed class DriveInfoWheels
{
    /// <summary>Gets or sets the number of wheels.</summary>
    [JsonProperty("count")]
    public int Count { get; set; }

    /// <summary>Gets or sets each wheel's radius, in metres.</summary>
    [JsonProperty("radius")]
    public List<double>? Radius { get; set; }

    /// <summary>Gets or sets whether each wheel is driven.</summary>
    [JsonProperty("powered")]
    public List<bool>? Powered { get; set; }

    /// <summary>Gets or sets whether each wheel steers.</summary>
    [JsonProperty("steerable")]
    public List<bool>? Steerable { get; set; }

    /// <summary>Gets or sets whether each wheel can be lifted.</summary>
    [JsonProperty("liftable")]
    public List<bool>? Liftable { get; set; }
}

/// <summary>
/// A trailer in a drive's information file.
/// </summary>
public sealed class DriveInfoTrailer
{
    /// <summary>Gets or sets when it was coupled, in the data file's clock.</summary>
    [JsonProperty("t")]
    public double Time { get; set; }

    /// <summary>Gets or sets its place behind the truck, from 1.</summary>
    [JsonProperty("trailer")]
    public int Number { get; set; }

    /// <summary>Gets or sets the game's id.</summary>
    [JsonProperty("id")]
    public string? Id { get; set; }

    /// <summary>Gets or sets the brand's name.</summary>
    [JsonProperty("brand")]
    public string? Brand { get; set; }

    /// <summary>Gets or sets the body type.</summary>
    [JsonProperty("bodyType")]
    public string? BodyType { get; set; }

    /// <summary>Gets or sets the chain type.</summary>
    [JsonProperty("chainType")]
    public string? ChainType { get; set; }

    /// <summary>Gets or sets the number of wheels.</summary>
    [JsonProperty("wheelCount")]
    public int WheelCount { get; set; }

    /// <summary>Gets or sets the wear; <see langword="null"/> when SimHub does not give it.</summary>
    [JsonProperty("wear")]
    public DriveInfoWear<DriveTrailerWear>? Wear { get; set; }
}

/// <summary>
/// The job's cargo in a drive's information file.
/// </summary>
public sealed class DriveInfoCargo
{
    /// <summary>Gets or sets when it changed to this, in the data file's clock.</summary>
    [JsonProperty("t")]
    public double Time { get; set; }

    /// <summary>Gets or sets the name the game shows.</summary>
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets its mass, kg.</summary>
    [JsonProperty("massKg")]
    public double? MassKg { get; set; }

    /// <summary>Gets or sets whether it is loaded.</summary>
    [JsonProperty("loaded")]
    public bool? Loaded { get; set; }
}

/// <summary>
/// An active mod in a drive's information file.
/// </summary>
public sealed class DriveInfoMod
{
    /// <summary>
    /// Gets or sets the mod's package as the profile names it: a local mod's file name without its extension, or
    /// <c>mod_workshop_package.&lt;id&gt;</c>.
    /// </summary>
    [JsonProperty("file")]
    public string? File { get; set; }

    /// <summary>Gets or sets the name the game shows.</summary>
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets the version the game logged.</summary>
    [JsonProperty("version")]
    public string? Version { get; set; }
}
