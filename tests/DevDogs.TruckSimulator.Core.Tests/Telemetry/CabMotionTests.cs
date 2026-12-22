using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Telemetry;

public class CabMotionTests
{
    [Theory]
    [InlineData(0f, 0d)]
    [InlineData(0.25f, 90d)] // left
    [InlineData(0.5f, 180d)] // backwards
    [InlineData(0.75f, -90d)] // right
    [InlineData(0.999f, -0.36d)] // a little to the right
    [InlineData(-0.01f, -3.6d)]
    public void FromSdk_Heading_IsDegreesFromMinus180To180(
        float turns,
        double degrees)
    {
        CabPlacement.FromSdk(0f, 0f, 0f, turns, 0f, 0f).Heading.Should().BeApproximately(degrees, 1e-4);
    }

    [Fact]
    public void FromSdk_PitchAndRoll_AreDegrees()
    {
        var placement = CabPlacement.FromSdk(0.5f, -0.25f, 1.5f, 0f, 0.25f, -0.5f);

        placement.X.Should().Be(0.5);
        placement.Y.Should().Be(-0.25);
        placement.Z.Should().Be(1.5);
        placement.Pitch.Should().Be(90); // straight up
        placement.Roll.Should().Be(-180);
    }

    [Fact]
    public void FromSdkTurns_IsDegrees()
    {
        CabVector.FromSdkTurns(1f, -0.5f, 0.125f).Should().Be(new CabVector(360, -180, 45));
    }
}
