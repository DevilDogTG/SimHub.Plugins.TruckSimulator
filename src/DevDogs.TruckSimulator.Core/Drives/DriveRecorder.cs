using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Records drives on a background thread (docs/adr/ADR-0018). SimHub's thread only fills a row and hands it over: rows are
/// used again, their number is limited, and when the disk cannot keep up a row is dropped and counted instead of waited for.
/// </summary>
public sealed class DriveRecorder : IDisposable
{
    /// <summary>How many rows a second are recorded.</summary>
    public const int RowsPerSecond = 20;

    // SimHub's update can come a few milliseconds early; it must not cost the row.
    private const double Early = 0.004;
    private const double TickSeconds = 0.5;
    private const int MostMarksWaiting = 100;

    private static readonly TimeSpan LongestClose = TimeSpan.FromSeconds(5);

    private readonly DriveSession _session;
    private readonly int _capacity;
    private readonly Func<double> _clock;
    private readonly Action<string> _log;
    private readonly object _gate = new();
    private readonly Queue<DriveRow> _queue;
    private readonly Stack<DriveRow> _free;
    private readonly Queue<double> _marks = new();
    private int _made;
    private Thread? _worker;
    private bool _stopping;
    private bool _forgetFailure;
    private volatile bool _enabled;
    private volatile DriveStatus _status = new(DriveStage.Off);
    private double _lastContact;

    // Only SimHub's thread uses these, except the wish for a new drive.
    private double _nextRow;
    private ulong _lastGameTimestamp;
    private bool _afterPause;
    private int _dropped;
    private volatile bool _startNew;

    /// <summary>
    /// Initializes a new instance of the <see cref="DriveRecorder"/> class, switched off.
    /// </summary>
    /// <param name="session">What decides on and writes the drives; used only by the recorder from now on.</param>
    /// <param name="log">Receives a line for SimHub's log.</param>
    /// <param name="capacity">The most rows held in memory: 600 are half a minute.</param>
    /// <param name="clock">A clock in seconds that never jumps; <see langword="null"/> for the PC's.</param>
    public DriveRecorder(
        DriveSession session,
        Action<string> log,
        int capacity = 600,
        Func<double>? clock = null)
    {
        _session = session;
        _log = log;
        _capacity = capacity;
        _clock = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        _queue = new Queue<DriveRow>(capacity);
        _free = new Stack<DriveRow>(capacity);
    }

    /// <summary>Gets the state, brought up to date about twice a second.</summary>
    public DriveStatus Status => _status;

    /// <summary>Gets a value indicating whether a drive is being recorded, also while the game is paused in it.</summary>
    public bool IsRecording => _status.HasDrive;

