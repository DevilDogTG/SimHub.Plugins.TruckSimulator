using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// Where a radar data build is.
/// </summary>
public enum RadarBuildState
{
    /// <summary>The builder runs.</summary>
    Running,

    /// <summary>The list was built and is in use.</summary>
    Done,

    /// <summary>The build failed; the previous list is unchanged.</summary>
    Failed,

    /// <summary>Another build of the game was already running (started elsewhere).</summary>
    Busy,

    /// <summary>The build was cancelled; the previous list is unchanged.</summary>
    Cancelled,
}

/// <summary>
/// A radar data build's state, for the plugin page.
/// </summary>
/// <param name="Game">The game being built.</param>
/// <param name="State">Where the build is.</param>
/// <param name="Fraction">How far it is, 0 to 1.</param>
/// <param name="Text">What it does now, or how it ended.</param>
public sealed record RadarBuildStatus(
    TruckGame Game,
    RadarBuildState State,
    double Fraction,
    string Text);

/// <summary>
/// A build a caller started or joined (<see cref="RadarBuildRunner.StartOrJoin"/>).
/// </summary>
/// <param name="Game">The game being built: another game's when that build was already running.</param>
/// <param name="Started">Whether this call started the build.</param>
/// <param name="Ended">Ends with the build's last status.</param>
public sealed record RadarBuild(
    TruckGame Game,
    bool Started,
    Task<RadarBuildStatus> Ended);

/// <summary>
/// Runs <c>DevDogs.TruckSimulator.DataBuilder.exe</c> for one game at a time (docs/adr/ADR-0012): reads its
/// <c>progress &lt;fraction&gt; &lt;text&gt;</c> lines, its <c>error: </c> lines and its exit code (0 done, 1 failed,
/// 2 usage, 3 another build of the game is running), writes everything to <c>&lt;store&gt;\&lt;game&gt;-build.log</c>,
/// and refreshes <see cref="CameraLists"/> when a list is built. Cancel kills the builder, which leaves the list in use
/// unchanged. Safe to use from several threads; <see cref="StatusChanged"/> is raised on the build's thread.
/// </summary>
public sealed class RadarBuildRunner
{
    private readonly IBuilderProcesses _processes;
    private readonly CameraLists _lists;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private IBuilderProcess? _process;
    private bool _cancelled;

    /// <summary>
    /// Initializes a new instance of the <see cref="RadarBuildRunner"/> class.
    /// </summary>
    /// <param name="processes">Starts the builder.</param>
    /// <param name="builderPath">The builder's path, next to the plugin.</param>
    /// <param name="lists">The lists, refreshed after a build; its store is where the builder writes.</param>
    /// <param name="log">Writes a line to SimHub's log.</param>
    public RadarBuildRunner(
        IBuilderProcesses processes,
        string builderPath,
        CameraLists lists,
        Action<string> log)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        BuilderPath = builderPath ?? throw new ArgumentNullException(nameof(builderPath));
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Raised when <see cref="Status"/> changes.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Gets the builder's path.</summary>
    public string BuilderPath { get; }

    /// <summary>Gets the last build's state, or <see langword="null"/> before the first build.</summary>
    public RadarBuildStatus? Status { get; private set; }

