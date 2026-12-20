using DevDogs.TruckSimulator.Core.Steering;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class ForceFeedbackApplierTests
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(10);

    private readonly List<string> _log = [];
    private readonly FakeAzom _azom = new(ForceFeedbackValues.TruckDefaults());

    private ForceFeedbackApplier NewApplier(TimeSpan? settle = null) =>
        new(_azom, line => { lock (_log) { _log.Add(line); } }, settle ?? TimeSpan.Zero);

    private static void Settle(ForceFeedbackApplier applier) => applier.WaitIdle(_wait).Should().BeTrue();

    [Fact]
    public void Request_StepsCoarseThenFine()
    {
        var applier = NewApplier();

        applier.Request(new ForceFeedbackValues { Damper = 70 }, "car");
        Settle(applier);

        _azom["Damper"].Should().Be(70);
        _azom.Steps.Should().Equal("Damper++", "Damper++", "Damper++", "Damper+"); // 35 -> 45 -> 55 -> 65 -> 70
    }

    [Fact]
    public void Request_StepsDown()
    {
        var applier = NewApplier();

        applier.Request(new ForceFeedbackValues { NaturalInertia = 1250 }, "car");
        Settle(applier);

        _azom["NaturalInertia"].Should().Be(1250);
        _azom.Steps.Should().Equal("NaturalInertia--", "NaturalInertia-"); // 1500 -> 1300 -> 1250
    }

    [Fact]
    public void Request_GameEffects_SetsAllFourGains()
    {
        var applier = NewApplier();

        applier.Request(new ForceFeedbackValues { GameEffects = 80 }, "car");
        Settle(applier);

        new[] { "GameDamper", "GameFriction", "GameInertia", "GameSpring" }
            .Select(name => _azom[name]).Should().AllBeEquivalentTo(80);
    }

    [Fact]
    public void Request_OutOfRange_IsHeldToTheRange()
    {
        var applier = NewApplier();

        applier.Request(new ForceFeedbackValues { Spring = 150, NaturalInertia = 20 }, "car");
        Settle(applier);

        _azom["Spring"].Should().Be(100);
        _azom["NaturalInertia"].Should().Be(100);
    }

    [Fact]
    public void Request_OffTheStepGrid_StopsWithinAFineStep()
    {
        _azom["Damper"] = 33;
        var applier = NewApplier();

        applier.Request(new ForceFeedbackValues { Damper = 50 }, "car");
        Settle(applier);

        _azom["Damper"].Should().Be(48); // 33 -> 43 -> 48: AZOM's steps cannot reach 50 from 33
    }

    [Fact]
    public void Request_ALateBaseAnswerMovesASettingBack_ItIsSteppedAgain()
    {
        _azom.LateAnswerOnce.Add("Damper");
        var applier = NewApplier();

        applier.Request(ForceFeedbackValues.CarDefaults(), "car");
        Settle(applier);

        _azom.Holds(ForceFeedbackValues.CarDefaults()).Should().BeTrue();
        _log.Should().Contain(line => line.Contains("Damper was back at 45 and was stepped again to 50"));
    }

    [Fact]
    public void Request_NothingStepped_NoSecondRead()
    {
        var applier = NewApplier();

        applier.Request(ForceFeedbackValues.TruckDefaults(), "truck");
        Settle(applier);

        _log.Should().ContainSingle().Which.Should().Be("truck: force feedback as set already");
    }

    [Fact]
    public void Request_WithDelays_StillReachesTheSet()
    {
        _azom.LateAnswerOnce.Add("Damper");
        var applier = new ForceFeedbackApplier(
            _azom, line => { lock (_log) { _log.Add(line); } }, TimeSpan.Zero, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20));

        applier.Request(ForceFeedbackValues.CarDefaults(), "car");
        Settle(applier);

        _azom.Holds(ForceFeedbackValues.CarDefaults()).Should().BeTrue();
    }

    [Fact]
    public void Request_ANewerRequestDuringTheSteps_StopsThisOne()
    {
        var applier = new ForceFeedbackApplier(
            _azom, line => { lock (_log) { _log.Add(line); } }, TimeSpan.Zero, TimeSpan.FromMilliseconds(300), TimeSpan.Zero);

        applier.Request(new ForceFeedbackValues { Spring = 100 }, "car"); // ten steps, 300 ms apart
        Thread.Sleep(100);
        applier.Request(ForceFeedbackValues.TruckDefaults(), "truck");
        Settle(applier);

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
        _log.Should().Contain(line => line.StartsWith("car: force feedback stopped for a newer request", StringComparison.Ordinal));
    }

    [Fact]
    public void Request_AlreadySet_StepsNothing()
    {
        var applier = NewApplier();

        applier.Request(ForceFeedbackValues.TruckDefaults(), "truck");
        Settle(applier);

        _azom.Steps.Should().BeEmpty();
        _log.Should().Contain("truck: force feedback as set already");
        applier.Current.Should().Be(ForceFeedbackValues.TruckDefaults());
    }

    [Fact]
    public void Request_AStepThatDoesNothing_StopsAndSays()
    {
        _azom.Stuck.Add("Spring");
        var applier = NewApplier();

        applier.Request(ForceFeedbackValues.CarDefaults(), "car");
        Settle(applier);

        _azom.Steps.Count(step => step.StartsWith("Spring", StringComparison.Ordinal)).Should().Be(1);
        _azom["Damper"].Should().Be(50); // the others are still set
        _log.Should().Contain(line => line.Contains("Spring did not move from 0"));
    }

    [Fact]
    public void Request_UnsupportedSetting_IsLeftQuietly()
    {
        _azom.Unsupported.Add("NaturalInertia");
        var applier = NewApplier();

        applier.Request(new ForceFeedbackValues { NaturalInertia = 2000, Damper = 50 }, "car");
        Settle(applier);

        _azom.Steps.Should().NotContain(step => step.StartsWith("NaturalInertia", StringComparison.Ordinal));
        _azom["Damper"].Should().Be(50);
        _log.Should().NotContain(line => line.Contains("NaturalInertia"));
    }

    [Fact]
    public void Request_AzomNotThere_SetsNothingAndSaysOnce()
    {
        _azom.Available = false;
        var applier = NewApplier();

        applier.Request(ForceFeedbackValues.CarDefaults(), "car");
        Settle(applier);
        applier.Request(ForceFeedbackValues.TruckDefaults(), "truck");
        Settle(applier);

        _azom.Steps.Should().BeEmpty();
        applier.Current.Should().BeNull();
        _log.Should().ContainSingle(line => line.Contains("AZOM is not running or the wheel base is not connected"));
    }

    [Fact]
    public void Request_TheSetIsCopied()
    {
        var applier = NewApplier(TimeSpan.FromMilliseconds(200));
        var values = ForceFeedbackValues.CarDefaults();

        applier.Request(values, "car");
        values.Damper = 90; // edited on the page while the request waits
        Settle(applier);

        _azom["Damper"].Should().Be(50);
    }

    [Fact]
    public void Requests_WithinTheSettleTime_OnlyTheLastIsApplied()
    {
        var applier = NewApplier(TimeSpan.FromMilliseconds(300));

        applier.Request(new ForceFeedbackValues { Damper = 40 }, "typing");
        applier.Request(new ForceFeedbackValues { Damper = 45 }, "typing");
        applier.Request(new ForceFeedbackValues { Damper = 50 }, "typing");
        Settle(applier);

        _azom.Steps.Should().Equal("Damper++", "Damper+");
    }

    [Fact]
    public void Restore_NothingApplied_DoesNothing()
    {
        _azom.Set(ForceFeedbackValues.CarDefaults());
        var applier = NewApplier();

        applier.Restore(ForceFeedbackValues.TruckDefaults(), "game stopped");
        Settle(applier);

        _azom.Steps.Should().BeEmpty();
    }

    [Fact]
    public void Restore_AfterTheCarSet_PutsTheTruckSetBack()
    {
        var applier = NewApplier();
        applier.Request(ForceFeedbackValues.CarDefaults(), "car");
        Settle(applier);

        applier.Restore(ForceFeedbackValues.TruckDefaults(), "game stopped");
        Settle(applier);

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
    }

    [Fact]
    public void Close_AfterTheCarSet_PutsTheTruckSetBackAtOnce()
    {
        var applier = NewApplier();
        applier.Request(ForceFeedbackValues.CarDefaults(), "car");
        Settle(applier);

        applier.Close(ForceFeedbackValues.TruckDefaults(), "SimHub is closing");

        _azom.Holds(ForceFeedbackValues.TruckDefaults()).Should().BeTrue();
        _log.Should().Contain(line => line.StartsWith("SimHub is closing: force feedback Damper 50 -> 35", StringComparison.Ordinal));
    }

    [Fact]
    public void Close_WhileTheCarSetWaits_DropsIt()
    {
        var applier = NewApplier(TimeSpan.FromSeconds(30));
        applier.Request(ForceFeedbackValues.CarDefaults(), "car");

        applier.Close(ForceFeedbackValues.TruckDefaults(), "SimHub is closing");
        Settle(applier);

        _azom.Steps.Should().BeEmpty();
    }

    [Fact]
    public void Settings_KeepBothSetsThroughJson()
    {
        var settings = new PluginSettings { ForceFeedbackEnabled = true };
        settings.CarForceFeedback.Damper = 60;

        var read = JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(settings))!;

        read.ForceFeedbackEnabled.Should().BeTrue();
        read.CarForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults() with { Damper = 60 });
        read.TruckForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        JsonConvert.SerializeObject(settings.TruckForceFeedback).Should().NotContain("EqualityContract");
    }

    [Fact]
    public void Settings_OlderFileOrNull_GetTheDefaults()
    {
        var older = JsonConvert.DeserializeObject<PluginSettings>("{\"WearWarningLevel\":7}")!;
        var damaged = JsonConvert.DeserializeObject<PluginSettings>("{\"TruckForceFeedback\":null,\"CarForceFeedback\":null}")!;

        older.TruckForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        older.CarForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults());
        damaged.TruckForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        damaged.CarForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults());
    }

    [Fact]
    public void Settings_AreTheAzomSettingsAndStepsOfAzom17()
    {
        ForceFeedbackSetting.All.Select(setting => (setting.Name, setting.Minimum, setting.Maximum, setting.Fine, setting.Coarse))
            .Should().Equal(
                ("FfbStrength", 0, 200, 5, 10),
                ("Damper", 0, 100, 5, 10),
                ("Friction", 0, 100, 5, 10),
                ("Spring", 0, 100, 5, 10),
                ("NaturalInertia", 100, 4000, 50, 200),
                ("GameDamper", 0, 100, 5, 10),
                ("GameFriction", 0, 100, 5, 10),
                ("GameInertia", 0, 100, 5, 10),
                ("GameSpring", 0, 100, 5, 10));
    }
}
