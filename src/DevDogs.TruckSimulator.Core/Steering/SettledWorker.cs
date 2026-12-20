using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// Applies requests one at a time on a pool thread, after each has waited a moment for a newer one: the latest request
/// wins, so a burst (typing a number, a vehicle change mid-load) is applied once. The caller's thread never waits.
/// </summary>
/// <typeparam name="T">A request.</typeparam>
/// <param name="apply">Applies a request, on the worker's thread.</param>
/// <param name="failed">Told when <paramref name="apply"/> throws; the worker goes on with the next request.</param>
/// <param name="settle">How long a request waits for a newer one.</param>
internal sealed class SettledWorker<T>(
    Action<T> apply,
    Action<T, Exception> failed,
    TimeSpan settle)
    where T : class
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _gate = new();
    private T? _pending;
    private TimeSpan _pendingAt;
    private T? _running;
    private bool _working;
    private bool _closed;

    /// <summary>Gets a value indicating whether a request is waiting or being applied.</summary>
    public bool Busy
    {
        get
        {
            lock (_gate)
            {
                return _pending is not null || _running is not null;
            }
        }
    }

    /// <summary>Gets a value indicating whether the worker was closed.</summary>
    public bool Closed
    {
        get
        {
            lock (_gate)
            {
                return _closed;
            }
        }
    }

    /// <summary>
    /// Queues a request, replacing one still waiting. Returns at once. Ignored once closed.
    /// </summary>
    /// <param name="request">The request.</param>
    public void Request(T request)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _pending = request;
            _pendingAt = _clock.Elapsed;
            if (_working)
            {
                Monitor.PulseAll(_gate);
                return;
            }

            _working = true;
        }

        Task.Run(Work);
    }

    /// <summary>
    /// Stops taking requests and drops one still waiting. One being applied runs on; the caller waits for it with its
    /// own lock around <c>apply</c>.
    /// </summary>
    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _pending = null;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Waits inside <c>apply</c>, for example before reading back what was written; cut short by a newer request or by
    /// <see cref="Close"/>.
    /// </summary>
    /// <param name="delay">How long to wait.</param>
    /// <returns><see langword="true"/> when no newer request is waiting and the worker is open: go on.</returns>
    public bool Pause(TimeSpan delay)
    {
        lock (_gate)
        {
            if (delay > TimeSpan.Zero && !_closed && _pending is null)
            {
                Monitor.Wait(_gate, delay);
            }

            return !_closed && _pending is null;
        }
    }

    /// <summary>
    /// Waits until every request has been applied (for tests).
    /// </summary>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns><see langword="true"/> when nothing is waiting or running.</returns>
    public bool WaitIdle(TimeSpan timeout)
    {
        var deadline = _clock.Elapsed + timeout;
        lock (_gate)
        {
            while (_working)
            {
                var left = deadline - _clock.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    return false;
                }

                Monitor.Wait(_gate, left);
            }

            return true;
        }
    }

    private void Work()
    {
        while (true)
        {
            T request;
            lock (_gate)
            {
                while (true)
                {
                    if (_closed || _pending is null)
                    {
                        _working = false;
                        Monitor.PulseAll(_gate);
                        return;
                    }

                    var wait = settle - (_clock.Elapsed - _pendingAt);
                    if (wait <= TimeSpan.Zero)
                    {
                        break;
                    }

                    Monitor.Wait(_gate, wait);
                }

                request = _pending;
                _pending = null;
                _running = request;
            }

            try
            {
                apply(request);
            }
            catch (Exception ex)
            {
                failed(request, ex);
            }
            finally
            {
                lock (_gate)
                {
                    _running = null;
                    Monitor.PulseAll(_gate);
                }
            }
        }
    }
}
