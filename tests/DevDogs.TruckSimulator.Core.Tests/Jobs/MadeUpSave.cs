using System.Globalization;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

/// <summary>
/// A made-up save with a company's vehicles in it, written as the game writes one: binary or text.
/// </summary>
internal sealed class MadeUpSave
{
    private static readonly Dictionary<string, (string Name, uint Type)[]> Structures = new()
    {
        ["economy"] = [("game_time", 0x27), ("experience_points", 0x27)],
        ["player"] = [("hq_city", 0x03), ("my_vehicles", 0x3A), ("assigned_vehicles", 0x39), ("assigned_truck", 0x39)],
        ["player_vehicles"] = [("vehicle", 0x3B), ("placement", 0x19)],
        ["vehicle"] = [("engine_wear", 0x05), ("accessories", 0x3A), ("odometer", 0x27), ("license_plate", 0x01)],
        ["vehicle_accessory"] = [("data_path", 0x01), ("refund", 0x27)],
        ["vehicle_wheel_accessory"] = [("offset", 0x2B), ("paint_color", 0x09), ("data_path", 0x01), ("refund", 0x27)],
        ["bank"] = [("money_account", 0x31)],
    };

    private readonly List<(string Type, ulong Id, Dictionary<string, object?> Values)> _units = [];
    private ulong _lastId = 0x100;

    public MadeUpSave(uint gameMinutes = 12345)
    {
        Add("economy", new() { ["game_time"] = gameMinutes });
        Add("bank", new() { ["money_account"] = 1000L });
    }

    /// <summary>The parts of a truck, without "/def/vehicle/truck/&lt;model&gt;/".</summary>
    public static string[] Longhaul(
        string engine = "example_500",
        string transmission = "example_12") =>
        ["data", "cabin/high", "engine/" + engine, "chassis/4x2", "transmission/" + transmission, "interior/basic", "f_tire:0", "r_tire:0", "r_tire:2"];

    /// <summary>A save whose player drives one truck, encrypted as the game writes it.</summary>
    public static byte[] WithTruck(
        string model = "example.longhaul",
        string plate = "AB 123 CD|exampleland",
        string engine = "example_500",
        string transmission = "example_12",
        uint gameMinutes = 12345)
    {
        var save = new MadeUpSave(gameMinutes);
        save.Drive(save.Vehicle(model, plate, Longhaul(engine, transmission)));
        return SaveJobFileTests.Encrypt(save.Binary());
    }

    /// <summary>Adds a vehicle and returns its id.</summary>
    public ulong Vehicle(
        string model,
        string? plate,
        string[] parts,
        string kind = "truck")
    {
        var id = ++_lastId;
        var values = new Dictionary<string, object?> { ["license_plate"] = plate, ["odometer"] = 1000u, ["engine_wear"] = 0.1f };
        _units.Add(("vehicle", id, values));
        values["accessories"] = parts.Select(part => part.Split(':') is [var tyre, var offset]
            ? Add("vehicle_wheel_accessory", new() { ["data_path"] = $"/def/vehicle/{tyre}/example.sii", ["offset"] = ushort.Parse(offset, CultureInfo.InvariantCulture) })
            : Add("vehicle_accessory", new() { ["data_path"] = part[0] == '/' ? part : $"/def/vehicle/{kind}/{model}/{part}.sii" })).ToArray();
        return id;
    }

    /// <summary>Adds the player, in one of the vehicles or in none.</summary>
    public void Drive(ulong? vehicle)
    {
        var other = Add("player_vehicles", []);
        var driven = Add("player_vehicles", new() { ["vehicle"] = vehicle });
        Add("player", new() { ["my_vehicles"] = new[] { other, driven }, ["assigned_vehicles"] = driven });
    }

    /// <summary>Takes a unit away, as in a save that is not whole.</summary>
    public void RemoveLast(string type) => _units.RemoveAt(_units.FindLastIndex(unit => unit.Type == type));

