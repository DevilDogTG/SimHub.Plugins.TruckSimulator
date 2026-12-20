using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// What kind of vehicle the player drives, for its steering lock.
/// </summary>
public enum VehicleClass
{
    /// <summary>Not known yet: the game has not reported a vehicle.</summary>
    Unknown,

    /// <summary>A truck: any vehicle not in the car list.</summary>
    Truck,

    /// <summary>A car: a vehicle in the car list, such as an ATS Road Trip car.</summary>
    Car,
}

/// <summary>
/// Tells cars from trucks by the game's vehicle id (<c>vehicle.&lt;brand&gt;.&lt;model&gt;</c>, for example
/// <c>vehicle.ford.victoria_06</c>) and a list the player can edit. A list entry with a dot names one vehicle
/// (<c>ford.victoria_06</c>, with or without <c>vehicle.</c>); one without names a whole brand (<c>ford</c>). Entries are
/// separated by commas, semicolons, spaces or new lines; case does not matter.
/// </summary>
public sealed class VehicleClassifier
{
    /// <summary>
    /// The car list for a new install: the ATS Road Trip cars of ATS 1.62 (<c>def/vehicle/car</c>), by vehicle, so a
    /// modded truck of the same brand stays a truck.
    /// </summary>
    public const string DefaultCars =
        "dodge.challengr_23, dodge.charger_70, dodge.vipergts_02, ford.bronco_24, ford.f150_23, ford.mustang_67, ford.victoria_06, ram.1500_25";

    private const string VehiclePrefix = "vehicle.";

    private static readonly char[] _separators = [',', ';', ' ', '\t', '\r', '\n'];

    private string? _list;
    private HashSet<string> _entries = [];

    /// <summary>
    /// Splits a car list into its entries: lower case, without the <c>vehicle.</c> prefix, empty ones dropped.
    /// </summary>
    /// <param name="list">The list as the setting holds it.</param>
    /// <returns>The entries.</returns>
    public static IReadOnlyCollection<string> ParseList(string? list) =>
        (list ?? "")
            .Split(_separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalise)
            .Where(entry => entry.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Tells what a vehicle is.
    /// </summary>
    /// <param name="vehicleId">The game's vehicle id, for example <c>vehicle.ford.victoria_06</c>; empty when unknown.</param>
    /// <param name="cars">The car list's entries, from <see cref="ParseList"/>.</param>
    /// <returns><see cref="VehicleClass.Car"/> when an entry names it or its brand; <see cref="VehicleClass.Unknown"/> for an empty id.</returns>
    public static VehicleClass Classify(
        string? vehicleId,
        IReadOnlyCollection<string> cars)
    {
        var name = Normalise(vehicleId ?? "");
        if (name.Length == 0)
        {
            return VehicleClass.Unknown;
        }

        var dot = name.IndexOf('.');
        var brand = dot > 0 ? name.Substring(0, dot) : name;
        foreach (var entry in cars)
        {
            var match = entry.IndexOf('.') >= 0
                ? string.Equals(entry, name, StringComparison.Ordinal)
                : string.Equals(entry, brand, StringComparison.Ordinal);
            if (match)
            {
                return VehicleClass.Car;
            }
        }

        return VehicleClass.Truck;
    }

    /// <summary>
    /// Tells what a vehicle is, parsing <paramref name="list"/> again only when it changed since the last call.
    /// </summary>
    /// <param name="vehicleId">The game's vehicle id; empty when unknown.</param>
    /// <param name="list">The car list as the setting holds it.</param>
    /// <returns>What the vehicle is.</returns>
    public VehicleClass Classify(
        string? vehicleId,
        string? list)
    {
        if (!string.Equals(list, _list, StringComparison.Ordinal))
        {
            _entries = new HashSet<string>(ParseList(list), StringComparer.Ordinal);
            _list = list;
        }

        return Classify(vehicleId, _entries);
    }

    private static string Normalise(string text)
    {
        var name = text.Trim().ToLowerInvariant();
        return name.StartsWith(VehiclePrefix, StringComparison.Ordinal) ? name.Substring(VehiclePrefix.Length) : name;
    }
}
