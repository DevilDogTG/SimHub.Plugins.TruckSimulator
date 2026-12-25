using System.Text;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

public class SaveTruckFileTests
{
    private const string Folder = "/def/vehicle/truck/example.longhaul/";

    [Fact]
    public void Read_BinarySave_GivesTheDrivenTrucksParts()
    {
        var truck = SaveTruckFile.Read(MadeUpSave.WithTruck())!;

        truck.Model.Should().Be("example.longhaul");
        truck.LicensePlate.Should().Be("AB 123 CD|exampleland");
        truck.GameMinutes.Should().Be(12345);
        truck.Parts.Should().BeEquivalentTo(
            new SaveTruckParts(
                Folder + "chassis/4x2.sii",
                Folder + "cabin/high.sii",
                Folder + "engine/example_500.sii",
                Folder + "transmission/example_12.sii",
                [
                    new SaveTyre("/def/vehicle/f_tire/example.sii", 0),
                    new SaveTyre("/def/vehicle/r_tire/example.sii", 0),
                    new SaveTyre("/def/vehicle/r_tire/example.sii", 2),
                ]),
            options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Read_TextSave_GivesTheSame(string lineEnd)
    {
        var save = Company();

        var text = SaveTruckFile.Read(Encoding.UTF8.GetBytes(save.Text().Replace("\n", lineEnd, StringComparison.Ordinal)));

        text.Should().BeEquivalentTo(SaveTruckFile.Read(save.Binary()), options => options.WithStrictOrdering());
        text!.Parts.Engine.Should().Be(Folder + "engine/example_730.sii"); // a text save with a truck
    }

    [Fact]
    public void Read_SeveralTrucksOfOneModel_TakesTheOneDriven()
    {
        var truck = SaveTruckFile.Read(Company().Binary())!;

        truck.Parts.Engine.Should().Be(Folder + "engine/example_730.sii");
        truck.LicensePlate.Should().Be("AB 222 CD|exampleland");
    }

    [Fact]
    public void Read_UnitsInAnotherOrder_FindsTheTruckAllTheSame()
    {
        var save = Company();

        SaveTruckFile.Read(save.Binary(backwards: true)).Should().BeEquivalentTo(SaveTruckFile.Read(save.Binary()));
    }

    [Theory]
    [InlineData("bus")]
    [InlineData("car")]
    public void Read_CoachOrCar_IsReadTheSameWay(string kind)
    {
        var save = new MadeUpSave();
        save.Drive(save.Vehicle("example.coach", null, ["data", "engine/example_460", "f_tire:0"], kind));

        var truck = SaveTruckFile.Read(save.Binary())!;

        truck.Model.Should().Be("example.coach");
        truck.LicensePlate.Should().BeEmpty();
        truck.Parts.Engine.Should().Be($"/def/vehicle/{kind}/example.coach/engine/example_460.sii");
        truck.Parts.Chassis.Should().BeNull();
        truck.Parts.Tyres.Should().ContainSingle();
    }

    [Fact]
    public void Read_NoTruckDriven_IsNull()
    {
        // A new profile between its first quick jobs.
        var save = new MadeUpSave();
        save.Vehicle("example.longhaul", "AB 1", MadeUpSave.Longhaul());
        save.Drive(null);

        SaveTruckFile.Read(save.Binary()).Should().BeNull();
        SaveTruckFile.Read(Encoding.UTF8.GetBytes(save.Text())).Should().BeNull();
        SaveTruckFile.Read(new MadeUpSave().Binary()).Should().BeNull();
    }

    [Fact]
    public void Read_PartOfTheTruckMissing_IsNullRatherThanHalf()
    {
        var save = new MadeUpSave();
        save.Drive(save.Vehicle("example.longhaul", "AB 1", MadeUpSave.Longhaul()));
        save.RemoveLast("vehicle_accessory");

        SaveTruckFile.Read(save.Binary()).Should().BeNull();
    }

    [Fact]
    public void Read_TwoEngines_NamesNone()
    {
        var save = new MadeUpSave();
        save.Drive(save.Vehicle("example.longhaul", "AB 1", [.. MadeUpSave.Longhaul(), "engine/other"]));

        var parts = SaveTruckFile.Read(save.Binary())!.Parts;

        parts.Engine.Should().BeNull();
        parts.Transmission.Should().NotBeNull();
    }

    [Fact]
    public void Read_CaughtHalfWritten_IsInvalidData()
    {
        var (binary, text) = (MadeUpSave.WithTruck(), Company().Text());

        foreach (var save in new[]
        {
            binary[..^16], binary[..60], [], Encoding.ASCII.GetBytes("hello"),
            Encoding.UTF8.GetBytes(text[..^2]), Encoding.UTF8.GetBytes(text[..(text.Length / 2)]),
        })
        {
            FluentActions.Invoking(() => SaveTruckFile.Read(save)).Should().Throw<InvalidDataException>();
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    [InlineData(10)]
    [InlineData(100_000)]
    public void Read_WrongSizeInTheHeader_IsInvalidData(int size)
    {
        var save = MadeUpSave.WithTruck();
        BitConverter.GetBytes(size).CopyTo(save, 52);

        FluentActions.Invoking(() => SaveTruckFile.Read(save)).Should().Throw<InvalidDataException>();
    }

    private static MadeUpSave Company()
    {
        var save = new MadeUpSave();
        save.Vehicle("example.longhaul", "AB 111 CD|exampleland", MadeUpSave.Longhaul());
        var driven = save.Vehicle("example.longhaul", "AB 222 CD|exampleland", MadeUpSave.Longhaul("example_730"));
        save.Vehicle("example.longhaul", null, MadeUpSave.Longhaul());
        save.Drive(driven);
        return save;
    }
}
