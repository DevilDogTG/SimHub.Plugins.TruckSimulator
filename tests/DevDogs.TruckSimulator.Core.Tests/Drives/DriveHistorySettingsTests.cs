using DevDogs.TruckSimulator.Core;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveHistorySettingsTests
{
    [Fact]
    public void DriveHistoryEnabled_NewSettings_IsOff()
    {
        var settings = new PluginSettings();

        settings.DriveHistoryEnabled.Should().BeFalse();
        settings.DriveHistoryFolder.Should().BeEmpty();
    }

    [Fact]
    public void DriveHistoryEnabled_SettingsOfAnOlderVersion_IsOff()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>("""{ "WearWarningLevel": 30 }""");

        settings!.DriveHistoryEnabled.Should().BeFalse(); // not null: the text is an object
        settings.WearWarningLevel.Should().Be(30);
    }
}
