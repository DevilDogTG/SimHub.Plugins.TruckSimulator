using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Updates;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core;

/// <summary>
/// User settings, persisted by SimHub under the key <c>DDTruckPluginSettings</c>.
/// Initialisers are the defaults for a new install.
/// </summary>
public sealed class PluginSettings
{
    /// <summary>
    /// Gets or sets the km/h above (or below, when negative) the speed limit at which speeding starts, used when the
    /// units are km/h (<see cref="SpeedMargin"/>).
    /// </summary>
    public int OverSpeedMarginKmh { get; set; } = 5;

    /// <summary>
    /// Gets or sets the mph above (or below, when negative) the speed limit at which speeding starts, used when the
    /// units are miles (<see cref="SpeedMargin"/>). Saved under the key of the single margin of 1.8.0 and older,
    /// which was always mph.
    /// </summary>
    [JsonProperty("OverSpeedMargin")]
    public int OverSpeedMarginMph { get; set; } = 3;

    /// <summary>Gets or sets the average wear percentage above which <c>Damage.WearWarning</c> turns on.</summary>
    public int WearWarningLevel { get; set; } = 5;

    /// <summary>Gets or sets the language code used for city and country names, for example <c>en_gb</c>.</summary>
    public string LocalisationLanguage { get; set; } = "en_gb";

    /// <summary>Gets or sets the distance, in metres, at which a speed camera ahead starts a radar alert.</summary>
    public int RadarAlertDistance { get; set; } = 350;

    /// <summary>Gets or sets the half-angle, in degrees, of the cone ahead of the truck the radar watches.</summary>
    public int RadarConeAngle { get; set; } = 25;

