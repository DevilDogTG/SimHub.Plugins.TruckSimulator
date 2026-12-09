using DevDogs.TruckSimulator.Core.Radar;

namespace DevDogs.TruckSimulator.Core.Tests.Radar;

/// <summary>
/// A fake radar data builder: each start runs <see cref="Script"/> on the build's thread, which writes lines and
/// returns the exit code.
/// </summary>
internal sealed class FakeBuilderProcesses : IBuilderProcesses
{
    private readonly List<string> _started = [];

    public Func<Action<string>, Action<string>, int> Script { get; set; } = (_, _) => 0;

    public IOException? StartError { get; set; }

    public Action? OnKill { get; set; }

    /// <summary>Gets the last start's arguments.</summary>
    public string? Arguments
    {
        get
        {
            lock (_started)
            {
                return _started.Count == 0 ? null : _started[^1];
            }
        }
    }

    /// <summary>Gets how many builders were started.</summary>
    public int Starts
    {
        get
        {
            lock (_started)
            {
                return _started.Count;
            }
        }
    }

    public IBuilderProcess Start(string fileName, string arguments, Action<string> output, Action<string> error)
    {
        if (StartError is not null)
        {
            throw StartError;
        }

        lock (_started)
        {
            _started.Add(arguments);
        }

        return new FakeProcess(this, output, error);
    }

    private sealed class FakeProcess(FakeBuilderProcesses owner, Action<string> output, Action<string> error) : IBuilderProcess
    {
        public int WaitForExit() => owner.Script(output, error);

        public void Kill() => owner.OnKill?.Invoke();

        public void Dispose()
        {
        }
    }
}
