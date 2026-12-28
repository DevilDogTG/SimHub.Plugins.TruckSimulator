using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// The button that simulates a drive, as it is now.
/// </summary>
/// <param name="Shown">Whether there is one.</param>
/// <param name="Enabled">Whether it can be used.</param>
/// <param name="ToolTip">What it does, or why it cannot be used.</param>
public sealed record SimulateButton(
    bool Shown,
    bool Enabled,
    string ToolTip);

/// <summary>
/// Starts Navigation Dash's simulator from where a recorded drive started to where it ended (docs/adr/ADR-0019). Navigation Dash
/// finds the way between the two and drives it at its own speeds.
/// </summary>
public static class DriveSimulation
{
    /// <summary>
    /// What stands in the way of simulating any drive of a game, whichever drive it is.
    /// </summary>
    /// <param name="addOns">The add-ons in the slot now.</param>
    /// <param name="folder">The folder that holds this plugin's DLL (SimHub's folder).</param>
    /// <param name="game">The game as a drive's information file names it (<c>ETS2</c>, <c>ATS</c>).</param>
    /// <returns>The button for every drive of the game; enabled when only the drive itself can stand in the way.</returns>
    public static SimulateButton ForGame(
        IReadOnlyList<AddOn> addOns,
        string folder,
        string game)
    {
        if (Simulator(addOns) is not { } simulator)
        {
            return NavigationDashInstall.Presence(addOns, folder) switch
            {
                NavigationDashPresence.Missing => new SimulateButton(false, false, ""),
                NavigationDashPresence.Disabled => Disabled(
                    "Navigation Dash is installed but not running. Turn on \"DevDogs Navigation Dash\" under SimHub's Add/remove features."),
                _ => Disabled($"This version of Navigation Dash{VersionOf(addOns)} cannot simulate a drive; it needs a newer one."),
            };
        }

        try
        {
            return simulator.SimulateProblem?.Invoke(game.ToLowerInvariant()) is { Length: > 0 } problem
                ? Disabled(problem)
                : new SimulateButton(true, true, "");
        }
        catch (Exception ex)
        {
            // Another plugin's code: whatever it throws belongs on its button and not in this page.
            return Disabled("Navigation Dash's simulator does not answer: " + ex.Message);
        }
    }

    /// <summary>
    /// The button of one drive.
    /// </summary>
    /// <param name="game">The button for every drive of its game, from <see cref="ForGame"/>.</param>
    /// <param name="recording">Whether the drive is still being recorded.</param>
    /// <param name="trip">Its trip, or <see langword="null"/> while that is still being looked for.</param>
    /// <returns>The button.</returns>
    public static SimulateButton ForDrive(
        SimulateButton game,
        bool recording,
        DriveTripResult? trip) => (game, recording, trip) switch
        {
            ({ Shown: false } or { Enabled: false }, _, _) => game,
            (_, true, _) => Disabled("It is still being recorded."),
            (_, _, null) => Disabled("Looking for where it started and ended..."),
            (_, _, { Trip: { } found }) => new SimulateButton(true, true, Describe(found)),
            _ => Disabled(trip.Problem ?? "It cannot be simulated."),
        };

    /// <summary>
    /// Starts the simulator with a drive's trip. Runs the add-on's code: not on the page's thread.
    /// </summary>
    /// <param name="addOns">The add-ons in the slot now.</param>
    /// <param name="drive">The drive.</param>
    /// <param name="trip">Its trip.</param>
    /// <returns>What to tell the player: that it started, or why not.</returns>
    public static string Start(
        IReadOnlyList<AddOn> addOns,
        DriveEntry drive,
        DriveTrip trip)
    {
        if (Simulator(addOns)?.SimulateDrive is not { } simulate)
        {
            return "Navigation Dash is not running any more.";
        }

        try
        {
            return simulate(Request(drive, trip)) is { Length: > 0 } problem
                ? "Navigation Dash did not start it: " + problem
                : "Navigation Dash's simulator is driving this trip.";
        }
        catch (Exception ex)
        {
            // Another plugin's code: whatever it throws is said, and this page goes on.
            return "Navigation Dash could not start it: " + ex.Message;
        }
    }

    // Names and types are the contract with Navigation Dash: more may be added, none changed.
    private static Dictionary<string, object> Request(
        DriveEntry drive,
        DriveTrip trip) => new(StringComparer.Ordinal)
        {
            ["game"] = (drive.Info.Game ?? "").ToLowerInvariant(),
            ["title"] = $"{DriveList.Truck(drive)}, {DriveList.Date(drive)}",
            ["startX"] = trip.StartX,
            ["startZ"] = trip.StartY,
            ["startHeading"] = trip.StartHeading,
            ["endX"] = trip.EndX,
            ["endZ"] = trip.EndY,
        };

    private static AddOn? Simulator(IReadOnlyList<AddOn> addOns) =>
        addOns.FirstOrDefault(addOn => addOn.Id == NavigationDashInstall.AddOnId && addOn.SimulateDrive is not null);

    private static string VersionOf(IReadOnlyList<AddOn> addOns) =>
        addOns.FirstOrDefault(addOn => addOn.Id == NavigationDashInstall.AddOnId)?.Version is { Length: > 0 } version ? $" ({version})" : "";

    private static SimulateButton Disabled(string reason) => new(true, false, reason);

    private static string Describe(DriveTrip trip) =>
        $"Drives this trip in Navigation Dash's simulator, without the game: {DriveText.Distance(trip.Metres / 1000)}, from where "
        + (trip.IsPart ? "its longest usable part without a jump" : "it")
        + " started to where it ended. Navigation Dash finds its own way between the two, so some of it can be other roads.";
}
