using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.GameData.Files;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.GameData.Cameras;

/// <summary>
/// What a placed enforcement model is.
/// </summary>
public enum CameraKind
{
    /// <summary>A fining speed camera (a <c>speedcam.*</c> hookup).</summary>
    Camera,

    /// <summary>A parked police car that checks speed (a <c>police_car.*</c> hookup), the ATS speed trap.</summary>
    Trap,
}

/// <summary>
/// A unit that places a model on the map.
/// </summary>
/// <param name="Name">The unit name, for example <c>sign.ch_37007</c> or <c>model.nm_474</c>.</param>
/// <param name="ItemType">The map item type that places it: <see cref="MapCameras.SignItemType"/> or <see cref="MapCameras.ModelItemType"/>.</param>
public sealed record PlacingUnit(
    string Name,
    uint ItemType);

/// <summary>
/// A sign or world model that enforces speed: a fining speed camera or a police speed trap.
/// </summary>
/// <param name="Model">The model path without extension, for example <c>model/sign/traffic/ch/speed_camera_ch</c>.</param>
/// <param name="Units">The <c>sign_model</c> and <c>model_def</c> units that place it, for example <c>sign.ch_37007</c>.</param>
/// <param name="Direction">
/// The travel direction the camera enforces, in degrees clockwise from the node's forward axis;
/// <see langword="null"/> when its camera locators enforce more than one direction (a two-way camera),
/// and for a trap.
/// </param>
/// <param name="Kind">Whether it is a camera or a police speed trap.</param>
public sealed record CameraModel(
    string Model,
    IReadOnlyList<PlacingUnit> Units,
    double? Direction,
    CameraKind Kind = CameraKind.Camera);

/// <summary>
/// The outcome of looking for camera models.
/// </summary>
/// <param name="Cameras">The camera and trap models found.</param>
/// <param name="Models">How many distinct sign and world models the game defines.</param>
/// <param name="ModelsRead">How many of their <c>.pmg</c> files were there and read.</param>
public sealed record CameraModelScan(
    IReadOnlyList<CameraModel> Cameras,
    int Models,
    int ModelsRead);

/// <summary>
/// Finds the models that enforce speed. ETS2 places cameras as sign items and ATS as model items, so
/// the candidates are the models of the <c>sign_model</c> units in <c>def/world/sign*.sii</c> and of the
/// <c>model_def</c> units in <c>def/world/model*.sii</c>. A model is a camera when its <c>.pmg</c> has a
/// <c>speedcam.*</c> hookup other than <c>speedcam.toll</c> (Scandinavian toll gates, not speed
/// enforcement), and a police speed trap when it has a <c>police_car.*</c> hookup instead (the parked
/// police car that checks passing speeds, <c>unit/hookup/police_car.sii</c>). Port of the DriveDogs Radar
/// <c>tools/scan_cameras.py</c>, plus the direction each camera enforces.
/// </summary>
public static class CameraModels
{
    /// <summary>
    /// How much of each <c>.pmg</c> is read first: its locators and hookup names come before the geometry, so the
    /// whole file (ETS2 1.62: 18,177 models, 4.6 GB) is read only when they reach past this (ETS2 4 files, ATS 15).
    /// </summary>
    internal const int PmgStartBytes = 16 * 1024;

    private const string SpeedCameraHookupPrefix = "speedcam.";
    private const string TollHookup = "speedcam.toll";
    private const string PoliceCarHookupPrefix = "police_car.";

    /// <summary>
    /// Locators of one model whose directions are within this many degrees enforce the same direction.
    /// </summary>
    private const double SameDirectionDegrees = 5;

    private static readonly byte[] SpeedCameraBytes = Encoding.ASCII.GetBytes(SpeedCameraHookupPrefix);
    private static readonly byte[] PoliceCarBytes = Encoding.ASCII.GetBytes(PoliceCarHookupPrefix);

    /// <summary>
    /// Turns, in degrees, for models whose camera hookup contradicts how the map places them, applied on
    /// top of <see cref="Direction"/>. Keep this short: each entry needs in-game evidence.
    /// </summary>
    /// <remarks>
    /// <c>speedcamera_small_01_it</c>: its <c>speedcam.20</c> locator puts every placed camera's trigger
    /// point on the carriageway going the other way, while <c>speedcamera_small_02_orange_it</c> has the
    /// same locator with <c>speedcam.r</c> and comes out right. In game (owner report 2026-11-01, Italian
    /// toll section) the radar alerted for the camera across the road and not for the one on the truck's
    /// side.
    /// </remarks>
    private static readonly Dictionary<string, double> DirectionCorrections = new(StringComparer.Ordinal)
    {
        ["model2/speedcamera/speedcamera_small_01_it"] = 180,
    };

