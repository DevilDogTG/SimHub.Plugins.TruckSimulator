using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// The radar's camera lists for Navigation Dash (docs/adr/ADR-0012): an AppDomain data slot holding BCL types only, as
/// the add-on slot (docs/adr/ADR-0007), so neither plugin references the other's assembly. This plugin sets it and
/// Navigation Dash reads it; without it (an older plugin) Navigation Dash keeps reading the embedded list.
/// </summary>
public static class RadarSlot
{
    /// <summary>
    /// The AppDomain data slot: a read-only <see cref="IDictionary{TKey, TValue}"/> of string to object with
    /// <c>version</c> (string), <c>describe</c>, <c>export</c> and <c>build</c> (see <see cref="Create"/>). A breaking
    /// change needs a new name (<c>...Radar.v2</c>).
    /// </summary>
    public const string SlotName = "DevDogs.TruckSimulator.Radar.v1";

    /// <summary><c>build</c>'s <c>state</c>: the list was built and is in use.</summary>
    public const string Done = "done";

    /// <summary><c>build</c>'s <c>state</c>: no list was built; the list in use did not change.</summary>
    public const string Failed = "failed";

    /// <summary>
    /// <c>build</c>'s <c>state</c>: the build was cancelled, by this caller or by the player on the plugin page (its
    /// Cancel stops any running build), or the caller stopped waiting for a build it joined; the list in use did not
    /// change.
    /// </summary>
    public const string Cancelled = "cancelled";

    private static readonly object Gate = new();