    /// <summary>
    /// Gets or sets a value indicating whether the radar alerts only for cameras facing the travel
    /// direction (the ones that can fine the driver).
    /// </summary>
    public bool RadarFacingFilter { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the plugin sets a MOZA wheel base's steering lock for the vehicle driven,
    /// through MOZA Pit House's or the AZOM plugin's UDP control (docs/adr/ADR-0016). Off by default: it writes to the
    /// wheel base.
    /// </summary>
    public bool SteeringLockEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the plugin sets the wheel base's force feedback for the vehicle driven,
    /// through the AZOM plugin's step actions (docs/adr/ADR-0016). Off by default: it changes the wheel base and AZOM's
    /// profile.
    /// </summary>
    public bool ForceFeedbackEnabled { get; set; }

    /// <summary>
    /// Gets or sets the steering lock and force feedback for every ETS2 vehicle (ETS2 has no cars); <see langword="null"/> (a
    /// damaged settings file) sets the defaults.
    /// </summary>
    public Steering.WheelSet WheelEts2Trucks
    {
        get => _wheelEts2Trucks;
        set => _wheelEts2Trucks = value ?? Steering.WheelSet.TruckDefaults();
    }

    /// <summary>
    /// Gets or sets the steering lock and force feedback for ATS trucks; <see langword="null"/> (a damaged settings file)
    /// sets the defaults.
    /// </summary>
    public Steering.WheelSet WheelAtsTrucks
    {
        get => _wheelAtsTrucks;
        set => _wheelAtsTrucks = value ?? Steering.WheelSet.TruckDefaults();
    }

    /// <summary>
    /// Gets or sets the steering lock and force feedback for ATS cars (<see cref="WheelAtsCarList"/>); <see langword="null"/>
    /// (a damaged settings file) sets the defaults.
    /// </summary>
    public Steering.WheelSet WheelAtsCars
    {
        get => _wheelAtsCars;
        set => _wheelAtsCars = value ?? Steering.WheelSet.CarDefaults();
    }

    /// <summary>
    /// Gets or sets the ATS vehicles that take <see cref="WheelAtsCars"/>: game vehicle ids (<c>ford.victoria_06</c>) or
    /// whole brands (<c>ford</c>), separated by commas (<see cref="Steering.VehicleClassifier"/>). Every other vehicle is a
    /// truck. Saved under the key of 1.17.0-dev.1 to dev.3, when the list was for both games.
    /// </summary>
    [JsonProperty("SteeringLockCars")]
    public string WheelAtsCarList { get; set; } = Steering.VehicleClassifier.DefaultCars;

    /// <summary>
    /// Gets or sets a value indicating whether the plugin serves the wheel data (vehicle class, steering lock, AZOM's force
    /// feedback settings, the base's live torque, angle and temperatures, and the truck's cab and driver's head) as JSON at
    /// <c>http://127.0.0.1:</c><see cref="WheelDataPort"/><c>/wheel</c>, for logging tools on this PC (docs/adr/ADR-0016).
    /// </summary>
    public bool WheelDataEnabled { get; set; }

    /// <summary>Gets or sets the port the wheel data is served on.</summary>
    public int WheelDataPort { get; set; } = Steering.WheelDataServer.DefaultPort;

    private Steering.WheelSet _wheelEts2Trucks = Steering.WheelSet.TruckDefaults();
    private Steering.WheelSet _wheelAtsTrucks = Steering.WheelSet.TruckDefaults();
    private Steering.WheelSet _wheelAtsCars = Steering.WheelSet.CarDefaults();

    // The one set for both games of 1.17.0-dev.1 to dev.3, read once into the per-game sets and never written again:
    // the truck values go to both games' trucks, the car values to ATS cars. Write-only for the JSON reader.
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    private int? SteeringLockTruckDegrees
    {
        get => null;
        set
        {
            if (value is { } degrees)
            {
                WheelEts2Trucks.LockDegrees = degrees;
                WheelAtsTrucks.LockDegrees = degrees;
            }
        }
    }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    private int? SteeringLockCarDegrees
    {
        get => null;
        set
        {
            if (value is { } degrees)
            {
                WheelAtsCars.LockDegrees = degrees;
            }
        }
    }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    private Steering.ForceFeedbackValues? TruckForceFeedback
    {
        get => null;
        set
        {
            if (value is not null)
            {
                WheelEts2Trucks.ForceFeedback = value.Copy();
                WheelAtsTrucks.ForceFeedback = value.Copy();
            }
        }
    }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    private Steering.ForceFeedbackValues? CarForceFeedback
    {
        get => null;
        set
        {
            if (value is not null)
            {
                WheelAtsCars.ForceFeedback = value.Copy();
            }
        }
    }

    /// <summary>
    /// Gets or sets where <c>Lights.AutoHighBeam</c> comes from: the game's option in the loaded profile
    /// (default), or a fixed value for when the plugin can't find the profile or picks the wrong one.
    /// </summary>
    public AutoHighBeamMode AutoHighBeam { get; set; } = AutoHighBeamMode.AutoDetect;

    /// <summary>
    /// Gets or sets where <c>Units.*</c> comes from: the game's Regional settings in the loaded profile
    /// (default), or one of the game's region presets.
    /// </summary>
    public UnitsMode Units { get; set; } = UnitsMode.AutoDetect;

    /// <summary>
    /// Gets or sets a value indicating whether the plugin page reads its update channel for a newer release the first time
    /// it opens in a SimHub session (docs/adr/ADR-0009, ADR-0011). "Check now" works either way.
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Gets or sets which releases the plugin page offers: releases only (default), or pre-releases (dev builds) too
    /// (docs/adr/ADR-0009).
    /// </summary>
    public UpdateChannel UpdateChannel { get; set; } = UpdateChannel.Stable;

    /// <summary>
    /// Gets or sets a value indicating whether the Settings tab suggests installing Navigation Dash while it is not
    /// installed (docs/adr/ADR-0010); "Not now" turns it off.
    /// </summary>
    public bool SuggestNavigationDash { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Settings tab suggests installing the Trucker Information dashboard while
    /// it is not in SimHub (docs/adr/ADR-0013); "Not now" turns it off.
    /// </summary>
    public bool SuggestTruckerInformation { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Trucker Information block shows its table of backups (docs/adr/ADR-0013,
    /// backups); hidden for a new install.
    /// </summary>
    public bool TruckerInformationBackupsShown { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the Air pressure rows show the table of learned air tanks (docs/adr/ADR-0017,
    /// table); hidden for a new install.
    /// </summary>
    public bool AirTanksShown { get; set; }

    /// <summary>
    /// Gets or sets the ETS2 folder the radar data builder reads, picked on the page when Steam does not have the game;
    /// empty: the one Steam has (docs/adr/ADR-0012).
    /// </summary>
    public string Ets2GameFolder { get; set; } = "";

    /// <summary>
    /// Gets or sets the ATS folder the radar data builder reads, picked on the page when Steam does not have the game;
    /// empty: the one Steam has (docs/adr/ADR-0012).
    /// </summary>
    public string AtsGameFolder { get; set; } = "";

    /// <summary>
    /// Gets or sets a value indicating whether every ETS2 and ATS drive is recorded for the drive history (docs/adr/ADR-0018);
    /// off for a new install: the files name the player's profile and mods, and take disk space.
    /// </summary>
    public bool DriveHistoryEnabled { get; set; }

    /// <summary>
    /// Gets or sets the drive history's folder, picked on the History tab; empty: <c>Drives</c> in the plugin's folder of
    /// SimHub's common storage.
    /// </summary>
    public string DriveHistoryFolder { get; set; } = "";

    /// <summary>
    /// Gets or sets a value indicating whether the History tab's Advanced section is unfolded: the telemetry recording for
    /// tests, which few players need.
    /// </summary>
    public bool HistoryAdvancedSectionExpanded { get; set; }

    /// <summary>Gets or sets a value indicating whether the Settings tab's General section is unfolded.</summary>
    public bool GeneralSectionExpanded { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Settings tab's Wheel base section is unfolded; folded for a new install,
    /// since most players have no MOZA base.
    /// </summary>
    public bool WheelBaseSectionExpanded { get; set; }

    /// <summary>Gets or sets a value indicating whether the Settings tab's Data builder section is unfolded.</summary>
    public bool DataBuilderSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Settings tab's Updates section is unfolded.</summary>
    public bool UpdatesSectionExpanded { get; set; } = true;
}
