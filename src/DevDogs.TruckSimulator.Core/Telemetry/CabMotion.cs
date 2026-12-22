namespace DevDogs.TruckSimulator.Core.Telemetry;

/// <summary>
/// The truck's cab and the driver's head as the SCS SDK reports them, in metres and degrees (served with the wheel data
/// for tools, docs/adr/ADR-0016). The SDK's axes: x to the right, y up, z backwards. Its angles and rotation rates come in
/// fractions of a full turn and are turned into degrees here.
/// </summary>
/// <param name="Cabin">
/// The cab's offset from its default position on the chassis, in vehicle space (SDK channel <c>truck.cabin.offset</c>);
/// <see langword="null"/> when the game does not give it.
/// </param>
/// <param name="CabinAngularVelocity">
/// The cab's angular velocity in cab space, degrees per second (<c>truck.cabin.velocity.angular</c>); <see langword="null"/>
/// when not given.
/// </param>
/// <param name="CabinAngularAcceleration">
/// The cab's angular acceleration in cab space, degrees per second² (<c>truck.cabin.acceleration.angular</c>);
/// <see langword="null"/> when not given.
/// </param>
/// <param name="Head">
/// The driver's head offset from its default position, in cab space (<c>truck.head.offset</c>; it jumps when the player
/// switches cameras or camera presets); <see langword="null"/> when not given.
/// </param>
public sealed record CabMotion(
    CabPlacement? Cabin,
    CabVector? CabinAngularVelocity,
    CabVector? CabinAngularAcceleration,
    CabPlacement? Head)
{
    /// <summary>Gets the degrees in the SDK's unit of angle and rotation, a full turn.</summary>
    public const double DegreesPerTurn = 360d;
}

/// <summary>
/// A position and orientation offset from the SCS SDK (<c>fplacement</c>), in metres and degrees.
/// </summary>
/// <param name="X">The offset to the right, in metres.</param>
/// <param name="Y">The offset up, in metres.</param>
/// <param name="Z">The offset backwards, in metres.</param>
/// <param name="Heading">The heading, in degrees: turning left (counterclockwise seen from above) is positive.</param>
/// <param name="Pitch">The pitch, in degrees: the front going up is positive.</param>
/// <param name="Roll">The roll, in degrees, counterclockwise looking along the roll axis, as the SDK measures it.</param>
public sealed record CabPlacement(double X, double Y, double Z, double Heading, double Pitch, double Roll)
{
    /// <summary>
    /// Builds a placement from the SDK's values: metres, and angles in fractions of a full turn (heading 0..1, pitch
    /// -0.25..0.25, roll -0.5..0.5).
    /// </summary>
    /// <param name="x">The offset to the right, in metres.</param>
    /// <param name="y">The offset up, in metres.</param>
    /// <param name="z">The offset backwards, in metres.</param>
    /// <param name="heading">The heading, in turns.</param>
    /// <param name="pitch">The pitch, in turns.</param>
    /// <param name="roll">The roll, in turns.</param>
    /// <returns>The placement in metres and degrees.</returns>
    public static CabPlacement FromSdk(float x, float y, float z, float heading, float pitch, float roll) =>
        new(x, y, z, Degrees(heading), Degrees(pitch), Degrees(roll));

    /// <summary>
    /// Turns an SDK angle in turns into degrees from -180 to 180: the heading comes as 0..1 turn, so a cab or head turned
    /// a little to the right reads a small negative number, not one near 360.
    /// </summary>
    private static double Degrees(float turns)
    {
        var degrees = turns * CabMotion.DegreesPerTurn;
        return degrees > 180d ? degrees - CabMotion.DegreesPerTurn : degrees;
    }
}

/// <summary>
/// A rotation rate from the SCS SDK (<c>fvector</c>), per axis, in degrees per second or per second². Signs by the
/// right-hand rule about the SDK's axes, which the SDK does not spell out for rates.
/// </summary>
/// <param name="X">About the x axis (to the right): the front going up is positive (pitch).</param>
/// <param name="Y">About the y axis (up): turning left is positive (heading).</param>
/// <param name="Z">About the z axis (backwards): the right side going up is positive (roll).</param>
public sealed record CabVector(double X, double Y, double Z)
{
    /// <summary>Builds a rate from the SDK's values, in turns per second (or per second²).</summary>
    /// <param name="x">About the x axis, in turns.</param>
    /// <param name="y">About the y axis, in turns.</param>
    /// <param name="z">About the z axis, in turns.</param>
    /// <returns>The rate in degrees.</returns>
    public static CabVector FromSdkTurns(float x, float y, float z) =>
        new(x * CabMotion.DegreesPerTurn, y * CabMotion.DegreesPerTurn, z * CabMotion.DegreesPerTurn);
}
