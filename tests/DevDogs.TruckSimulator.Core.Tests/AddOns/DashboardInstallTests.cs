using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Tests.Updates;
using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.AddOns.DashboardTestData;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.AddOns;

public class DashboardInstallTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 14, 5, 9, DateTimeKind.Local);

    private static IReadOnlyList<PackageFile> Files(string version) => DashboardInstall.Read(Package(version), Product, SemVer(version));

    [Fact]
    public void Presence_NoFolder_IsMissing()
    {
        using var simHub = SimHub();

        DashboardInstall.Presence(Templates(simHub), Product).Should().Be(DashboardPresence.Missing);
    }

    [Fact]
    public void Presence_Installed_ReadsTheMetadataVersion()
    {
        using var simHub = SimHub();
        Install(simHub, "2.4.0");

        var presence = DashboardInstall.Presence(Templates(simHub), Product);

        presence.Kind.Should().Be(DashboardPresenceKind.Installed);
        presence.Version!.ToString().Should().Be("2.4.0");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("two")]
    public void Presence_NoUsableVersion_IsInstalledWithoutVersion(string? version)
    {
        using var simHub = SimHub();
        Install(simHub, version);

        var presence = DashboardInstall.Presence(Templates(simHub), Product);

        presence.Should().Be(new DashboardPresence(DashboardPresenceKind.Installed, null));
    }

    [Fact]
    public void Presence_Junction_IsLinked()
    {
        using var simHub = SimHub();
        using var source = new TempFolder();
        File.WriteAllBytes(Path.Combine(source.Path, "Trucker Information.djson.metadata"), Metadata("2.4.0"));
        Junction(Installed(simHub), source.Path);

        var presence = DashboardInstall.Presence(Templates(simHub), Product);

        presence.Kind.Should().Be(DashboardPresenceKind.Linked);
        presence.Version!.ToString().Should().Be("2.4.0");
        Directory.Delete(Installed(simHub)); // the junction only
    }

    [Fact]
    public void ReadVersion_WithByteOrderMark_IsRead()
    {
        DashboardInstall.ReadVersion("\uFEFF{ \"DashboardVersion\": \"2.5.0-dev.1\" }")!.ToString().Should().Be("2.5.0-dev.1");
        DashboardInstall.ReadVersion("not json").Should().BeNull();
        DashboardInstall.ReadVersion("{ \"DashboardVersion\": 2 }").Should().BeNull();
    }

    [Fact]
    public void Read_Package_ReturnsPathsInsideTheFolder()
    {
        Files("2.4.0").Select(f => f.Name).Should().Equal(
            "Trucker Information.djson",
            "Trucker Information.djson.metadata",
            "Trucker Information.djson.png",
            "_SHFonts/Orbitron-Bold.ttf",
            "_SHFonts/DS-DIGI.TTF",
            "JavascriptExtensions/sample.js");
    }

    [Theory]
    [InlineData("Other/file.txt", "*outside*")]
    [InlineData("Trucker Information.djson", "*outside*")]
    [InlineData("Trucker Information/../evil.dll", "*plain*")]
    [InlineData("Trucker Information/sub/./x.js", "*plain*")]
    [InlineData("Trucker Information/C:/x.js", "*plain*")]
    [InlineData("Trucker Information/a//b.js", "*plain*")]
    [InlineData("Trucker Information/name. ", "*plain*")]
    public void Read_EntryOutsideOrNotPlain_IsRefused(string entry, string message)
    {
        var package = Package("2.4.0", (entry, Encoding.UTF8.GetBytes("x")));

        FluentActions.Invoking(() => DashboardInstall.Read(package, Product, SemVer("2.4.0")))
            .Should().Throw<UpdateException>().WithMessage(message);
    }

    [Fact]
    public void Read_SameFileTwice_IsRefused()
    {
        var package = Package("2.4.0", (Root + "trucker information.djson.png", Encoding.UTF8.GetBytes("again")));

        FluentActions.Invoking(() => DashboardInstall.Read(package, Product, SemVer("2.4.0")))
            .Should().Throw<UpdateException>().WithMessage("*twice*");
    }

    [Theory]
    [InlineData("Trucker Information.djson")]
    [InlineData("Trucker Information.djson.metadata")]
    public void Read_WithoutARequiredFile_IsRefused(string missing)
    {
        var package = Without(
            Zip(
                (Root + "Trucker Information.djson", Encoding.UTF8.GetBytes("djson")),
                (Root + "Trucker Information.djson.metadata", Metadata("2.4.0"))),
            Root + missing);

        FluentActions.Invoking(() => DashboardInstall.Read(package, Product, SemVer("2.4.0")))
            .Should().Throw<UpdateException>().WithMessage($"*no {missing}");
    }

    [Fact]
    public void Read_OtherVersionThanTheChannel_IsRefused()
    {
        FluentActions.Invoking(() => DashboardInstall.Read(Package("2.4.0"), Product, SemVer("2.5.0")))
            .Should().Throw<UpdateException>().WithMessage("*version 2.4.0, the update channel says 2.5.0");
    }

    [Fact]
    public void Read_Damaged_IsRefused()
    {
        FluentActions.Invoking(() => DashboardInstall.Read([1, 2, 3, 4], Product, SemVer("2.4.0")))
            .Should().Throw<UpdateException>().WithMessage("*damaged*");
    }

    [Fact]
    public void Install_Fresh_PutsTheFolderAndAddsItsFonts()
    {
        using var simHub = SimHub();

        var result = DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7);

        File.ReadAllText(Path.Combine(Installed(simHub), "Trucker Information.djson")).Should().Be("djson 2.4.0");
        File.ReadAllText(Path.Combine(Installed(simHub), "JavascriptExtensions", "sample.js")).Should().Be("js");
        DashboardInstall.Presence(Templates(simHub), Product).Version!.ToString().Should().Be("2.4.0");
        result.Backup.Should().BeNull();
        result.FontsAdded.Should().Equal("Orbitron-Bold.ttf", "DS-DIGI.TTF");
        result.FontsError.Should().BeNull();
        File.ReadAllText(Path.Combine(Fonts(simHub), "DS-DIGI.TTF")).Should().Be("font digi");
        Entries(Templates(simHub)).Should().Equal("Trucker Information");
    }

    [Fact]
    public void Install_Update_ReplacesTheFolderAndKeepsTheOldOneAsAZip()
    {
        using var simHub = SimHub();
        Install(simHub, "2.3.0");

        var result = DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7);

        File.Exists(Path.Combine(Installed(simHub), "old-only.txt")).Should().BeFalse();
        DashboardInstall.Presence(Templates(simHub), Product).Version!.ToString().Should().Be("2.4.0");
        result.Backup.Should().Be(Path.Combine(Templates(simHub), "Trucker Information_20261210_140509.zip"));
        using (var backup = ZipFile.OpenRead(result.Backup!))
        {
            // SimHub's own backups hold the files at the zip's root
            backup.Entries.Select(e => e.FullName).Should().BeEquivalentTo("Trucker Information.djson", "old-only.txt", "Trucker Information.djson.metadata");
        }

        Entries(Templates(simHub))
            .Should().BeEquivalentTo("Trucker Information", "Trucker Information_20261210_140509.zip");
    }

    [Fact]
    public void Install_TwiceInOneSecond_KeepsBothBackups()
    {
        using var simHub = SimHub();
        Install(simHub, "2.3.0");

        DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7);
        var second = DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 8);

        Path.GetFileName(second.Backup).Should().Be("Trucker Information_20261210_140509_2.zip");
    }

    [Fact]
    public void Install_FontSimHubHasAlready_IsNotReplaced()
    {
        using var simHub = SimHub();
        Directory.CreateDirectory(Fonts(simHub));
        File.WriteAllText(Path.Combine(Fonts(simHub), "orbitron-bold.ttf"), "mine");

        var result = DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7);

        result.FontsAdded.Should().Equal("DS-DIGI.TTF");
        File.ReadAllText(Path.Combine(Fonts(simHub), "orbitron-bold.ttf")).Should().Be("mine");
    }

    [Fact]
    public void Install_LinkedFolder_IsRefusedAndTheLinkedFolderUntouched()
    {
        using var simHub = SimHub();
        using var source = new TempFolder();
        File.WriteAllText(Path.Combine(source.Path, "Trucker Information.djson"), "repo");
        Junction(Installed(simHub), source.Path);

        FluentActions.Invoking(() => DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7))
            .Should().Throw<UpdateException>().WithMessage("*links to another folder*");

        source.Names().Should().Equal("Trucker Information.djson");
        File.ReadAllText(Path.Combine(source.Path, "Trucker Information.djson")).Should().Be("repo");
        Entries(Templates(simHub)).Should().Equal("Trucker Information");
        Directory.Delete(Installed(simHub));
    }

    [Fact]
    public void Install_NoDashTemplates_IsRefused()
    {
        using var simHub = new TempFolder();

        FluentActions.Invoking(() => DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7))
            .Should().Throw<UpdateException>().WithMessage("*was not found");
    }

    [Fact]
    public void Install_InstalledFileInUse_LeavesTheInstalledDashboardAsItWas()
    {
        using var simHub = SimHub();
        Install(simHub, "2.3.0");

        using (File.Open(Path.Combine(Installed(simHub), "old-only.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            FluentActions.Invoking(() => DashboardInstall.Install(Templates(simHub), Fonts(simHub), Product, Files("2.4.0"), Now, 7))
                .Should().Throw<UpdateException>().WithMessage("*could not replace the installed dashboard*");
        }

        DashboardInstall.Presence(Templates(simHub), Product).Version!.ToString().Should().Be("2.3.0");
        File.Exists(Path.Combine(Installed(simHub), "old-only.txt")).Should().BeTrue();
        Entries(Templates(simHub)).Should().Equal("Trucker Information");
        Directory.Exists(Fonts(simHub)).Should().BeFalse();
    }

    [Fact]
    public void RemoveLeftovers_DeletesOnlyThisDashboardsTemporaryFolders()
    {
        using var simHub = SimHub();
        foreach (var name in new[] { "Trucker Information.1.update-new", "Trucker Information.22.update-old", "Trucker Information.x.update-old", "Other.1.update-new", "Trucker Information" })
        {
            Directory.CreateDirectory(Path.Combine(Templates(simHub), name, "sub"));
        }

        DashboardInstall.RemoveLeftovers(Templates(simHub), Product).Should().Be(2);

        Directory.EnumerateDirectories(Templates(simHub)).Select(p => Path.GetFileName(p))
            .Should().BeEquivalentTo("Trucker Information.x.update-old", "Other.1.update-new", "Trucker Information");
    }

    private static IEnumerable<string> Entries(string folder) =>
        Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p));

    private static byte[] Without(byte[] zip, string entry)
    {
        using var stream = new MemoryStream();
        stream.Write(zip, 0, zip.Length);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.GetEntry(entry)!.Delete();
        }

        return stream.ToArray();
    }
}
