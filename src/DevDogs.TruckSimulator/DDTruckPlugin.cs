using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.TruckSimulator.Core;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Companies;
using DevDogs.TruckSimulator.Core.Diagnostics;
using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Localisation;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Recording;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Updates;
using DevDogs.TruckSimulator.GameConfig;
using DevDogs.TruckSimulator.Telemetry;
using DevDogs.TruckSimulator.UI;
using GameReaderCommon;
using SimHub.Plugins;

namespace DevDogs.TruckSimulator;

/// <summary>
/// SimHub entry point. The class name is the prefix of every property, event and action this plugin
/// registers (<c>DDTruckPlugin.*</c>) and must not change (docs/adr/ADR-0002).
/// </summary>
[PluginName("DevDogs Truck Simulator")]
[PluginDescription("Additional properties, events and actions for Euro Truck Simulator 2 and American Truck Simulator.")]
[PluginAuthor("DevilDogTG")]
public class DDTruckPlugin : IPlugin, IDataPlugin, IWPFSettingsV2
{
    /// <summary>The key SimHub stores this plugin's settings under.</summary>
    private const string SettingsKey = "DDTruckPluginSettings";

    /// <summary>
    /// The update check and install, shared by every instance SimHub creates in this session (it creates a new one on
    /// each game switch); <see langword="null"/> when the plugin's version cannot be read (docs/adr/ADR-0009).
    /// </summary>
    private static readonly Lazy<Updater?> SharedUpdater = new(CreateUpdater);

    /// <summary>
    /// The install of Navigation Dash from the Settings tab (docs/adr/ADR-0010), shared like the updater so a page built
    /// again cannot install twice.
    /// </summary>
    private static readonly Lazy<NavigationDashInstaller?> SharedNavigationDashInstaller = new(CreateNavigationDashInstaller);

    /// <summary>
    /// The install and updates of the Trucker Information dashboard from the Settings tab (docs/adr/ADR-0013), shared like
    /// the updater so a page built again cannot install twice.
    /// </summary>
    private static readonly Lazy<DashboardUpdater?> SharedDashboardUpdater = new(CreateDashboardUpdater);

