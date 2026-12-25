using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;
using ETS2Reader;
using GameReaderCommon;
using SCSSdkClient.Object;

namespace DevDogs.TruckSimulator.Telemetry;

/// <summary>
/// Fills the drive history's rows from SimHub's game data, this plugin's wheel data and the AZOM plugin's properties
/// (docs/adr/ADR-0018). Each column comes from the place the Vehicles project's telemetry logger reads it from. Runs on
/// SimHub's data thread, 20 times a second.
/// </summary>
/// <param name="vehicleSetup">What the wheel base is set up for.</param>
/// <param name="azom">Reads one of the AZOM plugin's values by name; <see langword="null"/> when it does not have it.</param>
/// <param name="profile">The loaded profile now, or <see langword="null"/>.</param>
/// <param name="log">Receives a line for SimHub's log.</param>
internal sealed class DriveReader(
    VehicleSetupSection vehicleSetup,
    Func<string, object?> azom,
    Func<DriveProfile?> profile,
    Action<string> log)
{
    // What changes rarely is looked at once a second rather than with every row.
    private const double SlowSeconds = 1;

    // Groups of values an older SimHub's reader may lack: each is read in a method of its own that is never inlined, so a
    // missing member fails that method only (docs/adr/ADR-0014), and is not asked for again.
    private static readonly (string Name, Action<SCSTelemetry, DriveRow> Read)[] Groups =
    [
        ("job and brakes", ReadLoggerValues),
        ("cargo loaded", ReadCargoLoaded),
        ("game controls", ReadControls),
        ("truck body", ReadBody),
        ("truck wheels", ReadTruckWheels),
        ("trailers", ReadTrailers),
        ("trailer wheels", ReadTrailerWheels),
        ("wipers", ReadWipers),
        ("game time", ReadGameTime),
    ];

    private static readonly bool[] GroupMissing = new bool[Groups.Length];
    private static bool _substancesMissing;
    private static bool _trailersMissing;
    private static bool _truckMissing;
    private static bool _plateMissing;
    private static bool _truckWearMissing;
    private static bool _trailerWearMissing;

    // AZOM's settings change when somebody turns a slider, its torque and angle all the time.
    private static readonly (string Name, DriveColumn Column)[] AzomSettings =
    [
        ("TorqueLimit", DriveColumns.TorqueLimit),
        ("Torque", DriveColumns.AzomTorque),
        ("FfbStrength", DriveColumns.AzomForceFeedback),
        ("Damper", DriveColumns.AzomDamper),
        ("Friction", DriveColumns.AzomFriction),
        ("Spring", DriveColumns.AzomSpring),
        ("NaturalInertia", DriveColumns.AzomInertia),
        ("GameSpring", DriveColumns.AzomGameSpring),
        ("GameDamper", DriveColumns.AzomGameDamper),
        ("SpeedDamping", DriveColumns.AzomSpeedDamping),
        ("MotorTemp", DriveColumns.MotorTemperature),
    ];

    private readonly double?[] _azomSettings = new double?[AzomSettings.Length];
    private readonly bool[] _groupFailed = new bool[Groups.Length];
    private readonly DriveSubstances _substances = new();
    private double _slowReadAt = double.NegativeInfinity;
    private DriveTruck? _truck;
    private IReadOnlyList<DriveTrailer> _trailers = [];
    private DriveCargo? _cargo;
    private DriveWear? _wear;

    /// <summary>
    /// Records this update when a row is due.
    /// </summary>
    /// <param name="data">SimHub's game data.</param>
    /// <param name="game">The game running, or <see cref="TruckGame.Unknown"/>.</param>
    /// <param name="recorder">The recorder.</param>
    public void Record(
        ref GameData data,
        TruckGame game,
        DriveRecorder recorder)
    {
        var running = game != TruckGame.Unknown;
        recorder.Contact(running, data.GamePaused);
        if (!running
            || data.GamePaused
            || data.NewData is not { } status
            || status.GetRawDataObject() is not TelemetryEx { Telemetry: { } sdk }
            || string.IsNullOrEmpty(sdk.TruckValues?.ConstantsValues?.Id)
            || recorder.Rent(sdk.Timestamp) is not { } row)
        {
            return;
        }

        try
        {
            Fill(ref data, status, sdk, game, row);
        }
        catch
        {
            recorder.Return(row);
            throw;
        }

        recorder.Submit(row);
    }

    private void Fill(
        ref GameData data,
        StatusDataBase status,
        SCSTelemetry sdk,
        TruckGame game,
        DriveRow row)
    {
        row.Utc = DateTime.UtcNow;
        row.Game = game;
        row.Profile = profile();
        ReadSlowly(sdk, row.Clock);

        row.Truck = _truck;
        row.Trailers = _trailers;
        row.Cargo = Cargo(sdk);
        row.Wear = _wear;
        row.Substances = _substances.Names;
        row.Set(DriveColumns.Game, DriveFolders.GameName(game));
        ReadStatus(status, row);
        ReadWheelData(TelemetryReader.ReadCab(ref data), row);
        for (var i = 0; i < Groups.Length; i++)
        {
            if (GroupMissing[i])
            {
                continue;
            }

            try
            {
                Groups[i].Read(sdk, row);
            }
            catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
            {
                GroupMissing[i] = true;
                log($"drive history: this SimHub has no {Groups[i].Name} values; their columns stay empty");
            }
            catch (Exception ex)
            {
                // One value out of order costs its group in this row, not the drive.
                if (!_groupFailed[i])
                {
                    _groupFailed[i] = true;
                    log($"drive history: reading the {Groups[i].Name} values failed: {ex.Message}");
                }
            }
        }
    }

    private static void ReadStatus(
        StatusDataBase status,
        DriveRow row)
    {
        row.Set(DriveColumns.SpeedKmh, status.SpeedKmh);
        row.Set(DriveColumns.Brake, status.Brake);
        row.Set(DriveColumns.Throttle, status.Throttle);
        row.Set(DriveColumns.Handbrake, status.Handbrake);
        row.Set(DriveColumns.Steer, status.SteeringInput);
        row.Set(DriveColumns.Gear, status.Gear);
        row.Set(DriveColumns.Rpm, status.Rpms);
        row.Set(DriveColumns.EngineBrake, status.EngineBrakeLevel);
        row.Set(DriveColumns.CruiseKmh, status.CruiseControlSpeedKmh);
        row.Set(DriveColumns.Surge, status.AccelerationSurge);
        row.Set(DriveColumns.Sway, status.AccelerationSway);
        row.Set(DriveColumns.Heave, status.AccelerationHeave);
        row.Set(DriveColumns.Pitch, status.OrientationPitch);
        row.Set(DriveColumns.Roll, status.OrientationRoll);
        row.Set(DriveColumns.YawRate, status.OrientationYawVelocity);
        row.Set(DriveColumns.PitchVelocity, status.PitchChangeVelocity);
        row.Set(DriveColumns.RollVelocity, status.RollChangeVelocity);
        row.Set(DriveColumns.Car, status.CarModel);
        row.Set(DriveColumns.CarId, status.CarId);

        if (status.FeedbackData is not { } feedback)
        {
            return;
        }

        row.Set(DriveColumns.Clutch, feedback.Clutch);
        row.Set(DriveColumns.SteerGameDegrees, feedback.SteeringWheelAngleDegrees);
        row.Set(DriveColumns.SuspensionFrontLeft, feedback.FrontLeftSuspensionPosition);
        row.Set(DriveColumns.SuspensionFrontRight, feedback.FrontRightSuspensionPosition);
        row.Set(DriveColumns.SuspensionRearLeft, feedback.RearLeftSuspensionPosition);
        row.Set(DriveColumns.SuspensionRearRight, feedback.RearRightSuspensionPosition);
        row.Set(DriveColumns.SuspensionVelocityFrontLeft, feedback.FrontLeftSuspensionVelocityMs);
        row.Set(DriveColumns.SuspensionVelocityFrontRight, feedback.FrontRightSuspensionVelocityMs);
        row.Set(DriveColumns.SlipFrontLeft, feedback.FrontLeftWheelSlip);
        row.Set(DriveColumns.SlipFrontRight, feedback.FrontRightWheelSlip);
        row.Set(DriveColumns.SlipRearLeft, feedback.RearLeftWheelSlip);
        row.Set(DriveColumns.SlipRearRight, feedback.RearRightWheelSlip);
        row.Set(DriveColumns.LockFrontLeft, feedback.FrontLeftWheelLock);
        row.Set(DriveColumns.LockRearLeft, feedback.RearLeftWheelLock);
        row.Set(DriveColumns.X, feedback.CoordinatesX);
        row.Set(DriveColumns.Y, feedback.CoordinatesY);
        row.Set(DriveColumns.Z, feedback.CoordinatesZ);
    }

    // What the wheel data for tools serves (docs/adr/ADR-0016), taken from the same places, so that setting can stay off.
    private void ReadWheelData(
        CabMotion? cab,
        DriveRow row)
    {
        var state = vehicleSetup.State;
        row.Set(DriveColumns.VehicleClass, state.Class == VehicleClass.Unknown ? null : state.Class.ToString());
        row.Set(DriveColumns.LockApplied, vehicleSetup.LockApplied);
        row.Set(DriveColumns.ForceFeedbackSet, state.ForceFeedbackClass == VehicleClass.Unknown ? null : state.ForceFeedbackClass.ToString());
        row.Set(DriveColumns.Torque, Azom("CurrentTorqueRaw"));
        row.Set(DriveColumns.SteeringAngle, Azom("SteeringAngle"));
        for (var i = 0; i < AzomSettings.Length; i++)
        {
            row.Set(AzomSettings[i].Column, _azomSettings[i]);
        }

        row.Set(DriveColumns.CabX, cab?.Cabin?.X);
        row.Set(DriveColumns.CabY, cab?.Cabin?.Y);
        row.Set(DriveColumns.CabZ, cab?.Cabin?.Z);
        row.Set(DriveColumns.CabHeading, cab?.Cabin?.Heading);
        row.Set(DriveColumns.CabPitch, cab?.Cabin?.Pitch);
        row.Set(DriveColumns.CabRoll, cab?.Cabin?.Roll);
        row.Set(DriveColumns.CabAngularVelocityX, cab?.CabinAngularVelocity?.X);
        row.Set(DriveColumns.CabAngularVelocityY, cab?.CabinAngularVelocity?.Y);
        row.Set(DriveColumns.CabAngularVelocityZ, cab?.CabinAngularVelocity?.Z);
        row.Set(DriveColumns.CabAngularAccelerationX, cab?.CabinAngularAcceleration?.X);
        row.Set(DriveColumns.CabAngularAccelerationY, cab?.CabinAngularAcceleration?.Y);
        row.Set(DriveColumns.CabAngularAccelerationZ, cab?.CabinAngularAcceleration?.Z);
        row.Set(DriveColumns.HeadX, cab?.Head?.X);
        row.Set(DriveColumns.HeadY, cab?.Head?.Y);
        row.Set(DriveColumns.HeadZ, cab?.Head?.Z);
        row.Set(DriveColumns.HeadHeading, cab?.Head?.Heading);
        row.Set(DriveColumns.HeadPitch, cab?.Head?.Pitch);
        row.Set(DriveColumns.HeadRoll, cab?.Head?.Roll);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadLoggerValues(
        SCSTelemetry sdk,
        DriveRow row)
    {
        var truck = sdk.TruckValues;
        var brakes = truck?.CurrentValues?.MotorValues?.BrakeValues;
        row.Set(DriveColumns.GameThrottle, sdk.ControlValues?.GameValues?.Throttle);
        row.Set(DriveColumns.RetarderLevel, brakes?.RetarderLevel);
        row.Set(DriveColumns.MotorBrake, brakes?.MotorBrake);
        row.Set(DriveColumns.BrakeTemperature, brakes?.Temperature);
        row.Set(DriveColumns.RetarderSteps, truck?.ConstantsValues?.MotorValues?.RetarderStepCount);
        row.Set(DriveColumns.CargoKg, sdk.JobValues?.CargoValues?.Mass);
        row.Set(DriveColumns.TruckId, truck?.ConstantsValues?.Id);
        row.Set(DriveColumns.TruckRoll, truck?.CurrentValues?.PositionValue?.Orientation?.Roll);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadCargoLoaded(
        SCSTelemetry sdk,
        DriveRow row) => row.Set(DriveColumns.CargoLoaded, sdk.JobValues?.CargoLoaded);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadControls(
        SCSTelemetry sdk,
        DriveRow row)
    {
        var controls = sdk.ControlValues?.GameValues;
        row.Set(DriveColumns.GameBrake, controls?.Brake);
        row.Set(DriveColumns.GameSteer, controls?.Steering);
        row.Set(DriveColumns.GameClutch, controls?.Clutch);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadBody(
        SCSTelemetry sdk,
        DriveRow row)
    {
        var current = sdk.TruckValues?.CurrentValues;
        var motion = current?.AccelerationValues;
        row.Set(DriveColumns.TruckHeading, current?.PositionValue?.Orientation?.Heading);
        row.Set(DriveColumns.LinearAccelerationX, motion?.LinearAcceleration?.X);
        row.Set(DriveColumns.LinearAccelerationY, motion?.LinearAcceleration?.Y);
        row.Set(DriveColumns.LinearAccelerationZ, motion?.LinearAcceleration?.Z);
        row.Set(DriveColumns.LinearVelocityX, motion?.LinearVelocity?.X);
        row.Set(DriveColumns.LinearVelocityY, motion?.LinearVelocity?.Y);
        row.Set(DriveColumns.LinearVelocityZ, motion?.LinearVelocity?.Z);
        row.Set(DriveColumns.AngularVelocityX, motion?.AngularVelocity?.X);
        row.Set(DriveColumns.AngularVelocityY, motion?.AngularVelocity?.Y);
        row.Set(DriveColumns.AngularVelocityZ, motion?.AngularVelocity?.Z);
        row.Set(DriveColumns.AngularAccelerationX, motion?.AngularAcceleration?.X);
        row.Set(DriveColumns.AngularAccelerationY, motion?.AngularAcceleration?.Y);
        row.Set(DriveColumns.AngularAccelerationZ, motion?.AngularAcceleration?.Z);
        row.Set(DriveColumns.AirPressure, current?.MotorValues?.BrakeValues?.AirPressure);
        row.Set(DriveColumns.Fuel, current?.DashboardValues?.FuelValue?.Amount);
        row.Set(DriveColumns.DifferentialLock, current?.DifferentialLock);
        row.Set(DriveColumns.CruiseOn, current?.DashboardValues?.CruiseControl);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadTruckWheels(
        SCSTelemetry sdk,
        DriveRow row)
    {
        if (sdk.TruckValues?.CurrentValues?.WheelsValues is not { } wheels)
        {
            return;
        }

        var count = (int)(sdk.TruckValues.ConstantsValues?.WheelsValues?.Count ?? 0);
        row.SetWheels(DriveColumns.TruckSuspension, wheels.SuspDeflection, count);
        row.SetWheels(DriveColumns.TruckOnGround, wheels.OnGround, count);
        row.SetWheels(DriveColumns.TruckWheelVelocity, wheels.Velocity, count);
        row.SetWheels(DriveColumns.TruckWheelSteering, wheels.Steering, count);
        row.SetWheels(DriveColumns.TruckLift, wheels.Lift, count);
        row.SetWheels(DriveColumns.TruckSurface, wheels.Substance, count);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadTrailers(
        SCSTelemetry sdk,
        DriveRow row)
    {
        for (var i = 0; i < DriveColumns.TrailerCount && i < (sdk.TrailerValues?.Length ?? 0); i++)
        {
            if (sdk.TrailerValues![i] is not { } trailer) // not null: its length was just read
            {
                continue;
            }

            // The first trailer's row of the logger is there without a trailer too; the others only when they are real.
            var columns = DriveColumns.Trailers[i];
            var there = trailer.Attached || !string.IsNullOrEmpty(trailer.Id);
            if (i == 0 || there)
            {
                row.Set(columns.Attached, trailer.Attached);
                row.Set(columns.Roll, trailer.Position?.Orientation?.Roll);
                row.Set(columns.Pitch, trailer.Position?.Orientation?.Pitch);
            }

            if (there)
            {
                // The truck's x, y, z are SimHub's order: east, south, height. The trailer's are put in the same.
                row.Set(columns.Id, trailer.Id);
                row.Set(columns.Heading, trailer.Position?.Orientation?.Heading);
                row.Set(columns.X, trailer.Position?.Position?.X);
                row.Set(columns.Y, trailer.Position?.Position?.Z);
                row.Set(columns.Z, trailer.Position?.Position?.Y);
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadTrailerWheels(
        SCSTelemetry sdk,
        DriveRow row)
    {
        for (var i = 0; i < DriveColumns.TrailerCount && i < (sdk.TrailerValues?.Length ?? 0); i++)
        {
            if (sdk.TrailerValues![i] is not { Wheelvalues: { } wheels } trailer // not null: its length was just read
                || (!trailer.Attached && string.IsNullOrEmpty(trailer.Id)))
            {
                continue;
            }

            var columns = DriveColumns.Trailers[i];
            var count = (int)(trailer.WheelsConstant?.Count ?? 0);
            row.SetWheels(columns.Suspension, wheels.SuspDeflection, count);
            row.SetWheels(columns.OnGround, wheels.OnGround, count);
            row.SetWheels(columns.WheelVelocity, wheels.Velocity, count);
            row.SetWheels(columns.WheelSteering, wheels.Steering, count);
            row.SetWheels(columns.Lift, wheels.Lift, count);
            row.SetWheels(columns.Surface, wheels.Substance, count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadWipers(
        SCSTelemetry sdk,
        DriveRow row) => row.Set(DriveColumns.Wipers, sdk.TruckValues?.CurrentValues?.DashboardValues?.Wipers);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadGameTime(
        SCSTelemetry sdk,
        DriveRow row) => row.Set(DriveColumns.GameMinutes, sdk.CommonValues?.GameTime?.Minutes);

    /// <summary>
    /// Reads what rarely changes: the truck's and the trailers' fixed values, their wear and AZOM's settings, once a second or as soon
    /// as the truck is another one. The objects stay the same while nothing changed, so a comparison is all a row costs.
    /// </summary>
    /// <param name="sdk">The raw telemetry.</param>
    /// <param name="clock">The row's clock; after a pause the values are always read again.</param>
    private void ReadSlowly(
        SCSTelemetry sdk,
        double clock)
    {
        if (clock - _slowReadAt < SlowSeconds && _truck?.Id == sdk.TruckValues?.ConstantsValues?.Id)
        {
            return;
        }

        _slowReadAt = clock;
        ReadSlowly(sdk);
    }

    // Apart from the check above, which runs with every row: the functions below keep the telemetry, which costs an object.
    private void ReadSlowly(SCSTelemetry sdk)
    {
        for (var i = 0; i < AzomSettings.Length; i++)
        {
            _azomSettings[i] = Azom(AzomSettings[i].Name);
        }

        var plate = Try(ref _plateMissing, () => LicensePlate(sdk)) ?? "";
        _truck = Try(ref _truckMissing, () => Truck(sdk, plate)) is { } truck && !Same(truck, _truck) ? truck : _truck;
        if (_truck?.Id != sdk.TruckValues?.ConstantsValues?.Id)
        {
            // A SimHub without the truck's fixed values: its id is all there is.
            _truck = new DriveTruck { Id = sdk.TruckValues?.ConstantsValues?.Id ?? "" };
        }

        if (Try(ref _trailersMissing, () => Trailers(sdk)) is { } trailers && !trailers.SequenceEqual(_trailers))
        {
            _trailers = trailers;
        }

        var truckWear = Try(ref _truckWearMissing, () => TruckWear(sdk));
        _wear = new DriveWear(truckWear, Try(ref _trailerWearMissing, () => TrailerWear(sdk)) ?? []);

        // Another game or other mods can number the surfaces another way.
        Try(ref _substancesMissing, () => Substances(sdk, _substances));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? LicensePlate(SCSTelemetry sdk) => sdk.TruckValues?.ConstantsValues?.LicensePlate;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DriveTruckWear? TruckWear(SCSTelemetry sdk) =>
        sdk.TruckValues?.CurrentValues?.DamageValues is { } wear
            ? new DriveTruckWear(Wear(wear.Engine), Wear(wear.Transmission), Wear(wear.Cabin), Wear(wear.Chassis), Wear(wear.WheelsAvg))
            : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<(int Number, DriveTrailerWear Wear)> TrailerWear(SCSTelemetry sdk)
    {
        var trailers = new List<(int Number, DriveTrailerWear Wear)>();
        for (var i = 0; i < (sdk.TrailerValues?.Length ?? 0); i++)
        {
            if (sdk.TrailerValues![i] is { Attached: true, DamageValues: { } wear }) // not null: its length was just read
            {
                trailers.Add((i + 1, new DriveTrailerWear(Wear(wear.Body), Wear(wear.Chassis), Wear(wear.Wheels), Wear(wear.Cargo))));
            }
        }

        return trailers;
    }

    private static double? Wear(float value) => float.IsNaN(value) || float.IsInfinity(value) ? null : Math.Round(value, 6);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DriveTruck Truck(
        SCSTelemetry sdk,
        string plate)
    {
        var constants = sdk.TruckValues?.ConstantsValues;
        var motor = constants?.MotorValues;
        var wheels = constants?.WheelsValues;
        var count = (int)(wheels?.Count ?? 0);
        return new DriveTruck
        {
            Id = constants?.Id ?? "",
            Brand = constants?.Brand ?? "",
            Name = constants?.Name ?? "",
            WheelCount = count,
            WheelRadius = First(wheels?.Radius, count),
            WheelPowered = First(wheels?.Powered, count),
            WheelSteerable = First(wheels?.Steerable, count),
            WheelLiftable = First(wheels?.Liftable, count),
            ForwardRatios = First(motor?.GearRatiosForward, (int)(motor?.ForwardGearCount ?? 0)),
            ReverseRatios = First(motor?.GearRatiosReverse, (int)(motor?.ReverseGearCount ?? 0)),
            DifferentialRatio = motor?.DifferentialRation ?? 0,
            RetarderSteps = (int)(motor?.RetarderStepCount ?? 0),
            RpmMax = motor?.EngineRpmMax ?? 0,
            LicensePlate = plate,
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<DriveTrailer> Trailers(SCSTelemetry sdk)
    {
        var trailers = new List<DriveTrailer>();
        for (var i = 0; i < (sdk.TrailerValues?.Length ?? 0); i++)
        {
            if (sdk.TrailerValues![i] is { Attached: true } trailer) // not null: its length was just read
            {
                trailers.Add(new DriveTrailer(
                    i + 1,
                    trailer.Id ?? "",
                    trailer.Brand ?? "",
                    trailer.BodyType ?? "",
                    trailer.ChainType ?? "",
                    (int)(trailer.WheelsConstant?.Count ?? 0)));
            }
        }

        return trailers;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IReadOnlyList<string>? Substances(
        SCSTelemetry sdk,
        DriveSubstances names)
    {
        names.Begin();
        if (sdk.Substances is { } substances)
        {
            foreach (var substance in substances)
            {
                names.Add(substance?.Index ?? -1, substance?.Value);
            }
        }

        return names.End();
    }

    private DriveCargo? Cargo(SCSTelemetry sdk)
    {
        if (sdk.JobValues?.CargoValues is not { } cargo)
        {
            return _cargo = null;
        }

        var loaded = TelemetryReader.ReadCargoLoadedIfKnown(sdk);
        var name = cargo.Name ?? "";
        if (_cargo is null || _cargo.Name != name || _cargo.MassKg != cargo.Mass || _cargo.Loaded != loaded)
        {
            _cargo = new DriveCargo(name, cargo.Mass, loaded);
        }

        return _cargo;
    }

    private static bool Same(
        DriveTruck now,
        DriveTruck? before) =>
        before is not null
        && now.Id == before.Id
        && now.Brand == before.Brand
        && now.Name == before.Name
        && now.LicensePlate == before.LicensePlate
        && now.IsComplete == before.IsComplete
        && now.SameParts(before);

    private static T[] First<T>(
        T[]? values,
        int count) => values is null ? [] : values.Take(count).ToArray();

    private static T? Try<T>(
        ref bool missing,
        Func<T?> read)
        where T : class
    {
        if (missing)
        {
            return null;
        }

        try
        {
            return read();
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            missing = true;
            return null;
        }
    }

    private double? Azom(string name)
    {
        try
        {
            return azom(name) is IConvertible value and not (string or bool)
                ? Convert.ToDouble(value, CultureInfo.InvariantCulture)
                : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException or InvalidCastException or OverflowException or FormatException)
        {
            return null;
        }
    }
}
