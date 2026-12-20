using System;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// Sets the wheel base's steering lock off the caller's thread, and only when it must change: the base keeps its
/// settings in flash, so it is never written on every update (docs/adr/ADR-0016). Requests wait a moment and the
/// latest wins, so typing a number writes once; the base is read first and written only when it is not at the lock
/// already, then read back for the log.
/// </summary>
public sealed class SteeringLockApplier
{
    /// <summary>How long a request waits for a newer one before it is applied.</summary>
    public static readonly TimeSpan DefaultSettle = TimeSpan.FromSeconds(1);

    /// <summary>How long after a write the base is read back.</summary>
    public static readonly TimeSpan DefaultVerifyDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a read waits for the base's answer.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(500);

    private readonly ISteeringLockClient _client;
    private readonly Action<string> _log;
    private readonly TimeSpan _verifyDelay;
    private readonly SettledWorker<LockRequest> _worker;

    // Held while the base is read or written, so Close waits for a write in progress.
    private readonly object _send = new();
    private readonly object _state = new();
    private int? _current;
    private bool _noAnswerLogged;

    /// <summary>
    /// Initializes a new instance of the <see cref="SteeringLockApplier"/> class with the usual delays.
    /// </summary>
    /// <param name="client">Talks to the wheel base.</param>
    /// <param name="log">Receives a line for each lock set or left.</param>
    public SteeringLockApplier(
        ISteeringLockClient client,
        Action<string> log)
        : this(client, log, DefaultSettle, DefaultVerifyDelay)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SteeringLockApplier"/> class.
    /// </summary>
    /// <param name="client">Talks to the wheel base.</param>
    /// <param name="log">Receives a line for each lock set or left.</param>
    /// <param name="settle">How long a request waits for a newer one.</param>
    /// <param name="verifyDelay">How long after a write the base is read back.</param>
    public SteeringLockApplier(
        ISteeringLockClient client,
        Action<string> log,
        TimeSpan settle,
        TimeSpan verifyDelay)
    {
        _client = client;
        _log = log;
        _verifyDelay = verifyDelay;
        _worker = new SettledWorker<LockRequest>(
            Apply,
            (request, ex) => _log($"{request.Reason}: could not set {request.Degrees}°: {ex.Message}"),
            settle);
    }

    /// <summary>
    /// Gets the base's lock as last read or written, in degrees; <see langword="null"/> before this applier has read or
    /// written it.
    /// </summary>
    public int? Current
    {
        get
        {
            lock (_state)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Asks for a lock. Returns at once; a newer request replaces one still waiting. Ignored once closed.
    /// </summary>
    /// <param name="degrees">The lock, lock to lock, in whole degrees.</param>
    /// <param name="reason">Why, for the log.</param>
    public void Request(
        int degrees,
        string reason) => _worker.Request(new LockRequest(degrees, reason));

    /// <summary>
    /// Asks for a lock only when the base may not be at it: a request is waiting or being applied, or the lock last read
    /// or written differs. Nothing when this applier has never touched the base.
    /// </summary>
    /// <param name="degrees">The lock to put back.</param>
    /// <param name="reason">Why, for the log.</param>
    public void Restore(
        int degrees,
        string reason)
    {
        if (_worker.Busy || (Current is { } current && current != degrees))
        {
            Request(degrees, reason);
        }
    }

    /// <summary>
    /// Stops applying requests: drops one still waiting, waits for one being applied, then writes
    /// <paramref name="finalDegrees"/> at once, without a read, when the lock last read or written differs. For when
    /// SimHub closes.
    /// </summary>
    /// <param name="finalDegrees">The lock to leave the base at; <see langword="null"/> to leave it as it is.</param>
    /// <param name="reason">Why, for the log.</param>
    public void Close(
        int? finalDegrees,
        string reason)
    {
        if (_worker.Closed)
        {
            return;
        }

        _worker.Close();
        lock (_send)
        {
            if (finalDegrees is not { } degrees || Current is not { } known || known == degrees)
            {
                return;
            }

            try
            {
                _client.Write(degrees);
                SetCurrent(degrees);
                _log($"{reason}: wrote {degrees}°");
            }
            catch (Exception ex)
            {
                _log($"{reason}: could not write {degrees}°: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Waits until every request has been applied (for tests).
    /// </summary>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns><see langword="true"/> when nothing is waiting or running.</returns>
    internal bool WaitIdle(TimeSpan timeout) => _worker.WaitIdle(timeout);

    private void Apply(LockRequest request)
    {
        var degrees = request.Degrees;
        SteeringLockReading? before;
        lock (_send)
        {
            if (_worker.Closed)
            {
                return;
            }

            before = _client.Read(ReadTimeout);
            if (before is not null && before.Is(degrees))
            {
                SetCurrent(degrees);
                _log($"{request.Reason}: the base is at {degrees}° already");
                return;
            }

            _client.Write(degrees);
            SetCurrent(degrees);
        }

        if (before is null)
        {
            _log(_noAnswerLogged
                ? $"{request.Reason}: wrote {degrees}° (no answer to the read)"
                : $"{request.Reason}: wrote {degrees}°; nothing answered the read on 127.0.0.1:{PitHouseUdp.Port}, so the lock "
                  + "cannot be checked (is MOZA Pit House running, or AZOM with its UDP control on?)");
            _noAnswerLogged = true;
            return;
        }

        _log($"{request.Reason}: wrote {degrees}° (the base was at {before.MaximumAngle}°)");
        Verify(degrees);
    }

    /// <summary>
    /// Reads the base back after a write and logs when it is not at the lock. Skipped when a newer request is waiting
    /// or the applier closed.
    /// </summary>
    private void Verify(int degrees)
    {
        if (!_worker.Pause(_verifyDelay))
        {
            return;
        }

        var after = _client.Read(ReadTimeout);
        if (after is null)
        {
            _log($"no answer to the check after writing {degrees}°");
        }
        else if (!after.Is(degrees))
        {
            _log($"the base reports {after.MaximumAngle}° (limit {after.LimitAngle}°) after writing {degrees}°");
        }
    }

    private void SetCurrent(int degrees)
    {
        lock (_state)
        {
            _current = degrees;
        }
    }

    private sealed record LockRequest(
        int Degrees,
        string Reason);
}