    /// <summary>
    /// Gets the camera list each game uses: built from the player's game when there is one, else built in
    /// (docs/adr/ADR-0012). Shared like the updater, since SimHub creates the plugin again on each game switch.
    /// </summary>
    internal static CameraLists RadarLists { get; } =
        new(CameraLists.DefaultStoreRoot, CameraDatabase.LoadEmbedded, () => DateTime.UtcNow, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Gets the radar data builder's runner (docs/adr/ADR-0012), shared like <see cref="RadarLists"/> so a page built
    /// again shows the running build. The builder is the plugin zip's <c>DevDogs.TruckSimulator.DataBuilder.exe</c>.
    /// </summary>
    internal static RadarBuildRunner RadarBuilder { get; } = new(
        new SystemBuilderProcesses(),
        Path.Combine(PluginFolder, UpdatePackage.DataBuilder),
        RadarLists,
        line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: " + line));

    /// <summary>
    /// Gets the company sets built on this PC (docs/adr/ADR-0015), shared by the profile's data and the simulator's.
    /// </summary>
    internal static CompanyStore CompanySets { get; } = new(CompanyStore.DefaultRoot);

    /// <summary>
    /// Gets the company data built from the loaded profile's active mods (docs/adr/ADR-0015), shared like
    /// <see cref="RadarLists"/>: SimHub makes a new plugin instance on a game switch, and the page and Navigation Dash's
    /// slot read the same data.
    /// </summary>
    internal static CompanyData Companies { get; } = new(
        CompanySets,
        "DevDogs.TruckSimulator " + InformationalVersion,
        line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: " + line));

    /// <summary>
    /// Gets the company data Navigation Dash's simulator builds from the mods its player picks (docs/adr/ADR-0015): its
    /// own instance, so the data that follows the game's profile does not change; the same store.
    /// </summary>
    internal static CompanyData SimulatorCompanies { get; } = new(
        CompanySets,
        "DevDogs.TruckSimulator " + InformationalVersion,
        line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: simulator " + line));

    private static readonly object AirTanksGate = new();
    private static (AirTankMemory Memory, AirTankSaver Saver)? _sharedAirTanks;

    private readonly HashSet<string> _failingSections = [];
    private readonly LiveTelemetryMonitor _monitor = new();
    private readonly ProfileConfigWatcher _profileConfig = new();

    private SimHubSectionBridge _bridge = null!; // assigned in Init, which SimHub calls before any other member
    private DashboardSection _dashboard = null!; // assigned in Init
    private RecordingSection _recording = null!; // assigned in Init
    private VehicleSetupSection _vehicleSetup = null!; // assigned in Init
    private AzomForceFeedbackControl _azom = null!; // assigned in Init
    private AirTankMemory _airTanks = new(); // replaced in Init by the shared memory
    private AirTankSaver? _airTankSaver;
    private AirSection _air = null!; // assigned in Init
    private bool _vehicleSetupFailed;
    private WheelDataServer? _wheelData;
    private int _wheelDataPort; // the port served, 0 when off
    private volatile CabMotion? _cab; // the cab and head of the last update, for the wheel data; null when off or no game
    private string _recordingsFolder = "";
    private DriveRecorder _drives = null!; // assigned in Init
    private DriveReader _driveReader = null!; // assigned in Init
    private DriveHistorySection _driveHistory = null!; // assigned in Init
    private DriveStore _driveStore = null!; // assigned in Init
    private string _drivesFolder = ""; // the drive history's folder while the player picked none
    private bool _drivesFailed;
    private ITelemetrySection[] _sections = [];
    private JobTracker _jobs = new(); // replaced in Init
    private bool _jobsFailed;
    private IDictionary<string, object>? _radarSlot;
    private IDictionary<string, object>? _companySlot;
    private ProfileCompanyNames? _companyNames;
    private Timer? _companyTimer;
    private volatile int _runningGame; // the TruckGame SimHub reports running, for the company check
    /// <summary>
    /// Gets or sets the SimHub plugin manager; assigned by SimHub before <see cref="Init"/> is called.
    /// </summary>
    public PluginManager PluginManager { get; set; } = null!; // set by SimHub before Init

    /// <summary>
    /// Gets the name shown in SimHub's left menu. Shorter than the plugin name ("DevDogs Truck
    /// Simulator"), which stays on the plugin's own page and in SimHub's plugin list.
    /// </summary>
    public string LeftMenuTitle => "Truck Simulator";

    /// <summary>
    /// Gets the icon shown in SimHub's left menu.
    /// </summary>
    public ImageSource PictureIcon { get; } = PluginIcon.Create();

    /// <summary>
    /// Gets the user settings; loaded in <see cref="Init"/>.
    /// </summary>
    public PluginSettings Settings { get; private set; } = new();

    /// <summary>
    /// Loads settings and declares every section's properties, events and actions.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    public void Init(PluginManager pluginManager)
    {
        Settings = this.ReadCommonSettings(SettingsKey, () => new PluginSettings());
        RemoveUpdateLeftovers();
        _bridge = new SimHubSectionBridge(pluginManager, GetType(), _monitor);

        _dashboard = new DashboardSection(Settings, () => _profileConfig.Units);

        // SimHub returns its storage path relative to its install folder; resolve it so the log and the
        // settings page show where recordings really are.
        _recordingsFolder = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            pluginManager.GetCommonStoragePath(),
            "DevDogs.TruckSimulator",
            "Recordings"));

        // Special transport's companies: the save's target and the truck at loading, matched to the depot list built
        // beside the radar's camera list, else the one that comes with the plugin, named as the profile's active mods
        // name them (docs/adr/ADR-0014), from the company data (docs/adr/ADR-0015). Where the job started is kept in a file
        // of its own beside the recordings, for a restart later in the job.
        var depots = new DepotLists(RadarLists.GameFolder, DepotList.LoadEmbedded);
        Action<string> jobLog = line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: " + line);
        _companyNames = new ProfileCompanyNames(
            Companies,
            () => _profileConfig.ProfileFolder,
            game => RadarEnvironment.GameFolder(Settings, game),
            RadarEnvironment.GameVersion);
        _jobs = new JobTracker(
            new SpecialCompanyResolver(
                depots.For,
                () => _profileConfig.ProfileFolder,
                jobLog,
                modNames: _companyNames,
                sources: SpecialJobSources.Load(Path.Combine(Path.GetDirectoryName(_recordingsFolder)!, SpecialJobSources.FileName), jobLog)),
            jobLog);

        _recording = new RecordingSection(new TelemetryRecorder(), new FileRecordingTarget(_recordingsFolder), InformationalVersion);

        // Each truck model's full air pressure, learned in play and kept in a file of its own beside the recordings
        // (docs/adr/ADR-0017); one memory for every instance SimHub makes in this session.
        (_airTanks, _airTankSaver) = SharedAirTanks(Path.Combine(Path.GetDirectoryName(_recordingsFolder)!, AirTankSaver.FileName));

        // The MOZA wheel base per vehicle class (docs/adr/ADR-0016): the steering lock through the PitHouse UDP control on
        // 127.0.0.1:40288, the force feedback through AZOM's own step actions.
        Action<string> steeringLog = line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: steering lock: " + line);
        Action<string> forceFeedbackLog = line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: " + line);
        _azom = new AzomForceFeedbackControl(pluginManager);
        _vehicleSetup = new VehicleSetupSection(
            Settings,
            new SteeringLockApplier(PitHouseUdpClient.Local(), steeringLog),
            new ForceFeedbackApplier(_azom, forceFeedbackLog),
            steeringLog);
        _wheelData = new WheelDataServer(WheelJson, forceFeedbackLog);

        InitDriveHistory();

        _air = new AirSection(Settings, _airTanks);
        _sections =
        [
            _air,
            new DamageSection(Settings),
            new DrivetrainSection(),
            new EngineSection(),
            new JobSection(Settings, () => _profileConfig.Units, () => _jobs.Current),
            new JobStatusSection(() => _jobs.Current),
            new JobModelSection(() => _jobs.Current),
            new LightsSection(Settings, () => _profileConfig.Value),
            new LocalisationSection(EmptyCityNameSource.Instance, () => _jobs.Current),
            new NavigationSection(),
            new RadarSection(Settings, () => _profileConfig.Units, () => _dashboard.Metric, RadarLists.For),
            new UnitsSection(Settings, () => _profileConfig.Units),
            _vehicleSetup,
            _recording,
        ];

        _dashboard.Register(_bridge);
        foreach (var section in _sections)
        {
            section.Register(_bridge);
        }

        _driveHistory.Register(_bridge);

        // Navigation Dash takes its map's cameras from the radar's lists through this slot (docs/adr/ADR-0012).
        _radarSlot = RadarSlot.Create(InformationalVersion, RadarLists, RadarBuilder, () => RadarEnvironment.Runtime() is not null);
        RadarSlot.Register(_radarSlot);

        // Company data follows the running game's profile: checked every 5 s off SimHub's threads; a check with nothing
        // changed reads profile.sii and the mods' file times only. Navigation Dash reads it through its slot.
        _companySlot = CompanySlot.Create(
            InformationalVersion,
            Companies,
            SimulatorCompanies,
            game => RadarEnvironment.GameFolder(Settings, game),
            RadarEnvironment.GameVersion);
        CompanySlot.Register(_companySlot);
        _companyTimer = new Timer(_ => CheckCompanies(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));

        SimHub.Logging.Current.Info($"DevDogs.TruckSimulator {InformationalVersion} loaded; recordings go to {_recordingsFolder}");
    }

    /// <summary>
    /// Updates every section from the current telemetry. Telemetry sections only run while ETS2 or
    /// ATS is running and reporting data.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    /// <param name="data">The current game data.</param>
    public void DataUpdate(
        PluginManager pluginManager,
        ref GameData data)
    {
        // The game first: the dashboard section reads the loaded profile's units.
        var running = data.GameRunning ? TruckGames.FromSimHubName(data.GameName) : TruckGame.Unknown;
        _profileConfig.SetGame(running);
        _runningGame = (int)running;
        _dashboard.Update(_bridge);
        if (running == TruckGame.Unknown)
        {
            StopVehicleSetup();
            _airTankSaver?.SaveSoon(DateTime.UtcNow);
        }
        else
        {
            // A learned air tank is written at most every 10 s, off this thread (docs/adr/ADR-0017).
            _airTankSaver?.Tick(DateTime.UtcNow);
        }

        SyncWheelData();

        // The cab and head for the wheel data, only while it is served: read from the game here, put in the JSON on the
        // server's thread.
        _cab = _wheelDataPort != 0 ? TelemetryReader.ReadCab(ref data) : null;

        RecordDrive(ref data, running);

        var hasTelemetry = TelemetryReader.TryRead(ref data, out var telemetry);
        if (_monitor.Enabled)
        {
            _monitor.OnUpdate(new LiveStatus(data.GameName ?? "", data.GameRunning, data.GamePaused, hasTelemetry), telemetry);
        }

        if (!hasTelemetry || telemetry is null)
        {
            return;
        }

        var now = DateTime.UtcNow;

        // The job, whatever its kind, once per update: the job sections read it (docs/adr/ADR-0014).
        try
        {
            _jobs.Update(telemetry, now);
        }
        catch (Exception ex)
        {
            if (!_jobsFailed)
            {
                _jobsFailed = true;
                SimHub.Logging.Current.Error("DevDogs.TruckSimulator: working out the job failed", ex);
            }
        }

        foreach (var section in _sections)
        {
            try
            {
                section.Update(telemetry, now, _bridge);
            }
            catch (Exception ex)
            {
                // One faulty section must not stop the others; log once per section to avoid
                // flooding the log at the telemetry rate.
                if (_failingSections.Add(section.GetType().Name))
                {
                    SimHub.Logging.Current.Error($"DevDogs.TruckSimulator: {section.GetType().Name} failed", ex);
                    _monitor.OnSectionFailed(section.GetType().Name);
                }
            }
        }
    }

    /// <summary>
    /// Puts the truck steering lock and force feedback back, finishes any recording, stops watching the game profile and saves settings when
    /// SimHub shuts down.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    public void End(PluginManager pluginManager)
    {
        // First, while SimHub still runs: the MOZA base keeps the lock this plugin set, and AZOM would not put it back.
        try
        {
            _vehicleSetup.Close();
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Error("DevDogs.TruckSimulator: putting the truck steering lock and force feedback back failed", ex);
        }

        try
        {
            _wheelData?.Dispose();
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: wheel data: stopping failed: " + ex.Message);
        }

        try
        {
            _airTankSaver?.Flush();
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: air tanks: saving failed: " + ex.Message);
        }

        try
        {
            // Writes what waits and closes the drive; at most a few seconds.
            _drives.Dispose();
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: drive history: closing the drive failed: " + ex.Message);
        }

        RadarSlot.Unregister(_radarSlot);
        CompanySlot.Unregister(_companySlot);
        _companyTimer?.Dispose();
        _recording.Recorder.Dispose();
        _profileConfig.Dispose();
        this.SaveCommonSettings(SettingsKey, Settings);
    }

    /// <summary>
    /// Makes the drive history's recorder (docs/adr/ADR-0018) and closes the drives a crash cut off, on a pool thread:
    /// also while the history is switched off, so no drive stays unfinished.
    /// </summary>
    private void InitDriveHistory()
    {
        Action<string> log = line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: " + line);
        _drivesFolder = Path.Combine(Path.GetDirectoryName(_recordingsFolder)!, "Drives"); // beside the recordings: always in a folder
        var setup = new DriveSetupReader(log); // used by the recorder's thread only
        _drives = new DriveRecorder(
            new DriveSession(new DriveOptions
            {
                PluginVersion = InformationalVersion,
                Root = () => HistoryPage.FolderOf(Settings, _drivesFolder),
                Setup = (game, profile, afterPause) => setup.Read(ProfileConfigWatcher.Folders(game), profile?.Folder, afterPause),
                GameRuns = GameProcess.Runs,
                Log = log,
            }),
            log);
        _driveReader = new DriveReader(
            _vehicleSetup,
            name => PluginManager.GetPropertyValue(AzomForceFeedbackControl.Prefix + name),
            () => _profileConfig.LoadedProfile,
            log);
        _driveHistory = new DriveHistorySection(_drives);
        _driveStore = new DriveStore(() => _drives.Status.InfoPath, RecycleBin.SendFile, log);

        var (folder, now) = (HistoryPage.FolderOf(Settings, _drivesFolder), DateTime.UtcNow);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                _driveStore.CloseUnfinished(folder, now);
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: drive history: looking for unfinished drives failed: " + ex.Message);
            }
        });
    }

    /// <summary>
    /// Records this update for the drive history when it is on. Whatever goes wrong here is logged once and touches nothing
    /// else.
    /// </summary>
    /// <param name="data">The current game data.</param>
    /// <param name="running">The game running, or <see cref="TruckGame.Unknown"/>.</param>
    private void RecordDrive(
        ref GameData data,
        TruckGame running)
    {
        try
        {
            if (_drives.Enabled != Settings.DriveHistoryEnabled)
            {
                _drives.Enabled = Settings.DriveHistoryEnabled;
            }

            if (_drives.Enabled)
            {
                _driveReader.Record(ref data, running, _drives);
            }

            _driveHistory.Refresh(_bridge);
        }
        catch (Exception ex)
        {
            if (!_drivesFailed)
            {
                _drivesFailed = true;
                SimHub.Logging.Current.Error("DevDogs.TruckSimulator: recording the drive failed", ex);
            }
        }
    }

    /// <summary>
    /// Starts, moves or stops the wheel data server to match its settings (docs/adr/ADR-0016, wheel data for tools). Called
    /// on every update; does something only when the setting or the port changed.
    /// </summary>
    private void SyncWheelData()
    {
        var wanted = Settings.WheelDataEnabled ? Math.Max(1024, Math.Min(65535, Settings.WheelDataPort)) : 0;
        if (wanted == _wheelDataPort || _wheelData is null)
        {
            return;
        }

        _wheelDataPort = wanted;
        try
        {
            if (wanted == 0)
            {
                _wheelData.Stop();
            }
            else
            {
                _wheelData.Start(wanted);
            }
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: wheel data: " + ex.Message);
        }
    }

    /// <summary>
    /// Builds the wheel data JSON for one request, on the wheel data server's thread: the vehicle setup's state, the
    /// AZOM plugin's values read from SimHub's properties, and the cab and head of SimHub's last update.
    /// </summary>
    /// <returns>The JSON.</returns>
    private string WheelJson() => WheelData.Json(
        DateTime.UtcNow,
        ((TruckGame)_runningGame).ToString(),
        _vehicleSetup.State,
        _vehicleSetup.LockApplied,
        name => PluginManager.GetPropertyValue(AzomForceFeedbackControl.Prefix + name),
        _cab);

    /// <summary>
    /// Tells the vehicle setup that no game runs, so it puts the truck lock and force feedback back after a game
    /// (docs/adr/ADR-0016). Called
    /// on SimHub's data thread; logs a failure once instead of throwing into SimHub.
    /// </summary>
    private void StopVehicleSetup()
    {
        try
        {
            _vehicleSetup.GameStopped(_bridge);
        }
        catch (Exception ex)
        {
            if (!_vehicleSetupFailed)
            {
                _vehicleSetupFailed = true;
                SimHub.Logging.Current.Error("DevDogs.TruckSimulator: putting the truck lock and force feedback back failed", ex);
            }
        }
    }

    /// <summary>
    /// Brings the running game's company data up to date (the timer's callback, on a pool thread). The data's own
    /// guard skips a check while one runs; nothing may escape onto the pool.
    /// </summary>
    private void CheckCompanies()
    {
        try
        {
            var game = (TruckGame)_runningGame;
            if (game is TruckGame.Ets2 or TruckGame.Ats)
            {
                _companyNames?.Refresh(game);
            }
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: company data check failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Creates the settings page shown in SimHub.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    /// <returns>The settings control.</returns>
    public Control GetWPFSettingsControl(PluginManager pluginManager) => 
        new SettingsControl(new SettingsPageModel(
            Settings,
            _recording,
            _recordingsFolder,
            _monitor,
            GetType().Name + ".",
            InformationalVersion,
            SharedUpdater.Value,
            RestartSimHub,
            PluginFolder,
            SharedNavigationDashInstaller.Value,
            RadarLists,
            RadarBuilder,
            SharedDashboardUpdater.Value,
            Companies,
            WheelBase,
            new AirTankPage(
                _airTanks,
                SetAirTank,
                ForgetAirTank,
                ForgetAirTanks,
                game => AirTankUnits.InPsi(Settings.Units, game, (TruckGame)_runningGame, _profileConfig.Units),
                () => (TruckGame)_runningGame == TruckGame.Unknown ? null : _air.Driven),
            new HistoryPage(
                Settings,
                () => this.SaveCommonSettings(SettingsKey, Settings),
                _drivesFolder,
                () => _drives.Status,
                _driveStore,
                line => SimHub.Logging.Current.Info("DevDogs.TruckSimulator: " + line))));

    /// <summary>
    /// Tells the plugin page's Wheel base section what AZOM, the wheel base and the vehicle setup are doing now (docs/adr/ADR-0016).
    /// </summary>
    /// <returns>The status.</returns>
    private WheelBaseStatus WheelBase() => new(
        _azom.Connected,
        _azom.Read("Rotation") ?? _vehicleSetup.LockApplied,
        _vehicleSetup.State);

    /// <summary>
    /// Gets the learned air tanks and their saver, read from the file the first time SimHub creates this plugin in a session
    /// (docs/adr/ADR-0017); later instances share them, so two never write the file at once.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The memory and its saver.</returns>
    private static (AirTankMemory Memory, AirTankSaver Saver) SharedAirTanks(string path)
    {
        lock (AirTanksGate)
        {
            if (_sharedAirTanks is { } shared)
            {
                return shared;
            }

            Action<string> warn = line => SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: " + line);
            var memory = AirTankSaver.Load(path, warn);
            var saver = new AirTankSaver(
                memory,
                json => AirTankSaver.WriteFile(path, json),
                write => ThreadPool.QueueUserWorkItem(_ => write()),
                AirTankSaver.DefaultInterval,
                warn);
            SimHub.Logging.Current.Info(
                $"DevDogs.TruckSimulator: air tanks: {memory.Count(TruckGame.Ets2)} ETS2 and {memory.Count(TruckGame.Ats)} ATS models learned, in {path}");
            _sharedAirTanks = (memory, saver);
            return (memory, saver);
        }
    }

    /// <summary>
    /// Sets a model's full air pressure as typed in the plugin page's table and saves at once (docs/adr/ADR-0017, table): a
    /// correction, which play can still raise or lower.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="model">The model.</param>
    /// <param name="psi">The full pressure, in psi.</param>
    private void SetAirTank(
        TruckGame game,
        string model,
        double psi)
    {
        if (_airTanks.Set(game, model, psi))
        {
            var value = _airTanks.Learned(game, model)?.ToString("0.00", CultureInfo.InvariantCulture);
            SimHub.Logging.Current.Info($"DevDogs.TruckSimulator: air tanks: {AirTankText.Game(game)} {model} set to {value} psi on the plugin page");
            _airTankSaver?.SaveSoon(DateTime.UtcNow);
        }
    }

    /// <summary>
    /// Forgets one model's learned air tank and saves at once (the plugin page's table, docs/adr/ADR-0017).
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="model">The model.</param>
    private void ForgetAirTank(
        TruckGame game,
        string model)
    {
        if (_airTanks.Forget(game, model))
        {
            SimHub.Logging.Current.Info($"DevDogs.TruckSimulator: air tanks: {AirTankText.Game(game)} {model} forgotten");
            _airTankSaver?.SaveSoon(DateTime.UtcNow);
        }
    }

    /// <summary>
    /// Forgets every learned air tank and saves at once (the plugin page's Forget all, docs/adr/ADR-0017).
    /// </summary>
    private void ForgetAirTanks()
    {
        if (_airTanks.Forget())
        {
            SimHub.Logging.Current.Info("DevDogs.TruckSimulator: air tanks: every learned value forgotten");
            _airTankSaver?.SaveSoon(DateTime.UtcNow);
        }
    }

    /// <summary>
    /// Creates the shared Trucker Information updater and logs what it does.
    /// </summary>
    /// <returns>The updater, or <see langword="null"/> when this plugin's version or folder is unknown.</returns>
    private static DashboardUpdater? CreateDashboardUpdater()
    {
        if (!SemanticVersion.TryParse(InformationalVersion, out var installed) || PluginFolder.Length == 0)
        {
            return null;
        }

        var updater = DashboardUpdater.ForPackagesRepository(DashboardProduct.TruckerInformation, PluginFolder, installed!);
        updater.StatusChanged += (_, _) =>
        {
            var status = updater.Status;
            if (status.Stage is not (UpdateStage.Available or UpdateStage.Installed or UpdateStage.CheckFailed or UpdateStage.InstallFailed))
            {
                return;
            }

            var message = $"DevDogs.TruckSimulator: {updater.Product.Name} dashboard ({status.Channel}): {status.Stage}"
                + (status.Release is { } release ? $" {release.Version}" : "")
                + (status.Result?.Backup is { } backup ? $", previous copy in {backup}" : "")
                + (status.Result?.FontsAdded is { Count: > 0 } fonts ? $", fonts added: {string.Join(", ", fonts)}" : "")
                + ((status.Error ?? status.Result?.FontsError) is { } error ? $": {error}" : "");
            if (status.Stage is UpdateStage.CheckFailed or UpdateStage.InstallFailed)
            {
                SimHub.Logging.Current.Warn(message);
            }
            else
            {
                SimHub.Logging.Current.Info(message);
            }
        };
        return updater;
    }

    /// <summary>
    /// Creates the shared Navigation Dash installer and logs what it does.
    /// </summary>
    /// <returns>The installer, or <see langword="null"/> when this plugin's version or folder is unknown.</returns>
    private static NavigationDashInstaller? CreateNavigationDashInstaller()
    {
        if (!SemanticVersion.TryParse(InformationalVersion, out var installed) || PluginFolder.Length == 0)
        {
            return null;
        }

        var installer = NavigationDashInstaller.ForPackagesRepository(PluginFolder, installed!);
        installer.StatusChanged += (_, _) =>
        {
            var status = installer.Status;
            if (status.Stage is AddOnInstallStage.Installed or AddOnInstallStage.Failed)
            {
                SimHub.Logging.Current.Info($"DevDogs.TruckSimulator: Navigation Dash install {status.Stage}"
                    + (status.Release is { } release ? $" {release.Version}" : "")
                    + (status.Error is { } error ? $": {error}" : ""));
            }
        };
        return installer;
    }

    /// <summary>
    /// Gets the folder SimHub loaded this plugin from (its install folder), where updates replace the plugin files.
    /// </summary>
    private static string PluginFolder => Path.GetDirectoryName(typeof(DDTruckPlugin).Assembly.Location) ?? "";

    /// <summary>
    /// Creates the shared updater and logs what it finds and does.
    /// </summary>
    /// <returns>The updater, or <see langword="null"/> when the plugin's version is not a version.</returns>
    private static Updater? CreateUpdater()
    {
        if (!SemanticVersion.TryParse(InformationalVersion, out var installed))
        {
            SimHub.Logging.Current.Warn($"DevDogs.TruckSimulator: version '{InformationalVersion}' is not X.Y.Z; update checks are off");
            return null;
        }

        if (PluginFolder.Length == 0)
        {
            SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: the plugin's folder is unknown; update checks are off");
            return null;
        }

        var updater = Updater.ForPackagesRepository(installed!, PluginFolder);
        var logged = (UpdateStage.Idle, UpdateChannel.Stable);
        updater.StatusChanged += (_, _) =>
        {
            var status = updater.Status;
            if ((status.Stage, status.Channel) == logged || status.Stage is UpdateStage.Checking or UpdateStage.Installing)
            {
                return;
            }

            logged = (status.Stage, status.Channel);
            var message = $"DevDogs.TruckSimulator update ({status.Channel}): {status.Stage}"
                + (status.Release is { } release ? $" {release.Version}" : "")
                + (status.Error is { } error ? $": {error}" : "");
            if (status.Stage is UpdateStage.CheckFailed or UpdateStage.InstallFailed)
            {
                SimHub.Logging.Current.Warn(message);
            }
            else
            {
                SimHub.Logging.Current.Info(message);
            }
        };
        return updater;
    }

    /// <summary>
    /// Deletes the plugin files an update replaced, now that SimHub has restarted and no longer has them loaded.
    /// </summary>
    private static void RemoveUpdateLeftovers()
    {
        if (PluginFolder.Length == 0)
        {
            return;
        }

        try
        {
            var removed = PluginFileSwap.RemoveLeftovers(PluginFolder);
            if (removed > 0)
            {
                SimHub.Logging.Current.Info($"DevDogs.TruckSimulator: removed {removed} files the last update replaced");
            }

            var folders = DashboardInstall.RemoveLeftovers(
                Path.Combine(PluginFolder, DashboardInstall.TemplatesFolderName),
                DashboardProduct.TruckerInformation);
            if (folders > 0)
            {
                SimHub.Logging.Current.Info($"DevDogs.TruckSimulator: removed {folders} folders an interrupted dashboard install left");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SimHub.Logging.Current.Warn($"DevDogs.TruckSimulator: could not look for files the last update replaced: {ex.Message}");
        }
    }

    /// <summary>
    /// Asks SimHub to exit and start again, so it loads the plugin files an update installed.
    /// </summary>
    /// <returns><see langword="false"/> when this SimHub has no way for a plugin to restart it.</returns>
    private bool RestartSimHub()
    {
        try
        {
            RequestRestart(PluginManager);
            return true;
        }
        catch (MissingMethodException)
        {
            return false;
        }
    }

    /// <summary>
    /// Calls <c>PluginManager.RequestApplicationExit(true)</c>. Kept in its own method so that a SimHub without it fails
    /// with <see cref="MissingMethodException"/> when this method is compiled, which <see cref="RestartSimHub"/> catches.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RequestRestart(PluginManager pluginManager) => pluginManager.RequestApplicationExit(true);

    /// <summary>
    /// Gets the version including any pre-release suffix, for example <c>0.1.0-dev.1</c>.
    /// </summary>
    private static string InformationalVersion =>
        typeof(DDTruckPlugin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "unknown";
}