    /// <summary>Gets a value indicating whether a build runs.</summary>
    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return Status?.State == RadarBuildState.Running;
            }
        }
    }

    /// <summary>Gets the running (or last) build's task, which ends with its last status.</summary>
    public Task<RadarBuildStatus>? Pending { get; private set; }

    /// <summary>
    /// The log file of a game's last build.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The file, or <see langword="null"/> for a game with no id.</returns>
    public string? LogFile(TruckGame game) => _lists.GameFolder(game) is { } folder ? folder + "-build.log" : null;

    /// <summary>
    /// Starts building a game's list, unless a build runs.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="gameFolder">The installed game's folder.</param>
    /// <returns><see langword="true"/> when the build started.</returns>
    public bool Start(
        TruckGame game,
        string gameFolder) => StartOrJoin(game, gameFolder) is { Started: true };

    /// <summary>
    /// Starts building a game's list or, when a build runs (of either game), gives that build.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="gameFolder">The installed game's folder.</param>
    /// <returns>The build, or <see langword="null"/> for a game with no id.</returns>
    public RadarBuild? StartOrJoin(
        TruckGame game,
        string gameFolder)
    {
        if (LogFile(game) is not { } logFile)
        {
            return null;
        }

        RadarBuild build;
        lock (_gate)
        {
            if (Status is { State: RadarBuildState.Running } running && Pending is { } pending)
            {
                return new RadarBuild(running.Game, Started: false, pending);
            }

            _cancelled = false;
            SetStatus(new RadarBuildStatus(game, RadarBuildState.Running, 0, "Starting the builder..."));
            Pending = Task.Run(() => Run(game, gameFolder, logFile));
            build = new RadarBuild(game, Started: true, Pending);
        }

        OnStatusChanged();
        return build;
    }

    /// <summary>
    /// Cancels the running build.
    /// </summary>
    public void Cancel() => Cancel(null);

    /// <summary>
    /// Cancels a build while it still runs, and no other.
    /// </summary>
    /// <param name="build">The build's task, from <see cref="StartOrJoin"/>.</param>
    public void Cancel(Task<RadarBuildStatus>? build)
    {
        lock (_gate)
        {
            if (Status?.State != RadarBuildState.Running || (build is not null && !ReferenceEquals(Pending, build)))
            {
                return;
            }

            _cancelled = true;
            _process?.Kill();
        }
    }

    /// <summary>
    /// Reads a <c>progress &lt;fraction&gt; &lt;text&gt;</c> line.
    /// </summary>
    /// <param name="line">The builder's output line.</param>
    /// <returns>The fraction and text, or <see langword="null"/> for another line.</returns>
    internal static (double Fraction, string Text)? Progress(string line)
    {
        const string Prefix = "progress ";
        if (!line.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var space = line.IndexOf(' ', Prefix.Length);
        var number = space < 0 ? line.Substring(Prefix.Length) : line.Substring(Prefix.Length, space - Prefix.Length);
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var fraction)
            ? (Math.Min(1, Math.Max(0, fraction)), space < 0 ? "" : line.Substring(space + 1))
            : null;
    }

    /// <summary>
    /// Runs the builder and reports its end.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="gameFolder">The game's folder.</param>
    /// <param name="logFile">The build log.</param>
    /// <returns>The build's last status.</returns>
    private RadarBuildStatus Run(
        TruckGame game,
        string gameFolder,
        string logFile)
    {
        StreamWriter? log = null;
        string? errorLine = null;
        string? firstLine = null;
        var outputFailed = false;

        // The builder's output arrives on the process's reader threads, where an exception would end SimHub.
        void Guard(Action handle)
        {
            try
            {
                handle();
            }
            catch (Exception ex)
            {
                if (!outputFailed)
                {
                    outputFailed = true;
                    _log($"Radar data build for {game}: handling the builder's output failed: {ex.Message}");
                }
            }
        }

        try
        {
            Directory.CreateDirectory(_lists.StoreRoot);
            log = new StreamWriter(logFile, append: false) { AutoFlush = true };
            var arguments = $"radar --game-folder {CommandLine.Quote(gameFolder)} --out {CommandLine.Quote(_lists.StoreRoot)}";
            Write(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {BuilderPath} {arguments}");

            int exitCode;
            using (var process = _processes.Start(
                BuilderPath,
                arguments,
                line => Guard(() =>
                {
                    Write(log, line);
                    if (Progress(line) is { } progress)
                    {
                        Update(game, progress.Fraction, progress.Text);
                    }
                }),
                line => Guard(() =>
                {
                    Write(log, line);

                    // The builder's own "error: " lines say why; without one, the first line is the message of whatever
                    // stopped it (the .NET host's, or an unhandled exception's), and the lines after it are details.
                    if (line.StartsWith("error: ", StringComparison.Ordinal))
                    {
                        errorLine = line.Substring(7);
                    }
                    else if (firstLine is null && line.Trim().Length > 0)
                    {
                        firstLine = line.Trim();
                    }
                })))
            {
                lock (_gate)
                {
                    _process = process;
                    if (_cancelled)
                    {
                        process.Kill();
                    }
                }

                exitCode = process.WaitForExit();
            }

            Write(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} exit code {exitCode}");
            return Finish(game, exitCode, errorLine ?? firstLine);
        }
        catch (Exception ex)
        {
            // Whatever went wrong, the build ends with a status: one left Running would show on the page for good, and
            // every later build would join it.
            if (log is not null)
            {
                Guard(() => Write(log, ex.Message));
            }

            return End(game, RadarBuildState.Failed, ex.Message);
        }
        finally
        {
            lock (_gate)
            {
                _process = null;
            }

            log?.Dispose();
        }
    }

    /// <summary>
    /// Reports how a build ended.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="exitCode">The builder's exit code.</param>
    /// <param name="lastError">Why it failed, from its error output, if it said.</param>
    /// <returns>The status it ended with.</returns>
    private RadarBuildStatus Finish(
        TruckGame game,
        int exitCode,
        string? lastError)
    {
        bool cancelled;
        lock (_gate)
        {
            cancelled = _cancelled;
        }

        // A builder that finished before the cancel reached it has put its list in place: that is a build, not a cancel.
        if (exitCode == 0)
        {
            _lists.Refresh();
            var info = _lists.Describe(game);
            return End(game, RadarBuildState.Done, $"Built from your game {info.GameVersion}: {RadarDataText.Counts(info.Cameras, info.Traps)}.");
        }

        if (cancelled)
        {
            return End(game, RadarBuildState.Cancelled, "Cancelled. The camera list in use did not change.");
        }

        if (exitCode == 3)
        {
            return End(game, RadarBuildState.Busy, "Another build of this game's camera list is running. Try again when it is done.");
        }

        var reason = lastError ?? $"the builder stopped with exit code {exitCode}";
        return End(game, RadarBuildState.Failed, $"The build failed: {reason.TrimEnd('.')}. The camera list in use did not change.");
    }

    /// <summary>
    /// Reports progress, unless the build was cancelled meanwhile.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="fraction">How far it is.</param>
    /// <param name="text">What it does now.</param>
    private void Update(
        TruckGame game,
        double fraction,
        string text)
    {
        lock (_gate)
        {
            if (_cancelled || Status?.State != RadarBuildState.Running)
            {
                return;
            }

            SetStatus(new RadarBuildStatus(game, RadarBuildState.Running, fraction, text));
        }

        OnStatusChanged();
    }

    /// <summary>
    /// Ends the build.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="state">How it ended.</param>
    /// <param name="text">What to show.</param>
    /// <returns>The status set.</returns>
    private RadarBuildStatus End(
        TruckGame game,
        RadarBuildState state,
        string text)
    {
        _log($"Radar data build for {game}: {state}. {text}");
        RadarBuildStatus status;
        lock (_gate)
        {
            status = new RadarBuildStatus(game, state, state == RadarBuildState.Done ? 1 : Status?.Fraction ?? 0, text);
            SetStatus(status);
        }

        OnStatusChanged();
        return status;
    }

    /// <summary>
    /// Sets the status. Call under the lock.
    /// </summary>
    /// <param name="status">The status.</param>
    private void SetStatus(RadarBuildStatus status) => Status = status;

    /// <summary>
    /// Raises <see cref="StatusChanged"/>, outside the lock. A handler that throws is logged and the others still run:
    /// this runs on the build's threads, where an exception would stop the build or end SimHub.
    /// </summary>
    private void OnStatusChanged()
    {
        if (StatusChanged is not { } handlers)
        {
            return;
        }

        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                _log($"Radar data build: a handler of the build's state failed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Writes a line to the build log.
    /// </summary>
    /// <param name="log">The log.</param>
    /// <param name="line">The line.</param>
    private static void Write(
        StreamWriter log,
        string line)
    {
        lock (log)
        {
            log.WriteLine(line);
        }
    }
}
