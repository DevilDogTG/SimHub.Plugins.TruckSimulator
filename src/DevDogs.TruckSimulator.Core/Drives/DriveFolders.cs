using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Where a drive's two files are (docs/adr/ADR-0018):
/// <c>&lt;root&gt;\&lt;game&gt;\&lt;profile&gt;\&lt;truck id&gt;\&lt;yyyyMMdd-HHmmss&gt;Z.csv.gz</c> and the same name with <c>.json</c>.
/// </summary>
public static class DriveFolders
{
    /// <summary>The data file's extension.</summary>
    public const string DataExtension = ".csv.gz";

    /// <summary>The information file's extension.</summary>
    public const string InfoExtension = ".json";

    /// <summary>
    /// What is put behind the name of a damaged file that a repair could not take over whole. It stays beside the drive and
    /// goes with it.
    /// </summary>
    public const string DamagedExtension = ".damaged";

    /// <summary>The folder of drives whose profile is not known.</summary>
    public const string UnknownProfile = "unknown";

    /// <summary>The longest name made for a folder, so the whole path stays within Windows' limit.</summary>
    internal const int MaxNameLength = 60;

    // Fixed rather than Path.GetInvalidFileNameChars, which depends on the system the code runs on.
    private const string InvalidCharacters = "<>:\"/\\|?*";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private const string TimeFormat = "yyyyMMdd-HHmmss";

    private static readonly Regex FileName = new(@"^\d{8}-\d{6}Z$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A game's folder name.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns><c>ETS2</c> or <c>ATS</c>.</returns>
    public static string GameName(TruckGame game) => game == TruckGame.Ats ? "ATS" : "ETS2";

    /// <summary>
    /// Makes a name safe for a folder: a player can call a profile almost anything. Two names can give the same folder;
    /// the exact name is in each drive's information file.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The folder's name; <see cref="UnknownProfile"/> for an empty one.</returns>
    public static string SafeName(string? name)
    {
        var safe = new StringBuilder();
        foreach (var character in name ?? "")
        {
            safe.Append(character < ' ' || InvalidCharacters.IndexOf(character) >= 0 ? '_' : character);
        }

        if (safe.Length > MaxNameLength)
        {
            safe.Length = char.IsHighSurrogate(safe[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        }

        // Windows drops dots and spaces at a name's end, so the folder made would not be the one asked for; "." and ".."
        // are other folders.
        var result = safe.ToString().Trim(' ').TrimEnd('.', ' ');
        if (result.Length == 0)
        {
            return string.IsNullOrWhiteSpace(name) ? UnknownProfile : "_";
        }

        return ReservedNames.Contains(result.Split('.')[0].TrimEnd(' ')) ? "_" + result : result;
    }

    /// <summary>
    /// The folder of a drive.
    /// </summary>
    /// <param name="root">The history's folder.</param>
    /// <param name="game">The game.</param>
    /// <param name="profile">The profile's name, or <see langword="null"/> when not known.</param>
    /// <param name="truckId">The game's truck id.</param>
    /// <returns>The folder.</returns>
    public static string For(
        string root,
        TruckGame game,
        string? profile,
        string truckId) => Path.Combine(root, GameName(game), SafeName(profile), SafeName(truckId));

    /// <summary>
    /// A drive's file name without an extension.
    /// </summary>
    /// <param name="startedAt">When it started, UTC.</param>
    /// <returns>The name.</returns>
    public static string Name(DateTime startedAt) => startedAt.ToString(TimeFormat, CultureInfo.InvariantCulture) + "Z";

    /// <summary>
    /// When a drive started, from its file name.
    /// </summary>
    /// <param name="infoPath">The information file.</param>
    /// <returns>The time, UTC, or <see langword="null"/> when the name is not a drive's.</returns>
    public static DateTime? StartOf(string infoPath) =>
        DateTime.TryParseExact(
            Path.GetFileNameWithoutExtension(infoPath),
            TimeFormat + "'Z'",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var start)
            ? start
            : null;

    /// <summary>
    /// The data file beside an information file.
    /// </summary>
    /// <param name="infoPath">The information file.</param>
    /// <returns>The data file.</returns>
    public static string DataPath(string infoPath) =>
        infoPath.Substring(0, infoPath.Length - InfoExtension.Length) + DataExtension;

    /// <summary>
    /// The information file beside a data file.
    /// </summary>
    /// <param name="dataPath">The data file.</param>
    /// <returns>The information file.</returns>
    public static string InfoPath(string dataPath) =>
        dataPath.Substring(0, dataPath.Length - DataExtension.Length) + InfoExtension;

    /// <summary>
    /// Whether a file is where a drive's information file can be: four folders deep under the history's folder in a game's
    /// folder, with a drive's name. Says nothing about what is in it.
    /// </summary>
    /// <param name="root">The history's folder.</param>
    /// <param name="infoPath">The file.</param>
    /// <returns><see langword="true"/> when the place and the name are a drive's.</returns>
    public static bool IsInfoPath(
        string root,
        string infoPath)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(infoPath))
        {
            return false;
        }

        string full;
        string fullRoot;
        try
        {
            full = Path.GetFullPath(infoPath);
            fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)
            || !full.EndsWith(InfoExtension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = full.Substring(fullRoot.Length).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Length == 4
            && parts.All(part => part.Length > 0)
            && (string.Equals(parts[0], "ETS2", StringComparison.OrdinalIgnoreCase)
                || string.Equals(parts[0], "ATS", StringComparison.OrdinalIgnoreCase))
            && FileName.IsMatch(parts[3].Substring(0, parts[3].Length - InfoExtension.Length));
    }
}
