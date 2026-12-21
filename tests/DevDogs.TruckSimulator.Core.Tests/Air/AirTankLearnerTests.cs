using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Air;

public class AirTankLearnerTests
{
    private const string Man = "vehicle.man.tgx_euro6";
    private const string Scania = "vehicle.scania.r_2016";

    [Fact]
    public void Up_ReadingsAboveTheDefault_RaiseTheValueAsTheyCome()
    {
        var drive = new Drive();

        drive.Readings(Man, 150, 160, 166.8, 166.8);

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Up_ReadingNotSeenTwice_CountsOnlyAsHighAsTheNext()
    {
        var drive = new Drive();

        drive.Readings(Man, 150, 160);

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(150);
    }

    [Fact]
    public void Up_OneUpdateSpike_IsDropped()
    {
        var drive = new Drive();

        drive.Readings(Scania, 140, 200, 140);

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().BeNull();
    }

    [Fact]
    public void Up_ReadingsOf250OrMore_AreIgnored()
    {
        var drive = new Drive();

        drive.Readings(Scania, 260, 260, 300);

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().BeNull();
    }

    [Fact]
    public void Up_BelowTheDefault_LearnsNothing()
    {
        var drive = new Drive();

        drive.Readings(Scania, 100, 120, 140);

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().BeNull();
    }

    [Fact]
    public void Up_VehicleWithoutAir_LearnsNothing()
    {
        var drive = new Drive { Game = TruckGame.Ats, HasAir = false };

        drive.Readings("vehicle.ford.f150_23", 150, 150, 150);

        drive.Memory.Entries().Should().BeEmpty();
    }

    [Fact]
    public void Up_NewVehicle_DoesNotCountTheLastVehiclesReading()
    {
        var drive = new Drive();
        drive.Readings(Man, 170);

        drive.Readings(Scania, 170);

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().BeNull();
    }

    [Fact]
    public void Down_FillEndingBelowTheValue_LowersIt()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);

        drive.Fill(Man, from: 90, to: 116);
        drive.Hold(Man, 116, TimeSpan.FromSeconds(11));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(116);
    }

    [Fact]
    public void Down_FillNotYetFlatForLongEnough_KeepsTheValue()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);

        drive.Fill(Man, from: 90, to: 116);
        drive.Hold(Man, 116, TimeSpan.FromSeconds(9));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_FirstFillOfAModel_StoresItsFullLevel()
    {
        var drive = new Drive();

        drive.Fill(Scania, from: 120, to: 145.04);
        drive.Hold(Scania, 145.04, TimeSpan.FromSeconds(11));

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().Be(145.04);
        drive.Memory.Count(TruckGame.Ets2).Should().Be(1);
    }

    [Fact]
    public void Down_FirstFillBelowTheDefault_LowersFromTheDefault()
    {
        var drive = new Drive();

        drive.Fill(Scania, from: 80, to: 116);
        drive.Hold(Scania, 116, TimeSpan.FromSeconds(11));

        drive.Memory.TankMax(TruckGame.Ets2, Scania).Should().Be(116);
    }

    [Fact]
    public void Down_FullWithinOnePsiOfTheValue_KeepsTheValue()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Scania, 145.04);

        drive.Fill(Scania, from: 130, to: 144.5);
        drive.Hold(Scania, 144.5, TimeSpan.FromSeconds(11));

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().Be(145.04);
    }

    [Fact]
    public void Down_WhilePaused_NeverEndsAFill()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);
        drive.Fill(Man, from: 90, to: 116);

        drive.Paused = true;
        drive.Hold(Man, 116, TimeSpan.FromSeconds(60));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_WithoutAClock_NeverEndsAFill()
    {
        var drive = new Drive { NoClock = true };
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);

        drive.Fill(Man, from: 90, to: 116);
        drive.Hold(Man, 116, TimeSpan.FromSeconds(60));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_EngineStoppedAfterTheRise_IsNotFull()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);
        drive.Fill(Man, from: 90, to: 116);

        drive.EngineRunning = false;
        drive.Hold(Man, 116, TimeSpan.FromSeconds(60));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_FlatAfterBraking_IsNotFull()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);
        drive.Hold(Man, 166.8, TimeSpan.FromSeconds(2));

        drive.Readings(Man, 160, 150);
        drive.Hold(Man, 150, TimeSpan.FromSeconds(60));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_FillCutShortByBraking_IsNotFull()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);

        drive.Fill(Man, from: 90, to: 120);
        drive.Readings(Man, 110);
        drive.Hold(Man, 110, TimeSpan.FromSeconds(60));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_FullFarBelowAnyTank_IsIgnored()
    {
        var drive = new Drive();

        drive.Fill(Scania, from: 40, to: 60);
        drive.Hold(Scania, 60, TimeSpan.FromSeconds(11));

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().BeNull();
    }

    [Fact]
    public void Down_ClockGoingBack_StartsAgain()
    {
        var drive = new Drive();
        drive.Memory.Set(TruckGame.Ets2, Man, 166.8);
        drive.Fill(Man, from: 90, to: 116);

        drive.Clock = 1_000; // a new game process
        drive.Hold(Man, 116, TimeSpan.FromSeconds(60));

        drive.Memory.Learned(TruckGame.Ets2, Man).Should().Be(166.8);
    }

    [Fact]
    public void Down_GlitchAfterAFill_HealsAtTheNextFill()
    {
        var drive = new Drive();
        drive.Readings(Scania, 200, 200);
        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().Be(200);

        drive.Readings(Scania, 120);
        drive.Fill(Scania, from: 120, to: 145.04);
        drive.Hold(Scania, 145.04, TimeSpan.FromSeconds(11));

        drive.Memory.Learned(TruckGame.Ets2, Scania).Should().Be(145.04);
    }

    /// <summary>A truck driven at 60 updates a second.</summary>
    private sealed class Drive
    {
        private static readonly ulong StepMicroseconds = 16_667;

        public Drive() => Learner = new AirTankLearner(Memory);

        public AirTankMemory Memory { get; } = new();

        public AirTankLearner Learner { get; }

        public TruckGame Game { get; init; } = TruckGame.Ets2;

        public bool HasAir { get; init; } = true;

        public bool NoClock { get; init; }

        public bool EngineRunning { get; set; } = true;

        public bool Paused { get; set; }

        public ulong Clock { get; set; } = 5_000_000;

        public void Readings(
            string id,
            params double[] readings)
        {
            foreach (var psi in readings)
            {
                Step(id, psi);
            }
        }

        public void Fill(
            string id,
            double from,
            double to)
        {
            // About 1.5 psi a second, as a slow idle fill.
            for (var psi = from; psi < to; psi += 0.025)
            {
                Step(id, psi);
            }

            Step(id, to);
        }

        public void Hold(
            string id,
            double psi,
            TimeSpan time)
        {
            var steps = (int)(time.TotalMilliseconds / 16.667);
            for (var i = 0; i < steps; i++)
            {
                Step(id, psi);
            }
        }

        private void Step(
            string id,
            double psi)
        {
            if (!Paused)
            {
                Clock += StepMicroseconds;
            }

            Learner.Observe(Game, id, HasAir, EngineRunning, psi, NoClock ? 0 : Clock);
        }
    }
}
