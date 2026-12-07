using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.GameConfig;

public class UnitOptionsTests
{
    // The Regional settings lines of the owner's ATS profile (1.62), as the game writes them.
    private const string AtsProfile =
        "uset g_mpg \"0\"\r\n" +
        "uset g_gallon \"1\"\r\n" +
        "uset g_psi \"1\"\r\n" +
        "uset g_fahrenheit \"1\"\r\n" +
        "uset g_pounds \"lb_short\"\r\n" +
        "uset g_mph \"1\"\r\n" +
        "uset g_currency \"0\"\r\n";

    [Fact]
    public void ReadUnits_AtsProfile_ReadsEveryUnit() =>
        ProfileConfig.ReadUnits(AtsProfile).Should().Be(
            new UnitOptions(true, WeightUnit.ShortTons, true, true, VolumeUnit.UsGallons, ConsumptionUnit.Default, 0));

    [Fact]
    public void ReadUnits_NoUnitKeys_ReturnsNull() =>
        ProfileConfig.ReadUnits("uset g_automatic_high_beams \"1\"\n").Should().BeNull();

    [Fact]
    public void ReadUnits_OnlySomeKeys_RestTakeEuropePreset() =>
        ProfileConfig.ReadUnits("uset g_mph \"1\"\n").Should().Be(UnitOptions.Europe with { Miles = true });

    [Theory]
    [InlineData("kg", WeightUnit.Tonnes)]
    [InlineData("lb", WeightUnit.LongTons)]
    [InlineData("lb_short", WeightUnit.ShortTons)]
    [InlineData("lb_only", WeightUnit.Pounds)]
    [InlineData("stone", WeightUnit.Tonnes)]
    public void ReadUnits_Pounds_MapsGameValues(
        string value,
        WeightUnit expected) =>
        ProfileConfig.ReadUnits($"uset g_pounds \"{value}\"\n")!.Weight.Should().Be(expected);

    [Theory]
    [InlineData("0", VolumeUnit.Litres)]
    [InlineData("1", VolumeUnit.UsGallons)]
    [InlineData("2", VolumeUnit.ImperialGallons)]
    [InlineData("9", VolumeUnit.Litres)]
    public void ReadUnits_Gallon_MapsGameValues(
        string value,
        VolumeUnit expected) =>
        ProfileConfig.ReadUnits($"uset g_gallon \"{value}\"\n")!.Volume.Should().Be(expected);

    [Theory]
    [InlineData("0", ConsumptionUnit.Default)]
    [InlineData("1", ConsumptionUnit.MpgUs)]
    [InlineData("2", ConsumptionUnit.MpgImperial)]
    [InlineData("3", ConsumptionUnit.KmPerLitre)]
    public void ReadUnits_Mpg_MapsGameValues(
        string value,
        ConsumptionUnit expected) =>
        ProfileConfig.ReadUnits($"uset g_mpg \"{value}\"\n")!.Consumption.Should().Be(expected);

    [Theory]
    [InlineData("5", 5)]
    [InlineData("", 0)]
    [InlineData("-1", 0)]
    [InlineData("x", 0)]
    public void ReadUnits_Currency_ParsesIndex(
        string value,
        int expected) =>
        ProfileConfig.ReadUnits($"uset g_currency \"{value}\"\n")!.Currency.Should().Be(expected);

    [Fact]
    public void Uk_Ets2_UsesPoundSterling() =>
        Currencies.Find(TruckGame.Ets2, UnitOptions.Uk(TruckGame.Ets2).Currency).Code.Should().Be("GBP");

    [Fact]
    public void Uk_Ats_KeepsDollars() =>
        Currencies.Find(TruckGame.Ats, UnitOptions.Uk(TruckGame.Ats).Currency).Code.Should().Be("USD");

    [Theory]
    [InlineData(UnitsMode.Europe)]
    [InlineData(UnitsMode.Uk)]
    [InlineData(UnitsMode.Usa)]
    public void Resolve_Preset_IgnoresProfile(UnitsMode mode)
    {
        var (_, fromGame) = UnitsSetting.Resolve(mode, UnitOptions.Usa, TruckGame.Ets2);

        fromGame.Should().BeFalse();
    }

    [Fact]
    public void Resolve_AutoDetect_UsesProfile() =>
        UnitsSetting.Resolve(UnitsMode.AutoDetect, UnitOptions.Usa, TruckGame.Ats).Should().Be((UnitOptions.Usa, true));

    [Fact]
    public void Resolve_AutoDetectUnknown_IsEurope() =>
        UnitsSetting.Resolve(UnitsMode.AutoDetect, null, TruckGame.Ats).Should().Be((UnitOptions.Europe, false));
}

public class CurrenciesTests
{
    [Theory]
    [InlineData(TruckGame.Ets2, 0, "EUR")]
    [InlineData(TruckGame.Ets2, 2, "CZK")]
    [InlineData(TruckGame.Ets2, 17, "ISK")]
    [InlineData(TruckGame.Ats, 0, "USD")]
    [InlineData(TruckGame.Ats, 3, "EUR")]
    public void Find_Index_ReturnsGameCurrency(
        TruckGame game,
        int index,
        string code) =>
        Currencies.Find(game, index).Code.Should().Be(code);

    [Theory]
    [InlineData(TruckGame.Ets2, 18, "EUR")]
    [InlineData(TruckGame.Ats, 4, "USD")]
    [InlineData(TruckGame.Ats, -1, "USD")]
    public void Find_OutOfRange_ReturnsNative(
        TruckGame game,
        int index,
        string code) =>
        Currencies.Find(game, index).Code.Should().Be(code);

    [Theory]
    [InlineData(TruckGame.Ets2)]
    [InlineData(TruckGame.Ats)]
    public void For_NativeFirstAtRatioOne(TruckGame game) =>
        Currencies.For(game)[0].Ratio.Should().Be(1);
}
