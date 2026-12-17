using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DevDogs.TruckSimulator.GameData.Cameras;
using DevDogs.TruckSimulator.GameData.Files;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.GameData.Companies;

/// <summary>
/// A company's depot placed on the map.
/// </summary>
/// <param name="Uid">The company item's id.</param>
/// <param name="Company">The company token, for example <c>tradeaux</c>.</param>
/// <param name="City">The city token, for example <c>berlin</c>.</param>
/// <param name="X">World X of the depot's node, in metres.</param>
/// <param name="Z">World Z of the depot's node, in metres.</param>
/// <param name="Sector">The map sector, for example <c>sec+0002-0003</c>.</param>
public sealed record MapDepot(
    ulong Uid,
    string Company,
    string City,
    double X,
    double Z,
    string Sector);

/// <summary>
/// Finds the companies' depots in the map sectors' <c>.base</c> files: company items (map item type 6), found by the
/// company token of each known company and checked against the fixed item header in front of it, the way
/// <see cref="MapCameras"/> finds cameras. A company item is the common header
/// (<c>u32 type | u64 uid | f32 kdop_min[5] | f32 kdop_max[5] | u32 flags | u8 view_distance</c>, 57 bytes), then
/// <c>u64 city | u64 prefab | u64 company | u64 node | ...</c> (map format 907, ETS2 and ATS 1.62; Navigation Dash's
/// sector reader). The depot's position is its node's: the node record (<c>u64 uid | i32 position×256 [3] | ...</c>)
/// nearest the item's bounding box; the box's centre when the node record is not in the sector.
/// </summary>
public static class MapDepots
{
    /// <summary>The map item type of a company.</summary>
    public const uint CompanyItemType = 6;

    // Offsets from the company token.
    private const int TypeOffset = -73;
    private const int UidOffset = -69;
    private const int BoundsOffset = -61;
    private const int CityOffset = -16;
    private const int NodeOffset = 8;

    /// <summary>How far, in metres, a node record may lie outside the item's bounding box to be its node.</summary>
    private const double NodeSlackMetres = 100;

    /// <summary>The largest packed token: 12 base-38 digits.</summary>
    private const ulong TokenLimit = 9_065_737_908_494_995_456UL;

    /// <summary>
    /// Scans every sector of a map folder.
    /// </summary>
    /// <param name="files">The game's files.</param>
    /// <param name="mapFolder">The map folder, for example <c>map/europe</c>.</param>
    /// <param name="companies">The company tokens to look for.</param>
    /// <param name="progress">Called after each sector with the sectors done and the total, or <see langword="null"/>.</param>
    /// <returns>The depots, sorted by company, city and position.</returns>
    public static IReadOnlyList<MapDepot> Find(
        IGameFiles files,
        string mapFolder,
        IEnumerable<string> companies,
        Action<int, int>? progress = null)
    {
        var tokens = new Dictionary<ulong, string>();
        foreach (var company in companies)
        {
            tokens[ScsToken.Encode(company)] = company;
        }

        var depots = new Dictionary<ulong, MapDepot>();
        var sectors = MapCameras.SectorFiles(files.Files(mapFolder)).Where(s => s.Base).ToList();
        for (var i = 0; i < sectors.Count; i++)
        {
            var sector = sectors[i].Sector;
            if (files.Read($"{mapFolder}/{sector}.base") is { } data)
            {
                Scan(data, sector, tokens, depots);
            }

            progress?.Invoke(i + 1, sectors.Count);
        }

        return depots.Values
            .OrderBy(d => d.Company, StringComparer.Ordinal)
            .ThenBy(d => d.City, StringComparer.Ordinal)
            .ThenBy(d => d.X)
            .ThenBy(d => d.Z)
            .ThenBy(d => d.Uid)
            .ToList();
    }

