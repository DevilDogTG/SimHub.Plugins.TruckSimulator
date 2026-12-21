namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// What the wheel base is set to for one kind of vehicle in one game (docs/adr/ADR-0016): the steering lock and the force
/// feedback. The settings keep one for ETS2 trucks, ATS trucks and ATS cars.
/// </summary>
public sealed class WheelSet
{
    private ForceFeedbackValues _forceFeedback = ForceFeedbackValues.TruckDefaults();

    /// <summary>Gets or sets the steering lock, in degrees lock to lock.</summary>
    public int LockDegrees { get; set; } = 1800;

    /// <summary>
    /// Gets or sets the force feedback; <see langword="null"/> (a damaged settings file) keeps the values it has.
    /// </summary>
    public ForceFeedbackValues ForceFeedback
    {
        get => _forceFeedback;
        set => _forceFeedback = value ?? _forceFeedback;
    }

    /// <summary>Gets the set for trucks of a new install: 1800° and the owner's AZOM ATS profile.</summary>
    /// <returns>A new set.</returns>
    public static WheelSet TruckDefaults() => new();

    /// <summary>Gets the set for cars of a new install: 1080° and <see cref="ForceFeedbackValues.CarDefaults"/>.</summary>
    /// <returns>A new set.</returns>
    public static WheelSet CarDefaults() => new() { LockDegrees = 1080, ForceFeedback = ForceFeedbackValues.CarDefaults() };
}
