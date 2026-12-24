using System.Collections.Generic;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// The names behind the numbers in the surface columns, as the game gives them now. Another game, or other mods, can number
/// them another way, so they are compared again and again; the list is a new object only when a name changed, which costs
/// SimHub's thread nothing the rest of the time.
/// </summary>
public sealed class DriveSubstances
{
    private const int MostNames = 1000;

    private readonly List<string> _now = [];

    /// <summary>Gets the names by number, or <see langword="null"/> while the game gives none.</summary>
    public IReadOnlyList<string>? Names { get; private set; }

    /// <summary>
    /// Starts a new look at what the game gives.
    /// </summary>
    public void Begin() => _now.Clear();

    /// <summary>
    /// Adds a name the game gives.
    /// </summary>
    /// <param name="index">Its number.</param>
    /// <param name="name">The name; nothing is added for an empty one.</param>
    public void Add(
        int index,
        string? name)
    {
        if (index is < 0 or > MostNames || string.IsNullOrEmpty(name))
        {
            return;
        }

        while (_now.Count <= index)
        {
            _now.Add("");
        }

        _now[index] = name!; // not null: checked just before
    }

    /// <summary>
    /// Ends the look.
    /// </summary>
    /// <returns><see cref="Names"/>, the same object when no name changed.</returns>
    public IReadOnlyList<string>? End()
    {
        if (_now.Count == 0)
        {
            Names = null;
        }
        else if (Names is null || !_now.SequenceEqual(Names))
        {
            Names = _now.ToArray();
        }

        return Names;
    }
}
