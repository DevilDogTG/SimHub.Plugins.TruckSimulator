using System.Text;
using DevDogs.TruckSimulator.GameData.Archives;
using DevDogs.TruckSimulator.GameData.Files;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

public class CityHashTests
{
    // Values from the owner's CityHash v1.0.3 port in Navigation Dash, checked against the game's archives ("def" and
    // "def/company.sii" are in def.scs's entry table under these hashes).
    [Theory]
    [InlineData("", 0x9ae16a3b2f90404fUL)]
    [InlineData("a", 0x2420662cd003acfaUL)]
    [InlineData("def", 0x2c6f469efb31c45aUL)]
    [InlineData("abcd", 0xf75a3b8a1499428dUL)]
    [InlineData("def/city.sii", 0x9a5cb1ebaac98229UL)]
    [InlineData("def/company.sii", 0x47fd59dbc5057bc5UL)]
    [InlineData("material/ui/company", 0x92a42f6dbd05a0c3UL)]
    [InlineData("material/ui/company/small/acc.tobj", 0xd4f89c9af3da1c2cUL)]
    [InlineData("model2/building/albania/some_long_folder/name_of_a_model_lod1.pmg", 0x97e9ac6b03495586UL)]
    [InlineData("1234def/company.sii", 0x04f57721040aad57UL)]
    public void Hash64_Paths_HashAsTheGameDoes(string path, ulong expected)
    {
        CityHash.Hash64(path).Should().Be(expected);
    }

    [Fact]
    public void Hash64_LongInput_UsesTheLongPath()
    {
        CityHash.Hash64(new string('x', 130)).Should().Be(0xfa5725a8f2b2ca51UL);
    }
}

