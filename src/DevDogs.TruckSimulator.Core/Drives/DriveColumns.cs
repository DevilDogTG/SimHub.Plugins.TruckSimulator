using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// The columns of a drive's data file, in the file's order (docs/adr/ADR-0018). Names, units and signs are those of the
/// Vehicles project's telemetry logger, so an old log and a drive read the same; the columns after them are new. A column
/// may be added at the end, never renamed, moved in meaning or dropped: tools read them by name.
/// </summary>
public static class DriveColumns
{
    /// <summary>How many trailers have columns.</summary>
    public const int TrailerCount = 3;

    // The fields below register themselves in the order they are written, which is the file's order: this list comes first.
    private static readonly List<DriveColumn> Registered = [];

    // The clock and the game.

    /// <summary>Seconds since the drive started, from a clock that never jumps.</summary>
    public static readonly DriveColumn Time = Number("t", 3);

    /// <summary><c>ETS2</c> or <c>ATS</c>.</summary>
    public static readonly DriveColumn Game = Text("game");

    // The logger's FIELDS: SimHub's own values, in SimHub's units and signs.

    /// <summary>Speed, km/h.</summary>
    public static readonly DriveColumn SpeedKmh = Number("speed_kmh", 4);

    /// <summary>Brake pedal, percent.</summary>
    public static readonly DriveColumn Brake = Number("brake", 3);

    /// <summary>Throttle pedal, percent.</summary>
    public static readonly DriveColumn Throttle = Number("throttle", 3);

    /// <summary>Clutch pedal, percent.</summary>
    public static readonly DriveColumn Clutch = Number("clutch", 3);

    /// <summary>SimHub's handbrake value.</summary>
    public static readonly DriveColumn Handbrake = Number("handbrake", 3);

    /// <summary>SimHub's steering input: the game's, with the sign turned.</summary>
    public static readonly DriveColumn Steer = Number("steer", 6);

    /// <summary>SimHub's steering wheel angle, degrees.</summary>
    public static readonly DriveColumn SteerGameDegrees = Number("steer_game_deg", 3);

    /// <summary>The gear, as SimHub names it.</summary>
    public static readonly DriveColumn Gear = Text("gear");

    /// <summary>Engine speed, rpm.</summary>
    public static readonly DriveColumn Rpm = Number("rpm", 2);

    /// <summary>SimHub's engine brake level.</summary>
    public static readonly DriveColumn EngineBrake = Number("engine_brake", 3);

    /// <summary>Cruise control speed, km/h.</summary>
    public static readonly DriveColumn CruiseKmh = Number("cruise_kmh", 2);

    /// <summary>SimHub's surge acceleration.</summary>
    public static readonly DriveColumn Surge = Number("surge", 5);

    /// <summary>SimHub's sway acceleration.</summary>
    public static readonly DriveColumn Sway = Number("sway", 5);

    /// <summary>SimHub's heave acceleration.</summary>
    public static readonly DriveColumn Heave = Number("heave", 5);

    /// <summary>Pitch, degrees.</summary>
    public static readonly DriveColumn Pitch = Number("pitch", 5);

    /// <summary>Roll, degrees.</summary>
    public static readonly DriveColumn Roll = Number("roll", 5);

    /// <summary>SimHub's yaw velocity.</summary>
    public static readonly DriveColumn YawRate = Number("yaw_rate", 5);

    /// <summary>SimHub's pitch velocity.</summary>
    public static readonly DriveColumn PitchVelocity = Number("pitch_vel", 5);

    /// <summary>SimHub's roll velocity.</summary>
    public static readonly DriveColumn RollVelocity = Number("roll_vel", 5);

    /// <summary>Front left suspension position.</summary>
    public static readonly DriveColumn SuspensionFrontLeft = Number("susp_fl", 6);

    /// <summary>Front right suspension position.</summary>
    public static readonly DriveColumn SuspensionFrontRight = Number("susp_fr", 6);

    /// <summary>Rear left suspension position.</summary>
    public static readonly DriveColumn SuspensionRearLeft = Number("susp_rl", 6);

