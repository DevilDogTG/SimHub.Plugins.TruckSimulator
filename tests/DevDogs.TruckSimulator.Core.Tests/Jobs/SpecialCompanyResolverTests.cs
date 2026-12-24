using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

public sealed class SpecialCompanyResolverTests : IDisposable
{
    private readonly string _profile = Path.Combine(Path.GetTempPath(), "ddts-profile-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];
    private readonly DepotList _depots = DepotList.Parse(new StringReader(DepotListTests.Csv));
    private DateTime _now = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        if (Directory.Exists(_profile))
        {
            Directory.Delete(_profile, true);
        }
    }

    private SpecialCompanyResolver Resolver(DepotList? depots = null) => new(
        _ => depots ?? _depots,
        () => _profile,
        _log.Add,
        () => _now,
        work => work());

    /// <summary>
    /// The companies an update after <paramref name="query"/>: the save is read in the background, so what it finds
    /// shows from the next update on.
    /// </summary>
    private static SpecialCompanies FindTwice(
        SpecialCompanyResolver resolver,
        SpecialJobQuery query)
    {
        resolver.Find(query);
        return resolver.Find(query);
    }

    /// <summary>The ATS special transport Omak - Yakima, the truck somewhere.</summary>
    private static SpecialJobQuery Yakima(
        double x = 0,
        double z = 0,
        bool loaded = false,
        string key = "job-1",
        double route = 0) => new(TruckGame.Ats, key, "mystery_box", 358, "helsinki", "yakima", x, z, loaded, route);

