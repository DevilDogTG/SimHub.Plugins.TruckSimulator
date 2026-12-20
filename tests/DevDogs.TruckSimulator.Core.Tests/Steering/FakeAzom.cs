using DevDogs.TruckSimulator.Core.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

/// <summary>
/// AZOM's force feedback settings as its step actions move them: a step moves a setting by its fine or coarse step,
/// held within its range (AZOM's <c>ClampStep</c>), and a read gives the value at once.
/// </summary>
internal sealed class FakeAzom : IForceFeedbackControl
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _values = [];
    private readonly List<string> _steps = [];

    public FakeAzom(ForceFeedbackValues values) => Set(values);

    public bool Available { get; set; } = true;

    /// <summary>Gets the settings whose step actions do nothing (an action AZOM does not have).</summary>
    public HashSet<string> Stuck { get; } = [];

    /// <summary>Gets the settings this base does not support (AZOM reads -1).</summary>
    public HashSet<string> Unsupported { get; } = [];

    /// <summary>Gets the step actions fired, as <c>Damper+</c> / <c>Damper++</c> / <c>Damper-</c> / <c>Damper--</c>.</summary>
    public IReadOnlyList<string> Steps
    {
        get
        {
            lock (_gate)
            {
                return [.. _steps];
            }
        }
    }

    public int this[string setting]
    {
        get
        {
            lock (_gate)
            {
                return _values[setting];
            }
        }

        set
        {
            lock (_gate)
            {
                _values[setting] = value;
            }
        }
    }

    public void Set(ForceFeedbackValues values)
    {
        lock (_gate)
        {
            foreach (var setting in ForceFeedbackSetting.All)
            {
                _values[setting.Name] = setting.Value(values);
            }
        }
    }

    /// <summary>Tells whether every setting is at a set's values.</summary>
    public bool Holds(ForceFeedbackValues values)
    {
        lock (_gate)
        {
            return ForceFeedbackSetting.All.All(setting => _values[setting.Name] == setting.Value(values));
        }
    }

    public int? Read(string setting)
    {
        lock (_gate)
        {
            return Unsupported.Contains(setting) ? null : _values[setting];
        }
    }

    public void Step(
        string setting,
        bool up,
        bool coarse)
    {
        lock (_gate)
        {
            _steps.Add(setting + (up ? "+" : "-") + (coarse ? (up ? "+" : "-") : ""));
            if (Stuck.Contains(setting))
            {
                return;
            }

            var definition = ForceFeedbackSetting.All.Single(candidate => candidate.Name == setting);
            var step = coarse ? definition.Coarse : definition.Fine;
            _values[setting] = Math.Max(definition.Minimum, Math.Min(definition.Maximum, _values[setting] + (up ? step : -step)));
        }
    }
}
