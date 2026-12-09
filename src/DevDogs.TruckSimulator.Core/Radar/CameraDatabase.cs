using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// What enforces the speed limit at a <see cref="SpeedCamera"/>.
/// </summary>
public enum SpeedCameraKind
{
    /// <summary>A fining speed camera.</summary>
    Camera,

    /// <summary>A parked police car that checks passing speeds (ATS speed trap).</summary>
    Trap,
}

/// <summary>
/// A fining speed camera or police speed trap placed on the map.
/// </summary>
/// <param name="Uid">The map item id.</param>
/// <param name="X">World X, in metres (same space as the truck's telemetry position).</param>
/// <param name="Y">World Y (height), in metres.</param>
/// <param name="Z">World Z, in metres.</param>
/// <param name="Model">The camera model, for example <c>speed_camera_ch</c>.</param>
/// <param name="Facing">
/// The travel direction the camera enforces, as a compass heading in degrees (0 = -Z north, 90 = +X
/// east); <see langword="null"/> when the database doesn't say or it enforces both directions.
/// </param>
/// <param name="Kind">Whether it is a camera or a police speed trap.</param>
public sealed record SpeedCamera(
    string Uid,
    double X,
    double Y,
    double Z,
    string Model,
    double? Facing = null,
    SpeedCameraKind Kind = SpeedCameraKind.Camera);