    /// <summary>
    /// Gets or sets a value indicating whether drives are recorded. Switching off ends the drive; switching on starts the
    /// background thread the first time.
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            lock (_gate)
            {
                if (value == _enabled || _stopping)
                {
                    return;
                }

                _enabled = value;
                if (value)
                {
                    _forgetFailure = true;
                    _status = new DriveStatus(DriveStage.Waiting);
                    if (_worker is null)
                    {
                        _worker = new Thread(Work)
                        {
                            IsBackground = true,
                            Name = "DevDogs.TruckSimulator drive history",
                            Priority = ThreadPriority.BelowNormal,
                        };
                        _worker.Start();
                    }
                }

                Monitor.PulseAll(_gate);
            }
        }
    }

    /// <summary>
    /// Asks for a new drive: the running one ends and the next row starts another. Safe from any thread.
    /// </summary>
    public void StartNewDrive() => _startNew = true;

    /// <summary>
    /// Marks this moment in the drive being recorded, also in a pause of it. Safe from any thread.
    /// </summary>
    public void MarkMoment()
    {
        lock (_gate)
        {
            if (_enabled && !_stopping && _marks.Count < MostMarksWaiting)
            {
                _marks.Enqueue(_clock());
                Monitor.Pulse(_gate);
            }
        }
    }

    /// <summary>
    /// Says on each update whether SimHub has the game running. Called by SimHub's thread before <see cref="Rent"/>.
    /// </summary>
    /// <param name="running">Whether SimHub reports ETS2 or ATS running.</param>
    /// <param name="paused">Whether the game is paused.</param>
    public void Contact(
        bool running,
        bool paused)
    {
        if (running)
        {
            Volatile.Write(ref _lastContact, _clock());
        }

        _afterPause |= !running || paused;
    }

    /// <summary>
    /// Gets an empty row to fill when it is time for one.
    /// </summary>
    /// <param name="gameTimestamp">The game's own clock; a row is taken only when it moved. 0 when not known.</param>
    /// <returns>
    /// The row, to be given to <see cref="Submit"/> or <see cref="Return"/>; <see langword="null"/> when none is due, the
    /// history is off, or every row waits for the disk (counted as dropped).
    /// </returns>
    public DriveRow? Rent(ulong gameTimestamp)
    {
        if (!_enabled || (gameTimestamp != 0 && gameTimestamp == _lastGameTimestamp))
        {
            return null;
        }

        var now = _clock();
        if (now < _nextRow - Early)
        {
            return null;
        }

        // Steps of a fixed length, so the rate holds when SimHub's updates do not fall on it.
        const double Step = 1.0 / RowsPerSecond;
        _nextRow = now - _nextRow > Step ? now + Step : _nextRow + Step;
        _lastGameTimestamp = gameTimestamp;

        DriveRow row;
        lock (_gate)
        {
            if (_free.Count > 0)
            {
                row = _free.Pop();
            }
            else if (_made < _capacity)
            {
                _made++;
                row = new DriveRow();
            }
            else
            {
                _dropped++;
                return null;
            }
        }

        row.Clear();
        row.Clock = now;
        row.GameTimestamp = gameTimestamp;
        return row;
    }

    /// <summary>
    /// Hands a filled row over to be written.
    /// </summary>
    /// <param name="row">The row from <see cref="Rent"/>; not to be used any more.</param>
    public void Submit(DriveRow row)
    {
        row.AfterPause = _afterPause;
        row.DroppedBefore = _dropped;
        row.StartsNewDrive = _startNew;
        lock (_gate)
        {
            if (_stopping || !_enabled)
            {
                _free.Push(row);
                return;
            }

            _queue.Enqueue(row);
            Monitor.Pulse(_gate);
        }

        _afterPause = false;
        _dropped = 0;
        if (row.StartsNewDrive)
        {
            _startNew = false;
        }
    }

    /// <summary>
    /// Gives a row back that could not be filled.
    /// </summary>
    /// <param name="row">The row from <see cref="Rent"/>.</param>
    public void Return(DriveRow row)
    {
        lock (_gate)
        {
            _free.Push(row);
        }
    }

    /// <summary>
    /// Writes what is waiting, ends the drive and stops the thread. Waits for it for a few seconds at most: a drive that is
    /// not closed by then is closed at the next start.
    /// </summary>
    public void Dispose()
    {
        Thread? worker;
        lock (_gate)
        {
            _stopping = true;
            _enabled = false;
            worker = _worker;
            Monitor.PulseAll(_gate);
        }

        if (worker is not null && !worker.Join(LongestClose))
        {
            _log("drive history: the drive could not be closed in time; it is closed at the next start");
        }
    }

    private void Work()
    {
        var lastTick = _clock();
        while (true)
        {
            DriveRow? row = null;
            double? mark = null;
            bool enabled;
            bool stopping;
            bool forgetFailure;
            lock (_gate)
            {
                if (_queue.Count == 0 && _marks.Count == 0 && !_stopping)
                {
                    // Off and nothing left to end: sleep until something happens.
                    Monitor.Wait(_gate, _enabled || _session.HasWork ? TimeSpan.FromSeconds(TickSeconds) : Timeout.InfiniteTimeSpan);
                }

                // A mark goes where it belongs among the rows: one of them may end the drive.
                if (_marks.Count > 0 && (_queue.Count == 0 || _queue.Peek().Clock > _marks.Peek()))
                {
                    mark = _marks.Dequeue();
                }
                else if (_queue.Count > 0)
                {
                    row = _queue.Dequeue();
                }

                enabled = _enabled;
                stopping = _stopping;
                forgetFailure = _forgetFailure;
                _forgetFailure = false;
            }

            try
            {
                if (forgetFailure)
                {
                    _session.ForgetFailure();
                }

                if (mark is { } moment)
                {
                    _session.Mark(moment);
                }
                else if (row is not null)
                {
                    _session.Add(row);
                }
                else if (stopping)
                {
                    // The rows that were waiting are written: now the drive can end.
                    _session.Stop(_clock());
                }
                else if (!enabled)
                {
                    _session.End(DriveEnds.SwitchedOff, _clock());
                }

                var now = _clock();
                if (now - lastTick >= TickSeconds || row is null)
                {
                    lastTick = now;
                    _session.Tick(now, Volatile.Read(ref _lastContact));
                    _status = enabled ? _session.Status(now) : new DriveStatus(DriveStage.Off);
                }
            }
            catch (Exception ex)
            {
                // The session handles a drive's own failures; whatever else happens must not end SimHub.
                _log($"drive history: {ex.GetType().Name}: {ex.Message}");
            }

            if (row is not null)
            {
                Return(row);
            }
            else if (stopping && mark is null)
            {
                return;
            }
        }
    }
}
