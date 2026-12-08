using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DevDogs.TruckSimulator.GameData.Cameras;

/// <summary>
/// Writes <c>camera_db.csv</c> and <c>camera_db.meta.json</c>, the files the plugin embeds. The CSV
/// matches the DriveDogs Radar extraction byte for byte, plus trailing <c>facing</c> and <c>kind</c> columns.
/// </summary>
public static class CameraDatabaseFile
{
    /// <summary>The CSV file name.</summary>
    public const string CsvName = "camera_db.csv";

    /// <summary>The metadata file name.</summary>
    public const string MetaName = "camera_db.meta.json";

    /// <summary>The <c>source</c> of the embedded lists, made by the maintainer.</summary>
    public const string DataToolsSource = "DevDogs.TruckSimulator tools/DevDogs.TruckSimulator.DataTools (cameras)";

    /// <summary>The <c>source</c> of a list built on the player's PC from the installed game (docs/adr/ADR-0012).</summary>
    public const string BuiltSource = "built";

    /// <summary>The CSV columns, in order.</summary>
    internal static readonly string[] Columns = ["uid", "x", "y", "z", "unit", "model", "sector", "facing", "kind"];

    /// <summary>
    /// Writes both files into a folder.
    /// </summary>
    /// <param name="directory">The output folder; created when needed.</param>
    /// <param name="game">The game id, <c>ets2</c> or <c>ats</c>.</param>
    /// <param name="gameVersion">The game version the cameras were read from.</param>
    /// <param name="cameras">The cameras.</param>
    public static void Write(
        string directory,
        string game,
        string gameVersion,
        IReadOnlyList<MapCamera> cameras) => Write(directory, Meta(game, gameVersion, cameras), cameras);

    /// <summary>
    /// Writes both files into a folder, with the given metadata.
    /// </summary>
    /// <param name="directory">The output folder; created when needed.</param>
    /// <param name="meta">The metadata, from <see cref="Meta"/> plus any more keys.</param>
    /// <param name="cameras">The cameras.</param>
    public static void Write(
        string directory,
        IReadOnlyList<KeyValuePair<string, object>> meta,
        IReadOnlyList<MapCamera> cameras)
    {
        Directory.CreateDirectory(directory);
        var utf8 = new UTF8Encoding(false);
        File.WriteAllText(Path.Combine(directory, CsvName), ToCsv(cameras), utf8);
        File.WriteAllText(Path.Combine(directory, MetaName), MetaJson(meta), utf8);
    }

    /// <summary>
    /// The metadata of a camera list, in file order.
    /// </summary>
    /// <param name="game">The game id.</param>
    /// <param name="gameVersion">The game version.</param>
    /// <param name="cameras">The cameras.</param>
    /// <param name="source">Who made the list: <see cref="DataToolsSource"/> or <see cref="BuiltSource"/>.</param>
    /// <returns>Each key with a string, whole number or string list value.</returns>
    public static IReadOnlyList<KeyValuePair<string, object>> Meta(
        string game,
        string gameVersion,
        IReadOnlyList<MapCamera> cameras,
        string source = DataToolsSource) =>
    [
        new("game", game),
        new("game_version", gameVersion),
        new("cameras", cameras.Count(c => c.Kind == CameraKind.Camera)),
        new("traps", cameras.Count(c => c.Kind == CameraKind.Trap)),
        new("source", source),
        new("columns", Columns),
        new("coordinates", "world space, metres - same as SCS telemetry truck.world.placement"),
        new("facing", "compass degrees of the travel direction the camera enforces: the item node's forward axis "
            + "turned by the model's speedcam locator (its yaw, and reverse_direction of its hookup) "
            + "(0 = -Z north, 90 = +X east); empty when the node wasn't found, the camera enforces both directions, "
            + "or the row is a trap"),
        new("kind", "camera: a fining speed camera (speedcam hookup); trap: a parked police car that checks speed "
            + "(police_car hookup)"),
    ];

    /// <summary>
    /// Formats the cameras as CSV with LF line endings.
    /// </summary>
    /// <param name="cameras">The cameras.</param>
    /// <returns>The CSV text, header first.</returns>
    internal static string ToCsv(IReadOnlyList<MapCamera> cameras)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(",", Columns)).Append('\n');
        foreach (var c in cameras)
        {
            csv.Append(c.Uid.ToString("x16", CultureInfo.InvariantCulture)).Append(',')
                .Append(Number(c.X)).Append(',')
                .Append(Number(c.Y)).Append(',')
                .Append(Number(c.Z)).Append(',')
                .Append(c.Unit).Append(',')
                .Append(c.Model).Append(',')
                .Append(c.Sector).Append(',')
                .Append(c.Facing is { } facing ? Number(facing) : "").Append(',')
                .Append(c.Kind == CameraKind.Trap ? "trap" : "camera")
                .Append('\n');
        }

        return csv.ToString();
    }

    /// <summary>
    /// Formats a number the way Python prints a float: shortest round-trip digits, always with a
    /// decimal point (<c>44.0</c>, <c>916.5</c>).
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    internal static string Number(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.IndexOf('.') >= 0 || text.IndexOf('E') >= 0 ? text : text + ".0";
    }

    /// <summary>
    /// Writes metadata as indented JSON with LF line endings and a final newline, laid out as System.Text.Json writes
    /// it with <c>WriteIndented</c> and relaxed escaping (what DataTools wrote before this library).
    /// </summary>
    /// <param name="meta">Each key with a string, a whole number or a string array.</param>
    /// <returns>The JSON text.</returns>
    /// <exception cref="ArgumentException">Another kind of value.</exception>
    internal static string MetaJson(IReadOnlyList<KeyValuePair<string, object>> meta)
    {
        var json = new StringBuilder("{\n");
        for (var i = 0; i < meta.Count; i++)
        {
            json.Append("  ").Append(Quote(meta[i].Key)).Append(": ");
            switch (meta[i].Value)
            {
                case string text:
                    json.Append(Quote(text));
                    break;
                case int or long:
                    json.Append(Convert.ToString(meta[i].Value, CultureInfo.InvariantCulture));
                    break;
                case IEnumerable<string> items:
                    json.Append("[\n").Append(string.Join(",\n", items.Select(item => "    " + Quote(item)))).Append("\n  ]");
                    break;
                default:
                    throw new ArgumentException($"Unsupported metadata value for '{meta[i].Key}'.", nameof(meta));
            }

            json.Append(i < meta.Count - 1 ? ",\n" : "\n");
        }

        return json.Append("}\n").ToString();
    }

    /// <summary>
    /// A JSON string literal: quotes, backslashes and control characters escaped; other characters as they are.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The literal.</returns>
    private static string Quote(string text)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in text)
        {
            quoted.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\b' => "\\b",
                '\f' => "\\f",
                < ' ' => "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture),
                _ => c.ToString(),
            });
        }

        return quoted.Append('"').ToString();
    }
}
