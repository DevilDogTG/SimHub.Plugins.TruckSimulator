using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.GameData.Archives;

namespace DevDogs.TruckSimulator.GameData.Files;

/// <summary>
/// An installed game as its <c>version.scs</c> says: <c>version.sii</c>, unit <c>fs_pack_set</c>, with
/// <c>application: eut2</c> or <c>ats</c> and <c>version: "1.62.3.3"</c>.
/// </summary>
/// <param name="Folder">The game's folder.</param>
/// <param name="Game">The game id: <c>ets2</c> or <c>ats</c>.</param>
/// <param name="Version">The full game version, for example <c>1.62.3.3</c>.</param>
public sealed record InstalledGame(
    string Folder,
    string Game,
    string Version)
{
    private static readonly Regex PackSet = new(
        @"fs_pack_set\s*:\s*[\w.]+\s*\{(?<body>.*?)\}",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex Application = new(
        @"^\s*application\s*:\s*""?(?<value>[\w]+)""?",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex VersionLine = new(
        @"^\s*version\s*:\s*""(?<value>[^""]+)""",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>Gets the map folder of the game: <c>map/europe</c> or <c>map/usa</c>.</summary>
    public string MapFolder => MapFolderOf(Game);

    /// <summary>
    /// The map folder of a game.
    /// </summary>
    /// <param name="game">The game id: <c>ets2</c> or <c>ats</c>.</param>
    /// <returns><c>map/europe</c> or <c>map/usa</c>.</returns>
    /// <exception cref="ArgumentException">Another game id.</exception>
    public static string MapFolderOf(string game) => game switch
    {
        "ets2" => "map/europe",
        "ats" => "map/usa",
        _ => throw new ArgumentException($"Unknown game '{game}'; use ets2 or ats.", nameof(game)),
    };

    /// <summary>
    /// Reads which game and version a folder holds.
    /// </summary>
    /// <param name="folder">The game's folder.</param>
    /// <returns>The game.</returns>
    /// <exception cref="FileNotFoundException">The folder has no <c>version.scs</c>.</exception>
    /// <exception cref="InvalidDataException"><c>version.scs</c> does not say which game and version.</exception>
    public static InstalledGame Read(string folder)
    {
        var file = Path.Combine(folder, "version.scs");
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"{folder} has no version.scs: not an ETS2 or ATS folder.", file);
        }

        using var archive = HashFsV2Archive.Open(file);
        var data = archive.ReadFile("version.sii") ?? throw new InvalidDataException($"{file} has no version.sii.");
        return Parse(folder, Encoding.UTF8.GetString(data)) ?? throw new InvalidDataException($"{file}: version.sii does not name the game and its version.");
    }

    /// <summary>
    /// Reads the game and version from <c>version.sii</c>.
    /// </summary>
    /// <param name="folder">The game's folder.</param>
    /// <param name="sii">The text of <c>version.sii</c>.</param>
    /// <returns>The game, or <see langword="null"/> when the text does not say.</returns>
    internal static InstalledGame? Parse(
        string folder,
        string sii)
    {
        var unit = PackSet.Match(sii);
        if (!unit.Success)
        {
            return null;
        }

        var body = unit.Groups["body"].Value;
        var application = Application.Match(body);
        var version = VersionLine.Match(body);
        if (!application.Success || !version.Success)
        {
            return null;
        }

        var game = application.Groups["value"].Value switch
        {
            "eut2" => "ets2",
            "ats" => "ats",
            _ => null,
        };
        return game is null ? null : new InstalledGame(folder, game, version.Groups["value"].Value);
    }
}