    /// <summary>Rear right suspension position.</summary>
    public static readonly DriveColumn SuspensionRearRight = Number("susp_rr", 6);

    /// <summary>Front left suspension velocity, m/s.</summary>
    public static readonly DriveColumn SuspensionVelocityFrontLeft = Number("suspv_fl", 6);

    /// <summary>Front right suspension velocity, m/s.</summary>
    public static readonly DriveColumn SuspensionVelocityFrontRight = Number("suspv_fr", 6);

    /// <summary>Front left wheel slip.</summary>
    public static readonly DriveColumn SlipFrontLeft = Number("slip_fl", 5);

    /// <summary>Front right wheel slip.</summary>
    public static readonly DriveColumn SlipFrontRight = Number("slip_fr", 5);

    /// <summary>Rear left wheel slip.</summary>
    public static readonly DriveColumn SlipRearLeft = Number("slip_rl", 5);

    /// <summary>Rear right wheel slip.</summary>
    public static readonly DriveColumn SlipRearRight = Number("slip_rr", 5);

    /// <summary>Front left wheel lock.</summary>
    public static readonly DriveColumn LockFrontLeft = Number("lock_fl", 5);

    /// <summary>Rear left wheel lock.</summary>
    public static readonly DriveColumn LockRearLeft = Number("lock_rl", 5);

    /// <summary>Position east, in metres.</summary>
    public static readonly DriveColumn X = Number("x", 4);

    /// <summary>Position south, in metres (the SDK's Z).</summary>
    public static readonly DriveColumn Y = Number("y", 4);

    /// <summary>Height, in metres (the SDK's Y).</summary>
    public static readonly DriveColumn Z = Number("z", 4);

    /// <summary>The truck, as SimHub names it.</summary>
    public static readonly DriveColumn Car = Text("car");

    /// <summary>SimHub's id of the truck.</summary>
    public static readonly DriveColumn CarId = Text("car_id");

    // The logger's WHEEL_FIELDS: this plugin's wheel data, the wheel base (AZOM's values), the cab and the driver's head.

    /// <summary>What the vehicle setup takes the vehicle for: Truck, Bus or Car.</summary>
    public static readonly DriveColumn VehicleClass = Text("vehicle_class");

    /// <summary>The wheel base's steering lock, degrees; empty when not known.</summary>
    public static readonly DriveColumn LockApplied = Number("lock_applied", 0);

    /// <summary>Whose force feedback set is asked for.</summary>
    public static readonly DriveColumn ForceFeedbackSet = Text("ffb_set");

    /// <summary>The base motor's torque, Nm, signed.</summary>
    public static readonly DriveColumn Torque = Number("torque_nm", 3);

    /// <summary>The steering wheel's angle, degrees.</summary>
    public static readonly DriveColumn SteeringAngle = Number("steer_deg", 3);

    /// <summary>The base's rated torque, Nm.</summary>
    public static readonly DriveColumn TorqueLimit = Number("torque_limit_nm", 3);

    /// <summary>AZOM's Torque setting.</summary>
    public static readonly DriveColumn AzomTorque = Number("az_torque_pct", 3);

    /// <summary>AZOM's FFB strength setting.</summary>
    public static readonly DriveColumn AzomForceFeedback = Number("az_ffb", 3);

    /// <summary>AZOM's Damper setting.</summary>
    public static readonly DriveColumn AzomDamper = Number("az_damper", 3);

    /// <summary>AZOM's Friction setting.</summary>
    public static readonly DriveColumn AzomFriction = Number("az_friction", 3);

    /// <summary>AZOM's Spring setting.</summary>
    public static readonly DriveColumn AzomSpring = Number("az_spring", 3);

    /// <summary>AZOM's Natural inertia setting.</summary>
    public static readonly DriveColumn AzomInertia = Number("az_inertia", 3);

    /// <summary>AZOM's Game spring setting.</summary>
    public static readonly DriveColumn AzomGameSpring = Number("az_game_spring", 3);

