using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DevDogs.TruckSimulator.Core.GameFiles;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// The truck the player drives as a save keeps it.
/// </summary>
/// <param name="Model">Its model's folder, for example <c>volvo.fh_2021</c>: telemetry's truck id without <c>vehicle.</c>.</param>
/// <param name="LicensePlate">Its licence plate as the save writes it; empty without one.</param>
/// <param name="GameMinutes">The game's time when it was saved, in minutes, or <see langword="null"/>.</param>
/// <param name="Parts">Its parts.</param>
public sealed record SaveTruck(
    string Model,
    string LicensePlate,
    long? GameMinutes,
    SaveTruckParts Parts);

/// <summary>
/// A truck's parts, each as the path of its definition (<c>/def/vehicle/truck/volvo.fh_2021/engine/d13k540.sii</c>);
/// <see langword="null"/> when the save names none, or more than one.
/// </summary>
/// <param name="Chassis">The chassis.</param>
/// <param name="Cab">The cab.</param>
/// <param name="Engine">The engine.</param>
/// <param name="Transmission">The gearbox.</param>
/// <param name="Tyres">The tyres, the front ones first.</param>
public sealed record SaveTruckParts(
    string? Chassis,
    string? Cab,
    string? Engine,
    string? Transmission,
    IReadOnlyList<SaveTyre> Tyres);

/// <summary>
/// The tyres of an axle.
/// </summary>
/// <param name="Path">Their definition: <c>/def/vehicle/f_tire/</c> for a front axle, <c>r_tire</c> for a rear one.</param>
/// <param name="Offset">The save's own number, two for each axle: 0 and 2 are the first and the second one of its kind.</param>
public sealed record SaveTyre(
    string Path,
    int Offset);

/// <summary>
/// Reads the truck the player drives from a game save (<c>game.sii</c>), binary or text (docs/adr/ADR-0018). Telemetry has
/// the truck's model, but not its engine. Read-only, and nothing else of the save is kept.
/// </summary>
public static class SaveTruckFile
{
    private const string None = "null";

    /// <summary>
    /// Reads a save's truck: <c>player.assigned_vehicles</c>, which is the company's truck on a quick job. A coach or a car
    /// is read the same way.
    /// </summary>
    /// <param name="save">The save's bytes.</param>
    /// <returns>The truck; <see langword="null"/> when the player has none, or it is not whole in the save.</returns>
    /// <exception cref="InvalidDataException">The file is not a save, or is being written.</exception>
    public static SaveTruck? Read(byte[] save)
    {
        var plain = SaveJobFile.Decrypt(save ?? throw new ArgumentNullException(nameof(save)));
        if (SaveJobFile.StartsWith(plain, "BSII"))
        {
            var reader = new BsiiReader(plain);
            return Truck(wanted => BinaryUnits(reader, wanted));
        }

        if (!SaveJobFile.StartsWith(plain, "SiiNunit"))
        {
            throw new InvalidDataException("Not a game save (no ScsC, BSII or SiiNunit header).");
        }

        return EndsWhole(plain)
            ? Truck(wanted => TextUnits(plain, wanted))
            : throw new InvalidDataException("The text save is cut short.");
    }

    // One unit leads to the next: player, its vehicle, the vehicle's accessories. The game writes them in this order, so one
    // walk finds them all and ends early; in another order it is walked again with what is known by then.
    private static SaveTruck? Truck(Func<Func<string, string, bool>, IEnumerable<Unit>> units)
    {
        var found = new Dictionary<string, Unit>(StringComparer.Ordinal);
        var asked = new HashSet<string>(StringComparer.Ordinal);
        Unit? economy = null;
        Unit? player = null;
        bool IsWanted(
            string type,
            string id) => type switch
            {
                "economy" => economy is null,
                "player" => player is null,
                _ => asked.Contains(id) && !found.ContainsKey(id),
            };

        for (var before = -1; before != found.Count;)
        {
            before = found.Count;
            foreach (var unit in units(IsWanted))
            {
                found[unit.Id] = unit;
                economy = unit.Type == "economy" ? unit : economy;
                player = unit.Type == "player" ? unit : player;
                asked.UnionWith(unit.References);
                if (economy is not null && player is not null && asked.All(found.ContainsKey))
                {
                    return Truck(economy, player, found);
                }
            }
        }

        return Truck(economy, player, found);
    }

