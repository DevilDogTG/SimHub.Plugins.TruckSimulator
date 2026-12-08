using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Tests;

public class SpeedMarginTests
{
    private static readonly PluginSettings _margins = new() { OverSpeedMarginKmh = 8, OverSpeedMarginMph = 3 };

    [Fact]
    public void Mph_ProfileInMiles_IsTheMphMargin() =>
        SpeedMargin.Mph(_margins, UnitOptions.Usa, TruckGame.Ats).Should().Be(3);

    [Fact]
    public void Mph_ProfileInKm_IsTheKmhMarginInMph() =>
        SpeedMargin.Mph(_margins, UnitOptions.Europe, TruckGame.Ets2).Should().BeApproximately(8 / 1.609344, 1e-9);

    [Fact]
    public void Mph_UnknownProfile_IsTheKmhMargin() =>
        SpeedMargin.Mph(_margins, null, TruckGame.Unknown).Should().BeApproximately(8 / 1.609344, 1e-9);

    [Theory]
    [InlineData(UnitsMode.Uk, 3.0)]
    [InlineData(UnitsMode.Usa, 3.0)]
    [InlineData(UnitsMode.Europe, 8 / 1.609344)]
    public void Mph_PresetWinsOverTheProfile(
        UnitsMode mode,
        double expected)
    {
        var settings = new PluginSettings { Units = mode, OverSpeedMarginKmh = 8, OverSpeedMarginMph = 3 };
        var profile = mode == UnitsMode.Europe ? UnitOptions.Usa : UnitOptions.Europe;

        SpeedMargin.Mph(settings, profile, TruckGame.Ets2).Should().BeApproximately(expected, 1e-9);
    }

    [Fact]
    public void NewSettings_DefaultTo5KmhAnd3Mph()
    {
        var settings = new PluginSettings();

        settings.OverSpeedMarginKmh.Should().Be(5);
        settings.OverSpeedMarginMph.Should().Be(3);
    }

    [Fact]
    public void SavedSingleMargin_LoadsAsTheMphMargin()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>("{\"OverSpeedMargin\":7}")!;

        settings.OverSpeedMarginMph.Should().Be(7);
        settings.OverSpeedMarginKmh.Should().Be(5);
    }

    [Fact]
    public void Save_KeepsTheOldKeyForTheMphMargin()
    {
        var json = JsonConvert.SerializeObject(new PluginSettings { OverSpeedMarginKmh = 6, OverSpeedMarginMph = 4 });

        json.Should().Contain("\"OverSpeedMargin\":4").And.Contain("\"OverSpeedMarginKmh\":6").And.NotContain("OverSpeedMarginMph");
    }
}