    /// <summary>AZOM's Game damper setting.</summary>
    public static readonly DriveColumn AzomGameDamper = Number("az_game_damper", 3);

    /// <summary>AZOM's Speed damping setting.</summary>
    public static readonly DriveColumn AzomSpeedDamping = Number("az_speed_damping", 3);

    /// <summary>The base motor's temperature, in AZOM's unit.</summary>
    public static readonly DriveColumn MotorTemperature = Number("motor_temp", 3);

    /// <summary>The cab's offset on the chassis, X, metres.</summary>
    public static readonly DriveColumn CabX = Number("cab_x", 5);

    /// <summary>The cab's offset on the chassis, Y, metres.</summary>
    public static readonly DriveColumn CabY = Number("cab_y", 5);

    /// <summary>The cab's offset on the chassis, Z, metres.</summary>
    public static readonly DriveColumn CabZ = Number("cab_z", 5);

    /// <summary>The cab's heading on the chassis, degrees.</summary>
    public static readonly DriveColumn CabHeading = Number("cab_heading", 5);

    /// <summary>The cab's pitch on the chassis, degrees.</summary>
    public static readonly DriveColumn CabPitch = Number("cab_pitch", 5);

    /// <summary>The cab's roll on the chassis, degrees.</summary>
    public static readonly DriveColumn CabRoll = Number("cab_roll", 5);

    /// <summary>The cab's angular velocity, X, degrees per second.</summary>
    public static readonly DriveColumn CabAngularVelocityX = Number("cab_wx", 5);

    /// <summary>The cab's angular velocity, Y, degrees per second.</summary>
    public static readonly DriveColumn CabAngularVelocityY = Number("cab_wy", 5);

    /// <summary>The cab's angular velocity, Z, degrees per second.</summary>
    public static readonly DriveColumn CabAngularVelocityZ = Number("cab_wz", 5);

    /// <summary>The cab's angular acceleration, X, degrees per second².</summary>
    public static readonly DriveColumn CabAngularAccelerationX = Number("cab_ax", 5);

    /// <summary>The cab's angular acceleration, Y, degrees per second².</summary>
    public static readonly DriveColumn CabAngularAccelerationY = Number("cab_ay", 5);

    /// <summary>The cab's angular acceleration, Z, degrees per second².</summary>
    public static readonly DriveColumn CabAngularAccelerationZ = Number("cab_az", 5);

    /// <summary>The driver's head offset in the cab, X, metres.</summary>
    public static readonly DriveColumn HeadX = Number("head_x", 5);

    /// <summary>The driver's head offset in the cab, Y, metres.</summary>
    public static readonly DriveColumn HeadY = Number("head_y", 5);

    /// <summary>The driver's head offset in the cab, Z, metres.</summary>
    public static readonly DriveColumn HeadZ = Number("head_z", 5);

    /// <summary>The driver's head heading, degrees.</summary>
    public static readonly DriveColumn HeadHeading = Number("head_heading", 5);

    /// <summary>The driver's head pitch, degrees.</summary>
    public static readonly DriveColumn HeadPitch = Number("head_pitch", 5);

    /// <summary>The driver's head roll, degrees.</summary>
    public static readonly DriveColumn HeadRoll = Number("head_roll", 5);

    // The logger's PROPERTIES: the game's raw telemetry.

    /// <summary>The throttle the game uses, 0 to 1.</summary>
    public static readonly DriveColumn GameThrottle = Number("game_throttle", 5);

    /// <summary>The retarder's step.</summary>
    public static readonly DriveColumn RetarderLevel = Number("retarder_level", 0);

    /// <summary>Whether the engine brake is on.</summary>
    public static readonly DriveColumn MotorBrake = Flag("motor_brake");

    /// <summary>The brakes' temperature, °C.</summary>
    public static readonly DriveColumn BrakeTemperature = Number("brake_temp", 3);

    /// <summary>How many steps the truck's retarder has.</summary>
    public static readonly DriveColumn RetarderSteps = Number("retarder_steps", 0);

    /// <summary>The job's cargo mass, kg.</summary>
    public static readonly DriveColumn CargoKg = Number("cargo_kg", 2);

