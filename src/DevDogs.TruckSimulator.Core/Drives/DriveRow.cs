using System;
using System.Collections.Generic;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// One line of a drive before it is written: the column values and what the drive's boundaries are decided from. Rows are
/// used again and again (docs/adr/ADR-0018), so filling one makes no garbage on SimHub's thread; a value not set stays an
/// empty cell.
/// </summary>
public sealed class DriveRow
{
    /// <summary>The most wheels kept of one vehicle; the game's telemetry has room for 14.</summary>
    public const int MaxWheels = 20;

    private readonly double[] _numbers = new double[DriveColumns.All.Count];
    private readonly string?[] _texts = new string?[DriveColumns.All.Count];
    private readonly double[]?[] _wheels = new double[]?[DriveColumns.All.Count];
    private readonly int[] _wheelCounts = new int[DriveColumns.All.Count];

    /// <summary>
    /// Initializes a new instance of the <see cref="DriveRow"/> class with every cell empty.
    /// </summary>
    public DriveRow() => Clear();

    /// <summary>Gets or sets the time of the row on a clock that never jumps, in seconds.</summary>
    public double Clock { get; set; }

    /// <summary>Gets or sets the time of the row, UTC.</summary>
    public DateTime Utc { get; set; }

    /// <summary>Gets or sets the game.</summary>
    public TruckGame Game { get; set; }

    /// <summary>Gets or sets the loaded profile; <see langword="null"/> while it is not known.</summary>
    public DriveProfile? Profile { get; set; }

    /// <summary>Gets or sets the truck; the same object as long as nothing about it changed.</summary>
    public DriveTruck? Truck { get; set; }

    /// <summary>Gets or sets the trailers coupled now; the same list as long as nothing changed.</summary>
    public IReadOnlyList<DriveTrailer> Trailers { get; set; } = [];

    /// <summary>Gets or sets the job's cargo; the same object as long as nothing changed.</summary>
    public DriveCargo? Cargo { get; set; }

    /// <summary>Gets or sets the wear of truck and trailers; the same object until it is read again, <see langword="null"/> when not known.</summary>
    public DriveWear? Wear { get; set; }

    /// <summary>Gets or sets the substances' names by index, for the surface columns; <see langword="null"/> when not known.</summary>
    public IReadOnlyList<string>? Substances { get; set; }

    /// <summary>Gets or sets the game's own clock in microseconds; 0 when not known. It starts over when a save is loaded.</summary>
    public ulong GameTimestamp { get; set; }

    /// <summary>Gets or sets a value indicating whether the game was paused, or sent nothing, since the row before.</summary>
    public bool AfterPause { get; set; }

    /// <summary>Gets or sets how many rows were lost since the row before, because the disk was too slow.</summary>
    public int DroppedBefore { get; set; }

    /// <summary>Gets or sets a value indicating whether the player asked for a new drive to start here.</summary>
    public bool StartsNewDrive { get; set; }

    /// <summary>
    /// Empties the row for its next use.
    /// </summary>
    public void Clear()
    {
        for (var i = 0; i < _numbers.Length; i++)
        {
            _numbers[i] = double.NaN;
        }

        Array.Clear(_texts, 0, _texts.Length);
        Array.Clear(_wheelCounts, 0, _wheelCounts.Length);
        Clock = 0;
        Utc = default;
        Game = TruckGame.Unknown;
        Profile = null;
        Truck = null;
        Trailers = [];
        Cargo = null;
        Wear = null;
        Substances = null;
        GameTimestamp = 0;
        AfterPause = false;
        DroppedBefore = 0;
        StartsNewDrive = false;
    }

    /// <summary>
    /// Sets a number.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="value">The value; <see langword="null"/>, NaN and infinity stay an empty cell.</param>
    public void Set(
        DriveColumn column,
        double? value) => _numbers[column.Index] = value ?? double.NaN;

    /// <summary>
    /// Sets a text.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="value">The text; <see langword="null"/> stays an empty cell.</param>
    public void Set(
        DriveColumn column,
        string? value) => _texts[column.Index] = value;

    /// <summary>
    /// Sets a yes or no.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="value">The value; <see langword="null"/> stays an empty cell.</param>
    public void Set(
        DriveColumn column,
        bool? value) => _numbers[column.Index] = value is null ? double.NaN : value.Value ? 1 : 0;

    /// <summary>
    /// Sets one number per wheel.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="values">The game's values, which may have more room than the vehicle has wheels.</param>
    /// <param name="count">The number of wheels; when 0, all the values are taken if one of them is not zero.</param>
    public void SetWheels(
        DriveColumn column,
        float[]? values,
        int count)
    {
        var length = Length(values?.Length ?? 0, count);
        var any = false;
        for (var i = 0; i < length; i++)
        {
            var value = (double)values![i]; // length is 0 without values
            Cells(column)[i] = value;
            any |= value != 0;
        }

        _wheelCounts[column.Index] = count > 0 || any ? length : 0;
    }

    /// <summary>
    /// Sets a yes or no per wheel.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="values">The game's values, which may have more room than the vehicle has wheels.</param>
    /// <param name="count">The number of wheels; when 0, all the values are taken if one of them is yes.</param>
    public void SetWheels(
        DriveColumn column,
        bool[]? values,
        int count)
    {
        var length = Length(values?.Length ?? 0, count);
        var any = false;
        for (var i = 0; i < length; i++)
        {
            var value = values![i]; // length is 0 without values
            Cells(column)[i] = value ? 1 : 0;
            any |= value;
        }

        _wheelCounts[column.Index] = count > 0 || any ? length : 0;
    }

    /// <summary>
    /// Sets a whole number per wheel.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="values">The game's values, which may have more room than the vehicle has wheels.</param>
    /// <param name="count">The number of wheels; when 0, all the values are taken if one of them is not zero.</param>
    public void SetWheels(
        DriveColumn column,
        uint[]? values,
        int count)
    {
        var length = Length(values?.Length ?? 0, count);
        var any = false;
        for (var i = 0; i < length; i++)
        {
            var value = values![i]; // length is 0 without values
            Cells(column)[i] = value;
            any |= value != 0;
        }

        _wheelCounts[column.Index] = count > 0 || any ? length : 0;
    }

    /// <summary>
    /// Gets a number, or a yes or no as 1 or 0.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <returns>The value; NaN for an empty cell.</returns>
    public double Number(DriveColumn column) => _numbers[column.Index];

    /// <summary>
    /// Gets a text.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <returns>The text, or <see langword="null"/> for an empty cell.</returns>
    public string? Text(DriveColumn column) => _texts[column.Index];

    /// <summary>
    /// Gets the values of a column with one number per wheel.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <returns>The values; empty for an empty cell.</returns>
    public ArraySegment<double> Wheels(DriveColumn column) =>
        new(_wheels[column.Index] ?? [], 0, _wheelCounts[column.Index]);

    private static int Length(
        int available,
        int count) => Math.Min(MaxWheels, count > 0 ? Math.Min(available, count) : available);

    private double[] Cells(DriveColumn column) => _wheels[column.Index] ??= new double[MaxWheels];
}
