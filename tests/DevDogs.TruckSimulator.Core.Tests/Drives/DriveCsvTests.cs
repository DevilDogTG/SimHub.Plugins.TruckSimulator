using System.Text;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveCsvTests
{
    [Theory]
    [InlineData(0, 3, "0")]
    [InlineData(-0.0, 3, "0")]
    [InlineData(5, 3, "5")]
    [InlineData(100, 0, "100")]
    [InlineData(1234.5, 3, "1234.5")]
    [InlineData(-0.05, 5, "-0.05")]
    [InlineData(0.000004, 5, "0")]
    [InlineData(-0.000004, 5, "0")]
    [InlineData(0.000005, 5, "0.00001")]
    [InlineData(2.9999999, 4, "3")]
    [InlineData(-10393.8125, 4, "-10393.8125")]
    [InlineData(1e20, 3, "1E+20")]
    [InlineData(double.NaN, 3, "")]
    [InlineData(double.PositiveInfinity, 3, "")]
    public void WriteNumber_AnyNumber_HasAPointAndNoZerosAtTheEnd(
        double value,
        int decimals,
        string expected)
    {
        var csv = new DriveCsv();

        csv.WriteNumber(value, decimals);

        Text(csv).Should().Be(expected);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("vehicle.example.longhaul", "vehicle.example.longhaul")]
    [InlineData("Box, \"long\"", "\"Box, \"\"long\"\"\"")]
    [InlineData("two\nlines", "\"two lines\"")]
    [InlineData("Škoda ทรัก", "Škoda ทรัก")]
    public void WriteText_AnyText_StaysOneCellOnOneLine(
        string? value,
        string expected)
    {
        var csv = new DriveCsv();

        csv.WriteText(value);

        Text(csv).Should().Be(expected);
    }

    [Fact]
    public void WriteRow_EmptyRow_LeavesEveryCellButTheTimeEmpty()
    {
        var csv = new DriveCsv();

        csv.WriteRow(new DriveRow(), 1.5);

        Text(csv).Should().Be("1.5" + new string(',', DriveColumns.All.Count - 1) + "\n");
    }

    [Fact]
    public void WriteRow_FilledRow_WritesEachKindItsWay()
    {
        var csv = new DriveCsv();

        csv.WriteRow(SimulatedDrive.Fill(new DriveRow()), 0);

        var cells = Text(csv).TrimEnd('\n').Split(',');
        cells.Should().HaveCount(DriveColumns.All.Count);
        cells[DriveColumns.Rpm.Index].Should().Be("1234.56");
        cells[DriveColumns.MotorBrake.Index].Should().Be("false");
        cells[DriveColumns.CruiseOn.Index].Should().Be("1");
        cells[DriveColumns.TruckSuspension.Index].Should().Be("0.01;-0.02;0;0;0;0");
        cells[DriveColumns.TruckOnGround.Index].Should().Be("1;1;1;1;0;0");
    }

    [Fact]
    public void SetWheels_CountNotKnown_TakesTheValuesOnlyWhenOneIsNotZero()
    {
        var row = new DriveRow();

        row.SetWheels(DriveColumns.TruckSuspension, [0f, 0f, 0f], 0);
        row.SetWheels(DriveColumns.TruckLift, [0f, 1f, 0f], 0);
        row.SetWheels(DriveColumns.TruckSurface, (uint[]?)null, 6);

        row.Wheels(DriveColumns.TruckSuspension).Should().BeEmpty();
        row.Wheels(DriveColumns.TruckLift).Should().Equal(0, 1, 0);
        row.Wheels(DriveColumns.TruckSurface).Should().BeEmpty();
    }

    [Fact]
    public void Clear_UsedRow_IsEmptyAgain()
    {
        var row = SimulatedDrive.Fill(new DriveRow { AfterPause = true, StartsNewDrive = true, DroppedBefore = 3 });

        row.Clear();

        row.Should().BeEquivalentTo(new DriveRow());
        row.Text(DriveColumns.Gear).Should().BeNull();
        row.Number(DriveColumns.Rpm).Should().Be(double.NaN);
        row.Wheels(DriveColumns.TruckSuspension).Should().BeEmpty();
    }

    [Fact]
    public void WriteRow_MoreThanTheBufferHolds_KeepsEveryRow()
    {
        var csv = new DriveCsv();
        var row = SimulatedDrive.Fill(new DriveRow());

        Enumerable.Range(0, 2000).ToList().ForEach(i => csv.WriteRow(row, i));

        Text(csv).Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(2000)
            .And.OnlyContain(line => line.Split(',').Length == DriveColumns.All.Count);
    }

    private static string Text(DriveCsv csv) => Encoding.UTF8.GetString(csv.Buffer, 0, csv.Length);
}
