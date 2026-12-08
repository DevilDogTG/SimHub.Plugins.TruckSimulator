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

    /// <summary>Gets the running (or last) build's task, for tests.</summary>
    public Task? Pending { get; private set; }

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
        string gameFolder)
    {
        if (LogFile(game) is not { } logFile)
        {
            return false;
        }

        lock (_gate)
        {
            if (Status?.State == RadarBuildState.Running)
            {
                return false;
            }

            _cancelled = false;
            SetStatus(new RadarBuildStatus(game, RadarBuildState.Running, 0, "Starting the builder..."));
            Pending = Task.Run(() => Run(game, gameFolder, logFile));
        }

        OnStatusChanged();
        return true;
    }

    /// <summary>
    /// Cancels the running build.
    /// </summary>
    public void Cancel()
    {
        lock (_gate)
        {
            if (Status?.State != RadarBuildState.Running)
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
    private void Run(
        TruckGame game,
        string gameFolder,
        string logFile)
    {
        StreamWriter? log = null;
        string? lastError = null;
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
                line =>
                {
                    Write(log, line);
                    if (Progress(line) is { } progress)
                    {
                        Update(game, progress.Fraction, progress.Text);
                    }
                },
                line =>
                {
                    Write(log, line);
                    if (line.Trim().Length > 0)
                    {
                        lastError = line.StartsWith("error: ", StringComparison.Ordinal) ? line.Substring(7) : line.Trim();
                    }
                }))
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
            Finish(game, exitCode, lastError);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (log is not null)
            {
                Write(log, ex.Message);
            }

            End(game, RadarBuildState.Failed, ex.Message);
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
    /// <param name="lastError">Its last error line, if any.</param>
    private void Finish(
        TruckGame game,
        int exitCode,
        string? lastError)
    {
        bool cancelled;
        lock (_gate)
        {
            cancelled = _cancelled;
        }

        if (cancelled)
        {
            End(game, RadarBuildState.Cancelled, "Cancelled. The camera list in use did not change.");
        }
        else if (exitCode == 0)
        {
            _lists.Refresh();
            var info = _lists.Describe(game);
            End(game, RadarBuildState.Done, $"Built from your game {info.GameVersion}: {info.Cameras:N0} cameras{(info.Traps > 0 ? $", {info.Traps:N0} speed traps" : "")}.");
        }
        else if (exitCode == 3)
        {
            End(game, RadarBuildState.Busy, "Another build of this game's camera list is running. Try again when it is done.");
        }
        else
        {
            var reason = lastError ?? $"the builder stopped with exit code {exitCode}";
            End(game, RadarBuildState.Failed, $"The build failed: {reason.TrimEnd('.')}. The camera list in use did not change.");
        }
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
    private void End(
        TruckGame game,
        RadarBuildState state,
        string text)
    {
        _log($"Radar data build for {game}: {state}. {text}");
        lock (_gate)
        {
            SetStatus(new RadarBuildStatus(game, state, state == RadarBuildState.Done ? 1 : Status?.Fraction ?? 0, text));
        }

        OnStatusChanged();
    }

    /// <summary>
    /// Sets the status. Call under the lock.
    /// </summary>
    /// <param name="status">The status.</param>
    private void SetStatus(RadarBuildStatus status) => Status = status;

    /// <summary>
    /// Raises <see cref="StatusChanged"/>, outside the lock.
    /// </summary>
    private void OnStatusChanged() => StatusChanged?.Invoke(this, EventArgs.Empty);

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
