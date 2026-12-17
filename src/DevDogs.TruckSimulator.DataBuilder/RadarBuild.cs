using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DevDogs.TruckSimulator.GameData.Cameras;
using DevDogs.TruckSimulator.GameData.Companies;
using DevDogs.TruckSimulator.GameData.Files;

namespace DevDogs.TruckSimulator.DataBuilder;

/// <summary>
/// Builds one game's radar camera list from its installed archives into the player's store, with DataTools' rules
/// (docs/adr/ADR-0012). Reports on <c>output</c>: <c>game &lt;id&gt; &lt;version&gt; &lt;n&gt; archives</c>, then
/// <see cref="ProgressLines"/>, then <c>done &lt;n&gt; cameras, &lt;m&gt; traps</c>; errors go to <c>error</c> as
/// <c>error: &lt;message&gt;</c>.
/// </summary>
internal static class RadarBuild
{
    /// <summary>Exit code: the list was built and is in place.</summary>
    public const int Done = 0;

    /// <summary>Exit code: the build failed; the previous list, if any, is unchanged.</summary>
    public const int Failed = 1;

    /// <summary>Exit code: the command line is wrong.</summary>
    public const int Usage = 2;

    /// <summary>Exit code: another build of the same game is running.</summary>
    public const int Busy = 3;

    /// <summary>
    /// Builds a game's list.
    /// </summary>
    /// <param name="gameFolder">The installed game's folder.</param>
    /// <param name="store">The store to put the list in.</param>
    /// <param name="output">Where progress goes.</param>
    /// <param name="error">Where errors go.</param>
    /// <param name="builderVersion">This builder's version, written into the list's metadata.</param>
    /// <param name="utcNow">The clock, for the build time.</param>
    /// <returns><see cref="Done"/>, <see cref="Failed"/> or <see cref="Busy"/>.</returns>
    public static int Run(
        string gameFolder,
        RadarStore store,
        TextWriter output,
        TextWriter error,
        string builderVersion,
        Func<DateTime> utcNow)
    {
        InstalledGame game;
        try
        {
            gameFolder = Path.GetFullPath(gameFolder);
            game = InstalledGame.Read(gameFolder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error.WriteLine($"error: {ex.Message}");
            return Failed;
        }

        using var gate = store.Lock(game.Game);
        if (gate is null)
        {
            error.WriteLine($"error: another build of the {game.Game} camera list is running.");
            return Busy;
        }

        store.RemoveLeftovers(game.Game);
        string? build = null;
        try
        {
            var progress = new ProgressLines(output);
            progress.Step(0, "Opening the game's archives");
            using var files = new ArchiveGameFiles(gameFolder);
            output.WriteLine($"game {game.Game} {game.Version} {files.Archives.Count} archives");
            foreach (var skipped in files.Skipped)
            {
                output.WriteLine($"note: {skipped} is not a HashFS v2 archive (not the base game or a DLC): left out.");
            }

            var scan = CameraModels.Find(
                files,
                (done, total) => progress.Report(0.02 + (0.20 * done / Math.Max(total, 1)), $"Reading the models ({done:N0} of {total:N0})"));
            if (scan.ModelsRead < scan.Models)
            {
                output.WriteLine($"note: {scan.Models - scan.ModelsRead} of {scan.Models} sign and world models have no .pmg in the game.");
            }

            if (scan.Cameras.Count == 0)
            {
                error.WriteLine($"error: no speed camera models found in {gameFolder}.");
                return Failed;
            }

            var cameras = MapCameras.Find(
                files,
                game.MapFolder,
                scan.Cameras,
                (done, total) => progress.Report(0.22 + (0.68 * done / Math.Max(total, 1)), $"Reading the map ({done:N0} of {total:N0} sectors)"));
            if (cameras.Count == 0)
            {
                error.WriteLine($"error: no speed cameras placed in {game.MapFolder} of {gameFolder}.");
                return Failed;
            }

            // The companies' depots, for special transport's companies (docs/adr/ADR-0014): built in the same run and
            // kept beside the camera list. A failure here leaves the depot list out, never the camera list.
            IReadOnlyList<MapDepot> depots = [];
            IReadOnlyDictionary<string, string> names = new Dictionary<string, string>();
            try
            {
                names = CompanyNames.Read(files);
                depots = MapDepots.Find(
                    files,
                    game.MapFolder,
                    names.Keys,
                    (done, total) => progress.Report(0.90 + (0.08 * done / Math.Max(total, 1)), $"Reading the depots ({done:N0} of {total:N0} sectors)"));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
            {
                output.WriteLine($"note: the depot list was not built: {ex.Message}");
            }

            if (depots.Count == 0)
            {
                output.WriteLine("note: no company depots found; special transport's companies stay unknown.");
            }

            progress.Step(0.98, "Writing the camera list");
            build = store.NewBuildFolder(game.Game);
            CameraDatabaseFile.Write(build, Meta(game, cameras, files.Archives, builderVersion, utcNow()), cameras);
            if (depots.Count > 0)
            {
                DepotListFile.Write(build, depots, names);
            }

            store.Install(game.Game, build);
            build = null;
            progress.Step(1, "Done");

            var traps = cameras.Count(c => c.Kind == CameraKind.Trap);
            output.WriteLine($"done {cameras.Count - traps} cameras, {traps} traps, {depots.Count} depots -> {store.GameFolder(game.Game)}");
            return Done;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            error.WriteLine($"error: {ex.Message}");
            return Failed;
        }
        finally
        {
            if (build is not null)
            {
                RadarStore.TryDelete(build);
            }
        }
    }

    /// <summary>
    /// The metadata of a built list: DataTools' keys with <c>source: built</c>, then the builder, the build time (UTC),
    /// the game folder and the archives read.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="cameras">The cameras.</param>
    /// <param name="archives">The archives, in mount order.</param>
    /// <param name="builderVersion">The builder's version.</param>
    /// <param name="builtAt">The build time, UTC.</param>
    /// <returns>The metadata.</returns>
    internal static IReadOnlyList<KeyValuePair<string, object>> Meta(
        InstalledGame game,
        IReadOnlyList<MapCamera> cameras,
        IReadOnlyList<string> archives,
        string builderVersion,
        DateTime builtAt) =>
        CameraDatabaseFile.Meta(game.Game, game.Version, cameras, CameraDatabaseFile.BuiltSource)
            .Concat(
            [
                new("builder", "DevDogs.TruckSimulator.DataBuilder " + builderVersion),
                new("built_at", builtAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                new("game_folder", game.Folder),
                new("archives", archives),
            ])
            .ToList();
}
