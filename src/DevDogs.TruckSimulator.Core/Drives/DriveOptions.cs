using System;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// How drives are recorded.
/// </summary>
public sealed record DriveOptions
{
    /// <summary>Gets the plugin's version, written in each drive.</summary>
    public string PluginVersion { get; init; } = "";

    /// <summary>Gets the history's folder now; a drive stays in the folder it started in.</summary>
    public Func<string> Root { get; init; } = () => "";

    /// <summary>
    /// Gets what reads the mods, options, version and newest save of the game now. Called again and again, off SimHub's thread; the
    /// last argument says that the game was paused or loading, so its log may name other mods.
    /// </summary>
    public Func<TruckGame, DriveProfile?, bool, DriveSetup> Setup { get; init; } = (_, _, _) => DriveSetup.Unknown;

    /// <summary>Gets what tells whether the game's program still runs.</summary>
    public Func<TruckGame, bool> GameRuns { get; init; } = _ => true;

    /// <summary>Gets what gives the time on the PC's clock, UTC: the game's saves have their time from it.</summary>
    public Func<DateTime> Now { get; init; } = () => DateTime.UtcNow;

    /// <summary>Gets what receives a line for SimHub's log.</summary>
    public Action<string> Log { get; init; } = _ => { };

    /// <summary>Gets the driving below which a drive is not kept, in seconds. Nothing is written before it.</summary>
    public double ShortestDrive { get; init; } = 60;

    /// <summary>Gets how much driving one block of the data file holds, in seconds: the most a crash costs.</summary>
    public double BlockSeconds { get; init; } = 15;

    /// <summary>Gets how often the information file is brought up to date, in seconds.</summary>
    public double InfoSeconds { get; init; } = 30;

    /// <summary>Gets how often the recorder looks whether the options or mods changed, in seconds; after a pause it always does.</summary>
    public double SetupSeconds { get; init; } = 1;

    /// <summary>Gets how long the recorder waits before it writes an information file again that was in use, in seconds.</summary>
    public double InUseSeconds { get; init; } = 5;

    /// <summary>
    /// Gets how long SimHub may report no running game before the recorder looks whether the game closed, in seconds.
    /// SimHub does so on a loading screen too, so silence alone does not end a drive.
    /// </summary>
    public double SilenceSeconds { get; init; } = 5;

    /// <summary>Gets how long a game that still runs may send nothing before the drive ends, in seconds.</summary>
    public double LongestSilence { get; init; } = 600;

    /// <summary>Gets how long the recorder waits after a failure to write before it starts a drive again, in seconds.</summary>
    public double RetrySeconds { get; init; } = 300;
}

/// <summary>
/// What the recorder is doing.
/// </summary>
public enum DriveStage
{
    /// <summary>Switched off.</summary>
    Off = 0,

    /// <summary>On; no drive yet.</summary>
    Waiting = 1,

    /// <summary>A drive has started, but is shorter than the shortest that is kept: nothing is written yet.</summary>
    Starting = 2,

    /// <summary>A drive is being recorded.</summary>
    Recording = 3,

    /// <summary>Writing failed; the recorder tries again later.</summary>
    Failed = 4,
}

/// <summary>
/// The recorder's state, for the plugin's page. Never changes: a new one replaces it.
/// </summary>
/// <param name="Stage">What it is doing.</param>
public sealed record DriveStatus(DriveStage Stage)
{
    /// <summary>Gets a value indicating whether the drive has had no row for a moment: the game is paused or loading.</summary>
    public bool Paused { get; init; }

    /// <summary>Gets the game's name, <c>ETS2</c> or <c>ATS</c>; empty without a drive.</summary>
    public string Game { get; init; } = "";

    /// <summary>Gets the profile's name, or <see langword="null"/> when not known.</summary>
    public string? Profile { get; init; }

    /// <summary>Gets the truck as the game names it; empty without a drive.</summary>
    public string Truck { get; init; } = "";

    /// <summary>Gets the seconds driven.</summary>
    public double DrivingSeconds { get; init; }

    /// <summary>Gets the metres driven.</summary>
    public double Metres { get; init; }

    /// <summary>Gets the rows recorded.</summary>
    public long Rows { get; init; }

    /// <summary>Gets the rows lost because the disk was too slow.</summary>
    public long Dropped { get; init; }

    /// <summary>Gets how many moments the player marked.</summary>
    public int Marks { get; init; }

    /// <summary>Gets the information file of the drive being recorded; <see langword="null"/> before it exists.</summary>
    public string? InfoPath { get; init; }

    /// <summary>Gets why writing failed, for <see cref="DriveStage.Failed"/>.</summary>
    public string? Error { get; init; }

    /// <summary>Gets a value indicating whether there is a drive now.</summary>
    public bool HasDrive => Stage is DriveStage.Starting or DriveStage.Recording;
}
