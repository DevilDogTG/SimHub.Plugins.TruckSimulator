using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DevDogs.TruckSimulator.Core.Telemetry;
using ETS2Reader;
using GameReaderCommon;

namespace DevDogs.TruckSimulator.Telemetry;

/// <summary>
/// Builds a <see cref="TruckTelemetry"/> snapshot from SimHub's game data.
/// Reads SimHub's typed ETS2/ATS telemetry object directly instead of looking properties up by
/// string, so a renamed field fails the build rather than an update tick. Each value is read from
/// the same source the original plugin used.
/// </summary>
internal static class TelemetryReader
{
    /// <summary>
    /// Gets the SimHub property each snapshot field is read from, keyed by the field's path as
    /// <c>SnapshotFields</c> lists it. Shown on the live telemetry tab so a value can be compared
    /// with SimHub's own. Keep in step with <see cref="Map"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Sources { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Game"] = "DataCorePlugin.GameName",
        ["Truck.Id"] = "GameRawData.TruckValues.ConstantsValues.Id",
        ["Truck.EngineRpm"] = "DataCorePlugin.GameData.Rpms",
        ["Truck.EngineEnabled"] = "GameRawData.Drivetrain.EngineEnabled",
        ["Truck.GearDashboard"] = "GameRawData.TruckValues.CurrentValues.DashboardValues.GearDashboards",
        ["Truck.ForwardGearCount"] = "GameRawData.TruckValues.ConstantsValues.MotorValues.ForwardGearCount",
        ["Truck.SpeedMph"] = "GameRawData.Drivetrain.SpeedMph",
        ["Truck.FuelAverageConsumption"] = "GameRawData.TruckValues.CurrentValues.DashboardValues.FuelValue.AverageConsumption",
        ["Truck.FuelRange"] = "GameRawData.TruckValues.CurrentValues.DashboardValues.FuelValue.Range",
        ["Truck.AirPressure"] = "GameRawData.TruckValues.CurrentValues.MotorValues.BrakeValues.AirPressure",
        ["Truck.Position.X"] = "GameRawData.TruckValues.CurrentValues.PositionValue.Position.X",
        ["Truck.Position.Y"] = "GameRawData.TruckValues.CurrentValues.PositionValue.Position.Y",
        ["Truck.Position.Z"] = "GameRawData.TruckValues.CurrentValues.PositionValue.Position.Z",
        ["Truck.Heading"] = "GameRawData.TruckValues.CurrentValues.PositionValue.Orientation.Heading",
        ["Truck.BlinkerLeftOn"] = "GameRawData.TruckValues.CurrentValues.LightsValues.BlinkerLeftOn",
        ["Truck.BlinkerRightOn"] = "GameRawData.TruckValues.CurrentValues.LightsValues.BlinkerRightOn",
        ["Truck.Damage.Cabin"] = "GameRawData.TruckValues.CurrentValues.DamageValues.Cabin",
        ["Truck.Damage.Chassis"] = "GameRawData.TruckValues.CurrentValues.DamageValues.Chassis",
        ["Truck.Damage.Engine"] = "GameRawData.TruckValues.CurrentValues.DamageValues.Engine",
        ["Truck.Damage.Transmission"] = "GameRawData.TruckValues.CurrentValues.DamageValues.Transmission",
        ["Truck.Damage.WheelsAverage"] = "GameRawData.TruckValues.CurrentValues.DamageValues.WheelsAvg",
        ["Truck.TrailerAttached"] = "GameRawData.TrailerValues[0].Attached",
        ["Job.CargoId"] = "GameRawData.JobValues.CargoValues.Id",
        ["Job.CompanySourceId"] = "GameRawData.JobValues.CompanySourceId",
        ["Job.CitySourceId"] = "GameRawData.JobValues.CitySourceId",
        ["Job.CitySource"] = "GameRawData.JobValues.CitySource",
        ["Job.CompanyDestinationId"] = "GameRawData.JobValues.CompanyDestinationId",
        ["Job.CityDestinationId"] = "GameRawData.JobValues.CityDestinationId",
        ["Job.CityDestination"] = "GameRawData.JobValues.CityDestination",
        ["Job.RemainingDeliveryTime"] = "GameRawData.JobValues.RemainingDeliveryTime.Time",
        ["Job.OnJob"] = "GameRawData.SpecialEventsValues.OnJob",
        ["Job.CompanySource"] = "GameRawData.JobValues.CompanySource",
        ["Job.CompanyDestination"] = "GameRawData.JobValues.CompanyDestination",
        ["Job.CargoName"] = "GameRawData.JobValues.CargoValues.Name",
        ["Job.Income"] = "GameRawData.JobValues.Income",
        ["Job.PlannedKm"] = "GameRawData.JobValues.PlannedDistanceKm",
        ["Job.SpecialJob"] = "GameRawData.JobValues.SpecialJob",
        ["Job.CargoLoaded"] = "GameRawData.JobValues.CargoLoaded",
        ["Job.Market"] = "GameRawData.JobValues.Market",
        ["Job.DeadlineMinutes"] = "GameRawData.JobValues.DeliveryTime.Minutes",
        ["CarJob.OnJob"] = "GameRawData.SpecialEventsValues.OnCarJob",
        ["CarJob.CompanySourceId"] = "GameRawData.CarJobValues.CompanySourceId",
        ["CarJob.CompanySource"] = "GameRawData.CarJobValues.CompanySource",
        ["CarJob.CitySourceId"] = "GameRawData.CarJobValues.CitySourceId",
        ["CarJob.CitySource"] = "GameRawData.CarJobValues.CitySource",
        ["CarJob.CompanyDestinationId"] = "GameRawData.CarJobValues.CompanyDestinationId",
        ["CarJob.CompanyDestination"] = "GameRawData.CarJobValues.CompanyDestination",
        ["CarJob.CityDestinationId"] = "GameRawData.CarJobValues.CityDestinationId",
        ["CarJob.CityDestination"] = "GameRawData.CarJobValues.CityDestination",
        ["CarJob.CargoId"] = "GameRawData.CarJobValues.CargoValues.Id",
        ["CarJob.CargoName"] = "GameRawData.CarJobValues.CargoValues.Name",
        ["CarJob.Income"] = "GameRawData.CarJobValues.Income",
        ["CarJob.PlannedKm"] = "GameRawData.CarJobValues.PlannedDistanceKm",
        ["CarJob.RemainingDeliveryTime"] = "GameRawData.CarJobValues.RemainingDeliveryTime.Time",
        ["CarJob.DeadlineMinutes"] = "GameRawData.CarJobValues.DeliveryTime.Minutes",
        ["CarJob.PrioritizesTime"] = "GameRawData.CarJobValues.CustomerPrioritizesTime",
        ["CarJob.PrioritizesAppearance"] = "GameRawData.CarJobValues.CustomerPrioritizesVehicleAppearance",
        ["CarJob.PrioritizesHandling"] = "GameRawData.CarJobValues.CustomerPrioritizesCargoHandling",
        ["BusJob.OnJob"] = "GameRawData.SpecialEventsValues.OnBusJob",
        ["BusJob.Market"] = "GameRawData.BusJobValues.Market",
        ["BusJob.Income"] = "GameRawData.BusJobValues.Income",
        ["BusJob.PlannedKm"] = "GameRawData.BusJobValues.PlannedDistanceKm",
        ["BusJob.Satisfaction"] = "GameRawData.BusJobValues.AverageSatisfaction",
        ["BusJob.StageCount"] = "GameRawData.BusJobValues.StagesCount",
        ["BusJob.StageIndex"] = "GameRawData.BusJobValues.CurrentStageIndex",
        ["BusJob.FirstStopId"] = "GameRawData.BusJobValues.Stages[0].SourceStopId",
        ["BusJob.FirstDepartureMinutes"] = "GameRawData.BusJobValues.Stages[0].SourceDepartureTimePlanned.Minutes",
        ["BusJob.Stage.SourceStopType"] = "GameRawData.BusJobValues.CurrentStage.SourceStopType",
        ["BusJob.Stage.SourceStopId"] = "GameRawData.BusJobValues.CurrentStage.SourceStopId",
        ["BusJob.Stage.SourceStopName"] = "GameRawData.BusJobValues.CurrentStage.SourceStopName",
        ["BusJob.Stage.DestinationStopType"] = "GameRawData.BusJobValues.CurrentStage.DestinationStopType",
        ["BusJob.Stage.DestinationStopId"] = "GameRawData.BusJobValues.CurrentStage.DestinationStopId",
        ["BusJob.Stage.DestinationStopName"] = "GameRawData.BusJobValues.CurrentStage.DestinationStopName",
        ["BusJob.Stage.TimeToDeparture"] = "GameRawData.BusJobValues.CurrentStage.RemainingTimeToDeparture.Time",
        ["BusJob.Stage.TimeToArrival"] = "GameRawData.BusJobValues.CurrentStage.RemainingTimeToArrival.Time",
        ["BusJob.Stage.PassengersBoarding"] = "GameRawData.BusJobValues.CurrentStage.SourceEnteringPassengersPlanned",
        ["BusJob.Stage.PassengersLeaving"] = "GameRawData.BusJobValues.CurrentStage.DestinationLeavingPassengersPlanned",
        ["JobEnds"] = "GameRawData.SpecialEventsValues (JobDelivered, CarJobDelivered, BusJobCompleted...)",
        ["Sdk.Active"] = "GameRawData.SdkActive",
        ["Sdk.Timestamp"] = "GameRawData.Timestamp",
        ["Navigation.Distance"] = "GameRawData.NavigationValues.NavigationDistance",
        ["Navigation.Time"] = "GameRawData.NavigationValues.NavigationTime",
        ["Navigation.SpeedLimitMph"] = "GameRawData.Job.SpeedLimitMph",
        ["NextRestStop"] = "GameRawData.CommonValues.NextRestStop.Time",
        ["Fine.Active"] = "GameRawData.SpecialEventsValues.Fined",
        ["Fine.Offence"] = "GameRawData.GamePlay.FinedEvent.Offence",
        ["Fine.Amount"] = "GameRawData.GamePlay.FinedEvent.Amount",
    };

    /// <summary>
    /// Reads the current snapshot when a supported game is running and has data.
    /// </summary>
    /// <param name="data">SimHub's game data for this tick.</param>
    /// <param name="telemetry">The snapshot, when one could be read.</param>
    /// <returns><see langword="true"/> when <paramref name="telemetry"/> was read.</returns>
    public static bool TryRead(
        ref GameData data,
        out TruckTelemetry? telemetry)
    {
        telemetry = null;

        var game = TruckGames.FromSimHubName(data.GameName);
        if (!data.GameRunning || game == TruckGame.Unknown || data.NewData is null)
        {
            return false;
        }

        if (data.NewData.GetRawDataObject() is not TelemetryEx raw || raw.Telemetry is null)
        {
            return false;
        }

        telemetry = Map(game, data.NewData.Rpms, raw);
        return true;
    }

    /// <summary>
    /// Maps SimHub's raw telemetry to a snapshot, substituting defaults for missing values.
    /// </summary>
    /// <param name="game">The running game.</param>
    /// <param name="rpm">The engine speed SimHub normalised for this tick.</param>
    /// <param name="raw">The raw telemetry object.</param>
    /// <returns>The snapshot.</returns>
    private static TruckTelemetry Map(
        TruckGame game,
        double rpm,
        TelemetryEx raw)
    {
        var sdk = raw.Telemetry;
        var legacy = raw.Legacy;
        var constants = sdk.TruckValues?.ConstantsValues;
        var current = sdk.TruckValues?.CurrentValues;
        var dashboard = current?.DashboardValues;
        var lights = current?.LightsValues;
        var placement = current?.PositionValue;
        var damage = current?.DamageValues;
        var job = sdk.JobValues;
        var navigation = sdk.NavigationValues;

        return new TruckTelemetry
        {
            Game = game,
            NextRestStop = sdk.CommonValues?.NextRestStop?.Time ?? TimeSpan.Zero,
            Fine = new FineState
            {
                Active = sdk.SpecialEventsValues?.Fined ?? false,
                Offence = sdk.GamePlay?.FinedEvent?.Amount > 0 ? sdk.GamePlay.FinedEvent.Offence.ToString() : "",
                Amount = sdk.GamePlay?.FinedEvent?.Amount ?? 0,
            },
            Truck = new TruckState
            {
                Id = constants?.Id ?? "",
                EngineRpm = rpm,
                EngineEnabled = legacy?.Drivetrain?.EngineEnabled ?? false,
                GearDashboard = dashboard?.GearDashboards ?? 0,
                ForwardGearCount = (int)(constants?.MotorValues?.ForwardGearCount ?? 0),
                SpeedMph = legacy?.Drivetrain?.SpeedMph ?? 0f,
                FuelAverageConsumption = dashboard?.FuelValue?.AverageConsumption ?? 0f,
                FuelRange = dashboard?.FuelValue?.Range ?? 0f,
                AirPressure = current?.MotorValues?.BrakeValues?.AirPressure ?? 0f,
                Position = new WorldPosition
                {
                    X = placement?.Position?.X ?? 0d,
                    Y = placement?.Position?.Y ?? 0d,
                    Z = placement?.Position?.Z ?? 0d,
                },
                Heading = placement?.Orientation?.Heading ?? 0f,
                BlinkerLeftOn = lights?.BlinkerLeftOn ?? false,
                BlinkerRightOn = lights?.BlinkerRightOn ?? false,
                Damage = new TruckDamage
                {
                    Cabin = damage?.Cabin ?? 0f,
                    Chassis = damage?.Chassis ?? 0f,
                    Engine = damage?.Engine ?? 0f,
                    Transmission = damage?.Transmission ?? 0f,
                    WheelsAverage = damage?.WheelsAvg ?? 0f,
                },
                TrailerAttached = TrailerAttached(sdk),
            },
            Job = new JobState
            {
                CargoId = job?.CargoValues?.Id ?? "",
                CompanySourceId = job?.CompanySourceId ?? "",
                CitySourceId = job?.CitySourceId ?? "",
                CitySource = job?.CitySource ?? "",
                CompanyDestinationId = job?.CompanyDestinationId ?? "",
                CityDestinationId = job?.CityDestinationId ?? "",
                CityDestination = job?.CityDestination ?? "",
                RemainingDeliveryTime = job?.RemainingDeliveryTime?.Time ?? TimeSpan.Zero,
                OnJob = sdk.SpecialEventsValues?.OnJob ?? false,
                CompanySource = job?.CompanySource ?? "",
                CompanyDestination = job?.CompanyDestination ?? "",
                CargoName = job?.CargoValues?.Name ?? "",
                Income = ToLong(job?.Income ?? 0),
                PlannedKm = (int)(job?.PlannedDistanceKm ?? 0),
                SpecialJob = SpecialJob(sdk),
                CargoLoaded = CargoLoaded(sdk),
                Market = Market(sdk),
                DeadlineMinutes = (int)(job?.DeliveryTime?.Minutes ?? 0),
            },
            CarJob = CarJob(sdk),
            BusJob = BusJob(sdk),
            JobEnds = Ends(sdk),
            Sdk = new SdkState { Active = sdk.SdkActive, Timestamp = sdk.Timestamp },
            Navigation = new NavigationState
            {
                Distance = navigation?.NavigationDistance ?? 0f,
                Time = navigation?.NavigationTime ?? TimeSpan.Zero,
                SpeedLimitMph = legacy?.Job?.SpeedLimitMph ?? 0f,
            },
        };
    }

    // Members newer than some SimHub versions (special transport, car jobs, bus lines and their end flags)
    // are read in methods of their own that are never inlined: a SimHub whose ETS2Reader lacks them fails
    // only that method, when it is compiled, with MissingMemberException or TypeLoadException. The miss is
    // remembered, so such a SimHub sees freight jobs only, as before (docs/adr/ADR-0014).
    private static bool _specialJobMissing;
    private static bool _carJobMissing;
    private static bool _busJobMissing;
    private static bool _dlcEndsMissing;
    private static bool _cabMissing; // the cab and head of the wheel data for tools, read the same way

    private static bool SpecialJob(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        if (_specialJobMissing)
        {
            return false;
        }

        try
        {
            return ReadSpecialJob(sdk);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _specialJobMissing = true;
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadSpecialJob(SCSSdkClient.Object.SCSTelemetry sdk) => sdk.JobValues?.SpecialJob ?? false;

    private static bool _cargoLoadedMissing;

    private static bool CargoLoaded(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        if (_cargoLoadedMissing)
        {
            return false;
        }

        try
        {
            return ReadCargoLoaded(sdk);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _cargoLoadedMissing = true;
            return false;
        }
    }

    /// <summary>
    /// Whether the cargo is loaded, for the drive history, which leaves a value nobody knows empty.
    /// </summary>
    /// <param name="sdk">The raw telemetry.</param>
    /// <returns>The value; <see langword="null"/> when this SimHub does not have it.</returns>
    internal static bool? ReadCargoLoadedIfKnown(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        var loaded = CargoLoaded(sdk);
        return _cargoLoadedMissing ? null : loaded;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ReadCargoLoaded(SCSSdkClient.Object.SCSTelemetry sdk) => sdk.JobValues?.CargoLoaded ?? false;

    private static bool _marketMissing;

    private static string Market(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        if (_marketMissing)
        {
            return "";
        }

        try
        {
            return ReadMarket(sdk);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _marketMissing = true;
            return "";
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string ReadMarket(SCSSdkClient.Object.SCSTelemetry sdk) =>
        sdk.JobValues is { Market: var market } && market != SCSSdkClient.JobMarket.NoValue ? market.ToString() : "";

    private static bool _trailerMissing;

    /// <summary>Whether the first trailer is attached to the truck; null when SimHub reports no trailer values.</summary>
    private static bool? TrailerAttached(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        if (_trailerMissing)
        {
            return null;
        }

        try
        {
            return ReadTrailerAttached(sdk);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _trailerMissing = true;
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool? ReadTrailerAttached(SCSSdkClient.Object.SCSTelemetry sdk) =>
        sdk.TrailerValues is { Length: > 0 } trailers && trailers[0] is { } first ? first.Attached : null;

    private static CarJobState CarJob(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        if (_carJobMissing)
        {
            return _noCarJob;
        }

        try
        {
            return ReadCarJob(sdk);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _carJobMissing = true;
            return _noCarJob;
        }
    }

    private static readonly CarJobState _noCarJob = new();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CarJobState ReadCarJob(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        var onJob = sdk.SpecialEventsValues?.OnCarJob ?? false;
        var car = sdk.CarJobValues;
        if (car is null)
        {
            return onJob ? new CarJobState { OnJob = true } : _noCarJob;
        }

        return new CarJobState
        {
            OnJob = onJob,
            CompanySourceId = car.CompanySourceId ?? "",
            CompanySource = car.CompanySource ?? "",
            CitySourceId = car.CitySourceId ?? "",
            CitySource = car.CitySource ?? "",
            CompanyDestinationId = car.CompanyDestinationId ?? "",
            CompanyDestination = car.CompanyDestination ?? "",
            CityDestinationId = car.CityDestinationId ?? "",
            CityDestination = car.CityDestination ?? "",
            CargoId = car.CargoValues?.Id ?? "",
            CargoName = car.CargoValues?.Name ?? "",
            Income = ToLong(car.Income),
            PlannedKm = (int)car.PlannedDistanceKm,
            RemainingDeliveryTime = car.RemainingDeliveryTime?.Time ?? TimeSpan.Zero,
            DeadlineMinutes = (int)(car.DeliveryTime?.Minutes ?? 0),
            PrioritizesTime = car.CustomerPrioritizesTime,
            PrioritizesAppearance = car.CustomerPrioritizesVehicleAppearance,
            PrioritizesHandling = car.CustomerPrioritizesCargoHandling,
        };
    }

    private static BusJobState BusJob(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        if (_busJobMissing)
        {
            return _noBusJob;
        }

        try
        {
            return ReadBusJob(sdk);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _busJobMissing = true;
            return _noBusJob;
        }
    }

    private static readonly BusJobState _noBusJob = new();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static BusJobState ReadBusJob(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        var onJob = sdk.SpecialEventsValues?.OnBusJob ?? false;
        var bus = sdk.BusJobValues;
        if (bus is null)
        {
            return onJob ? new BusJobState { OnJob = true } : _noBusJob;
        }

        var stage = bus.CurrentStage;
        var stages = bus.Stages;
        return new BusJobState
        {
            OnJob = onJob,
            Market = bus.Market ?? "",
            Income = ToLong(bus.Income),
            PlannedKm = (int)bus.PlannedDistanceKm,
            Satisfaction = bus.AverageSatisfaction,
            StageCount = (int)bus.StagesCount,
            StageIndex = (int)bus.CurrentStageIndex,
            FirstStopId = stages is { Length: > 0 } ? stages[0]?.SourceStopId ?? "" : "",
            FirstDepartureMinutes = stages is { Length: > 0 } ? (int)(stages[0]?.SourceDepartureTimePlanned?.Minutes ?? 0) : 0,
            Stage = stage is null
                ? new BusStageState()
                : new BusStageState
                {
                    SourceStopType = stage.SourceStopType ?? "",
                    SourceStopId = stage.SourceStopId ?? "",
                    SourceStopName = stage.SourceStopName ?? "",
                    DestinationStopType = stage.DestinationStopType ?? "",
                    DestinationStopId = stage.DestinationStopId ?? "",
                    DestinationStopName = stage.DestinationStopName ?? "",
                    TimeToDeparture = stage.RemainingTimeToDeparture?.Time ?? TimeSpan.Zero,
                    TimeToArrival = stage.RemainingTimeToArrival?.Time ?? TimeSpan.Zero,
                    PassengersBoarding = (int)stage.SourceEnteringPassengersPlanned,
                    PassengersLeaving = (int)stage.DestinationLeavingPassengersPlanned,
                },
        };
    }

    /// <summary>
    /// The end flags raised this tick: the freight job's from members every supported SimHub has, the car
    /// job's and bus line's guarded.
    /// </summary>
    /// <param name="sdk">The raw telemetry.</param>
    /// <returns>The flags.</returns>
    private static JobEnds Ends(SCSSdkClient.Object.SCSTelemetry sdk)
    {
        var events = sdk.SpecialEventsValues;
        if (events is null)
        {
            return JobEnds.None;
        }

        var ends = JobEnds.None;
        if (events.JobDelivered)
        {
            ends |= JobEnds.Delivered;
        }

        if (events.JobFinished)
        {
            ends |= JobEnds.Finished;
        }

        if (events.JobCancelled)
        {
            ends |= JobEnds.Cancelled;
        }

        if (_dlcEndsMissing)
        {
            return ends;
        }

        try
        {
            return ends | ReadDlcEnds(events);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            _dlcEndsMissing = true;
            return ends;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static JobEnds ReadDlcEnds(SCSSdkClient.Object.SCSTelemetry.SpecialEvents events)
    {
        var ends = JobEnds.None;
        if (events.CarJobDelivered)
        {
            ends |= JobEnds.CarDelivered;
        }

        if (events.CarJobFinished)
        {
            ends |= JobEnds.CarFinished;
        }

        if (events.CarJobCancelled)
        {
            ends |= JobEnds.CarCancelled;
        }

        if (events.BusJobCompleted)
        {
            ends |= JobEnds.BusCompleted;
        }

        if (events.BusJobFinished)
        {
            ends |= JobEnds.BusFinished;
        }

        if (events.BusJobCancelled)
        {
            ends |= JobEnds.BusCancelled;
        }

        return ends;
    }

    private static long ToLong(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;

    /// <summary>
    /// Reads the truck's cab and the driver's head for the wheel data for tools (docs/adr/ADR-0016, amendment 1.20.0):
    /// <c>GameRawData.TruckValues.Positioning.CabinOffset</c> / <c>.HeadOffset</c> and
    /// <c>GameRawData.TruckValues.CurrentValues.AccelerationValues.CabinAngularVelocity</c> /
    /// <c>.CabinAngularAcceleration</c>, in metres and degrees.
    /// </summary>
    /// <param name="data">SimHub's game data for this tick.</param>
    /// <returns>The cab and head; <see langword="null"/> when no supported game runs or it has no data.</returns>
    public static CabMotion? ReadCab(ref GameData data)
    {
        if (_cabMissing
            || !data.GameRunning
            || TruckGames.FromSimHubName(data.GameName) == TruckGame.Unknown
            || data.NewData?.GetRawDataObject() is not TelemetryEx raw
            || raw.Telemetry?.TruckValues is not { } truck)
        {
            return null;
        }

        try
        {
            return ReadCabValues(truck);
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException)
        {
            // A SimHub whose reader has no cab values: stop asking.
            _cabMissing = true;
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CabMotion ReadCabValues(SCSSdkClient.Object.SCSTelemetry.Truck truck)
    {
        var positioning = truck.Positioning;
        var acceleration = truck.CurrentValues?.AccelerationValues;
        return new CabMotion(
            Placement(positioning?.CabinOffset),
            Rate(acceleration?.CabinAngularVelocity),
            Rate(acceleration?.CabinAngularAcceleration),
            Placement(positioning?.HeadOffset));
    }

    private static CabPlacement? Placement(SCSSdkClient.Object.SCSTelemetry.FPlacement? placement) =>
        placement?.Position is { } position && placement.Orientation is { } orientation
            ? CabPlacement.FromSdk(position.X, position.Y, position.Z, orientation.Heading, orientation.Pitch, orientation.Roll)
            : null;

    private static CabVector? Rate(SCSSdkClient.Object.SCSTelemetry.FVector? vector) =>
        vector is null ? null : CabVector.FromSdkTurns(vector.X, vector.Y, vector.Z);
}