    private static readonly Regex UnitPattern = new(
        @"^\s*(sign_model|model_def)\s*:\s*([\w.]+)\s*\{(.*?)^\s*\}",
        RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ModelDescPattern = new(
        "model_desc\\s*:\\s*\"/?([^\"]+)\\.pmd\"",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex HookupUnitPattern = new(
        @"^\s*speed_camera\s*:\s*([\w.]+)\s*\{(.*?)^\s*\}",
        RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ReverseDirectionPattern = new(
        @"^\s*reverse_direction\s*:\s*true\b",
        RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Scans the game's files.
    /// </summary>
    /// <param name="files">The game's files: an extracted game or the installed archives.</param>
    /// <param name="progress">Called after each model with the models done and the total, or <see langword="null"/>.</param>
    /// <returns>The camera and trap models found, sorted by model path.</returns>
    /// <exception cref="InvalidOperationException">The game defines no speed camera hookups, or a camera's model is not a PMG 0x15 file.</exception>
    public static CameraModelScan Find(
        IGameFiles files,
        Action<int, int>? progress = null)
    {
        var hookups = files.Read("unit/hookup/speed_camera.sii")
            ?? throw new InvalidOperationException(
                $"unit/hookup/speed_camera.sii not found in {files.Source}; it says which camera hookups enforce the reverse direction.");

        var reversed = ReversedHookups(Encoding.UTF8.GetString(hookups));
        var units = UnitsByModel(files);
        var cameras = new List<CameraModel>();
        var read = 0;
        var done = 0;

        foreach (var entry in units.OrderBy(u => u.Key, StringComparer.Ordinal))
        {
            progress?.Invoke(done++, units.Count);
            var path = entry.Key + ".pmg";
            var start = files.ReadStart(path, PmgStartBytes);
            if (start is null)
            {
                continue;
            }

            read++;
            var locators = PmgLocators.TryRead(start);
            if (locators is null)
            {
                var whole = start.Length < PmgStartBytes ? start : files.Read(path)!;
                if (IndexOf(whole, SpeedCameraBytes) < 0 && IndexOf(whole, PoliceCarBytes) < 0)
                {
                    continue;
                }

                locators = PmgLocators.Read(whole);
            }

            var withHookup = locators.Where(l => l.Hookup is not null).ToList();
            var cameraLocators = withHookup
                .Where(l => l.Hookup!.StartsWith(SpeedCameraHookupPrefix, StringComparison.Ordinal) && l.Hookup != TollHookup)
                .ToList();
            if (cameraLocators.Count > 0)
            {
                cameras.Add(new CameraModel(entry.Key, entry.Value, Corrected(entry.Key, Direction(cameraLocators, reversed))));
            }
            else if (withHookup.Any(l => l.Hookup!.StartsWith(PoliceCarHookupPrefix, StringComparison.Ordinal)))
            {
                // A parked car watching a field of view, not a travel direction: it alerts from either side.
                cameras.Add(new CameraModel(entry.Key, entry.Value, null, CameraKind.Trap));
            }
        }

        progress?.Invoke(units.Count, units.Count);
        return new CameraModelScan(cameras, units.Count, read);
    }

    /// <summary>
    /// The direction a camera model enforces, relative to its node's forward axis. A camera locator's
    /// forward axis looks at the traffic it measures, so it enforces the opposite heading, unless its
    /// hookup has <c>reverse_direction</c>. Calibrated on <c>speed_camera_ch</c> (ADR-0005's Berlin fines):
    /// locator turned 180°, plain hookup, enforces the node's own forward direction.
    /// </summary>
    /// <param name="locators">The model's camera locators.</param>
    /// <param name="reversed">The hookups that enforce the reverse direction.</param>
    /// <returns>Degrees clockwise from the node's forward axis, 0..360; <see langword="null"/> when the locators disagree.</returns>
    internal static double? Direction(
        IReadOnlyList<PmgLocator> locators,
        ISet<string> reversed)
    {
        var directions = locators
            .Select(l => Normalize(MapCameras.CompassFromYawQuaternion(l.Rotation.W, l.Rotation.Y) + (reversed.Contains(l.Hookup!) ? 0 : 180)))
            .ToList();
        var first = directions[0];
        return directions.All(d => AngleBetween(d, first) <= SameDirectionDegrees) ? first : null;
    }

    /// <summary>
    /// Applies a model's entry in <see cref="DirectionCorrections"/>, if any.
    /// </summary>
    /// <param name="model">The model path without extension.</param>
    /// <param name="direction">The direction from the model's locators.</param>
    /// <returns>The corrected direction; two-way (<see langword="null"/>) stays two-way.</returns>
    internal static double? Corrected(
        string model,
        double? direction) =>
        direction is { } d && DirectionCorrections.TryGetValue(model, out var turn) ? Normalize(d + turn) : direction;

    /// <summary>
    /// Reads which <c>speed_camera</c> hookups enforce the reverse direction.
    /// </summary>
    /// <param name="sii">The content of <c>unit/hookup/speed_camera.sii</c>.</param>
    /// <returns>The hookup names with <c>reverse_direction: true</c>, for example <c>speedcam.r</c>.</returns>
    internal static ISet<string> ReversedHookups(string sii) =>
        new HashSet<string>(
            HookupUnitPattern.Matches(sii).Cast<Match>()
                .Where(m => ReverseDirectionPattern.IsMatch(m.Groups[2].Value))
                .Select(m => m.Groups[1].Value),
            StringComparer.Ordinal);

    /// <summary>
    /// Wraps an angle into 0..360, keeping one decimal.
    /// </summary>
    /// <param name="degrees">The angle.</param>
    /// <returns>The wrapped angle.</returns>
    internal static double Normalize(double degrees)
    {
        var wrapped = Math.Round(((degrees % 360) + 360) % 360, 1);
        return wrapped >= 360 ? 0 : wrapped;
    }

    /// <summary>
    /// Reads which <c>sign_model</c> and <c>model_def</c> units use which model: every <c>def/world/sign*.sii</c> and
    /// <c>model*.sii</c> (names compared without case, as a Windows file search does), in name order.
    /// </summary>
    /// <param name="files">The game's files.</param>
    /// <returns>Model path (no extension) to the units that place it.</returns>
    internal static Dictionary<string, IReadOnlyList<PlacingUnit>> UnitsByModel(IGameFiles files)
    {
        var byModel = new Dictionary<string, List<PlacingUnit>>(StringComparer.Ordinal);
        var names = files.Files("def/world")
            .Where(n => n.EndsWith(".sii", StringComparison.OrdinalIgnoreCase)
                && (n.StartsWith("sign", StringComparison.OrdinalIgnoreCase) || n.StartsWith("model", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(n => n, StringComparer.Ordinal);

        foreach (var name in names)
        {
            var data = files.Read("def/world/" + name);
            if (data is null)
            {
                continue;
            }

            foreach (var (unit, model) in ParseUnits(Encoding.UTF8.GetString(data)))
            {
                if (!byModel.TryGetValue(model, out var list))
                {
                    byModel[model] = list = [];
                }

                list.Add(unit);
            }
        }

        return byModel.ToDictionary(e => e.Key, e => (IReadOnlyList<PlacingUnit>)e.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// Extracts <c>sign_model</c> and <c>model_def</c> units and their model from SII text.
    /// </summary>
    /// <param name="sii">The SII file content.</param>
    /// <returns>Each unit with its model path (no extension, no leading slash).</returns>
    internal static IEnumerable<(PlacingUnit Unit, string Model)> ParseUnits(string sii)
    {
        foreach (Match unit in UnitPattern.Matches(sii))
        {
            var model = ModelDescPattern.Match(unit.Groups[3].Value);
            if (model.Success)
            {
                var itemType = unit.Groups[1].Value == "sign_model" ? MapCameras.SignItemType : MapCameras.ModelItemType;
                yield return (new PlacingUnit(unit.Groups[2].Value, itemType), model.Groups[1].Value);
            }
        }
    }

    /// <summary>
    /// The first offset of a byte pattern.
    /// </summary>
    /// <param name="data">The bytes to search.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="start">Where to start.</param>
    /// <returns>The offset, or -1.</returns>
    internal static int IndexOf(
        byte[] data,
        byte[] pattern,
        int start = 0)
    {
        var last = data.Length - pattern.Length;
        for (var i = Math.Max(start, 0); i <= last; i++)
        {
            // The first byte with Array.IndexOf (a fast loop on every runtime), then the rest.
            i = Array.IndexOf(data, pattern[0], i, last - i + 1);
            if (i < 0)
            {
                return -1;
            }

            var j = 1;
            while (j < pattern.Length && data[i + j] == pattern[j])
            {
                j++;
            }

            if (j == pattern.Length)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The smaller angle between two headings.
    /// </summary>
    /// <param name="a">One heading.</param>
    /// <param name="b">The other heading.</param>
    /// <returns>Degrees, 0..180.</returns>
    private static double AngleBetween(
        double a,
        double b)
    {
        var delta = Math.Abs(a - b) % 360;
        return delta > 180 ? 360 - delta : delta;
    }
}