    private static SaveTruck? Truck(
        Unit? economy,
        Unit? player,
        Dictionary<string, Unit> found)
    {
        if (player?.References.FirstOrDefault() is not { } assigned
            || !found.TryGetValue(assigned, out var vehicles)
            || vehicles.References.FirstOrDefault() is not { } driven
            || !found.TryGetValue(driven, out var vehicle)
            || !vehicle.References.All(found.ContainsKey))
        {
            return null;
        }

        var accessories = vehicle.References.Select(id => found[id]).Where(unit => unit.DataPath is not null).ToList();
        var paths = accessories.Select(unit => unit.DataPath!.Split('/')).ToList(); // not null: filtered above

        // "/def/vehicle/truck/<model>/data.sii" is there for every vehicle; a coach has "bus" and a car "car" for "truck".
        var models = paths.Where(path => IsVehiclePart(path, 6) && path[5] == "data.sii").Select(path => path[4]).Distinct().ToList();
        if (models.Count != 1)
        {
            return null;
        }

        string? Part(string kind)
        {
            var parts = paths.Where(path => IsVehiclePart(path, 7) && path[5] == kind).Select(path => string.Join("/", path)).Distinct().ToList();
            return parts.Count == 1 ? parts[0] : null;
        }

        return new SaveTruck(
            models[0],
            vehicle.LicensePlate ?? "",
            economy?.GameTime,
            new SaveTruckParts(
                Part("chassis"),
                Part("cabin"),
                Part("engine"),
                Part("transmission"),
                accessories
                    .Where(unit => unit.DataPath!.Split('/') is { Length: >= 5 } path && IsVehiclePart(path, 5) && path[3].EndsWith("_tire", StringComparison.Ordinal))
                    .Select(unit => new SaveTyre(unit.DataPath!, (int)(unit.Offset ?? 0))) // not null: filtered above
                    .OrderBy(tyre => tyre.Path.IndexOf("/f_tire/", StringComparison.Ordinal) < 0)
                    .ThenBy(tyre => tyre.Offset)
                    .ThenBy(tyre => tyre.Path, StringComparer.Ordinal)
                    .ToList()));
    }

    // Split at "/", so the first one is empty.
    private static bool IsVehiclePart(
        string[] path,
        int length) => path.Length >= length && path[0].Length == 0 && path[1] == "def" && path[2] == "vehicle";

    private static IEnumerable<Unit> BinaryUnits(
        BsiiReader save,
        Func<string, string, bool> isWanted)
    {
        save.Restart();
        while (save.Next() is { } structure)
        {
            // The id of any other unit is not worth a text: a save has some 60,000 of them.
            if (!Unit.CanBe(structure.Name))
            {
                save.SkipId();
                save.SkipValues(structure);
                continue;
            }

            var id = save.Id();
            if (!isWanted(structure.Name, id))
            {
                save.SkipValues(structure);
                continue;
            }

            var unit = new Unit(structure.Name, id);
            foreach (var (name, type) in structure.Fields)
            {
                switch (type)
                {
                    case var _ when BsiiReader.IsId(type) && unit.Leads(name):
                        unit.Lead(save.Id());
                        break;
                    case var _ when BsiiReader.IsId(type - 1) && unit.Leads(name):
                        for (var left = save.U32(); left > 0; left--)
                        {
                            unit.Lead(save.Id());
                        }

                        break;
                    case 0x01 when Unit.IsText(name):
                        unit.SetText(name, save.Str());
                        break;
                    case var _ when Unit.IsNumber(name):
                        unit.SetNumber(name, save.Number(type));
                        break;
                    default:
                        save.Skip(type);
                        break;
                }
            }

            yield return unit;
        }
    }

