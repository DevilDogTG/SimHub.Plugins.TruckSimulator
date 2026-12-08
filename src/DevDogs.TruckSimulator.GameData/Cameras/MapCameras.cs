using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DevDogs.TruckSimulator.GameData.Files;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.GameData.Cameras;

/// <summary>
/// A speed camera or police speed trap placed on the map.
/// </summary>
/// <param name="Uid">The sign or model item id.</param>
/// <param name="X">World X, in metres (centre of the item's bounding box).</param>
/// <param name="Y">World Y (height), in metres.</param>
/// <param name="Z">World Z, in metres.</param>
/// <param name="Unit">The sign or model unit, for example <c>sign.ch_37007</c>.</param>
/// <param name="Model">The model name, for example <c>speed_camera_ch</c>.</param>
/// <param name="Sector">The map sector, for example <c>sec+0002-0003</c>.</param>
/// <param name="Facing">
/// Compass heading of the travel direction the camera enforces: the item node's forward axis turned by
/// the model's <see cref="CameraModel.Direction"/> (0 = -Z north, 90 = +X east); <see langword="null"/>
/// when the node wasn't found, the camera enforces both directions, or it is a trap.
/// </param>
/// <param name="Kind">Whether it is a camera or a police speed trap.</param>
public sealed record MapCamera(
    ulong Uid,
    double X,
    double Y,
    double Z,
    string Unit,
    string Model,
    string Sector,
    double? Facing,
    CameraKind Kind = CameraKind.Camera);

/// <summary>
/// Finds placed cameras and traps in the map sectors' <c>.aux</c> and <c>.base</c> files (ETS2 1.62: 701 in
/// <c>.aux</c>, 8 in <c>.base</c>). Sign items (type 36, ETS2 cameras) and model items (type 5, ATS cameras and traps)
/// are found by the model token of each model's unit, checking the fixed item header in front of it
/// (<c>u32 type | u64 uid | f32 kdop_min[5] | f32 kdop_max[5] | u32 flags | u8 view_distance | u64 model</c>);
/// a sign item's node follows the model token (<c>u64 model | u64 node</c>), a model item's follows its
/// variant, look and extra parts (<c>u64 model | u64 variant | u64 look | u32 parts | u64 part[parts] | u64 node</c>,
/// ATS 1.61.3.1). The node record
/// (<c>u64 uid | i32 position×256 [3] | f32 quaternion w,x,y,z</c>) gives the node's heading, which the
/// model's camera locators turn into the facing.
/// Port of the DriveDogs Radar <c>tools/extract_camera_db.py</c>, plus the facing (map format 907, 1.61).
/// </summary>
public static class MapCameras
{
    /// <summary>The map item type of a sign, which ETS2 uses for cameras.</summary>
    public const uint SignItemType = 36;

    /// <summary>The map item type of a model, which ATS uses for cameras and traps.</summary>
    public const uint ModelItemType = 5;

    private const int TypeOffset = -57;
    private const int UidOffset = -53;
    private const int BoundsOffset = -45;
    private const int SignNodeOffset = 8;
    private const int ModelPartsOffset = 24;

    /// <summary>How close, in metres, a node record must be to the camera to be its node (the uid also appears as the item's own reference).</summary>
    private const double NodeMatchMetres = 30;

