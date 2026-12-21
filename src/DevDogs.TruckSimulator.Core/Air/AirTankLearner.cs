using System;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Air;

/// <summary>
/// Learns the full air pressure of the truck driven from its readings, one update at a time, and trusts what play shows
/// both ways (docs/adr/ADR-0017), since a part the player changes can change the tank without the plugin knowing:
/// <list type="bullet">
/// <item><b>Up, at once:</b> a reading above the truck's value becomes its value: a tank never reads more than it holds.
/// A reading counts only when the next update reads at least as high, so a one-update spike is dropped.</item>
/// <item><b>Down, at the end of a fill:</b> the pressure rose by <see cref="MinimumRisePsi"/> or more with the engine
/// running, then stayed within <see cref="FlatPsi"/> for <see cref="FullAfter"/> of game time with the engine still
/// running: the compressor has stopped, so that level is full. It becomes the value of a model not learned yet, and of
/// one whose value is more than <see cref="LowerByPsi"/> higher.</item>
/// </list>
/// Game time is the telemetry plugin's clock, which stops while the game is paused, so a paused fill never ends; with no
/// clock (0) no fill ends. Flat after braking (no rise first) or with the engine off is not full.
/// </summary>
/// <param name="memory">Where the values are kept.</param>
public sealed class AirTankLearner(AirTankMemory memory)
{
    /// <summary>The rise, in psi, that makes a fill.</summary>
    public const double MinimumRisePsi = 1.0;

    /// <summary>How far, in psi, the pressure may move and still be flat.</summary>
    public const double FlatPsi = 0.1;

    /// <summary>How far, in psi, a full level must be below the value to lower it.</summary>
    public const double LowerByPsi = 1.0;

    /// <summary>The share of the game's default tank a full level must reach to count (a modded tank of 6 bar still does).</summary>
    public const double MinimumFullShare = 0.6;

    /// <summary>How long, in game time, the pressure must stay flat after a rise to be full.</summary>
    public static readonly TimeSpan FullAfter = TimeSpan.FromSeconds(10);

    private const ulong MicrosecondsPerTick = 10; // TimeSpan ticks are 100 ns
    private static readonly ulong FullAfterMicroseconds = (ulong)FullAfter.Ticks / MicrosecondsPerTick;

    private TruckGame _game;
    private string _model = "";
    private double? _previous;
    private bool _filling; // watching for the end of a fill
    private double _low; // where the rise started
    private double _high; // the level the pressure is flat around
    private double _top; // the highest reading since the rise started
    private ulong _flatSince; // game time when the pressure last moved beyond FlatPsi
    private bool _rose;

    /// <summary>
    /// Takes one update's reading.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="vehicleId">The game's vehicle id; empty when unknown.</param>
    /// <param name="hasAir">Whether the vehicle has an air system; nothing is learned for one without.</param>
    /// <param name="engineRunning">Whether the engine runs (the compressor turns only then).</param>
    /// <param name="psi">The air pressure, in psi.</param>
    /// <param name="timestamp">The telemetry plugin's clock, in microseconds; 0 when unknown.</param>
    public void Observe(
        TruckGame game,
        string? vehicleId,
        bool hasAir,
        bool engineRunning,
        double psi,
        ulong timestamp)
    {
        var model = AirTankMemory.Model(vehicleId);
        if (game != _game || !string.Equals(model, _model, StringComparison.Ordinal))
        {
            _game = game;
            _model = model;
            _previous = null;
            _filling = false;
        }

        if (game == TruckGame.Unknown || model.Length == 0 || !hasAir || !AirTankMemory.IsPlausible(psi))
        {
            _previous = null;
            _filling = false;
            return;
        }

        if (_previous is { } previous)
        {
            var counted = Math.Min(previous, psi);
            if (counted > memory.TankMax(game, model))
            {
                memory.Set(game, model, counted);
            }
        }

        _previous = psi;
        WatchFill(engineRunning, psi, timestamp);
    }

    private void WatchFill(
        bool engineRunning,
        double psi,
        ulong timestamp)
    {
        if (!engineRunning || timestamp == 0)
        {
            _filling = false;
            return;
        }

        if (!_filling || timestamp < _flatSince)
        {
            // A new watch, or the clock went back (a new game process): start from here.
            StartRise(psi, timestamp);
            _filling = true;
            return;
        }

        _top = Math.Max(_top, psi);
        if (psi > _high + FlatPsi)
        {
            _high = psi;
            _flatSince = timestamp;
            _rose |= _high - _low >= MinimumRisePsi;
            return;
        }

        if (psi < _high - FlatPsi)
        {
            // Air was used: a fill starts again from here.
            StartRise(psi, timestamp);
            return;
        }

        if (_rose && timestamp - _flatSince >= FullAfterMicroseconds)
        {
            _rose = false;
            LearnFull(_top);
        }
    }

    private void StartRise(
        double psi,
        ulong timestamp)
    {
        _low = psi;
        _high = psi;
        _top = psi;
        _flatSince = timestamp;
        _rose = false;
    }

    private void LearnFull(double full)
    {
        if (full < MinimumFullShare * AirTankMemory.DefaultPsi(_game))
        {
            return;
        }

        var learned = memory.Learned(_game, _model);
        if (learned is null || full < learned.Value - LowerByPsi)
        {
            memory.Set(_game, _model, full);
        }
    }
}
