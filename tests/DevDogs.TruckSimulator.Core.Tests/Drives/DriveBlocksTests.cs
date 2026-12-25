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
    public void Read_AnyOneBitFlipped_TakesOnlyWhatOtherReadersReadToTheEnd()
    {
        // The bits that say where the compressed data ends are in no checksum: with one wrong, the data is right, and another
        // reader still goes on into the checksum and stops there. Bits that only fill the last byte are of no use to anybody.
        byte[] all = [.. First, .. Second];
        var file = TwoBlocks().ToArray();
        DriveBlocks.Read(new MemoryStream(file)).Should().Equal(First);
        var length = (int)BitConverter.ToUInt32(file, 16);
        var wrong = new List<int>();

        for (var bit = 0; bit < length * 8; bit++)
        {
            file[bit / 8] ^= (byte)(1 << (bit % 8));
            if (DriveBlocks.Read(new MemoryStream(file)) is { } data && !(data.SequenceEqual(First) && IsReadAs(file, all)))
            {
                wrong.Add(bit);
            }

            file[bit / 8] ^= (byte)(1 << (bit % 8));
        }

        wrong.Should().BeEmpty();
    }

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    public void Read_LastBlockEndsInZeros_IsNotTaken(int zeros)
    {
        // What a power cut leaves: the file has its new length, but its end never reached the disk.
        using var file = TwoBlocks();
        Array.Clear(file.GetBuffer(), (int)file.Length - zeros, zeros);

        DriveBlocks.Read(file).Should().Equal(First);
        DriveBlocks.Read(file).Should().BeNull();
    }

    [Theory]
    [InlineData(0x00FFFFFF)]
    [InlineData(0x1FFFFFFF)]
    [InlineData(0x7FFFFFFF)]
    public void Read_LengthNoBlockHas_IsRefusedWithoutTheMemoryForIt(int length)
    {
        using var file = TwoBlocks();
        DriveBlocks.Read(file);
        BitConverter.TryWriteBytes(file.GetBuffer().AsSpan((int)file.Length - 4), length);
        var before = GC.GetAllocatedBytesForCurrentThread();

        DriveBlocks.Read(file).Should().BeNull();

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(32 * 1024 * 1024);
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

    [Theory]
    [InlineData(0)]
    [InlineData(65_526)]
    [InlineData(200_000)]
    public void Find_PastDamage_GivesTheNextWholeBlock(int damage)
    {
        // 65,526 bytes put the header across two of the parts the file is read in.
        using var file = new MemoryStream();
        file.Write(new byte[damage]);
        DriveBlocks.Write(file, Second, Second.Length);

        DriveBlocks.Find(file, 0).Should().Be(damage);
        DriveBlocks.Find(file, damage + 1).Should().Be(-1);
    }

    [Fact]
    public void Write_Nothing_WritesNoBlock()
    {
        using var file = new MemoryStream();

        DriveBlocks.Write(file, First, 0);

        file.Length.Should().Be(0);
    }

    private static bool IsReadAs(
        byte[] file,
        byte[] expected)
    {
        try
        {
            using var gzip = new GZipStream(new MemoryStream(file), CompressionMode.Decompress);
            using var all = new MemoryStream();
            gzip.CopyTo(all);
            return all.ToArray().SequenceEqual(expected);
        }
        catch (InvalidDataException)
        {
            return false;
        }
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
