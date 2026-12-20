using DevDogs.TruckSimulator.Core.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

/// <summary>
/// A wheel base behind the UDP control: keeps the lock written, answers reads unless told not to.
/// </summary>
internal sealed class FakeSteeringLockClient : ISteeringLockClient
{
    private readonly object _gate = new();
    private readonly List<int> _writes = [];
    private int _reads;
    private int _baseDegrees;

    public FakeSteeringLockClient(int baseDegrees) => _baseDegrees = baseDegrees;

    /// <summary>Gets or sets a value indicating whether reads are answered (nothing answers when Pit House and AZOM are off).</summary>
    public bool Answers { get; set; } = true;

    /// <summary>Gets the locks written, in order.</summary>
    public IReadOnlyList<int> Writes
    {
        get
        {
            lock (_gate)
            {
                return [.. _writes];
            }
        }
    }

    /// <summary>Gets how many reads were asked.</summary>
    public int Reads
    {
        get
        {
            lock (_gate)
            {
                return _reads;
            }
        }
    }

    /// <summary>Gets or sets the base's lock.</summary>
    public int BaseDegrees
    {
        get
        {
            lock (_gate)
            {
                return _baseDegrees;
            }
        }

        set
        {
            lock (_gate)
            {
                _baseDegrees = value;
            }
        }
    }

    public void Write(int degrees)
    {
        lock (_gate)
        {
            _writes.Add(degrees);
            _baseDegrees = degrees;
        }
    }

    public SteeringLockReading? Read(TimeSpan timeout)
    {
        lock (_gate)
        {
            _reads++;
            return Answers ? new SteeringLockReading(_baseDegrees, _baseDegrees) : null;
        }
    }
}