    /// <summary>
    /// Scans every sector of a map folder.
    /// </summary>
    /// <param name="files">The game's files.</param>
    /// <param name="mapFolder">The map folder, for example <c>map/europe</c>.</param>
    /// <param name="models">The camera and trap models to look for.</param>
    /// <param name="progress">Called after each sector with the sectors done and the total, or <see langword="null"/>.</param>
    /// <returns>The placed cameras and traps, sorted by sector then uid.</returns>
    public static IReadOnlyList<MapCamera> Find(
        IGameFiles files,
        string mapFolder,
        IReadOnlyList<CameraModel> models,
        Action<int, int>? progress = null)
    {
        var tokens = Tokens(models);
        var cameras = new Dictionary<ulong, MapCamera>();

        // Sector by sector, its .aux before its .base: the order of their file names, so the first file to hold a uid wins.
        var sectors = SectorFiles(files.Files(mapFolder));
        for (var i = 0; i < sectors.Count; i++)
        {
            var (sector, hasAux, hasBase) = sectors[i];
            var aux = hasAux ? files.Read($"{mapFolder}/{sector}.aux") : null;
            var @base = hasBase ? files.Read($"{mapFolder}/{sector}.base") : null;
            if (aux is not null)
            {
                Scan(aux, sector, aux, @base, tokens, cameras);
            }

            if (@base is not null)
            {
                Scan(@base, sector, aux, @base, tokens, cameras);
            }

            progress?.Invoke(i + 1, sectors.Count);
        }

        return cameras.Values
            .OrderBy(c => c.Sector, StringComparer.Ordinal)
            .ThenBy(c => c.Uid.ToString("x16", CultureInfo.InvariantCulture), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Where an item's node uid is, relative to its model token.
    /// </summary>
    /// <param name="data">The sector bytes.</param>
    /// <param name="at">The offset of the model token.</param>
    /// <param name="itemType">The item type.</param>
    /// <returns>The offset of the node uid from the model token; negative when the item is cut off.</returns>
    internal static int NodeOffset(
        byte[] data,
        int at,
        uint itemType)
    {
        if (itemType == SignItemType)
        {
            return SignNodeOffset;
        }

        if (at + ModelPartsOffset + 4 > data.Length)
        {
            return -1;
        }

        var parts = BitConverter.ToInt32(data, at + ModelPartsOffset);
        return ModelPartsOffset + 4 + (8 * parts);
    }

    /// <summary>
    /// The travel direction a placed camera enforces.
    /// </summary>
    /// <param name="nodeFacing">The compass heading of the item node's forward axis, if found.</param>
    /// <param name="direction">The model's direction relative to that axis; <see langword="null"/> for a two-way camera.</param>
    /// <returns>The compass heading, 0..360; <see langword="null"/> when either is unknown.</returns>
    internal static double? Facing(
        double? nodeFacing,
        double? direction) =>
        nodeFacing is { } node && direction is { } turn ? CameraModels.Normalize(node + turn) : null;

    /// <summary>
    /// The compass heading of a node's forward axis: the node quaternion is a yaw about +Y, and the
    /// forward axis (-Z) rotated by yaw θ points at compass heading -θ.
    /// </summary>
    /// <param name="w">Quaternion w.</param>
    /// <param name="y">Quaternion y.</param>
    /// <returns>The heading in degrees, 0..360, rounded to 0.1.</returns>
    internal static double CompassFromYawQuaternion(
        float w,
        float y)
    {
        var heading = -2 * Math.Atan2(y, w) * 180 / Math.PI;
        return Math.Round(((heading % 360) + 360) % 360, 1);
    }

    /// <summary>
    /// Finds the node record next to the camera and returns its facing.
    /// </summary>
    /// <param name="sector">A sector file's bytes.</param>
    /// <param name="node">The node uid.</param>
    /// <param name="x">The camera's X.</param>
    /// <param name="z">The camera's Z.</param>
    /// <returns>The facing, or <see langword="null"/> when no matching node record exists.</returns>
    internal static double? NodeFacing(
        byte[] sector,
        ulong node,
        double x,
        double z)
    {
        var pattern = BitConverter.GetBytes(node);
        for (var at = CameraModels.IndexOf(sector, pattern); at >= 0; at = CameraModels.IndexOf(sector, pattern, at + 1))
        {
            if (at + 36 > sector.Length)
            {
                continue;
            }

            var nodeX = BitConverter.ToInt32(sector, at + 8) / 256.0;
            var nodeZ = BitConverter.ToInt32(sector, at + 16) / 256.0;
            if (Math.Abs(nodeX - x) < NodeMatchMetres && Math.Abs(nodeZ - z) < NodeMatchMetres)
            {
                return CompassFromYawQuaternion(BitConverter.ToSingle(sector, at + 20), BitConverter.ToSingle(sector, at + 28));
            }
        }

        return null;
    }

    /// <summary>
    /// Groups a map folder's <c>.aux</c> and <c>.base</c> files by sector.
    /// </summary>
    /// <param name="names">The map folder's file names.</param>
    /// <returns>Each sector, sorted, with whether it has each file.</returns>
    internal static IReadOnlyList<(string Sector, bool Aux, bool Base)> SectorFiles(IEnumerable<string> names) =>
        names
            .Where(n => n.EndsWith(".aux", StringComparison.Ordinal) || n.EndsWith(".base", StringComparison.Ordinal))
            .GroupBy(n => n.Substring(0, n.LastIndexOf('.')), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, g.Any(n => n.EndsWith(".aux", StringComparison.Ordinal)), g.Any(n => n.EndsWith(".base", StringComparison.Ordinal))))
            .ToList();

    /// <summary>
    /// The model tokens to look for: each camera unit's name after its class (<c>sign.ch_37007</c> -> <c>ch_37007</c>),
    /// with the units and models it stands for, models by path then their units. Unit tokens collide across classes,
    /// so the item type decides between them.
    /// </summary>
    /// <param name="models">The camera and trap models.</param>
    /// <returns>Token to its units and models.</returns>
    private static Dictionary<ulong, List<(PlacingUnit Unit, CameraModel Model)>> Tokens(IReadOnlyList<CameraModel> models)
    {
        var tokens = new Dictionary<ulong, List<(PlacingUnit Unit, CameraModel Model)>>();
        foreach (var model in models)
        {
            foreach (var unit in model.Units)
            {
                var token = ScsToken.Encode(unit.Name.Substring(unit.Name.IndexOf('.') + 1));
                if (!tokens.TryGetValue(token, out var list))
                {
                    tokens[token] = list = [];
                }

                list.Add((unit, model));
            }
        }

        return tokens;
    }

    /// <summary>
    /// Finds the camera items in one sector file: one pass over it, checking each sign or model item header for a
    /// camera unit's model token.
    /// </summary>
    /// <param name="data">The file's bytes.</param>
    /// <param name="sector">The sector name.</param>
    /// <param name="aux">The sector's <c>.aux</c> bytes, where its node records may be.</param>
    /// <param name="base">The sector's <c>.base</c> bytes, likewise.</param>
    /// <param name="tokens">The tokens to look for.</param>
    /// <param name="cameras">The cameras found so far, by uid; a uid found before is kept.</param>
    private static void Scan(
        byte[] data,
        string sector,
        byte[]? aux,
        byte[]? @base,
        Dictionary<ulong, List<(PlacingUnit Unit, CameraModel Model)>> tokens,
        Dictionary<ulong, MapCamera> cameras)
    {
        var end = data.Length - 8;
        for (var at = -TypeOffset; at <= end; at++)
        {
            var type = data[at + TypeOffset];
            if ((type != SignItemType && type != ModelItemType)
                || data[at + TypeOffset + 1] != 0 || data[at + TypeOffset + 2] != 0 || data[at + TypeOffset + 3] != 0
                || !tokens.TryGetValue(BitConverter.ToUInt64(data, at), out var entries))
            {
                continue;
            }

            foreach (var (unit, model) in entries)
            {
                if (unit.ItemType != type)
                {
                    continue;
                }

                var uid = BitConverter.ToUInt64(data, at + UidOffset);
                if (cameras.ContainsKey(uid))
                {
                    break;
                }

                var (x, y, z) = BoundsCentre(data, at + BoundsOffset);
                var nodeAt = at + NodeOffset(data, at, unit.ItemType);
                double? nodeFacing = null;
                if (nodeAt >= at && nodeAt + 8 <= data.Length)
                {
                    var node = BitConverter.ToUInt64(data, nodeAt);
                    nodeFacing = (aux is null ? null : NodeFacing(aux, node, x, z)) ?? (@base is null ? null : NodeFacing(@base, node, x, z));
                }

                var modelName = model.Model.Substring(model.Model.LastIndexOf('/') + 1);
                cameras[uid] = new MapCamera(
                    uid, Math.Round(x, 2), Math.Round(y, 2), Math.Round(z, 2), unit.Name, modelName, sector, Facing(nodeFacing, model.Direction), model.Kind);
                break;
            }
        }
    }

    /// <summary>
    /// The centre of an item's bounding box (first three of five kdop axes = world x, y, z).
    /// </summary>
    /// <param name="data">The sector bytes.</param>
    /// <param name="at">Where the kdop minimums start; the maximums follow.</param>
    /// <returns>The centre.</returns>
    private static (double X, double Y, double Z) BoundsCentre(
        byte[] data,
        int at)
    {
        // Sum as double, like the Python original, so rounded positions match it exactly.
        var centre = new double[3];
        for (var i = 0; i < 3; i++)
        {
            centre[i] = ((double)BitConverter.ToSingle(data, at + (i * 4)) + BitConverter.ToSingle(data, at + 20 + (i * 4))) / 2.0;
        }

        return (centre[0], centre[1], centre[2]);
    }
}
