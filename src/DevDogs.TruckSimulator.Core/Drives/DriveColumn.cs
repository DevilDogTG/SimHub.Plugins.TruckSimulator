namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// How a column of a drive's data file is written.
/// </summary>
public enum DriveColumnKind
{
    /// <summary>A number with a decimal point.</summary>
    Number = 0,

    /// <summary>A text, quoted when it needs to be.</summary>
    Text = 1,

    /// <summary><c>true</c> or <c>false</c>, as the logger this format follows writes SimHub's booleans.</summary>
    Flag = 2,

    /// <summary><c>1</c> or <c>0</c>.</summary>
    Bit = 3,

    /// <summary>One number per wheel, in the game's wheel order, with <c>;</c> between them.</summary>
    WheelNumbers = 4,
}

/// <summary>
/// One column of a drive's data file (docs/adr/ADR-0018).
/// </summary>
/// <param name="index">The column's place in the file, from 0.</param>
/// <param name="name">The name in the file's first line.</param>
/// <param name="kind">How the values are written.</param>
/// <param name="decimals">The most decimals written of a number; zeros at the end are left out.</param>
public sealed class DriveColumn(
    int index,
    string name,
    DriveColumnKind kind,
    int decimals)
{
    /// <summary>Gets the column's place in the file, from 0.</summary>
    public int Index { get; } = index;

    /// <summary>Gets the name in the file's first line.</summary>
    public string Name { get; } = name;

    /// <summary>Gets how the values are written.</summary>
    public DriveColumnKind Kind { get; } = kind;

    /// <summary>Gets the most decimals written of a number.</summary>
    public int Decimals { get; } = decimals;

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>
/// The columns of one trailer.
/// </summary>
/// <param name="Attached">Whether the trailer is coupled.</param>
/// <param name="Id">The game's trailer id.</param>
/// <param name="Heading">Heading, a fraction of a turn.</param>
/// <param name="Pitch">Pitch, a fraction of a turn.</param>
/// <param name="Roll">Roll, a fraction of a turn.</param>
/// <param name="X">Position east, in metres, as the truck's <c>x</c>.</param>
/// <param name="Y">Position south, in metres, as the truck's <c>y</c>.</param>
/// <param name="Z">Height, in metres, as the truck's <c>z</c>.</param>
/// <param name="Suspension">Per wheel: suspension travel, in metres.</param>
/// <param name="OnGround">Per wheel: 1 when it touches the ground.</param>
/// <param name="WheelVelocity">Per wheel: rotations per second.</param>
/// <param name="WheelSteering">Per wheel: steering, a fraction of a turn.</param>
/// <param name="Lift">Per wheel: how far the axle is lifted, 0 to 1.</param>
/// <param name="Surface">Per wheel: the index of the substance under it.</param>
public sealed record DriveTrailerColumns(
    DriveColumn Attached,
    DriveColumn Id,
    DriveColumn Heading,
    DriveColumn Pitch,
    DriveColumn Roll,
    DriveColumn X,
    DriveColumn Y,
    DriveColumn Z,
    DriveColumn Suspension,
    DriveColumn OnGround,
    DriveColumn WheelVelocity,
    DriveColumn WheelSteering,
    DriveColumn Lift,
    DriveColumn Surface);
