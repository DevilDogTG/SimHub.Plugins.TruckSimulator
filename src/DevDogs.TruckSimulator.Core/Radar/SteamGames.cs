using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// Where Steam installed ETS2 and ATS: the Steam folder and every library listed in its
/// <c>steamapps\libraryfolders.vdf</c>, each holding <c>steamapps\common\&lt;game&gt;</c>.
/// </summary>
public static class SteamGames
{
    private static readonly Regex PathLine = new(@"""path""\s+""(?<path>(?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant);

    /// <summary>
    /// The game's folder name under <c>steamapps\common</c>.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The folder name, or <see langword="null"/> for another game.</returns>
    public static string? FolderName(TruckGame game) => game switch
    {
        TruckGame.Ets2 => "Euro Truck Simulator 2",
        TruckGame.Ats => "American Truck Simulator",
        _ => null,
    };

    /// <summary>
    /// The game's 64-bit executable under <c>bin\win_x64</c>, which tells the two games apart.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The file name, or <see langword="null"/> for another game.</returns>
    public static string? ExecutableName(TruckGame game) => game switch
    {
        TruckGame.Ets2 => "eurotrucks2.exe",
        TruckGame.Ats => "amtrucks.exe",
        _ => null,
    };

    /// <summary>
    /// The Steam folder and every library its <c>libraryfolders.vdf</c> lists, without repeats.
    /// </summary>
    /// <param name="steamRoot">The Steam folder.</param>
    /// <param name="vdf">The <c>libraryfolders.vdf</c> text, or <see langword="null"/> when there is none.</param>
    /// <returns>The library folders, the Steam folder first.</returns>
    public static IReadOnlyList<string> Libraries(
        string steamRoot,
        string? vdf)
    {
        var libraries = new List<string>();
        void Add(string path)
        {
            var full = Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar)).TrimEnd(Path.DirectorySeparatorChar);
            if (!libraries.Any(l => string.Equals(l, full, StringComparison.OrdinalIgnoreCase)))
            {
                libraries.Add(full);
            }
        }

        Add(steamRoot);
        foreach (Match match in PathLine.Matches(vdf ?? ""))
        {
            Add(match.Groups["path"].Value.Replace(@"\\", @"\"));
        }

        return libraries;
    }

    /// <summary>
    /// Finds the game in the Steam libraries.
    /// </summary>
    /// <param name="steamRoot">The Steam folder, or <see langword="null"/> when Steam is not installed.</param>
    /// <param name="game">The game.</param>
    /// <returns>The game's folder (the one with <c>version.scs</c>), or <see langword="null"/> when no library has it.</returns>
    public static string? FindGame(
        string? steamRoot,
        TruckGame game)
    {
        if (string.IsNullOrWhiteSpace(steamRoot) || FolderName(game) is not { } name)
        {
            return null;
        }

        try
        {
            var vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            var vdf = File.Exists(vdfPath) ? File.ReadAllText(vdfPath) : null;
            return Libraries(steamRoot!, vdf)
                .Select(library => Path.Combine(library, "steamapps", "common", name))
                .FirstOrDefault(folder => IsGameFolder(folder, game));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a folder holds the installed game: its <c>version.scs</c> and its executable.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="game">The game.</param>
    /// <returns><see langword="true"/> for that game's folder.</returns>
    public static bool IsGameFolder(
        string folder,
        TruckGame game)
    {
        try
        {
            return ExecutableName(game) is { } exe
                && File.Exists(Path.Combine(folder, "version.scs"))
                && File.Exists(Path.Combine(folder, "bin", "win_x64", exe));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
