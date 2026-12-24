using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveBlocksTests
{
    private static readonly byte[] First = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0.05,ETS2,72.4\n", 500)));
    private static readonly byte[] Second = Encoding.UTF8.GetBytes("last,line\n");

    [Fact]
    public void Write_TwoBlocks_AnyGzipReaderSeesOneFile()
    {
        using var file = TwoBlocks();

        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var all = new MemoryStream();
        gzip.CopyTo(all);

        all.ToArray().Should().Equal([.. First, .. Second]);
    }

    [Fact]
    public void Read_WholeFile_GivesEachBlockThenNull()
    {
        using var file = TwoBlocks();

        DriveBlocks.Read(file).Should().Equal(First);
        DriveBlocks.Read(file).Should().Equal(Second);
        DriveBlocks.Read(file).Should().BeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(20)]
    public void Read_CutInTheLastBlock_GivesTheWholeOnesOnly(int missing)
    {
        using var file = TwoBlocks();
        file.SetLength(file.Length - missing);

        DriveBlocks.Read(file).Should().Equal(First);
        DriveBlocks.Read(file).Should().BeNull();
    }

    [Fact]
    public void Read_DamagedBlock_IsNotTaken()
    {
        using var file = TwoBlocks();
        file.GetBuffer()[DriveBlocks.HeaderLength + 5] ^= 0xFF;

        DriveBlocks.Read(file).Should().BeNull();
    }

    [Fact]
    public void Read_AnotherProgramsGzip_IsNotTaken()
    {
        using var file = new MemoryStream();
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(First);
        }

        file.Position = 0;

        DriveBlocks.Read(file).Should().BeNull();
    }

    [Fact]
    public void Write_Nothing_WritesNoBlock()
    {
        using var file = new MemoryStream();

        DriveBlocks.Write(file, First, 0);

        file.Length.Should().Be(0);
    }

    private static MemoryStream TwoBlocks()
    {
        var file = new MemoryStream();
        DriveBlocks.Write(file, First, First.Length);
        DriveBlocks.Write(file, Second, Second.Length);
        file.Position = 0;
        return file;
    }
}