    // "type : id {", then a line "name: value" or "name[0]: value" each, then "}".
    private static IEnumerable<Unit> TextUnits(
        byte[] save,
        Func<string, string, bool> isWanted)
    {
        using var reader = new StreamReader(new MemoryStream(save), Encoding.UTF8);
        Unit? unit = null;
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            var colon = line.IndexOf(':');
            if (line == "}")
            {
                if (unit is not null)
                {
                    yield return unit;
                }

                unit = null;
            }
            else if (colon > 0 && line[line.Length - 1] == '{')
            {
                var type = line.Substring(0, colon).Trim();
                var id = line.Substring(colon + 1, line.Length - colon - 2).Trim();
                unit = Unit.CanBe(type) && isWanted(type, id) ? new Unit(type, id) : null;
            }
            else if (unit is not null && colon > 0)
            {
                var name = line.Substring(0, colon);
                var value = line.Substring(colon + 1).Trim();
                var item = name.IndexOf('[');
                if (item > 0 ? unit.Leads(name.Substring(0, item)) : unit.Leads(name) && !IsWhole(value))
                {
                    unit.Lead(value);
                }
                else if (Unit.IsText(name))
                {
                    unit.SetText(name, SiiText.Unescape(value.Trim('"')));
                }
                else if (Unit.IsNumber(name) && IsWhole(value))
                {
                    unit.SetNumber(name, long.Parse(value, CultureInfo.InvariantCulture));
                }
            }
        }
    }

    // An array's own line is its length.
    private static bool IsWhole(string value) => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    // The last unit's "}" and then the file's own: a file caught half written has not both.
    private static bool EndsWhole(byte[] text)
    {
        var closed = 0;
        for (var i = text.Length - 1; i >= 0 && closed < 2; i--)
        {
            if (text[i] == '}')
            {
                closed++;
            }
            else if (text[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                return false;
            }
        }

        return closed == 2;
    }

    /// <summary>
    /// A unit on the way to the truck's parts, with the few values needed of it.
    /// </summary>
    private sealed class Unit(
        string type,
        string id)
    {
        /// <summary>Gets the kind.</summary>
        public string Type => type;

        /// <summary>Gets the id.</summary>
        public string Id => id;

        /// <summary>Gets the units it leads to.</summary>
        public List<string> References { get; } = [];

        /// <summary>Gets an accessory's definition.</summary>
        public string? DataPath { get; private set; }

        /// <summary>Gets a vehicle's licence plate.</summary>
        public string? LicensePlate { get; private set; }

        /// <summary>Gets a wheel accessory's place.</summary>
        public long? Offset { get; private set; }

        /// <summary>Gets the economy's time.</summary>
        public long? GameTime { get; private set; }

        /// <summary>Whether a kind of unit can be on the way.</summary>
        public static bool CanBe(string type) =>
            type is "economy" or "player" or "player_vehicles" || type.StartsWith("vehicle", StringComparison.Ordinal);

        /// <summary>Whether a value is a text needed.</summary>
        public static bool IsText(string name) => name is "data_path" or "license_plate";

        /// <summary>Whether a value is a number needed.</summary>
        public static bool IsNumber(string name) => name is "offset" or "game_time";

        /// <summary>Whether a value leads to the next units.</summary>
        public bool Leads(string name) => (type, name) is ("player", "assigned_vehicles") or ("player_vehicles", "vehicle") or ("vehicle", "accessories");

        /// <summary>Notes a unit it leads to.</summary>
        public void Lead(string to)
        {
            if (to.Length > 0 && to != None)
            {
                References.Add(to);
            }
        }

        /// <summary>Sets a text.</summary>
        public void SetText(
            string name,
            string value)
        {
            if (name == "data_path")
            {
                DataPath = value;
            }
            else
            {
                LicensePlate = value;
            }
        }

        /// <summary>Sets a number.</summary>
        public void SetNumber(
            string name,
            long value)
        {
            if (name == "offset")
            {
                Offset = value;
            }
            else
            {
                GameTime = value;
            }
        }
    }
}
