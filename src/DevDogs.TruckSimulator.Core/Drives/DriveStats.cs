using System;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Adds up a drive's length, distance and top speed, and finds the jumps in it: a save loaded, a teleport, a ferry. Used
/// while recording and again when a drive a crash cut off is closed, so both give the same numbers.
/// </summary>
public sealed class DriveStats
{
    /// <summary>The longest time between two rows still taken for driving, when nobody says the game was paused.</summary>
    public const double LongestStep = 1;

    // A truck cannot get this far off its own speed between two rows, whatever SimHub's update rate.
    private const double JumpMetres = 25;

    private double _time = double.NaN;
    private double _x;
    private double _y;
    private double _z;
    private double _speed;

    /// <summary>Gets the seconds driven, without pauses.</summary>
    public double DrivingSeconds { get; private set; }

    /// <summary>Gets the metres driven on the map, without jumps.</summary>
    public double Metres { get; private set; }

    /// <summary>Gets the top speed, km/h.</summary>
    public double TopSpeedKmh { get; private set; }

    /// <summary>
    /// Adds a row.
    /// </summary>
    /// <param name="time">Seconds since the drive started.</param>
    /// <param name="speedKmh">The speed; NaN when not known.</param>
    /// <param name="x">Position east, in metres; NaN when not known.</param>
    /// <param name="y">Position south.</param>
    /// <param name="z">Height.</param>
    /// <param name="afterPause">Whether the game was paused since the row before.</param>
    /// <returns><see langword="true"/> when the truck jumped since the row before.</returns>
    public bool Add(
        double time,
        double speedKmh,
        double x,
        double y,
        double z,
        bool afterPause)
    {
        var first = double.IsNaN(_time);
        var step = first ? 0 : time - _time;
        if (!afterPause && step > 0)
        {
            DrivingSeconds += step;
        }

        var speed = double.IsNaN(speedKmh) ? 0 : Math.Abs(speedKmh);
        TopSpeedKmh = Math.Max(TopSpeedKmh, speed);
        _time = time;

        if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z))
        {
            _speed = speed;
            return false;
        }

        // No position yet is all zeros in SimHub: the middle of the sea between nowhere, not a place to jump from.
        var known = !first && (_x != 0 || _y != 0 || _z != 0);
        var moved = Math.Sqrt(Square(x - _x) + Square(y - _y) + Square(z - _z));
        var reach = JumpMetres + (afterPause ? 0 : 2 * Math.Max(speed, _speed) / 3.6 * step);
        var jumped = known && moved > reach;
        if (known && !jumped)
        {
            Metres += moved;
        }

        (_x, _y, _z, _speed) = (x, y, z, speed);
        return jumped;
    }

    private static double Square(double value) => value * value;
}