    /// <summary>
    /// Finds the company items in one sector file.
    /// </summary>
    /// <param name="data">The <c>.base</c> file's bytes.</param>
    /// <param name="sector">The sector name.</param>
    /// <param name="tokens">The company tokens to look for.</param>
    /// <param name="depots">The depots found so far, by uid; a uid found before is kept.</param>
    internal static void Scan(
        byte[] data,
        string sector,
        IReadOnlyDictionary<ulong, string> tokens,
        Dictionary<ulong, MapDepot> depots)
    {
        var end = data.Length - (NodeOffset + 8);
        for (var at = -TypeOffset; at <= end; at++)
        {
            if (data[at + TypeOffset] != CompanyItemType
                || data[at + TypeOffset + 1] != 0 || data[at + TypeOffset + 2] != 0 || data[at + TypeOffset + 3] != 0
                || !tokens.TryGetValue(BitConverter.ToUInt64(data, at), out var company))
            {
                continue;
            }

            var city = Token(BitConverter.ToUInt64(data, at + CityOffset));
            var uid = BitConverter.ToUInt64(data, at + UidOffset);
            if (city is null || depots.ContainsKey(uid))
            {
                continue;
            }

            var (minX, minZ, maxX, maxZ) = Bounds(data, at + BoundsOffset);
            if (!(minX <= maxX && minZ <= maxZ))
            {
                continue; // not an item header after all
            }

            var node = BitConverter.ToUInt64(data, at + NodeOffset);
            var (x, z) = NodePosition(data, node, minX, minZ, maxX, maxZ) ?? ((minX + maxX) / 2, (minZ + maxZ) / 2);
            depots[uid] = new MapDepot(uid, company, city, Math.Round(x, 2), Math.Round(z, 2), sector);
        }
    }

    /// <summary>
    /// A packed city token's text, or <see langword="null"/> when the value is not a token.
    /// </summary>
    /// <param name="value">The packed value.</param>
    /// <returns>The token, or <see langword="null"/>.</returns>
    internal static string? Token(ulong value)
    {
        if (value == 0 || value >= TokenLimit)
        {
            return null;
        }

        var text = ScsToken.Decode(value);
        return text.IndexOf('\0') >= 0 ? null : text;
    }

    /// <summary>
    /// The node record of <paramref name="node"/> nearest the item's box, within <see cref="NodeSlackMetres"/> of it.
    /// The uid also appears in items that refer to the node, so a record counts only near the item.
    /// </summary>
    private static (double X, double Z)? NodePosition(
        byte[] data,
        ulong node,
        double minX,
        double minZ,
        double maxX,
        double maxZ)
    {
        var pattern = BitConverter.GetBytes(node);
        (double X, double Z)? best = null;
        var bestDistance = double.MaxValue;
        for (var at = CameraModels.IndexOf(data, pattern); at >= 0; at = CameraModels.IndexOf(data, pattern, at + 1))
        {
            if (at + 20 > data.Length)
            {
                continue;
            }

            var x = BitConverter.ToInt32(data, at + 8) / 256.0;
            var z = BitConverter.ToInt32(data, at + 16) / 256.0;
            var distance = Math.Max(Outside(x, minX, maxX), Outside(z, minZ, maxZ));
            if (distance <= NodeSlackMetres && distance < bestDistance)
            {
                bestDistance = distance;
                best = (x, z);
            }
        }

        return best;
    }

    private static double Outside(
        double value,
        double min,
        double max) => value < min ? min - value : value > max ? value - max : 0;

    /// <summary>
    /// An item's bounding box on the ground (kdop axes 0 and 2 = world x and z), minimums then maximums.
    /// </summary>
    private static (double MinX, double MinZ, double MaxX, double MaxZ) Bounds(
        byte[] data,
        int at) => (
            BitConverter.ToSingle(data, at),
            BitConverter.ToSingle(data, at + 8),
            BitConverter.ToSingle(data, at + 20),
            BitConverter.ToSingle(data, at + 28));

    /// <summary>
    /// A depot's CSV line: <c>company,city,x,z</c>.
    /// </summary>
    /// <param name="depot">The depot.</param>
    /// <returns>The line.</returns>
    public static string CsvLine(MapDepot depot) =>
        string.Join(
            ",",
            depot.Company,
            depot.City,
            depot.X.ToString("0.##", CultureInfo.InvariantCulture),
            depot.Z.ToString("0.##", CultureInfo.InvariantCulture));
}