    private void Save(
        string slot,
        string cargo = "mystery_box",
        int plannedKm = 358)
    {
        var folder = Path.Combine(_profile, "save", slot);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "game.sii");
        File.WriteAllBytes(file, SaveJobFileTests.Encrypt(SaveJobFileTests.BsiiWithJob("special", SaveJobFileTests.YakimaTarget, cargo, plannedKm)));
        File.SetLastWriteTimeUtc(file, _now);
    }

    [Fact]
    public void Find_ModNamesTheCompany_ItsName_ModsReadOncePerJob()
    {
        Save("autosave_drive");
        var mods = new FakeModNames();
        var resolver = new SpecialCompanyResolver(_ => _depots, () => _profile, _log.Add, () => _now, work => work(), modNames: mods);

        FindTwice(resolver, Yakima()).Destination.Should().Be("Sunshine Crops, Yakima", "no mod names it yet");
        mods.Ats["sc_frm"] = "ADM";
        resolver.Find(Yakima()).Should().Be(new SpecialCompanies("", "", "sc_frm", "ADM"));
        mods.Refreshes.Should().Equal(TruckGame.Ats);

        resolver.Find(Yakima(key: "job-2"));
        mods.Refreshes.Should().Equal(TruckGame.Ats, TruckGame.Ats);
    }

    [Fact]
    public void Find_ModNamesNotRead_AskedAgainEveryFiveSeconds_UntilRead()
    {
        var mods = new FakeModNames { Reads = false };
        var resolver = new SpecialCompanyResolver(_ => _depots, () => _profile, _log.Add, () => _now, work => work(), modNames: mods);

        resolver.Find(Yakima());
        resolver.Find(Yakima());
        mods.Refreshes.Should().HaveCount(1, "the next read waits five seconds");

        _now += SpecialCompanyResolver.SaveCheckInterval;
        mods.Reads = true;
        resolver.Find(Yakima());
        mods.Refreshes.Should().HaveCount(2);

        _now += SpecialCompanyResolver.SaveCheckInterval;
        resolver.Find(Yakima());
        mods.Refreshes.Should().HaveCount(2, "the names were read for this job");
    }

    private sealed class FakeModNames : IModCompanyNames
    {
        public Dictionary<string, string> Ats { get; } = [];

        public Dictionary<string, string> Ets2 { get; } = [];

        public List<TruckGame> Refreshes { get; } = [];

        public bool Reads { get; set; } = true;

        public IReadOnlyDictionary<string, string> Names(TruckGame game) => game == TruckGame.Ats ? Ats : Ets2;

        public bool Refresh(TruckGame game)
        {
            Refreshes.Add(game);
            return Reads;
        }
    }

    [Fact]
    public void Find_SaveHoldsTheJob_TheDepotNearestItsTarget()
    {
        Save("autosave_drive");

        var found = FindTwice(Resolver(), Yakima());

        found.Should().Be(new SpecialCompanies("", "", "sc_frm", "Sunshine Crops, Yakima"));
        _log.Should().ContainSingle().Which.Should().Contain("Sunshine Crops, Yakima (sc_frm)");
    }

    [Fact]
    public void Find_SaveOlderThanTheJob_CheckedAgainUntilItHoldsIt()
    {
        Save("autosave", cargo: "tank");
        var resolver = Resolver();

        resolver.Find(Yakima()).Destination.Should().BeEmpty();
        _now += TimeSpan.FromSeconds(2);
        Save("autosave_drive");
        resolver.Find(Yakima()).Destination.Should().BeEmpty("the save is checked every five seconds");

        _now += SpecialCompanyResolver.SaveCheckInterval;
        FindTwice(resolver, Yakima()).Destination.Should().Be("Sunshine Crops, Yakima");
    }

    [Fact]
    public void Find_TargetFarFromEveryDepot_StaysUnknownWithoutCheckingAgain()
    {
        Save("autosave_drive");
        var far = DepotList.Parse(new StringReader("company,city,x,z,name\nsc_frm,yakima,0,0,Sunshine Crops\n"));
        var resolver = Resolver(far);

        resolver.Find(Yakima()).Destination.Should().BeEmpty();
        _now += TimeSpan.FromMinutes(1);
        resolver.Find(Yakima()).Destination.Should().BeEmpty();

        _log.Should().ContainSingle().Which.Should().Contain("no depot within 1000 m");
    }

    [Fact]
    public void Find_CargoLoaded_TheSourceDepotNearestTheTruck()
    {
        var resolver = Resolver();

        resolver.Find(Yakima(46500, -56000)).Source.Should().BeEmpty("the cargo is not loaded yet");
        resolver.Find(Yakima(46500, -56000, loaded: true)).Should().Be(new SpecialCompanies("cont_port", "Container port", "", ""));
        resolver.Find(Yakima(0, 0, loaded: true)).Source.Should().Be("Container port", "the source is found once");
    }

    [Fact]
    public void Find_CargoLoadedFarFromTheSource_StaysUnknown()
    {
        var resolver = Resolver();
        resolver.Find(Yakima(0, 0));

        resolver.Find(Yakima(0, 0, loaded: true)).Source.Should().BeEmpty();
        resolver.Find(Yakima(46500, -56000, loaded: true)).Source.Should().BeEmpty("only the update the cargo turns loaded counts");
        _log.Should().ContainSingle().Which.Should().Contain("no depot within 1000 m");
    }

    [Fact]
    public void Find_LoadedFromTheStart_TheDepotNearestTheTruckAtTheStartOfTheRoute()
    {
        var resolver = Resolver();

        resolver.Find(Yakima(46500, -56000, loaded: true, route: 357_000)).Source.Should().Be("Container port");
    }

    [Fact]
    public void Find_FirstSeenLoadedMidJob_SourceStaysUnknown()
    {
        // SimHub started with the cargo already loaded and the route half done: the truck is not at the source.
        var resolver = Resolver();

        resolver.Find(Yakima(46500, -56000, loaded: true, route: 180_000)).Source.Should().BeEmpty();
        resolver.Find(Yakima(46500, -56000, loaded: true, route: 179_000)).Source.Should().BeEmpty();
        _log.Should().BeEmpty();
    }

    /// <summary>Plymouth's depots in ETS2 1.62.4.2.</summary>
    private const string Plymouth = """
        company,city,x,z,name
        euroacres,plymouth,-59728.61,-8371.09,EuroAcres
        eurogoodies,plymouth,-60083.51,-7665.55,EuroGoodies
        stokes,plymouth,-59664.54,-7822.62,Stokes
        trameri,plymouth,-59883.72,-7867.09,Trameri
        """;

    /// <summary>
    /// The ETS2 special transport Plymouth - Dover of 2026-12-22, 456 km planned and a route of 603 km.
    /// </summary>
    private static SpecialJobQuery Dover(
        double x,
        double z,
        string key = "dover-1") => new(TruckGame.Ets2, key, "dumper_tire", 456, "plymouth", "dover", x, z, true, 603_000);

    /// <summary>The truck as the job was taken: 20 m from Stokes.</summary>
    private static SpecialJobQuery DoverTaken(string key = "dover-1") => Dover(-59654.7, -7805.6, key);

    /// <summary>The truck a day later, 285 m on: 256 m from Trameri, 266 m from Stokes.</summary>
    private static SpecialJobQuery DoverResumed(string key = "dover-1") => Dover(-59739.2, -8077.9, key);

    /// <summary>A resolver as SimHub makes one at each start, with what the last one left in the file.</summary>
    private SpecialCompanyResolver Restarted() => new(
        _ => DepotList.Parse(new StringReader(Plymouth)),
        () => _profile,
        _log.Add,
        () => _now,
        work => work(),
        sources: SpecialJobSources.Load(Path.Combine(_profile, SpecialJobSources.FileName), _log.Add));

    [Fact]
    public void Find_SameJobAfterARestart_KeepsTheSourceFoundAtItsStart()
    {
        Restarted().Find(DoverTaken()).Source.Should().Be("Stokes");

        var resumed = Restarted().Find(DoverResumed());

        resumed.SourceId.Should().Be("stokes");
        resumed.Source.Should().Be("Stokes");
        _log.Should().HaveCount(2);
        _log[1].Should().Contain("Stokes (stokes), as found when the job started");
    }

    [Fact]
    public void Find_FirstSeenAFewHundredMetresOn_SourceStaysUnknown()
    {
        // The job was taken while SimHub was off: Trameri is the nearest depot now, but not where the job started.
        Restarted().Find(DoverResumed()).Source.Should().BeEmpty();

        _log.Should().ContainSingle().Which.Should().Contain("no depot within 100 m");
    }

    [Fact]
    public void Find_SourceNotKnownAtFirst_NotGuessedAfterARestart()
    {
        Restarted().Find(DoverResumed());

        // Restarted again beside Trameri's depot, still near the start of the route.
        Restarted().Find(Dover(-59880, -7870)).Source.Should().BeEmpty();
    }

    [Fact]
    public void Find_AnotherJobAfterARestart_FindsItsOwnSource()
    {
        Restarted().Find(DoverTaken());

        Restarted().Find(Dover(-59880, -7870, "dover-2")).Source.Should().Be("Trameri");
    }

    [Fact]
    public void Find_RememberedSource_NamedAsTheModsNameIt()
    {
        Restarted().Find(DoverTaken());
        var mods = new FakeModNames();
        mods.Ets2["stokes"] = "DHL";
        var resolver = new SpecialCompanyResolver(
            _ => null,
            () => _profile,
            _log.Add,
            () => _now,
            work => work(),
            modNames: mods,
            sources: SpecialJobSources.Load(Path.Combine(_profile, SpecialJobSources.FileName), _log.Add));

        resolver.Find(DoverResumed()).Source.Should().Be("DHL");
    }

    [Fact]
    public void Find_SaveThatDoesNotRead_LoggedOnceAndLeftOut()
    {
        Save("autosave_drive");
        var resolver = new SpecialCompanyResolver(_ => _depots, () => _profile, _log.Add, () => _now, work => work(), _ => throw new ArgumentOutOfRangeException("p"));

        resolver.Find(Yakima()).Destination.Should().BeEmpty();
        _now += TimeSpan.FromMinutes(1);
        Save("quicksave");
        resolver.Find(Yakima()).Destination.Should().BeEmpty();

        _log.Should().ContainSingle().Which.Should().Contain("could not be read (ArgumentOutOfRangeException");
    }

    [Fact]
    public void Find_SaveBeingWritten_ReadAgainAtTheNextCheck()
    {
        Save("autosave_drive");
        var reads = 0;
        var resolver = new SpecialCompanyResolver(
            _ => _depots,
            () => _profile,
            _log.Add,
            () => _now,
            work => work(),
            path => ++reads == 1 ? throw new InvalidDataException("still being written") : SaveJobFile.Read(path));

        resolver.Find(Yakima());
        _now += SpecialCompanyResolver.SaveCheckInterval;

        FindTwice(resolver, Yakima()).Destination.Should().Be("Sunshine Crops, Yakima");
        reads.Should().Be(2);
    }

    [Fact]
    public void Find_AnotherJob_StartsOver()
    {
        Save("autosave_drive");
        var resolver = Resolver();
        resolver.Find(Yakima(46500, -56000, loaded: true));

        var next = FindTwice(resolver, Yakima(key: "job-2"));

        next.Source.Should().BeEmpty();
        next.Destination.Should().Be("Sunshine Crops, Yakima", "the save read for the last job is read again for this one");
    }

    [Fact]
    public void Find_NoProfile_Unknown()
    {
        var resolver = new SpecialCompanyResolver(_ => _depots, () => null, _log.Add, () => _now, work => work());

        resolver.Find(Yakima()).Should().Be(SpecialCompanies.Unknown);
    }

    [Fact]
    public void NewestSave_TheNewestSlot()
    {
        Save("autosave");
        _now += TimeSpan.FromMinutes(1);
        Save("quicksave");

        SpecialCompanyResolver.NewestSave(_profile)!.Value.Path.Should().EndWith(Path.Combine("quicksave", "game.sii"));
        SpecialCompanyResolver.NewestSave(Path.Combine(_profile, "none")).Should().BeNull();
    }
}