    /// <summary>Whether the cargo is loaded.</summary>
    public static readonly DriveColumn CargoLoaded = Flag("cargo_loaded");

    /// <summary>The game's truck id, for example <c>vehicle.scania.r_2016</c>.</summary>
    public static readonly DriveColumn TruckId = Text("truck_id");

    /// <summary>The truck's roll, a fraction of a turn.</summary>
    public static readonly DriveColumn TruckRoll = Number("truck_roll_raw", 8);

    private static readonly DriveColumn FirstTrailerAttached = Flag("trailer_attached");
    private static readonly DriveColumn FirstTrailerRoll = Number("trailer_roll", 8);
    private static readonly DriveColumn FirstTrailerPitch = Number("trailer_pitch", 8);

    // New with the drive history: the truck's wheels, body and controls.

    /// <summary>Per wheel: suspension travel, in metres.</summary>
    public static readonly DriveColumn TruckSuspension = Wheels("truck_susp", 6);

    /// <summary>Per wheel: 1 when it touches the ground.</summary>
    public static readonly DriveColumn TruckOnGround = Wheels("truck_on_ground", 0);

    /// <summary>Per wheel: rotations per second.</summary>
    public static readonly DriveColumn TruckWheelVelocity = Wheels("truck_wheel_vel", 5);

    /// <summary>Per wheel: steering, a fraction of a turn.</summary>
    public static readonly DriveColumn TruckWheelSteering = Wheels("truck_wheel_steer", 6);

    /// <summary>Per wheel: how far the axle is lifted, 0 to 1.</summary>
    public static readonly DriveColumn TruckLift = Wheels("truck_lift", 4);

    /// <summary>Per wheel: the index of the substance under it.</summary>
    public static readonly DriveColumn TruckSurface = Wheels("truck_surface", 0);

    /// <summary>The truck's heading, a fraction of a turn.</summary>
    public static readonly DriveColumn TruckHeading = Number("truck_heading", 8);

    /// <summary>Linear acceleration, the SDK's X, m/s².</summary>
    public static readonly DriveColumn LinearAccelerationX = Number("lin_acc_x", 5);

    /// <summary>Linear acceleration, the SDK's Y, m/s².</summary>
    public static readonly DriveColumn LinearAccelerationY = Number("lin_acc_y", 5);

    /// <summary>Linear acceleration, the SDK's Z, m/s².</summary>
    public static readonly DriveColumn LinearAccelerationZ = Number("lin_acc_z", 5);

    /// <summary>Linear velocity, the SDK's X, m/s.</summary>
    public static readonly DriveColumn LinearVelocityX = Number("lin_vel_x", 5);

    /// <summary>Linear velocity, the SDK's Y, m/s.</summary>
    public static readonly DriveColumn LinearVelocityY = Number("lin_vel_y", 5);

    /// <summary>Linear velocity, the SDK's Z, m/s.</summary>
    public static readonly DriveColumn LinearVelocityZ = Number("lin_vel_z", 5);

    /// <summary>Angular velocity, the SDK's X, rotations per second.</summary>
    public static readonly DriveColumn AngularVelocityX = Number("ang_vel_x", 7);

    /// <summary>Angular velocity, the SDK's Y, rotations per second.</summary>
    public static readonly DriveColumn AngularVelocityY = Number("ang_vel_y", 7);

    /// <summary>Angular velocity, the SDK's Z, rotations per second.</summary>
    public static readonly DriveColumn AngularVelocityZ = Number("ang_vel_z", 7);

    /// <summary>Angular acceleration, the SDK's X, rotations per second².</summary>
    public static readonly DriveColumn AngularAccelerationX = Number("ang_acc_x", 7);

    /// <summary>Angular acceleration, the SDK's Y, rotations per second².</summary>
    public static readonly DriveColumn AngularAccelerationY = Number("ang_acc_y", 7);

    /// <summary>Angular acceleration, the SDK's Z, rotations per second².</summary>
    public static readonly DriveColumn AngularAccelerationZ = Number("ang_acc_z", 7);

