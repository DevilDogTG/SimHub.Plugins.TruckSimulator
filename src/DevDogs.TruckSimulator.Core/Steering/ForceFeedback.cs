using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// One set of wheel base force feedback values, in the units AZOM's Base tab shows (docs/adr/ADR-0016).
/// </summary>
public sealed record ForceFeedbackValues
{
    /// <summary>Gets or sets the game's force feedback strength, in percent (AZOM <c>FfbStrength</c>, 0..200).</summary>
    public int FfbStrength { get; set; } = 100;

    /// <summary>Gets or sets the base's damper, in percent (AZOM <c>Damper</c>, 0..100).</summary>
    public int Damper { get; set; } = 35;

    /// <summary>Gets or sets the base's friction, in percent (AZOM <c>Friction</c>, 0..100).</summary>
    public int Friction { get; set; } = 15;

    /// <summary>Gets or sets the base's centring spring, in percent (AZOM <c>Spring</c>, 0..100).</summary>
    public int Spring { get; set; }

    /// <summary>Gets or sets the steering wheel's inertia (AZOM <c>NaturalInertia</c>, 100..4000).</summary>
    public int NaturalInertia { get; set; } = 1500;

    /// <summary>
    /// Gets or sets the gain on the game's own effects, in percent: AZOM's <c>GameDamper</c>, <c>GameFriction</c>,
    /// <c>GameInertia</c> and <c>GameSpring</c> together (0..100).
    /// </summary>
    public int GameEffects { get; set; } = 100;

    /// <summary>Gets the set for trucks of a new install: the owner's AZOM ATS profile.</summary>
    /// <returns>A new set.</returns>
    public static ForceFeedbackValues TruckDefaults() => new();

    /// <summary>Gets the set for cars of a new install: centring and resistance at any speed, the rest as trucks.</summary>
    /// <returns>A new set.</returns>
    public static ForceFeedbackValues CarDefaults() => new() { Damper = 50, Friction = 20, Spring = 30 };

    /// <summary>Copies the set, so a later edit of the settings does not change the copy.</summary>
    /// <returns>The copy.</returns>
    public ForceFeedbackValues Copy() => this with { };
}

/// <summary>
/// One AZOM wheel base setting the force feedback sets change: its name (the SimHub property
/// <c>MozaPlugin.AZOM.&lt;Name&gt;</c> and the step actions <c>MozaPlugin.AZOM.&lt;Name&gt;Up</c> / <c>Down</c> /
/// <c>UpCoarse</c> / <c>DownCoarse</c>), range and steps as AZOM 1.7.x defines them.
/// </summary>
/// <param name="Name">AZOM's name for it.</param>
/// <param name="Minimum">The lowest value.</param>
/// <param name="Maximum">The highest value.</param>
/// <param name="Fine">The fine step.</param>
/// <param name="Coarse">The coarse step.</param>
/// <param name="Value">Takes its value from a set.</param>
public sealed record ForceFeedbackSetting(
    string Name,
    int Minimum,
    int Maximum,
    int Fine,
    int Coarse,
    Func<ForceFeedbackValues, int> Value)
{
    /// <summary>Gets the settings a set changes, in the order they are applied.</summary>
    public static IReadOnlyList<ForceFeedbackSetting> All { get; } =
    [
        new("FfbStrength", 0, 200, 5, 10, values => values.FfbStrength),
        new("Damper", 0, 100, 5, 10, values => values.Damper),
        new("Friction", 0, 100, 5, 10, values => values.Friction),
        new("Spring", 0, 100, 5, 10, values => values.Spring),
        new("NaturalInertia", 100, 4000, 50, 200, values => values.NaturalInertia),
        new("GameDamper", 0, 100, 5, 10, values => values.GameEffects),
        new("GameFriction", 0, 100, 5, 10, values => values.GameEffects),
        new("GameInertia", 0, 100, 5, 10, values => values.GameEffects),
        new("GameSpring", 0, 100, 5, 10, values => values.GameEffects),
    ];

    /// <summary>Gets the value a set asks for, within the setting's range.</summary>
    /// <param name="values">The set.</param>
    /// <returns>The value.</returns>
    public int Target(ForceFeedbackValues values) => Math.Max(Minimum, Math.Min(Maximum, Value(values)));
}

/// <summary>
/// Reads and steps the wheel base's force feedback settings: AZOM's SimHub properties and step actions.
/// </summary>
public interface IForceFeedbackControl
{
    /// <summary>Gets a value indicating whether the settings can be changed now: AZOM runs and the base is connected.</summary>
    bool Available { get; }

    /// <summary>
    /// Reads a setting.
    /// </summary>
    /// <param name="setting">AZOM's name for it.</param>
    /// <returns>The value; <see langword="null"/> when AZOM does not have it or the base does not support it.</returns>
    int? Read(string setting);

