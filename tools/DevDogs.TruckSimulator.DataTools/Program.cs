using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DevDogs.TruckSimulator.GameData.Cameras;
using DevDogs.TruckSimulator.GameData.Files;

namespace DevDogs.TruckSimulator.DataTools;

/// <summary>
/// Maintainer tool that generates the plugin's embedded game data from an extracted or installed game.
/// </summary>
internal static class Program
{
    private const string Usage = """
        usage: dotnet run --project tools/DevDogs.TruckSimulator.DataTools -- cameras
                 --base <extracted game root, e.g. ...\Extracted\base\1.61.1.9>  --game ets2|ats
               | --from-game <installed game folder, e.g. ...\steamapps\common\Euro Truck Simulator 2>
                 --out <folder, e.g. src/DevDogs.TruckSimulator.Core/Radar/Data/ets2>
                 [--game-version <version>]     default: the --base folder name, or the installed game's version
                 [--allow-missing-models]       --base only: continue when sign or world model .pmg files aren't extracted
        --from-game reads the game's own archives (base game and DLC, docs/adr/ADR-0012); --game is read from it.
        """;

    /// <summary>
    /// Runs a command.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>0 on success.</returns>
    public static int Main(string[] args)
    {
        try
        {
            return args.FirstOrDefault() switch
            {
                "cameras" => Cameras(Options(args.Skip(1))),
                _ => Fail(Usage),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException or InvalidDataException)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>
    /// Generates the camera database for one game.
    /// </summary>
    /// <param name="options">The parsed options.</param>
    /// <returns>0 on success.</returns>
    private static int Cameras(Dictionary<string, string> options)
    {
        var output = Required(options, "out");
        string game;
        string gameVersion;
        IGameFiles files;
        if (options.TryGetValue("from-game", out var gameFolder) && gameFolder.Length > 0)
        {
            var installed = InstalledGame.Read(gameFolder);
            game = installed.Game;
            gameVersion = options.GetValueOrDefault("game-version") ?? installed.Version;
            var archives = new ArchiveGameFiles(gameFolder);
            files = archives;
            Console.WriteLine($"{game} {installed.Version}: {archives.Archives.Count} archives in {gameFolder}");
            foreach (var skipped in archives.Skipped)
            {
                Console.WriteLine($"note: {skipped} is not a HashFS v2 archive: left out.");
            }
        }
        else
        {
            var baseDirectory = Required(options, "base");
            game = Required(options, "game");
            gameVersion = options.GetValueOrDefault("game-version") ?? new DirectoryInfo(baseDirectory).Name;
            files = new FolderGameFiles(baseDirectory);
        }

        using (files)
        {
            var mapFolder = InstalledGame.MapFolderOf(game);
            var scan = CameraModels.Find(files);
            var missing = scan.Models - scan.ModelsRead;
            var traps = scan.Cameras.Count(c => c.Kind == CameraKind.Trap);
            Console.WriteLine($"{scan.Cameras.Count - traps} camera and {traps} trap models in {scan.ModelsRead} of {scan.Models} sign and world models read");
            if (missing > 0 && !options.ContainsKey("allow-missing-models"))
            {
                return Fail(
                    $"{missing} sign and world models have no .pmg in {files.Source}; a camera among them would be missed. "
                    + "Extract their .pmg files, or pass --allow-missing-models to accept the result.");
            }

            if (scan.Cameras.Count == 0)
            {
                return Fail($"No camera models found in {files.Source}.");
            }

            var cameras = MapCameras.Find(files, mapFolder, scan.Cameras);
            if (cameras.Count == 0)
            {
                return Fail($"No cameras placed in {mapFolder} of {files.Source}.");
            }

            CameraDatabaseFile.Write(output, game, gameVersion, cameras);
            var placedTraps = cameras.Count(c => c.Kind == CameraKind.Trap);
            var withoutFacing = cameras.Count(c => c.Kind == CameraKind.Camera && c.Facing is null);
            Console.WriteLine($"{cameras.Count - placedTraps} cameras ({withoutFacing} without facing) and {placedTraps} traps placed on the map -> {output}");
            return 0;
        }
    }

    /// <summary>
    /// Parses <c>--name value</c> pairs and <c>--flag</c> switches.
    /// </summary>
    /// <param name="args">The arguments after the command.</param>
    /// <returns>The options by name.</returns>
    private static Dictionary<string, string> Options(IEnumerable<string> args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (!list[i].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected argument '{list[i]}'.\n{Usage}");
            }

            var name = list[i][2..];
            var hasValue = i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal);
            options[name] = hasValue ? list[++i] : "";
        }

        return options;
    }

    /// <summary>
    /// Gets a required option.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="name">The option name.</param>
    /// <returns>The value.</returns>
    private static string Required(
        Dictionary<string, string> options,
        string name) =>
        options.TryGetValue(name, out var value) && value.Length > 0
            ? value
            : throw new ArgumentException($"Missing --{name}.\n{Usage}");

    /// <summary>
    /// Prints an error.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>1.</returns>
    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
