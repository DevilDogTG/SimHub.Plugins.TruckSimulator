using DevDogs.TruckSimulator.Core.Updates;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

public class PluginFileSwapTests
{
    private const long Stamp = 638_000_000_000_000_000;

    [Fact]
    public void Install_ReplacesEveryFileAndKeepsTheOldOnesRenamed()
    {
        using var folder = PluginFolder();

        PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        foreach (var name in UpdatePackage.AllowedFiles)
        {
            folder.Read(name).Should().Be("new " + name);
            folder.Read($"{name}.{Stamp}.update-old").Should().Be("old " + name);
        }

        folder.Names().Should().NotContain(n => n.EndsWith(".update-new", StringComparison.Ordinal));
    }

    [Fact]
    public void Install_FileNotThereBefore_IsAdded()
    {
        using var folder = PluginFolder();
        File.Delete(Path.Combine(folder.Path, "DevDogs.TruckSimulator.INSTALL.txt"));

        PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        folder.Read("DevDogs.TruckSimulator.INSTALL.txt").Should().Be("new DevDogs.TruckSimulator.INSTALL.txt");
        folder.Names().Should().NotContain($"DevDogs.TruckSimulator.INSTALL.txt.{Stamp}.update-old");
    }

    [Fact]
    public void Install_FirstReleaseWithTheDataBuilder_AddsItNextToTheOtherFiles()
    {
        using var folder = PluginFolder();
        File.Delete(Path.Combine(folder.Path, UpdatePackage.DataBuilder));
        var zip = Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll, UpdatePackage.DataBuilder);

        PluginFileSwap.Install(folder.Path, UpdatePackage.Read(zip), Stamp);

        folder.Read(UpdatePackage.DataBuilder).Should().Be("new " + UpdatePackage.DataBuilder);
        folder.Read(UpdatePackage.PluginDll).Should().Be("new " + UpdatePackage.PluginDll);
        folder.Names().Should().NotContain($"{UpdatePackage.DataBuilder}.{Stamp}.update-old");
    }

    [Fact]
    public void Install_FolderWithoutThePlugin_ThrowsAndWritesNothing()
    {
        using var folder = new TempFolder();

        var install = () => PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        install.Should().Throw<UpdateException>().WithMessage("the plugin's files are not in *");
        folder.Names().Should().BeEmpty();
    }

    [Fact]
    public void Install_FailureWhileSwapping_PutsTheFolderBack()
    {
        using var folder = PluginFolder();
        var before = folder.Names();
        // A folder where the Core DLL's old copy should go makes its rename fail after the plugin DLL was swapped.
        var blocker = $"{UpdatePackage.CoreDll}.{Stamp}.update-old";
        Directory.CreateDirectory(Path.Combine(folder.Path, blocker));
        var files = UpdatePackage.Read(Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll));

        var install = () => PluginFileSwap.Install(folder.Path, files, Stamp);

        install.Should().Throw<UpdateException>().WithMessage("could not write to *");
        folder.Names().Should().BeEquivalentTo(before.Append(blocker));
        foreach (var name in UpdatePackage.AllowedFiles)
        {
            folder.Read(name).Should().Be("old " + name);
        }
    }

    [Fact]
    public void Install_FailureWhileWriting_LeavesNoNewFiles()
    {
        using var folder = PluginFolder();
        var before = folder.Names();
        var blocker = $"{UpdatePackage.CoreDll}.{Stamp}.update-new";
        Directory.CreateDirectory(Path.Combine(folder.Path, blocker));

        var install = () => PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        install.Should().Throw<UpdateException>();
        folder.Names().Should().BeEquivalentTo(before.Append(blocker));
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public void RemoveLeftovers_DeletesOnlyThisPluginsUpdateFiles()
    {
        using var folder = PluginFolder();
        string[] leftovers =
        [
            $"DevDogs.TruckSimulator.dll.{Stamp}.update-old",
            $"DevDogs.TruckSimulator.Core.dll.{Stamp}.update-old",
            $"DevDogs.TruckSimulator.LICENSE.txt.{Stamp}.update-new",
        ];
        string[] kept =
        [
            $"DevDogs.TruckSimulator.NavigationDash.dll.{Stamp}.update-old",
            "DevDogs.TruckSimulator.dll.abc.update-old",
            "DevDogs.TruckSimulator.dll.old",
        ];
        foreach (var name in leftovers.Concat(kept))
        {
            File.WriteAllText(Path.Combine(folder.Path, name), "x");
        }

        var removed = PluginFileSwap.RemoveLeftovers(folder.Path);

        removed.Should().Be(leftovers.Length);
        folder.Names().Should().BeEquivalentTo(UpdatePackage.AllowedFiles.Concat(kept));
    }
}
