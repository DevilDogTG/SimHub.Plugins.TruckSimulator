using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class SemanticVersionTests
{
    [Theory]
    [InlineData("1.6.0", "1.6.0")]
    [InlineData("v1.6.0", "1.6.0")]
    [InlineData(" 1.6.0 ", "1.6.0")]
    [InlineData("1.6.0-dev.1", "1.6.0-dev.1")]
    [InlineData("1.6.0-dev.1+5a1164e", "1.6.0-dev.1")]
    [InlineData("1.5.0+abd565c", "1.5.0")]
    public void TryParse_Version_ReadsIt(string text, string expected)
    {
        SemanticVersion.TryParse(text, out var version).Should().BeTrue();
        version!.ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("1.6")]
    [InlineData("1.6.0.0")]
    [InlineData("01.6.0")]
    [InlineData("1.6.0-")]
    [InlineData("1.6.0-dev..1")]
    [InlineData("99999999999.0.0")]
    public void TryParse_NotAVersion_Fails(string? text)
    {
        SemanticVersion.TryParse(text, out var version).Should().BeFalse();
        version.Should().BeNull();
    }

    [Theory]
    [InlineData("1.5.0", "1.6.0")]
    [InlineData("1.6.0", "1.6.1")]
    [InlineData("1.6.0", "2.0.0")]
    [InlineData("1.9.0", "1.10.0")]
    [InlineData("1.6.0-dev.1", "1.6.0")]
    [InlineData("1.6.0-dev.1", "1.6.0-dev.2")]
    [InlineData("1.6.0-dev.2", "1.6.0-dev.10")]
    [InlineData("1.6.0-alpha", "1.6.0-alpha.1")]
    [InlineData("1.6.0-1", "1.6.0-alpha")]
    [InlineData("1.6.0-dev.1", "1.6.0-spike.1")]
    [InlineData("1.5.0-updatetest.1", "1.5.0")]
    public void CompareTo_OlderAndNewer_OrderedBySemver(string older, string newer)
    {
        SemVer(older).CompareTo(SemVer(newer)).Should().BeNegative();
        SemVer(newer).CompareTo(SemVer(older)).Should().BePositive();
    }

    [Fact]
    public void CompareTo_SameVersionWithTagAndBuild_IsEqual()
    {
        SemVer("v1.6.0").CompareTo(SemVer("1.6.0+5a1164e")).Should().Be(0);
    }

    [Fact]
    public void IsPreRelease_DevBuild_IsTrue()
    {
        SemVer("1.6.0-dev.1").IsPreRelease.Should().BeTrue();
        SemVer("1.6.0").IsPreRelease.Should().BeFalse();
    }
}
