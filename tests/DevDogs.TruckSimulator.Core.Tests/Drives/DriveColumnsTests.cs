using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveColumnsTests
{
    // The telemetry logger's columns, in its order: an old log and a drive must read the same.
    private const string LoggerColumns =
        "t,game,speed_kmh,brake,throttle,clutch,handbrake,steer,steer_game_deg,gear,rpm,engine_brake,cruise_kmh,"
        + "surge,sway,heave,pitch,roll,yaw_rate,pitch_vel,roll_vel,susp_fl,susp_fr,susp_rl,susp_rr,suspv_fl,suspv_fr,"
        + "slip_fl,slip_fr,slip_rl,slip_rr,lock_fl,lock_rl,x,y,z,car,car_id,vehicle_class,lock_applied,ffb_set,"
        + "torque_nm,steer_deg,torque_limit_nm,az_torque_pct,az_ffb,az_damper,az_friction,az_spring,az_inertia,"
        + "az_game_spring,az_game_damper,az_speed_damping,motor_temp,cab_x,cab_y,cab_z,cab_heading,cab_pitch,"
        + "cab_roll,cab_wx,cab_wy,cab_wz,cab_ax,cab_ay,cab_az,head_x,head_y,head_z,head_heading,head_pitch,head_roll,"
        + "game_throttle,retarder_level,motor_brake,brake_temp,retarder_steps,cargo_kg,cargo_loaded,truck_id,"
        + "truck_roll_raw,trailer_attached,trailer_roll,trailer_pitch";

    private const string NewColumns =
        "truck_susp,truck_on_ground,truck_wheel_vel,truck_wheel_steer,truck_lift,truck_surface,truck_heading,"
        + "lin_acc_x,lin_acc_y,lin_acc_z,lin_vel_x,lin_vel_y,lin_vel_z,ang_vel_x,ang_vel_y,ang_vel_z,ang_acc_x,ang_acc_y,ang_acc_z,"
        + "air_psi,fuel_l,diff_lock,cruise_on,game_brake,game_steer,game_clutch,"
        + "trailer_id,trailer_heading,trailer_x,trailer_y,trailer_z,trailer_susp,trailer_on_ground,trailer_wheel_vel,"
        + "trailer_wheel_steer,trailer_lift,trailer_surface,"
        + "trailer2_attached,trailer2_id,trailer2_heading,trailer2_pitch,trailer2_roll,trailer2_x,trailer2_y,trailer2_z,"
        + "trailer2_susp,trailer2_on_ground,trailer2_wheel_vel,trailer2_wheel_steer,trailer2_lift,trailer2_surface,"
        + "trailer3_attached,trailer3_id,trailer3_heading,trailer3_pitch,trailer3_roll,trailer3_x,trailer3_y,trailer3_z,"
        + "trailer3_susp,trailer3_on_ground,trailer3_wheel_vel,trailer3_wheel_steer,trailer3_lift,trailer3_surface";

    private const string Dev4Columns = "wipers,game_time_min";

    [Fact]
    public void Header_FormatVersion1_IsTheLoggersColumnsThenTheNewOnes()
    {
        DriveColumns.Header.Should().Be(LoggerColumns + "," + NewColumns + "," + Dev4Columns);
    }

    [Fact]
    public void FirstCount_ColumnsOfTheFirstDrives_AreAllBeforeTheOnesAddedLater()
    {
        string.Join(",", DriveColumns.All.Take(DriveColumns.FirstCount).Select(column => column.Name)).Should().Be(LoggerColumns + "," + NewColumns);
    }

    [Fact]
    public void All_EveryColumn_HasItsPlaceAndAnOwnName()
    {
        DriveColumns.All.Select(column => column.Index).Should().BeInAscendingOrder().And.StartWith([0]);
        DriveColumns.All.Select(column => column.Name).Should().OnlyHaveUniqueItems();
        DriveColumns.Trailers.Should().HaveCount(DriveColumns.TrailerCount);
    }

    [Theory]
    [InlineData("motor_brake", DriveColumnKind.Flag)]
    [InlineData("cargo_loaded", DriveColumnKind.Flag)]
    [InlineData("trailer_attached", DriveColumnKind.Flag)]
    [InlineData("diff_lock", DriveColumnKind.Bit)]
    [InlineData("cruise_on", DriveColumnKind.Bit)]
    [InlineData("truck_on_ground", DriveColumnKind.WheelNumbers)]
    public void All_YesAndNo_KeepsTheLoggersTrueAndFalseForItsOwnColumns(
        string name,
        DriveColumnKind kind)
    {
        DriveColumns.All.Single(column => column.Name == name).Kind.Should().Be(kind);
    }
}