    /// <summary>Air pressure in the brake tank, psi.</summary>
    public static readonly DriveColumn AirPressure = Number("air_psi", 3);

    /// <summary>Fuel, litres.</summary>
    public static readonly DriveColumn Fuel = Number("fuel_l", 3);

    /// <summary>Whether the differential is locked.</summary>
    public static readonly DriveColumn DifferentialLock = Bit("diff_lock");

    /// <summary>Whether cruise control is on.</summary>
    public static readonly DriveColumn CruiseOn = Bit("cruise_on");

    /// <summary>The brake the game uses, 0 to 1.</summary>
    public static readonly DriveColumn GameBrake = Number("game_brake", 5);

    /// <summary>The steering the game uses, -1 to 1, the SDK's sign.</summary>
    public static readonly DriveColumn GameSteer = Number("game_steer", 6);

    /// <summary>The clutch the game uses, 0 to 1.</summary>
    public static readonly DriveColumn GameClutch = Number("game_clutch", 5);

    /// <summary>The columns of each trailer, the first coupled to the truck first.</summary>
    public static readonly IReadOnlyList<DriveTrailerColumns> Trailers =
    [
        Trailer("trailer_", FirstTrailerAttached, FirstTrailerPitch, FirstTrailerRoll),
        Trailer("trailer2_"),
        Trailer("trailer3_"),
    ];

    // New with 1.21.0-dev.4, at the end: the columns before are those of every drive recorded until then.

    /// <summary>Whether the wipers are on.</summary>
    public static readonly DriveColumn Wipers = Bit("wipers");

    /// <summary>The game's time, whole minutes since its first day began.</summary>
    public static readonly DriveColumn GameMinutes = Number("game_time_min", 0);

    /// <summary>
    /// How many columns the first drives have (1.21.0-dev.1 to dev.3). Columns are only added at the end, so a row with fewer
    /// than today's has the first ones.
    /// </summary>
    public const int FirstCount = 149;

    /// <summary>Gets every column, in the file's order.</summary>
    public static ReadOnlyCollection<DriveColumn> All { get; } = Registered.AsReadOnly();

    /// <summary>Gets the file's first line, without its line end.</summary>
    public static string Header { get; } = string.Join(",", Registered.Select(column => column.Name));

    private static DriveColumn Number(
        string name,
        int decimals) => Register(name, DriveColumnKind.Number, decimals);

    private static DriveColumn Text(string name) => Register(name, DriveColumnKind.Text, 0);

    private static DriveColumn Flag(string name) => Register(name, DriveColumnKind.Flag, 0);

    private static DriveColumn Bit(string name) => Register(name, DriveColumnKind.Bit, 0);

    private static DriveColumn Wheels(
        string name,
        int decimals) => Register(name, DriveColumnKind.WheelNumbers, decimals);

    private static DriveTrailerColumns Trailer(
        string prefix,
        DriveColumn? attached = null,
        DriveColumn? pitch = null,
        DriveColumn? roll = null) => new(
        Attached: attached ?? Flag(prefix + "attached"),
        Id: Text(prefix + "id"),
        Heading: Number(prefix + "heading", 8),
        Pitch: pitch ?? Number(prefix + "pitch", 8),
        Roll: roll ?? Number(prefix + "roll", 8),
        X: Number(prefix + "x", 4),
        Y: Number(prefix + "y", 4),
        Z: Number(prefix + "z", 4),
        Suspension: Wheels(prefix + "susp", 6),
        OnGround: Wheels(prefix + "on_ground", 0),
        WheelVelocity: Wheels(prefix + "wheel_vel", 5),
        WheelSteering: Wheels(prefix + "wheel_steer", 6),
        Lift: Wheels(prefix + "lift", 4),
        Surface: Wheels(prefix + "surface", 0));

    private static DriveColumn Register(
        string name,
        DriveColumnKind kind,
        int decimals)
    {
        var column = new DriveColumn(Registered.Count, name, kind, decimals);
        Registered.Add(column);
        return column;
    }
}
