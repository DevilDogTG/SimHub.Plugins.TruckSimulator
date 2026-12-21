using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Air;

/// <summary>
/// Keeps the air tank memory's file up to date without writing on every update (docs/adr/ADR-0017): a change is written
/// at most once per interval, off SimHub's data thread, and at once when the game stops or SimHub closes. One write at a
/// time; a failed write is tried again at the next chance.
/// </summary>
public sealed class AirTankSaver
{
    /// <summary>The file's name, in the plugin's folder of SimHub's common storage.</summary>
    public const string FileName = "air-tanks.json";

    /// <summary>The shortest time between two writes while a game runs.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(10);

    private readonly AirTankMemory _memory;
    private readonly Action<string> _write;
    private readonly Action<Action> _runInBackground;
    private readonly TimeSpan _interval;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly object _writeGate = new();
    private long _savedVersion;
    private DateTime _lastWrite = DateTime.MinValue;
    private bool _writing;
    private bool _failed; // the last write failed: logged once, and SaveSoon waits for the interval

    /// <summary>
    /// Initializes a new instance of the <see cref="AirTankSaver"/> class. What the memory holds now counts as saved.
    /// </summary>
    /// <param name="memory">The memory to save.</param>
    /// <param name="write">Writes the file's text; may throw.</param>
    /// <param name="runInBackground">Runs a write off the caller's thread.</param>
    /// <param name="interval">The shortest time between two writes from <see cref="Tick"/>.</param>
    /// <param name="log">Receives a line when a write fails (once until one succeeds).</param>
    public AirTankSaver(
        AirTankMemory memory,
        Action<string> write,
        Action<Action> runInBackground,
        TimeSpan interval,
        Action<string> log)
    {
        _memory = memory;
        _write = write;
        _runInBackground = runInBackground;
        _interval = interval;
        _log = log;
        _savedVersion = memory.Version;
    }

    /// <summary>
    /// Reads a memory from its file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="log">Receives a line when the file cannot be read.</param>
    /// <returns>The memory; empty when there is no file or it cannot be read.</returns>
    public static AirTankMemory Load(
        string path,
        Action<string> log)
    {
        try
        {
            return File.Exists(path) ? AirTankMemory.FromJson(File.ReadAllText(path, Encoding.UTF8)) : new AirTankMemory();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log($"air tanks: could not read {path}, starting empty: {ex.Message}");
            return new AirTankMemory();
        }
    }

    /// <summary>
    /// Writes a memory's file text in place of the old file: to a temporary file next to it first, so a crash mid-write
    /// leaves the old file whole.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="json">The text.</param>
    public static void WriteFile(
        string path,
        string json)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        if (File.Exists(path))
        {
            try
            {
                File.Replace(temp, path, null);
                return;
            }
            catch (Exception ex) when (ex is PlatformNotSupportedException or IOException)
            {
                // A volume without replace support: delete and move instead.
                File.Delete(path);
            }
        }

        File.Move(temp, path);
    }

    /// <summary>
    /// Starts a background write when the memory changed and the last write is at least the interval ago. Call on every update.
    /// </summary>
    /// <param name="now">The current time.</param>
    public void Tick(DateTime now)
    {
        if (TryStart(now, soon: false))
        {
            _runInBackground(Write);
        }
    }

    /// <summary>
    /// Starts a background write when the memory changed, whatever the interval: for when the game stops or values were
    /// forgotten. After a failed write it waits for the interval, as <see cref="Tick"/>, so it may be called on every update.
    /// </summary>
    /// <param name="now">The current time.</param>
    public void SaveSoon(DateTime now)
    {
        if (TryStart(now, soon: true))
        {
            _runInBackground(Write);
        }
    }

    /// <summary>
    /// Writes now, on the caller's thread, when the memory changed since the last write: for when SimHub closes. Waits for a
    /// background write that is running.
    /// </summary>
    public void Flush() => Write();

    private bool TryStart(
        DateTime now,
        bool soon)
    {
        lock (_gate)
        {
            var waitForInterval = !soon || _failed;
            if (_writing || _memory.Version == _savedVersion || (waitForInterval && now - _lastWrite < _interval))
            {
                return false;
            }

            _writing = true;
            _lastWrite = now;
            return true;
        }
    }

    private void Write()
    {
        try
        {
            lock (_writeGate)
            {
                var (json, version) = _memory.Snapshot();
                lock (_gate)
                {
                    if (version == _savedVersion)
                    {
                        return;
                    }
                }

                try
                {
                    _write(json);
                }
                catch (Exception ex)
                {
                    bool first;
                    lock (_gate)
                    {
                        first = !_failed;
                        _failed = true;
                    }

                    if (first)
                    {
                        _log("air tanks: saving failed: " + ex.Message);
                    }

                    return;
                }

                lock (_gate)
                {
                    _savedVersion = version;
                    _failed = false;
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _writing = false;
            }
        }
    }
}