/// <summary>
/// The speed cameras and police speed traps of one game, extracted from that game's map for one game version.
/// </summary>
/// <param name="Game">The game the cameras belong to.</param>
/// <param name="GameVersion">The game version the map was extracted from, for example <c>1.61.1.1</c>.</param>
/// <param name="Cameras">The cameras.</param>
public sealed record CameraDatabase(
    TruckGame Game,
    string GameVersion,
    IReadOnlyList<SpeedCamera> Cameras)
{
    /// <summary>The <c>source</c> of a list built on the player's PC (docs/adr/ADR-0012).</summary>
    public const string BuiltSource = "built";

    private const string ResourcePrefix = "DevDogs.TruckSimulator.Radar/";

    /// <summary>
    /// Gets who made the list, from its metadata: <see cref="BuiltSource"/> for one built on the player's PC, the
    /// maintainer's tool for the embedded lists; empty when the metadata does not say.
    /// </summary>
    public string Source { get; init; } = "";

    /// <summary>Gets when a built list was built (UTC, <c>yyyy-MM-ddTHH:mm:ssZ</c>), or <see langword="null"/>.</summary>
    public string? BuiltAt { get; init; }

    /// <summary>Gets a value indicating whether the list was built on the player's PC.</summary>
    public bool IsBuilt => Source == BuiltSource;

    /// <summary>
    /// Gets the text the list was read from, kept so the list in use can be handed on as is (the Navigation Dash slot's
    /// <c>export</c>, docs/adr/ADR-0012); <see langword="null"/> for a list made in code.
    /// </summary>
    public CameraListFiles? Files { get; init; }

    /// <summary>
    /// Loads the database built into the plugin for a game.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The database, or <see langword="null"/> when the plugin has none for that game.</returns>
    public static CameraDatabase? LoadEmbedded(TruckGame game)
    {
        var folder = game switch
        {
            TruckGame.Ets2 => "ets2",
            TruckGame.Ats => "ats",
            _ => null,
        };
        if (folder is null)
        {
            return null;
        }

        var assembly = typeof(CameraDatabase).Assembly;
        using var csv = OpenResource(assembly, folder + "/camera_db.csv");
        using var meta = OpenResource(assembly, folder + "/camera_db.meta.json");
        if (csv is null || meta is null)
        {
            return null;
        }

        return Parse(game, new CameraListFiles(new StreamReader(meta).ReadToEnd(), new StreamReader(csv).ReadToEnd()));
    }

    /// <summary>
    /// Reads a database from its files' text, as <see cref="Parse(TruckGame, string, TextReader)"/>, and keeps the
    /// text in <see cref="Files"/>.
    /// </summary>
    /// <param name="game">The game the database belongs to.</param>
    /// <param name="files">The <c>camera_db.meta.json</c> and <c>camera_db.csv</c> text.</param>
    /// <returns>The database.</returns>
    /// <exception cref="InvalidDataException">The metadata names a different game.</exception>
    public static CameraDatabase Parse(
        TruckGame game,
        CameraListFiles files)
    {
        if (files is null)
        {
            throw new ArgumentNullException(nameof(files));
        }

        return Parse(game, files.Meta, new StringReader(files.Csv)) with { Files = files };
    }

    /// <summary>
    /// Reads a database: the metadata JSON and the <c>uid,x,y,z,unit,model,sector[,facing][,kind]</c> CSV
    /// written by <c>tools/DevDogs.TruckSimulator.DataTools</c>. The optional <c>facing</c> and <c>kind</c>
    /// columns are found by their header name; databases without them load with unknown facing and as
    /// cameras. Malformed rows are skipped.
    /// </summary>
    /// <param name="game">The game the database belongs to.</param>
    /// <param name="metaJson">The <c>camera_db.meta.json</c> content.</param>
    /// <param name="csv">The <c>camera_db.csv</c> content, header first.</param>
    /// <returns>The database.</returns>
    /// <exception cref="InvalidDataException">The metadata names a different game.</exception>
    public static CameraDatabase Parse(
        TruckGame game,
        string metaJson,
        TextReader csv)
    {
        // Dates stay text: Newtonsoft would otherwise turn built_at into a DateTime and back in the local format.
        var meta = JsonConvert.DeserializeObject<Meta>(metaJson, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None }) ?? new Meta();
        if (!string.Equals(meta.Game, game.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Camera database is for '{meta.Game}', not {game}.");
        }

        var cameras = new List<SpeedCamera>();
        var header = (csv.ReadLine() ?? "").Split(',');
        var facingColumn = Array.IndexOf(header, "facing");
        var kindColumn = Array.IndexOf(header, "kind");
        while (csv.ReadLine() is { } line)
        {
            var cells = line.Split(',');
            if (cells.Length >= 6
                && TryParse(cells[1], out var x)
                && TryParse(cells[2], out var y)
                && TryParse(cells[3], out var z))
            {
                double? facing = facingColumn >= 0 && facingColumn < cells.Length && TryParse(cells[facingColumn], out var f)
                    ? f
                    : null;
                var kind = kindColumn >= 0 && kindColumn < cells.Length && cells[kindColumn] == "trap"
                    ? SpeedCameraKind.Trap
                    : SpeedCameraKind.Camera;
                cameras.Add(new SpeedCamera(cells[0], x, y, z, cells[5], facing, kind));
            }
        }

        return new CameraDatabase(game, meta.GameVersion ?? "", cameras) { Source = meta.Source ?? "", BuiltAt = meta.BuiltAt };
    }

    /// <summary>
    /// Parses a coordinate written with an invariant decimal point.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when the text is a number.</returns>
    private static bool TryParse(
        string text,
        out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// Opens an embedded resource by its path under the radar data folder. MSBuild writes the folder
    /// separator of the logical name as the OS separator, so both separators are accepted.
    /// </summary>
    /// <param name="assembly">The assembly holding the resources.</param>
    /// <param name="path">The path, for example <c>ets2/camera_db.csv</c>.</param>
    /// <returns>The stream, or <see langword="null"/> when there is no such resource.</returns>
    private static Stream? OpenResource(
        Assembly assembly,
        string path)
    {
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.Replace('\\', '/').Equals(ResourcePrefix + path, StringComparison.OrdinalIgnoreCase));

        return name is null ? null : assembly.GetManifestResourceStream(name);
    }

    /// <summary>
    /// The fields of <c>camera_db.meta.json</c> the plugin uses.
    /// </summary>
    private sealed class Meta
    {
        /// <summary>Gets or sets the game id, <c>ets2</c> or <c>ats</c>.</summary>
        [JsonProperty("game")]
        public string? Game { get; set; }

        /// <summary>Gets or sets the game version the map was extracted from.</summary>
        [JsonProperty("game_version")]
        public string? GameVersion { get; set; }

        /// <summary>Gets or sets who made the list.</summary>
        [JsonProperty("source")]
        public string? Source { get; set; }

        /// <summary>Gets or sets when a built list was built.</summary>
        [JsonProperty("built_at")]
        public string? BuiltAt { get; set; }
    }
}
