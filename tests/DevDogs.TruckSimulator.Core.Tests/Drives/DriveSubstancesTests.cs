using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveSubstancesTests
{
    private readonly DriveSubstances _substances = new();

    [Fact]
    public void End_SameNamesAgain_GivesTheSameList()
    {
        var first = Look((1, "road"), (3, "dirt"));

        first.Should().Equal("", "road", "", "dirt");
        Look((1, "road"), (3, "dirt")).Should().BeSameAs(first);
    }

    [Fact]
    public void End_NamesOfAnotherGame_ReplaceTheOldOnes()
    {
        Look((1, "road"), (2, "dirt"));

        Look((1, "dirt")).Should().Equal("", "dirt");
        _substances.Names.Should().Equal("", "dirt");
    }

    [Fact]
    public void End_NoNamesNow_KeepsNoneOfAnotherGame()
    {
        Look((1, "road"));

        Look().Should().BeNull();
        _substances.Names.Should().BeNull();
    }

    [Fact]
    public void Add_NumberOrNameOfNoUse_IsLeftOut() =>
        Look((-1, "road"), (5000, "road"), (2, null), (0, "none")).Should().Equal("none");

    private IReadOnlyList<string>? Look(params (int Index, string? Name)[] names)
    {
        _substances.Begin();
        foreach (var (index, name) in names)
        {
            _substances.Add(index, name);
        }

        return _substances.End();
    }
}