    /// <summary>
    /// Moves a setting one step, as AZOM's own step action does (it writes the base and saves AZOM's profile).
    /// </summary>
    /// <param name="setting">AZOM's name for it.</param>
    /// <param name="up"><see langword="true"/> to step up.</param>
    /// <param name="coarse"><see langword="true"/> for the coarse step.</param>
    void Step(
        string setting,
        bool up,
        bool coarse);
}

/// <summary>
/// Sets a force feedback set off the caller's thread, through AZOM's step actions (docs/adr/ADR-0016): each setting is
/// read and stepped, coarse while the gap allows and then fine, only where it differs, and read again after each step.
/// It always starts from what AZOM reports, never from what it set before, so a set left behind by a crash is put
/// right the next time. Requests wait a moment and the latest wins, as for the steering lock.
/// </summary>
public sealed class ForceFeedbackApplier
{
    private const int MaxSteps = 100;

    /// <summary>How long to wait between two steps, so the base's answer to one lands before the next.</summary>
    public static readonly TimeSpan DefaultStepDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>How long after the last step every setting is read again, to catch one an old answer moved back.</summary>
    public static readonly TimeSpan DefaultRecheckDelay = TimeSpan.FromMilliseconds(500);

    private readonly IForceFeedbackControl _control;
    private readonly Action<string> _log;
    private readonly TimeSpan _stepDelay;
    private readonly TimeSpan _recheckDelay;
    private readonly SettledWorker<SetRequest> _worker;
    private readonly object _send = new();
    private readonly object _state = new();
    private ForceFeedbackValues? _current;
    private bool _unavailableLogged;

    /// <summary>
    /// Initializes a new instance of the <see cref="ForceFeedbackApplier"/> class with the usual delays.
    /// </summary>
    /// <param name="control">Reads and steps the settings.</param>
    /// <param name="log">Receives a line for each set applied.</param>
    public ForceFeedbackApplier(
        IForceFeedbackControl control,
        Action<string> log)
        : this(control, log, SteeringLockApplier.DefaultSettle, DefaultStepDelay, DefaultRecheckDelay)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ForceFeedbackApplier"/> class without delays between steps (for tests).
    /// </summary>
    /// <param name="control">Reads and steps the settings.</param>
    /// <param name="log">Receives a line for each set applied.</param>
    /// <param name="settle">How long a request waits for a newer one.</param>
    public ForceFeedbackApplier(
        IForceFeedbackControl control,
        Action<string> log,
        TimeSpan settle)
        : this(control, log, settle, TimeSpan.Zero, TimeSpan.Zero)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ForceFeedbackApplier"/> class.
    /// </summary>
    /// <param name="control">Reads and steps the settings.</param>
    /// <param name="log">Receives a line for each set applied.</param>
    /// <param name="settle">How long a request waits for a newer one.</param>
    /// <param name="stepDelay">How long to wait between two steps.</param>
    /// <param name="recheckDelay">How long after the last step every setting is read again.</param>
    public ForceFeedbackApplier(
        IForceFeedbackControl control,
        Action<string> log,
        TimeSpan settle,
        TimeSpan stepDelay,
        TimeSpan recheckDelay)
    {
        _control = control;
        _log = log;
        _stepDelay = stepDelay;
        _recheckDelay = recheckDelay;
        _worker = new SettledWorker<SetRequest>(
            Apply,
            (request, ex) => _log($"{request.Reason}: could not set the force feedback: {ex.Message}"),
            settle);
    }

    /// <summary>Gets the set last applied; <see langword="null"/> before one was.</summary>
    public ForceFeedbackValues? Current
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
    /// Asks for a set. Returns at once; a newer request replaces one still waiting. Ignored once closed.
    /// </summary>
    /// <param name="values">The set; copied.</param>
    /// <param name="reason">Why, for the log.</param>
    public void Request(
        ForceFeedbackValues values,
        string reason) => _worker.Request(new SetRequest(values.Copy(), reason));

    /// <summary>
    /// Asks for a set only when another may be on the base: a request is waiting or being applied, or the set last applied
    /// differs. Nothing when this applier has applied nothing.
    /// </summary>
    /// <param name="values">The set to put back.</param>
    /// <param name="reason">Why, for the log.</param>
    public void Restore(
        ForceFeedbackValues values,
        string reason)
    {
        if (_worker.Busy || (Current is { } current && current != values))
        {
            Request(values, reason);
        }
    }