    /// <summary>
    /// Creates the slot's entry. Its delegates, with game ids <c>ets2</c> / <c>ats</c> (any case; another id is no game):
    /// <list type="bullet">
    /// <item><c>describe</c>: <c>Func&lt;string, IDictionary&lt;string, object&gt;&gt;</c>, the list a game uses now,
    /// looking at the store first: <c>source</c> (<c>built</c>, <c>built-in</c> or <c>none</c>), <c>gameVersion</c>
    /// (string, empty for none), <c>cameras</c> and <c>traps</c> (int) and, when they apply, <c>builtAt</c>
    /// (<c>yyyy-MM-ddTHH:mm:ssZ</c>) and <c>problem</c> (why a built list is not used).</item>
    /// <item><c>export</c>: <c>Func&lt;string, string, string?&gt;</c> (game, folder): writes the list in use as
    /// <c>&lt;folder&gt;\&lt;game&gt;\camera_db.csv</c> and <c>camera_db.meta.json</c>, the text the radar read; returns
    /// the CSV's path, or null when the game has no list. Throws <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> when it cannot write.</item>
    /// <item><c>build</c>: <c>Func&lt;string, string, Action&lt;double, string&gt;?, CancellationToken,
    /// Task&lt;IDictionary&lt;string, object&gt;&gt;&gt;</c> (game, game folder, progress, cancel): see
    /// <see cref="Build"/>.</item>
    /// </list>
    /// Null arguments throw <see cref="ArgumentNullException"/>.
    /// </summary>
    /// <param name="version">This plugin's version: <c>X.Y.Z</c>, or <c>X.Y.Z-dev.N</c> for a dev build.</param>
    /// <param name="lists">The lists the radar uses.</param>
    /// <param name="runner">The builder's runner, shared with the plugin page.</param>
    /// <param name="runtimeInstalled">Whether the .NET runtime the builder needs is installed.</param>
    /// <returns>The entry.</returns>
    public static IDictionary<string, object> Create(
        string version,
        CameraLists lists,
        RadarBuildRunner runner,
        Func<bool> runtimeInstalled)
    {
        if (version is null)
        {
            throw new ArgumentNullException(nameof(version));
        }

        if (lists is null)
        {
            throw new ArgumentNullException(nameof(lists));
        }

        if (runner is null)
        {
            throw new ArgumentNullException(nameof(runner));
        }

        if (runtimeInstalled is null)
        {
            throw new ArgumentNullException(nameof(runtimeInstalled));
        }

        return new ReadOnlyDictionary<string, object>(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["version"] = version,
            ["describe"] = new Func<string, IDictionary<string, object>>(game => Describe(lists, Game(game, nameof(game)))),
            ["export"] = new Func<string, string, string?>((game, folder) => lists.Export(Game(game, nameof(game)), folder)),
            ["build"] = new Func<string, string, Action<double, string>?, CancellationToken, Task<IDictionary<string, object>>>(
                (game, gameFolder, progress, cancel) => Build(lists, runner, runtimeInstalled, game, gameFolder, progress, cancel)),
        });
    }

    /// <summary>
    /// Puts an entry in the slot, in place of any other.
    /// </summary>
    /// <param name="entry">The entry, from <see cref="Create"/>.</param>
    public static void Register(IDictionary<string, object> entry)
    {
        lock (Gate)
        {
            AppDomain.CurrentDomain.SetData(SlotName, entry ?? throw new ArgumentNullException(nameof(entry)));
        }
    }

    /// <summary>
    /// Empties the slot while it still holds <paramref name="entry"/>, so the old plugin instance of a game switch cannot
    /// remove the new one's entry.
    /// </summary>
    /// <param name="entry">The entry this instance registered.</param>
    public static void Unregister(IDictionary<string, object>? entry)
    {
        lock (Gate)
        {
            if (entry is not null && ReferenceEquals(AppDomain.CurrentDomain.GetData(SlotName), entry))
            {
                AppDomain.CurrentDomain.SetData(SlotName, null);
            }
        }
    }

    /// <summary>
    /// Builds a game's list from the installed game. Checks first, and starts nothing when one fails: the game id, the
    /// builder next to the plugin, the .NET runtime, and that the folder is that game's. When a build of the game runs
    /// (started on the plugin page or by another caller) the call joins it; when the other game's runs, it waits for it
    /// and then starts. The task ends with <c>state</c> (<see cref="Done"/>, <see cref="Failed"/> or
    /// <see cref="Cancelled"/>), <c>text</c> (what to show) and <c>describe</c>'s keys for the list in use after it; it
    /// never faults.
    /// </summary>
    /// <param name="lists">The lists.</param>
    /// <param name="runner">The runner.</param>
    /// <param name="runtimeInstalled">Whether the .NET runtime is installed.</param>
    /// <param name="id">The game id.</param>
    /// <param name="gameFolder">The installed game's folder.</param>
    /// <param name="progress">Called with how far the build is (0 to 1) and what it does, on a worker thread; or null.</param>
    /// <param name="cancel">
    /// Cancels the build when this call started it; when it joined one, only stops waiting for it.
    /// </param>
    /// <returns>The outcome.</returns>
    internal static Task<IDictionary<string, object>> Build(
        CameraLists lists,
        RadarBuildRunner runner,
        Func<bool> runtimeInstalled,
        string id,
        string gameFolder,
        Action<double, string>? progress,
        CancellationToken cancel)
    {
        var game = Game(id, nameof(id));
        if (gameFolder is null)
        {
            throw new ArgumentNullException(nameof(gameFolder));
        }

        return game == TruckGame.Unknown
            ? Task.FromResult(Outcome(lists, game, Failed, $"'{id}' is not a game: use ets2 or ats."))
            : BuildAsync(lists, runner, runtimeInstalled, game, gameFolder, progress, cancel);
    }

    /// <summary>
    /// The game of an id.
    /// </summary>
    /// <param name="id">The id: <c>ets2</c> or <c>ats</c>, any case.</param>
    /// <param name="name">The argument's name, for the exception.</param>
    /// <returns>The game; <see cref="TruckGame.Unknown"/> for another id.</returns>
    internal static TruckGame Game(
        string? id,
        string name) => id is null
            ? throw new ArgumentNullException(name)
            : id.Equals("ets2", StringComparison.OrdinalIgnoreCase) ? TruckGame.Ets2
            : id.Equals("ats", StringComparison.OrdinalIgnoreCase) ? TruckGame.Ats
            : TruckGame.Unknown;

    /// <summary>
    /// <c>describe</c>'s answer.
    /// </summary>
    /// <param name="lists">The lists.</param>
    /// <param name="game">The game.</param>
    /// <returns>The keys.</returns>
    internal static IDictionary<string, object> Describe(
        CameraLists lists,
        TruckGame game)
    {
        var info = lists.Describe(game);
        var result = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["source"] = info.Source switch
            {
                CameraListSource.Built => "built",
                CameraListSource.BuiltIn => "built-in",
                _ => "none",
            },
            ["gameVersion"] = info.GameVersion,
            ["cameras"] = info.Cameras,
            ["traps"] = info.Traps,
        };
        if (info.BuiltAt is { } builtAt)
        {
            result["builtAt"] = builtAt;
        }

        if (info.Problem is { } problem)
        {
            result["problem"] = problem;
        }

        return result;
    }

    /// <summary>
    /// Builds, once the checks passed. See <see cref="Build"/>.
    /// </summary>
    /// <param name="lists">The lists.</param>
    /// <param name="runner">The runner.</param>
    /// <param name="runtimeInstalled">Whether the .NET runtime is installed.</param>
    /// <param name="game">The game.</param>
    /// <param name="gameFolder">The game's folder.</param>
    /// <param name="progress">The progress callback, or null.</param>
    /// <param name="cancel">The caller's cancellation.</param>
    /// <returns>The outcome.</returns>
    private static async Task<IDictionary<string, object>> BuildAsync(
        CameraLists lists,
        RadarBuildRunner runner,
        Func<bool> runtimeInstalled,
        TruckGame game,
        string gameFolder,
        Action<double, string>? progress,
        CancellationToken cancel)
    {
        // The task goes to another plugin: whatever goes wrong comes back as a failed build with its message, never as
        // a faulted task that plugin may not observe.
        try
        {
            var problem = !File.Exists(runner.BuilderPath) ? RadarDataText.BuilderMissing
                : !runtimeInstalled() ? RadarDataText.RuntimeMissing
                : !SteamGames.IsGameFolder(gameFolder, game) ? RadarDataText.NotGameFolder(gameFolder, game)
                : null;
            if (problem is not null)
            {
                return Outcome(lists, game, Failed, problem);
            }

            void OnStatusChanged(object? sender, EventArgs e)
            {
                if (runner.Status is { State: RadarBuildState.Running } status && status.Game == game)
                {
                    Report(progress, status);
                }
            }

            runner.StatusChanged += OnStatusChanged;
            try
            {
                while (true)
                {
                    if (cancel.IsCancellationRequested)
                    {
                        return Outcome(lists, game, Cancelled, "Cancelled. The camera list in use did not change.");
                    }

                    var build = runner.StartOrJoin(game, gameFolder)!;
                    if (!build.Started && build.Game == game && runner.Status is { State: RadarBuildState.Running } now && now.Game == game)
                    {
                        Report(progress, now);
                    }

                    var ended = await EndedOrCancelled(build.Ended, cancel).ConfigureAwait(false);
                    if (ended is null && !build.Started)
                    {
                        return Outcome(
                            lists,
                            game,
                            Cancelled,
                            build.Game == game
                                ? "Stopped waiting for the running build, which goes on."
                                : "Cancelled while the other game's list was being built. The camera list in use did not change.");
                    }

                    if (ended is null)
                    {
                        runner.Cancel(build.Ended);
                        ended = await build.Ended.ConfigureAwait(false);
                    }

                    if (build.Game == game)
                    {
                        return Outcome(lists, game, ended.State switch
                        {
                            RadarBuildState.Done => Done,
                            RadarBuildState.Cancelled => Cancelled,
                            _ => Failed,
                        }, ended.Text);
                    }

                    // That was the other game's build: start this game's now.
                }
            }
            finally
            {
                runner.StatusChanged -= OnStatusChanged;
            }
        }
        catch (Exception ex)
        {
            var text = $"The build failed: {ex.Message}";
            try
            {
                return Outcome(lists, game, Failed, text);
            }
            catch (Exception)
            {
                // Even the list in use cannot be described: the answer still says how the build ended.
                return new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["state"] = Failed,
                    ["text"] = text,
                    ["source"] = "none",
                    ["gameVersion"] = "",
                    ["cameras"] = 0,
                    ["traps"] = 0,
                };
            }
        }
    }

    /// <summary>
    /// Waits for a build's end, or for the caller to cancel.
    /// </summary>
    /// <param name="ended">The build's task.</param>
    /// <param name="cancel">The caller's cancellation.</param>
    /// <returns>The build's last status, or <see langword="null"/> when the caller cancelled first.</returns>
    private static async Task<RadarBuildStatus?> EndedOrCancelled(
        Task<RadarBuildStatus> ended,
        CancellationToken cancel)
    {
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancel.Register(() => cancelled.TrySetResult(true)))
        {
            var first = await Task.WhenAny(ended, cancelled.Task).ConfigureAwait(false);
            return first == ended ? await ended.ConfigureAwait(false) : null;
        }
    }

    /// <summary>
    /// Passes a running build's progress to the caller.
    /// </summary>
    /// <param name="progress">The caller's callback, or null.</param>
    /// <param name="status">The build's status.</param>
    private static void Report(
        Action<double, string>? progress,
        RadarBuildStatus status)
    {
        try
        {
            progress?.Invoke(status.Fraction, status.Text);
        }
        catch (Exception)
        {
            // The callback belongs to another plugin and runs on the builder's output thread: what it throws must not
            // stop the build from reading its output.
        }
    }

    /// <summary>
    /// <c>build</c>'s answer: its state and text, and the list in use now.
    /// </summary>
    /// <param name="lists">The lists.</param>
    /// <param name="game">The game.</param>
    /// <param name="state">The state.</param>
    /// <param name="text">What to show.</param>
    /// <returns>The keys.</returns>
    private static IDictionary<string, object> Outcome(
        CameraLists lists,
        TruckGame game,
        string state,
        string text)
    {
        var result = Describe(lists, game);
        result["state"] = state;
        result["text"] = text;
        return result;
    }
}
