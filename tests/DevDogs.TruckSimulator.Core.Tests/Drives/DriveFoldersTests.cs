using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveFoldersTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "history");

    [Theory]
    [InlineData("Test Driver", "Test Driver")]
    [InlineData("A/B\\C:D*E?F\"G<H>I|J", "A_B_C_D_E_F_G_H_I_J")]
    [InlineData("tab\there", "tab_here")]
    [InlineData("dots...", "dots")]
    [InlineData("  spaces  ", "spaces")]
    [InlineData("..", "_")]
    [InlineData(".", "_")]
    [InlineData("...", "_")]
    [InlineData("../../Windows", ".._.._Windows")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("com1", "_com1")]
    [InlineData("COM10", "COM10")]
    [InlineData("คนขับ 🚚", "คนขับ 🚚")]
    [InlineData("", "unknown")]
    [InlineData("   ", "unknown")]
    [InlineData(null, "unknown")]
    public void SafeName_OddProfileName_IsAPlainFolderName(
        string? name,
        string expected)
    {
        DriveFolders.SafeName(name).Should().Be(expected);
    }

    [Fact]
    public void SafeName_LongName_IsCutWithoutBreakingACharacter()
    {
        var name = new string('a', DriveFolders.MaxNameLength - 1) + "🚚🚚";

        DriveFolders.SafeName(name).Should().Be(new string('a', DriveFolders.MaxNameLength - 1));
    }

    [Fact]
    public void For_ProfileNamedLikeAPath_StaysInTheHistorysFolder()
    {
        var folder = DriveFolders.For(Root, TruckGame.Ats, @"..\..\..", "vehicle.example.longhaul");

        Path.GetFullPath(folder).Should().Be(Path.Combine(Root, "ATS", ".._.._", "vehicle.example.longhaul"));
    }

    [Fact]
    public void For_NoProfile_IsUnknown()
    {
        DriveFolders.For(Root, TruckGame.Ets2, null, "vehicle.example.longhaul")
            .Should().Be(Path.Combine(Root, "ETS2", "unknown", "vehicle.example.longhaul"));
    }

    [Theory]
    [InlineData("ETS2/p/t/20261224-183000Z.json", true)]
    [InlineData("ats/p/t/20261224-183000Z.json", true)]
    [InlineData("ETS2/p/t/20261224-183000Z.csv.gz", false)]
    [InlineData("ETS2/p/t/20261224-183000.json", false)]
    [InlineData("ETS2/p/t/notes.json", false)]
    [InlineData("ETS2/p/20261224-183000Z.json", false)]
    [InlineData("ETS2/p/t/deeper/20261224-183000Z.json", false)]
    [InlineData("OMSI/p/t/20261224-183000Z.json", false)]
    [InlineData("20261224-183000Z.json", false)]
    [InlineData("../ETS2/p/t/20261224-183000Z.json", false)]
    [InlineData("ETS2/p/../../../x/20261224-183000Z.json", false)]
    public void IsInfoPath_AnyPath_IsOnlyWhereTheRecorderWrites(
        string relative,
        bool expected)
    {
        DriveFolders.IsInfoPath(Root, Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar))).Should().Be(expected);
    }

    [Fact]
    public void IsInfoPath_FolderWithTheSameStart_IsAnotherFolder()
    {
        DriveFolders.IsInfoPath(Root, Path.Combine(Root + "2", "ETS2", "p", "t", "20261224-183000Z.json")).Should().BeFalse();
        DriveFolders.IsInfoPath("", Path.Combine(Root, "ETS2", "p", "t", "20261224-183000Z.json")).Should().BeFalse();
    }
}