    public byte[] Binary(bool backwards = false)
    {
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        void Text(string text)
        {
            writer.Write((uint)Encoding.UTF8.GetByteCount(text));
            writer.Write(Encoding.UTF8.GetBytes(text));
        }

        void Id(ulong? id)
        {
            writer.Write(id is null ? (byte)0 : (byte)0xFF);
            if (id is not null)
            {
                writer.Write(id.Value);
            }
        }

        writer.Write(Encoding.ASCII.GetBytes("BSII"));
        writer.Write(3u);
        var types = Structures.Keys.ToList();
        foreach (var type in types)
        {
            writer.Write(0u);
            writer.Write((byte)1);
            writer.Write((uint)types.IndexOf(type) + 1);
            Text(type);
            foreach (var (name, kind) in Structures[type])
            {
                writer.Write(kind);
                Text(name);
            }

            writer.Write(0u);
        }

        foreach (var (type, id, values) in backwards ? Enumerable.Reverse(_units) : _units)
        {
            writer.Write((uint)types.IndexOf(type) + 1);
            Id(id);
            foreach (var (name, kind) in Structures[type])
            {
                var value = values.GetValueOrDefault(name);
                switch (kind)
                {
                    case 0x01:
                        Text((string?)value ?? "");
                        break;
                    case 0x03:
                        writer.Write(0UL);
                        break;
                    case 0x05:
                        writer.Write((float?)value ?? 0f);
                        break;
                    case 0x09:
                        writer.Write(new byte[12]);
                        break;
                    case 0x19:
                        writer.Write(new byte[32]);
                        break;
                    case 0x27:
                        writer.Write((uint?)value ?? 0u);
                        break;
                    case 0x2B:
                        writer.Write((ushort?)value ?? 0);
                        break;
                    case 0x31:
                        writer.Write((long?)value ?? 0L);
                        break;
                    case 0x39 or 0x3B:
                        Id((ulong?)value);
                        break;
                    case 0x3A:
                        var ids = (ulong[]?)value ?? [];
                        writer.Write((uint)ids.Length);
                        ids.ToList().ForEach(item => Id(item));
                        break;
                }
            }
        }

        writer.Write(0u);
        writer.Write((byte)0);
        return stream.ToArray();
    }

    /// <summary>The same as a text save (<c>g_save_format 2</c>).</summary>
    public string Text()
    {
        static string Id(ulong? id) => id is null ? "null" : "_nameless." + id.Value.ToString("x", CultureInfo.InvariantCulture);
        var text = new StringBuilder("SiiNunit\n{\n");
        foreach (var (type, id, values) in _units)
        {
            text.Append(CultureInfo.InvariantCulture, $"{type} : {Id(id)} {{\n");
            foreach (var (name, kind) in Structures[type])
            {
                var value = values.GetValueOrDefault(name);
                switch (kind)
                {
                    case 0x01:
                        text.Append(CultureInfo.InvariantCulture, $" {name}: \"{value}\"\n");
                        break;
                    case 0x39 or 0x3B:
                        text.Append(CultureInfo.InvariantCulture, $" {name}: {Id((ulong?)value)}\n");
                        break;
                    case 0x3A:
                        var ids = (ulong[]?)value ?? [];
                        text.Append(CultureInfo.InvariantCulture, $" {name}: {ids.Length}\n");
                        text.Append(string.Concat(ids.Select((item, i) => $" {name}[{i}]: {Id(item)}\n")));
                        break;
                    default:
                        text.Append(CultureInfo.InvariantCulture, $" {name}: {value ?? "0"}\n");
                        break;
                }
            }

            text.Append("}\n\n");
        }

        return text.Append("}\n").ToString();
    }

    private ulong Add(
        string type,
        Dictionary<string, object?> values)
    {
        _units.Add((type, ++_lastId, values));
        return _lastId;
    }
}