    /// <summary>
    /// Stops applying requests: drops one still waiting, waits for one being applied, then applies
    /// <paramref name="final"/> at once when the set last applied differs. For when SimHub closes.
    /// </summary>
    /// <param name="final">The set to leave; <see langword="null"/> to leave it as it is.</param>
    /// <param name="reason">Why, for the log.</param>
    public void Close(
        ForceFeedbackValues? final,
        string reason)
    {
        if (_worker.Closed)
        {
            return;
        }

        _worker.Close();
        lock (_send)
        {
            if (final is null || Current is not { } known || known == final)
            {
                return;
            }

            try
            {
                ApplyNow(final.Copy(), reason, Sleep);
            }
            catch (Exception ex)
            {
                _log($"{reason}: could not set the force feedback: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Waits until every request has been applied (for tests).
    /// </summary>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns><see langword="true"/> when nothing is waiting or running.</returns>
    internal bool WaitIdle(TimeSpan timeout) => _worker.WaitIdle(timeout);

    private static bool Sleep(TimeSpan delay)
    {
        if (delay > TimeSpan.Zero)
        {
            Thread.Sleep(delay);
        }

        return true;
    }

    private void Apply(SetRequest request)
    {
        lock (_send)
        {
            if (!_worker.Closed)
            {
                ApplyNow(request.Values, request.Reason, _worker.Pause);
            }
        }
    }

    /// <summary>
    /// Steps every setting to the set, then reads them all again after a moment and steps again any an old answer of the
    /// base moved back (seen once: the damper read 45 after stepping to 50).
    /// </summary>
    /// <param name="values">The set.</param>
    /// <param name="reason">Why, for the log.</param>
    /// <param name="wait">Waits; <see langword="false"/> when a newer request came, which stops this one.</param>
    private void ApplyNow(
        ForceFeedbackValues values,
        string reason,
        Func<TimeSpan, bool> wait)
    {
        if (!_control.Available)
        {
            if (!_unavailableLogged)
            {
                _unavailableLogged = true;
                _log($"{reason}: force feedback not set: AZOM is not running or the wheel base is not connected");
            }

            return;
        }

        _unavailableLogged = false;
        var changes = new List<string>();
        var problems = new List<string>();
        var stepped = false;
        var reached = new HashSet<string>(StringComparer.Ordinal);
        foreach (var setting in ForceFeedbackSetting.All)
        {
            var result = StepTo(setting, setting.Target(values), wait);
            if (result.Interrupted)
            {
                _log($"{reason}: force feedback stopped for a newer request after {Joined(changes, "no change")}");
                return;
            }

            stepped |= result.From != result.To;
            if (result.Problem is null)
            {
                reached.Add(setting.Name);
            }

            Record(setting, result, changes, problems);
        }

        if (stepped && wait(_recheckDelay))
        {
            // Only the settings the first pass reached: one AZOM would not move is not tried again.
            foreach (var setting in ForceFeedbackSetting.All.Where(setting => reached.Contains(setting.Name)))
            {
                var target = setting.Target(values);
                if (_control.Read(setting.Name) is not { } now || Math.Abs(target - now) < setting.Fine)
                {
                    continue;
                }

                var result = StepTo(setting, target, wait);
                problems.Add($"{setting.Name} was back at {now} and was stepped again to {result.To}");
                if (result.Interrupted)
                {
                    break;
                }
            }
        }

        lock (_state)
        {
            _current = values;
        }

        var done = changes.Count == 0 ? "force feedback as set already" : "force feedback " + string.Join(", ", changes);
        _log(problems.Count == 0 ? $"{reason}: {done}" : $"{reason}: {done}; {string.Join("; ", problems)}");
    }

    private static void Record(
        ForceFeedbackSetting setting,
        StepResult result,
        List<string> changes,
        List<string> problems)
    {
        if (result.From != result.To)
        {
            changes.Add($"{setting.Name} {result.From} -> {result.To}");
        }

        if (result.Problem is { } problem)
        {
            problems.Add(problem);
        }
    }

    private static string Joined(
        List<string> items,
        string none) => items.Count == 0 ? none : string.Join(", ", items);

    private StepResult StepTo(
        ForceFeedbackSetting setting,
        int target,
        Func<TimeSpan, bool> wait)
    {
        if (_control.Read(setting.Name) is not { } current)
        {
            return new StepResult(0, 0, null, false); // AZOM does not have it, or this base does not support it
        }

        var from = current;
        for (var steps = 0; Math.Abs(target - current) >= setting.Fine; steps++)
        {
            var gap = target - current;
            if (steps >= MaxSteps)
            {
                return new StepResult(from, current, $"{setting.Name} stopped at {current} after {MaxSteps} steps", false);
            }

            if (steps > 0 && !wait(_stepDelay))
            {
                return new StepResult(from, current, null, true);
            }

            _control.Step(setting.Name, gap > 0, Math.Abs(gap) >= setting.Coarse);
            var next = _control.Read(setting.Name);
            if (next is null || next == current)
            {
                return new StepResult(from, current, $"{setting.Name} did not move from {current}", false);
            }

            if (Math.Abs(target - next.Value) >= Math.Abs(gap))
            {
                return new StepResult(from, next.Value, $"{setting.Name} went to {next} instead of {target}", false);
            }

            current = next.Value;
        }

        return new StepResult(from, current, null, false);
    }

    private sealed record SetRequest(
        ForceFeedbackValues Values,
        string Reason);

    private sealed record StepResult(
        int From,
        int To,
        string? Problem,
        bool Interrupted);
}