public sealed class HashFsV2ArchiveTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ddtruck-hashfs-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData((ushort)0)]
    [InlineData((ushort)1234)]
    public void ReadFile_StoredAndZlibFiles_ReturnsTheirBytes(ushort salt)
    {
        var path = Archive("a.scs", salt, ("def/world/sign.sii", Text("sign"), true), ("version.sii", Text("v"), false));
        using var archive = HashFsV2Archive.Open(path);

        archive.ReadFile("def/world/sign.sii").Should().Equal(Text("sign"));
        archive.ReadFile("/version.sii").Should().Equal(Text("v"));
        archive.FileExists("def/world/sign.sii").Should().BeTrue();
        archive.ReadFile("def/world/model.sii").Should().BeNull();
        archive.FileExists("def/world").Should().BeFalse("a folder is not a file");
    }

    [Fact]
    public void ListFiles_Folder_ListsItsFilesNotItsSubFolders()
    {
        var path = Archive("a.scs", 0, ("map/europe/sec+0000+0000.base", Text("b"), true), ("map/europe/sec+0000+0000.aux", Text("a"), true), ("map/europe.mbd", Text("m"), true));
        using var archive = HashFsV2Archive.Open(path);

        archive.ListFiles("map/europe").Should().Equal("sec+0000+0000.aux", "sec+0000+0000.base");
        archive.ListFiles("map").Should().Equal("europe.mbd");
        archive.ListFiles("def").Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadFileStart_LargeFile_ReturnsOnlyItsStart(bool zlib)
    {
        // Random bytes barely compress, so a zlib read needs more than one round of compressed bytes.
        var data = new byte[100_000];
        new Random(7).NextBytes(data);
        var path = Archive("a.scs", 0, ("model/x.pmg", data, zlib));
        using var archive = HashFsV2Archive.Open(path);

        archive.ReadFileStart("model/x.pmg", 16_384).Should().Equal(data.Take(16_384));
    }

    [Fact]
    public void ReadFileStart_FileShorterThanAsked_ReturnsTheWholeFile()
    {
        var path = Archive("a.scs", 0, ("model/x.pmg", Text("short"), true));
        using var archive = HashFsV2Archive.Open(path);

        archive.ReadFileStart("model/x.pmg", 16_384).Should().Equal(Text("short"));
        archive.ReadFileStart("model/y.pmg", 16_384).Should().BeNull();
    }

    [Fact]
    public void Open_NotHashFs_Throws()
    {
        var path = Path.Combine(_folder.FullName, "zip.scs");
        File.WriteAllBytes(path, Text("PK\u0003\u0004 and more bytes than a header needs........................"));

        var open = () => HashFsV2Archive.Open(path);

        open.Should().Throw<InvalidDataException>().WithMessage("*not a HashFS archive*");
    }

    [Fact]
    public void ArchiveGameFiles_TwoArchives_LaterNameWinsAndListingsMerge()
    {
        Archive("base.scs", 0, ("def/world/sign.sii", Text("base"), true), ("map/europe/sec+0000+0000.base", Text("b"), true));
        Archive("dlc_east.scs", 0, ("def/world/sign.sii", Text("dlc"), true), ("map/europe/sec+0001+0000.base", Text("e"), false));

        using var files = new ArchiveGameFiles(_folder.FullName);

        files.Archives.Should().Equal("base.scs", "dlc_east.scs");
        files.Read("def/world/sign.sii").Should().Equal(Text("dlc"));
        files.ReadStart("def/world/sign.sii", 2).Should().Equal(Text("dl"));
        files.Files("map/europe").Should().Equal("sec+0000+0000.base", "sec+0001+0000.base");
        files.Files("map/usa").Should().BeEmpty();
    }

    [Fact]
    public void ArchiveGameFiles_ZipOrHashFsV1Scs_IsLeftOutAndNamed()
    {
        Archive("base.scs", 0, ("def/world/sign.sii", Text("base"), true));
        File.WriteAllBytes(Path.Combine(_folder.FullName, "a_mod.scs"), Text("PK\u0003\u0004 a zip mod put in the game folder........................"));
        File.WriteAllBytes(Path.Combine(_folder.FullName, "old_mod.scs"), [.. Text("SCS#"), 1, 0, .. new byte[60]]);
        File.WriteAllBytes(Path.Combine(_folder.FullName, "empty.scs"), []);

        using var files = new ArchiveGameFiles(_folder.FullName);

        files.Archives.Should().Equal("base.scs");
        files.Skipped.Should().Equal("a_mod.scs", "empty.scs", "old_mod.scs");
        files.Read("def/world/sign.sii").Should().Equal(Text("base"));
        HashFsV2Archive.IsHashFsV2(Path.Combine(_folder.FullName, "base.scs")).Should().BeTrue();
    }

    [Fact]
    public void ArchiveGameFiles_DamagedHashFsV2_StillFails()
    {
        File.WriteAllBytes(Path.Combine(_folder.FullName, "base.scs"), [.. Text("SCS#"), 2, 0, .. Text("XX")]);

        var open = () => new ArchiveGameFiles(_folder.FullName);

        open.Should().Throw<Exception>("a game archive that cannot be read is not skipped")
            .Which.Should().Match<Exception>(e => e is IOException || e is InvalidDataException);
    }

    [Fact]
    public void InstalledGame_Read_ReadsTheGameAndVersionFromVersionScs()
    {
        Archive("version.scs", 0, ("version.sii", Text("SiiNunit\n{\nfs_pack_set : _nameless.2d74.4ec0 {\n application: eut2\n version: \"1.62.3.3\"\n platforms: 1\n}\n}\n"), true));

        var game = InstalledGame.Read(_folder.FullName);

        game.Should().Be(new InstalledGame(_folder.FullName, "ets2", "1.62.3.3"));
        game.MapFolder.Should().Be("map/europe");
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    private string Archive(string name, ushort salt, params (string Path, byte[] Data, bool Zlib)[] files)
    {
        var path = Path.Combine(_folder.FullName, name);
        HashFsV2Writer.Write(path, files.ToDictionary(f => f.Path, f => (f.Data, f.Zlib)), salt);
        return path;
    }
}

public sealed class GameFilesTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ddtruck-gamefiles-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void FolderGameFiles_ReadsFilesTheirStartAndListings()
    {
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "def", "world", "sub"));
        File.WriteAllText(Path.Combine(_folder.FullName, "def", "world", "sign.sii"), "sign units");
        File.WriteAllText(Path.Combine(_folder.FullName, "def", "world", "model.sii"), "model units");
        using var files = new FolderGameFiles(_folder.FullName);

        files.Read("def/world/sign.sii").Should().Equal(Encoding.UTF8.GetBytes("sign units"));
        files.ReadStart("def/world/sign.sii", 4).Should().Equal(Encoding.UTF8.GetBytes("sign"));
        files.ReadStart("def/world/sign.sii", 100).Should().Equal(Encoding.UTF8.GetBytes("sign units"));
        files.Read("def/world/none.sii").Should().BeNull();
        files.ReadStart("def/world/none.sii", 4).Should().BeNull();
        files.Files("def/world").Should().Equal("model.sii", "sign.sii");
        files.Files("map/europe").Should().BeEmpty();
    }

    [Theory]
    [InlineData("fs_pack_set : _nameless.1 {\n application: ats\n version: \"1.62.2.2\"\n}", "ats", "1.62.2.2")]
    [InlineData("fs_pack_set : _nameless.1 {\n application: \"eut2\"\n version: \"1.62.3.3\"\n}", "ets2", "1.62.3.3")]
    public void InstalledGame_Parse_ReadsGameAndVersion(string sii, string game, string version)
    {
        InstalledGame.Parse("folder", sii).Should().Be(new InstalledGame("folder", game, version));
    }

    [Theory]
    [InlineData("fs_pack_set : _nameless.1 {\n application: other\n version: \"1.0\"\n}")]
    [InlineData("fs_pack_set : _nameless.1 {\n application: ats\n}")]
    [InlineData("SiiNunit { }")]
    public void InstalledGame_Parse_NotAGameVersion_IsNull(string sii)
    {
        InstalledGame.Parse("folder", sii).Should().BeNull();
    }

    [Fact]
    public void InstalledGame_Read_FolderWithoutVersionScs_Throws()
    {
        var read = () => InstalledGame.Read(_folder.FullName);

        read.Should().Throw<FileNotFoundException>().WithMessage("*not an ETS2 or ATS folder*");
    }
}
