# DevDogs.TruckSimulator

A [SimHub](https://www.simhubdash.com/) plugin that adds extra properties, events and actions for
**Euro Truck Simulator 2** and **American Truck Simulator**.

<img src="docs/images/plugin-icon.svg" width="48" alt="Plugin icon"> In SimHub it appears in the left
menu as **Truck Simulator**.

## Install

1. Download `DevDogs.TruckSimulator-<version>.zip` from the newest `trucksimulator-v*` release in the
   [packages repo](https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/tree/main/products/trucksimulator)
   (or from this repository's releases page).
2. Close SimHub.
3. Extract the zip into the SimHub folder, next to `SimHubWPF.exe` (usually `C:\Program Files (x86)\SimHub`).
4. Start SimHub and enable **DevDogs Truck Simulator** when SimHub asks.

To uninstall, close SimHub and delete the `DevDogs.TruckSimulator.*` files from the SimHub folder.

## Updates

From 1.6.0 the plugin page tells you when a newer release is out: the first time you open it in a SimHub
session, it looks for the newest release and shows a notice above the tabs. Nothing is installed until you click
**Install**: the plugin downloads the release zip, checks its size and SHA-256, puts the new files in place (the
running version keeps working) and offers **Restart SimHub** to start using it. A new major version also warns that
it renames or removes properties, so dashboards may need changes.

From 1.11.0 the page looks in the [DevDogs.TruckSimulator packages
repo](https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator) (the plugin's update channel file there) and
downloads from its releases; 1.6.0 to 1.10.0 read this repository's releases, which keep being published too
([ADR-0011](docs/adr/ADR-0011-update-from-the-packages-repository.md)).

From 1.11.1 the page can also install `DevDogs.TruckSimulator.DataBuilder.exe`, the radar data builder a later
release adds ([ADR-0012](docs/adr/ADR-0012-build-the-radar-camera-list-on-the-players-pc.md)). 1.6.0 to 1.11.0
cannot install that release from the page: install it by hand once.

From 1.13.0 the notice also shows in the *Truck Simulator* block of the Settings tab's **Updates** section, where
each DevDogs plugin has a block of the same shape (an add-on such as Navigation Dash brings its own). On the bar
above the tabs the notice names the plugin (*Truck Simulator version 1.13.1 is available*), and an add-on can show
its own notice under it (Navigation Dash 1.22.0 does when it has a newer version).

Turn the check off with *Check for updates when this page opens* in Settings; **Check now** works either way.
If the page cannot install a release (for example the SimHub folder is not writable), its notice links the
release page for a manual install. Design: [ADR-0009](docs/adr/ADR-0009-update-from-github-releases.md),
[ADR-0011](docs/adr/ADR-0011-update-from-the-packages-repository.md).

From 1.7.0, *Update channel* in Settings picks what the page offers. **Stable** (the default) offers releases
only. **Pre-release** also offers pre-releases, test builds of the next version published as pre-releases (the
packages repo's beta channel from 1.11.0), and the release that follows them; the notice names them, for example *Pre-release 1.7.0-dev.2 is
available*. Pre-releases can have bugs. Neither channel installs an older version: after switching back to
Stable you keep the pre-release until a newer release is out. Versions before 1.7.0 offer releases only.

Requires SimHub 9.x on Windows.

### The Trucker Information dashboard

From 1.14.0 the Settings tab's **Updates** section also looks after the
[Trucker Information](https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/tree/main/products/truckerinformation)
dashboard. While it is not in SimHub, a card offers **Install Trucker Information** (**Not now** hides the card).
Once it is installed, its block shows its version and offers newer ones, with the same check and channel as this
plugin (it has no settings of its own). The page puts the dashboard straight into SimHub's `DashTemplates` folder
and SimHub shows it at once; the copy you had is kept next to it as `Trucker Information_<date>_<time>.zip`, so
changes you made in Dash Studio are not lost (close the dashboard in Dash Studio before updating). From 1.17.0
the block's **Backups** row counts those zips and their size: **Show** lists them with the version each holds, and
**Restore** puts one back (the dashboard you have is kept as a backup first); **Delete** and **Delete all** move them to
the Recycle Bin. Only zips named exactly so count: never another dashboard's, and never the installed dashboard. Fonts it brings
that SimHub does not have are added to SimHub's `DashFonts`, which SimHub loads after a restart. A dashboard folder
that links to another folder is never changed. Design:
[ADR-0013](docs/adr/ADR-0013-install-and-update-the-trucker-information-dashboard.md).

## The plugin page

Open **Truck Simulator** in SimHub's left menu:

- **Settings**, in four sections that can each be folded away:
  - **General:** over-speed margin (one in km/h, one in mph; the Units speed unit picks which), wear warning level,
    automatic high beams (Auto-detect / Always on / Always off), units (Auto-detect / Europe / UK / USA, also metric
    or imperial dashboard units), the speed-camera radar's alert distance, cone angle and "only cameras facing my
    direction" filter, and the learned air tanks: a table to edit or forget each, and **Forget all** (see
    [Air pressure](#air-pressure)).
  - **Wheel base:** a MOZA wheel base's steering lock and force feedback for ETS2 trucks, ATS trucks and ATS cars,
    through the AZOM plugin (see [Wheel base (MOZA)](#wheel-base-moza)). Folded until you open it.
  - **Data builder:** the radar's camera lists (see [Camera lists from your game](#camera-lists-from-your-game)) and
    the company data from your active mods (see [Company data from your mods](#company-data-from-your-mods)).
  - **Updates:** the update check and channel, for this plugin and for each add-on, and the Trucker Information
    dashboard's install and updates (see [Updates](#updates)).
- **Live telemetry:** switch on to see what this plugin reads from the game (each value with the SimHub
  property it comes from), every value it publishes, and its recent events. Only this plugin's data,
  so its values can't be confused with SimHub's own. Off by default; refreshed only while the tab is open.
- **History:** switch *Record every drive* on to have each drive recorded by itself, and see, note, lock and delete the
  drives by game, profile and truck, or drive one again in Navigation Dash's simulator (see [Drive history](#drive-history)).
  Its *Advanced* part has the recording for tests (see [Telemetry recording](#telemetry-recording)).
- **Add-on tabs:** other DevDogs plugins can show their settings here as a tab of their own, for example
  **Navigation Dash** from [DevDogs.TruckSimulator.NavigationDash](https://github.com/DevilDogTG/SimHub.Plugins.TruckSimulator.NavigationDash)
  1.3.0 or newer. Their own SimHub page stays; turn off its *Show in left main menu* switch under SimHub's
  **Add/remove features** if you only want the tab. The version line at the top of the page names each add-on
  with its version, for example `Version 1.4.0 · Navigation Dash 1.5.1`.

## Properties

Every name below is prefixed with `DDTruckPlugin.`, for example `DDTruckPlugin.Job.Status`.

### Dashboard
| Property | Type | Meaning |
|---|---|---|
| `Dashboard.DisplayUnitMetric` | bool | Dashboards should show metric units: km, not miles, in the **Units** setting (the game's own on Auto-detect). `SwitchDisplayUnit` turns it over until the units change or SimHub restarts. |

### Damage
| Property | Type | Meaning |
|---|---|---|
| `Damage.WearAverage` | number | Average wear of cabin, chassis, engine, transmission and wheels, in percent (0–100). |
| `Damage.WearWarning` | bool | Average wear is above the wear warning level setting. |

### Drivetrain
| Property | Type | Meaning |
|---|---|---|
| `Drivetrain.GearDashboard` | text | Gear label: `N`, `R1`…, the gear number, or `C1`/`C2` crawler gears on 12+2 gearboxes (road gears renumbered from 1). |
| `Drivetrain.PeakTorque` | bool | Engine speed is inside the truck's peak-torque band. |
| `Drivetrain.PeakTorque.Min` / `.Max` | number | The peak-torque band, in RPM (known per base truck; 1000–1300 otherwise). |
| `Drivetrain.FuelRangeStable` | number | Fuel range in km, holding the last value while the game briefly reports 0. |
| `Drivetrain.FuelValue.AverageConsumptionLitresPer100Mile` | number | Average consumption, litres per 100 miles. |
| `Drivetrain.FuelValue.AverageConsumptionMilesPerGallonUK` | number | Average fuel economy, miles per UK gallon. |
| `Drivetrain.FuelValue.AverageConsumptionMilesPerGallonUS` | number | Average fuel economy, miles per US gallon. |

### Engine and lights
| Property | Type | Meaning |
|---|---|---|
| `Engine.Starting` | bool | The engine is cranking (turning but not yet running). |
| `Lights.HazardWarningOn` | bool | Hazard lights are on (both blinkers), held steady between flashes. |
| `Lights.AutoHighBeam` | bool | The game's "Automatic high beams" option is on, so the game may dim the high beams while the switch stays on. |

`Lights.AutoHighBeam` comes from the loaded profile's `config.cfg` (`g_automatic_high_beams`). The plugin
learns the profile from the game's `game.log.txt` and re-reads the file whenever the game writes it, which
it does as soon as Options is applied. It is `false` when the game is not running or the profile can't be
found. If the plugin picks the wrong profile, set **Automatic high beams** on the Settings tab to
**Always on** or **Always off**.

### Air pressure
| Property | Type | Meaning |
|---|---|---|
| `Air.TankMax` | number | The truck model's full air pressure, in psi (multiply by `Units.PressureFactor` for the game's unit): learned as you drive, else the game's tank (ETS2 10 bar = 145.04 psi, ATS 8.5 bar = 123.28 psi). Never 0. |
| `Air.HasAir` | bool | The vehicle has an air system: false for the ATS cars (the **ATS cars** list of the Wheel base section, the Road Trip cars unless changed), true otherwise and while the vehicle is not known yet. |

The game reports the air pressure but not how much the tank holds, so a dashboard's air gauge can scale to
`Air.TankMax`. The plugin learns it per game and truck model (`Truck.Id`, for example `man.tgx_euro6`) and keeps it
after SimHub restarts: a reading above the value raises it at once, and a fill that stops lower (the pressure rose with
the engine running, then stayed level for 10 seconds of play) lowers it, so it follows parts you change in a garage.
Readings of 250 psi or more and one-update spikes are ignored, and nothing is learned while the game is paused. The
values are in `PluginsData\Common\DevDogs.TruckSimulator\air-tanks.json` in SimHub's folder. **Learned air tanks** on
the Settings tab counts them; **Show** lists every model learned with its full pressure in the game's unit (the Units
setting; a game not running: ETS2 bar, ATS psi), marks the truck you drive, and has for each **Edit** (type a
correction; play can still raise or lower it) and **Forget** (back to the game's tank, learned again as it fills).
**Forget all** does that for every model. Design: [ADR-0017](docs/adr/ADR-0017-learn-each-truck-models-air-tank.md).

### Units
How the game shows values (Options, Regional settings), so a dashboard can show metric telemetry the same
way: multiply by the `…Factor`, then write the `…Unit`.

| Property | Type | Meaning |
|---|---|---|
| `Units.FromGame` | bool | The units come from the loaded profile (not the setting or the metric default). |
| `Units.SpeedUnit` / `Units.SpeedFactor` | text / number | `km/h` or `mph`; multiply km/h by the factor. |
| `Units.DistanceUnit` / `Units.DistanceFactor` | text / number | `km` or `mi`; multiply km by the factor. |
| `Units.ShortDistanceUnit` / `Units.ShortDistanceFactor` | text / number | `m` or `yd`; multiply metres by the factor. |
| `Units.WeightUnit` / `Units.WeightFactor` | text / number | `t`, `LT` (long tons), `ST` (short tons) or `lb`; multiply kg by the factor. |
| `Units.TemperatureUnit` / `Units.Fahrenheit` | text / bool | `°C` or `°F`; °F = °C × 1.8 + 32. |
| `Units.VolumeUnit` / `Units.VolumeFactor` | text / number | `L` or `gal` (US or imperial, as the game is set); multiply litres by the factor. |
| `Units.PressureUnit` / `Units.PressureFactor` | text / number | `bar` or `psi`; multiply psi (the air pressure telemetry) by the factor. |
| `Units.FuelEconomy` / `Units.FuelEconomyUnit` | number / text | Average fuel economy in `L/100km`, `mpg` or `km/L`; 0 before the game reports an average. |
| `Units.CurrencyCode` / `Units.CurrencyRatio` | text / number | The money currency, for example `EUR`; multiply native money (EUR in ETS2, USD in ATS) by the ratio. |
| `Units.CurrencyPrefix` / `Units.CurrencySuffix` | text | Written before (after any minus sign) and after the amount, for example `€` or ` Kč`. |

The units come from the loaded profile's `config.cfg` (`g_mph`, `g_pounds`, `g_fahrenheit`, `g_psi`, `g_gallon`,
`g_mpg`, `g_currency`), read like `Lights.AutoHighBeam`. With the game not running or the profile not found they
are metric with the native currency. If the plugin picks the wrong profile, set **Units** on the Settings tab to a
region preset. The currency list and rates are the game's own (`def/economy_data.sii`, 1.62.3).

### Job and navigation
The job properties describe whichever job you have: a freight job, a special transport, an ATS Road Trip car job or
an ETS2 Coaches bus line (docs/adr/ADR-0014). Use `Job.Kind` to show a dash layer per kind.

| Property | Type | Meaning |
|---|---|---|
| `Job.Kind` | text | `None`, `Freight`, `Special` (special transport), `Car` (Road Trip) or `Bus` (Coaches). |
| `Job.Status` | text | `None`, `Taken`, `Loading`, `Ongoing`, `Completed` or `Abandoned`, from the game's own signals. A freight job or special transport is `Taken` until its cargo is on the truck (your own trailer loaded, or a company trailer attached at the pickup), `Loading` at the pickup, then `Ongoing`; it is `Completed` or `Abandoned` when the game delivers or cancels it, which SimHub sees once you leave the results screen. A car job or bus line has no `Loading`; it is `Ongoing` once it has a route, and completed or abandoned when the game ends it. `Completed` and `Abandoned` show for 2 seconds. |
| `Job.InProgress` | bool | A job is under way: a freight job while the game reports one, a car job or bus line until the game ends it. |
| `Job.Source.Company` / `Job.Source.City` | text | Where the job starts. A bus line: the stop of the current leg (no city). |
| `Job.Destination.Company` / `Job.Destination.City` | text | Where it goes. A bus line: the next stop. A special transport's companies come from your game's save and map, named as your active mods name them; `Special transport` until they are known. The company it starts from is found when you take the job and kept across restarts; if SimHub was off then, it may stay `Special transport`. |
| `Job.Cargo` | text | The cargo's name (its id when the game gives no name); empty for a bus line. |
| `Job.Income` | number | The job's pay in the game's base currency (euro in ETS2, dollar in ATS), as the game reports it. |
| `Job.RemainingDeliveryTime.Minutes` | number | The whole time left, in in-game minutes. A bus line: to the next stop's arrival. |
| `Job.Bus.StopIndex` / `Job.Bus.StopCount` | number | Stop n of m: the stop being driven to, and the stops after the start. |
| `Job.Bus.NextStop` / `Job.Bus.NextStopType` | text | The next stop's name and type. |
| `Job.Bus.MinutesToArrival` / `Job.Bus.MinutesToDeparture` | number | In-game minutes until the planned arrival at the next stop, and until the bus must leave the current one. |
| `Job.Bus.PassengersBoarding` / `Job.Bus.PassengersLeaving` | number | Passengers the game plans to board at the current stop and to leave at the next. |
| `Job.Bus.Satisfaction` | number | The passengers' average satisfaction. |
| `Job.Car.PrioritizesTime` / `.PrioritizesAppearance` / `.PrioritizesHandling` | bool | What the car job's customer cares most about. |
| `Job.OverSpeedLimit` | bool | Speed is above the road's limit plus the over-speed margin: the km/h or the mph one, for the speed unit of the **Units** setting (the game's own on Auto-detect). |
| `Job.OverSpeedLimitPercentage` | number | 0–1: position of the speed between the limit and the limit plus the margin. |
| `Job.NextRestWarning` | bool | Less than one in-game hour until the driver must rest. |
| `Job.RemainingDeliveryTime.Time.Days` / `.Hours` / `.Minutes` | number | Delivery time left (a bus line: to the next stop), split into days, hours (0–23) and minutes (0–59). |
| `Navigation.TotalDaysLeft` / `.TotalHoursLeft` / `.Minutes` | number | Route time left, split into days, hours (0–23) and minutes (0–59). |

### City and country names
| Property | Type | Meaning |
|---|---|---|
| `L.Job.CitySource` / `L.Job.CityDestination` | text | Source and destination city of the job, whatever its kind. |
| `L.Job.CountrySource` / `L.Job.CountryDestination` | text | Source and destination country. |
| `L.A.Job.…` (same four names) | text | The same names using ASCII characters only (`Kraków` → `Krakow`). |
| `L.A.Job.CitySourceFromSDK` / `L.A.Job.CityDestinationFromSDK` | text | The city names as the game reports them, in ASCII. |

Translated names are not included yet; these properties show the names the game reports.

### Speed-camera radar (ETS2 and ATS)
Warns when a fining speed camera, or in ATS a police speed trap, is ahead. Both come from the game's map
(built in: ETS2 1.62.3.3, 709 cameras; ATS 1.62.2.2, 5 cameras and 16 parked police cars that check your
speed). A camera counts only when it faces your direction of travel, because that is the only traffic it fines
(cameras that fine both directions, and police traps, count from either side). In real
drives the game fined about 25 m before the camera, so the default 350 m alert gives plenty of warning.

#### Camera lists from your game

The list that comes with the plugin is read from one game version with one set of DLC. The Settings tab can build
the list from your own installed game instead: in the **Data builder** section, **Build from my game** next to ETS2 or
ATS.
The build reads the base game and your DLC (not mods) for a few seconds to a minute, then the radar uses that list
right away, without restarting SimHub; **Build again** after a game update (the card says when the list is older
than the game you last ran). Building needs the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
(x64); without it the radar uses the built-in list. Lists built from your game are in
`%LOCALAPPDATA%\DevDogs\TruckSimulator\radar`; delete a game's folder there to go back to the built-in list. A game
that is not in your Steam libraries can be picked by its folder. Design:
[ADR-0012](docs/adr/ADR-0012-build-the-radar-camera-list-on-the-players-pc.md).
The same build also lists your game's company depots, which name a special transport's companies (`Job.Source.Company`
and `Job.Destination.Company`); without a build, the depot list that comes with the plugin is used. A mod your profile
has active that renames companies (for example to real brands) names them, as in the game
([ADR-0014](docs/adr/ADR-0014-one-job-model-for-every-job-kind.md)), from the
[company data](#company-data-from-your-mods).

#### Company data from your mods

Mods such as DriveDogs: World or Real Companies rename the game's companies and bring their logos. The plugin reads
the mods active in your loaded profile and keeps what each one changes, as the game shows it: when two mods change the
same company, the one higher in Mod Manager wins. Nothing to set up and no button to press: while the game runs, the
plugin checks the profile every few seconds, and a mod it has not seen (or a new version of it) takes about a second
to read. Special transport jobs name their companies with it, and Navigation Dash shows these names and logos on its
map from its version that no longer builds company data itself.

The **Company data** card in the **Data builder** section lists what was built on this PC, per game: each mod with the
companies it renames or adds, its logos, and whether it is **In use** in the loaded profile, **Not in use**, or **Mod
not found** (an older version you removed). **Delete** one, or **Delete unused** for all that are not in use; a mod
still active is simply read again. The data is in `%LOCALAPPDATA%\DevDogs\TruckSimulator\companies`. Design:
[ADR-0015](docs/adr/ADR-0015-company-data-from-the-profiles-active-mods.md).

| Property | Type | Meaning |
|---|---|---|
| `Radar.CameraAhead` | bool | A camera facing your direction, or a police trap, is ahead within the alert distance and cone. |
| `Radar.Kind` | text | What is ahead: `Camera` or `Trap`; empty when none. |
| `Radar.TrapAhead` | bool | The alert is for a police speed trap (ATS). |
| `Radar.Distance` | number | Distance to it: metres or miles, as `Dashboard.DisplayUnitMetric` says; 0 when none. |
| `Radar.DistanceMeters` | number | Distance to it in metres, whatever the units. |
| `Radar.CameraModel` | text | The camera or trap model, for example `speed_camera_ch` or `police_sc`. |
| `Radar.OverSpeed` | bool | A camera is ahead and you are above the limit plus the over-speed margin (as `Job.OverSpeedLimit`). |
| `Radar.Debug.*` | | Cameras loaded, database game version, list in use (`ListSource`: `built` from your game or `built-in`), truck X/Z, nearest camera (any direction) with distance, model and facing angle, alert counters. |

The radar holds an alert until the camera is alongside, lets a nearer camera take over, and keeps the
alert through pauses. Example dashboard: `examples/dashboards/DDTruck Radar Test`.

### Wheel base (MOZA)
The **Wheel base** section of the Settings tab (folded until you open it) sets a MOZA wheel base for what you drive,
through the AZOM SimHub plugin. It keeps one set of values for each game and vehicle, side by side in one table:
**ETS2 trucks**, **ATS trucks** and **ATS cars**; the column in use is marked *now*. Every ETS2 vehicle takes the ETS2
trucks set; in ATS, the vehicles in **ATS cars** take the ATS cars set and every other one the ATS trucks set. Beside
*Control through AZOM*, a line says whether AZOM and the base are there, and the base's lock.

- **ATS cars** lists the vehicles that take the ATS cars set, by the game's vehicle id (`ford.victoria_06`) or a whole
  brand (`ford`), separated by commas (*Edit list* opens it). It starts with the 8 Road Trip cars of ATS 1.62. A
  vehicle's id is shown in the Live telemetry tab (`Truck.Id`) and in SimHub's log
  (`steering lock: vehicle.ford.victoria_06 is a car (Ats)`).
- Values change when you change between a truck and a car or between games (or change a value in the table), never on
  every update. The game's truck values are put back when the game stops, when you turn a switch off and when SimHub
  closes, so the next game does not start with the car values. AZOM would not put them back by itself.

#### Steering lock
With **Steering lock** on (off by default), the plugin sets the base's lock to lock from the set: 1800° for trucks and
1080° for ATS cars unless you change them. It goes through the UDP control AZOM serves on this PC (`127.0.0.1:40288`;
in AZOM it is on unless turned off; MOZA Pit House serves it too).

- The base keeps its settings in memory that wears with writing: the plugin reads the base first and writes only when
  it is not at the lock already.
- SimHub's log says what was done: `DevDogs.TruckSimulator: steering lock: ...`; AZOM logs
  `[PitHouseUdp] PacketId 3 SteerLock write applied`.

| Property | Type | Meaning |
|---|---|---|
| `SteeringLock.VehicleClass` | text | `Truck` or `Car`; empty when both switches are off or no vehicle is known yet. |
| `SteeringLock.Target` | number | The lock for the vehicle driven, in degrees lock to lock; 0 when off or not known. |
| `SteeringLock.Applied` | number | The base's lock as the plugin last read or wrote it, in degrees; 0 before it has. |

#### Force feedback
With **Force feedback** on (off by default), the plugin also sets the base's FFB strength, damper, friction, spring,
steering wheel inertia and game effects (AZOM's four game effect gains together) from the set. The ATS car values to
start with give the wheel weight at any speed (damper 50 %, friction 20 %, spring 30 %); the truck values are 100 % /
35 % / 15 % / 0 % / 1500 / 100 %. Set the truck values to the ones you use: in a truck they replace AZOM's.

- It uses AZOM's own step buttons (`MozaPlugin.AZOM.<Name>Up` / `Down` / `UpCoarse` / `DownCoarse`), so each change is
  what moving AZOM's slider does: AZOM writes the base and saves its profile. Values move in AZOM's steps (5 %, 50 for
  the inertia).
- Only the values that differ are changed (truck to car with the starting values is 6 steps). The plugin reads AZOM's
  values each time, so if SimHub or the PC stops while you are in a car (AZOM's profile then keeps the car values), the
  next truck you drive gets the truck values back.
- SimHub's log says what was changed: `DevDogs.TruckSimulator: <vehicle> (car, Ats): force feedback Damper 35 -> 50, ...`.
  The plugin waits a moment between steps and reads every value again after the last one; a value an old answer of
  the base moved back is stepped again (the log says so).

#### Wheel data for tools
With **Wheel data for tools** on (Wheel base, Advanced; off by default), the plugin answers
`GET http://127.0.0.1:8891/wheel` (the port is a setting) with one JSON object, for logging tools on this PC (read only;
not reachable from other PCs):

```json
{"time": "2026-12-20T04:30:00.123Z", "unixMs": 1797741000123, "game": "Ats",
 "vehicleId": "vehicle.ford.victoria_06", "vehicleClass": "Car", "lockTarget": 900, "lockApplied": 900, "ffbSet": "Car",
 "azom": {"BaseConnected": true, "CurrentTorque": 2.3, "CurrentTorqueRaw": -2.3, "MaxTorque": 6.1, "TorqueLimit": 9,
          "SteeringAngle": -45.2, "SteeringPosition": 47.5, "MotorTemp": 41, "MosfetTemp": 38, "McuTemp": 35, "BaseState": 1,
          "FfbStrength": 115, "Torque": 100, "Rotation": 900, "Damper": 50, "Friction": 20, "Inertia": 100, "Spring": 30,
          "NaturalInertia": 1500, "GameDamper": 100, "GameFriction": 100, "GameInertia": 100, "GameSpring": 100,
          "SpeedDamping": 0, "SpeedDampingPoint": 0, "RoadSensitivity": 5},
 "cabin": {"x": 0.0012, "y": -0.0031, "z": 0.0008, "heading": -0.05, "pitch": -0.62, "roll": 0.41,
           "angularVelocityX": -2.1, "angularVelocityY": 0.3, "angularVelocityZ": 1.2,
           "angularAccelerationX": -15.4, "angularAccelerationY": 0.8, "angularAccelerationZ": 6.7},
 "head": {"x": 0.004, "y": -0.002, "z": 0.001, "heading": 0, "pitch": 0, "roll": 0}}
```

- `vehicleClass` / `ffbSet`: `Truck`, `Car`, or empty when not known or off; `lockTarget` / `lockApplied`: degrees, 0
  when not known.
- `azom` holds the AZOM plugin's own SimHub properties (`MozaPlugin.AZOM.<Name>`), `null` when AZOM does not have one.
  Measured by the base: `CurrentTorque` (motor torque, Nm, unsigned) and `CurrentTorqueRaw` (signed), which AZOM reads
  5 times a second; `MaxTorque` (the peak this game session); `SteeringAngle` (degrees) and `SteeringPosition` (0..100,
  50 = centre) from the wheel's own input; the temperatures, in AZOM's unit. `TorqueLimit` is the base's rated torque
  (Nm). The others are AZOM's Base-tab settings in its units (-1 when the base does not support one).
- Not given by AZOM: clipping and wheel speed (work them out from the torque and the angle over time).
- `cabin` and `head` (1.20.0): the truck's cab and the driver's head from the game's telemetry, as of SimHub's last data
  update (SCS SDK channels `truck.cabin.offset`, `truck.cabin.velocity.angular`, `truck.cabin.acceleration.angular` and
  `truck.head.offset`; in SimHub `GameRawData.TruckValues.Positioning.CabinOffset` / `.HeadOffset` and
  `GameRawData.TruckValues.CurrentValues.AccelerationValues.CabinAngularVelocity` / `.CabinAngularAcceleration`). Every
  key is always there, `null` when no game runs or the game does not give the value.
  - Axes are the SDK's: x to the right, y up, z backwards. Positions in **metres**; angles in **degrees** (the SDK gives
    fractions of a full turn; the plugin multiplies by 360). `heading`: -180..180, turning left is positive; `pitch`:
    the front going up is positive (so the cab pitching forward under braking reads negative); `roll`: as the SDK
    measures it, counterclockwise looking along the roll axis.
  - `cabin.x` ... `cabin.roll`: the cab's offset from its rest position on the chassis (vehicle space).
  - `cabin.angularVelocityX/Y/Z` in **degrees per second** and `cabin.angularAccelerationX/Y/Z` in **degrees per
    second²** (the SDK gives rotations per second): the cab's rotation in cab space, about x (pitch), y (yaw) and z
    (roll). The SDK does not spell out their signs; by the right-hand rule a positive x is the front going up and a
    positive z the right side going up. Check the sign against a braking test before fitting to it.
  - `head`: the driver's head offset from its default position in the cab (cab space). It jumps when you switch cameras
    or camera presets.
  - **`cabin` is 0 when the truck's cab has no suspension in the game** (checked in ATS 1.62 on 2026-12-22): its cab
    file, `/def/vehicle/truck/<truck>/cabin/<cab>.sii`, then has `suspension: false`, which fixes the cab to the frame.
    In the base game that is 20 of the 61 cabs, every cab of `volvo.vnl` (the 2014 VNL), `kenworth.t680` (the older
    T680), `peterbilt.389`, `peterbilt.579`, `intnational.9900i`, `westernstar.5700xe` and `westernstar.57x`; a mod can
    change it. With the suspension on (`suspension: true`, `suspension_type: hinge2air`) the VNL day cab's values move:
    pitch and roll up to about 2.5 degrees, position up to about 3 cm, and `pitch` about -0.4 while braking at 0.55 to
    0.59 g (front down). The other trucks' cabs use `hinge2air` in the base game; they have not been logged yet, and
    neither has ETS2.
  - **`head` holds only the seat position you set** in ATS 1.62 (it changes when you adjust the seat), not the head
    motion you see in the interior camera, so head motion cannot be logged from the telemetry today.

### Recording
| Property | Type | Meaning |
|---|---|---|
| `DriveHistory.Recording` | bool | The drive history is recording a drive, also while the game is paused in it. |
| `Recorder.Recording` | bool | A telemetry recording is running or waiting for game data. |

## Events and actions

| Event | When |
|---|---|
| `DamageIncrease` | Average wear rose by more than one percentage point (not on start-up). |
| `JobTaken`, `JobLoading`, `JobOngoing`, `JobCompleted`, `JobAbandoned` | `Job.Status` changes. |
| `JobReset` | The `JobStatusReset` action ran. |
| `RadarCameraAhead` / `RadarCameraPassed` | A camera or police trap came into the alert zone / was passed or left behind. |

| Action | Does |
|---|---|
| `SwitchDisplayUnit` | Turns `Dashboard.DisplayUnitMetric` over until the units change or SimHub restarts (not saved). |
| `JobStatusReset` | Forgets the tracked job so the status is worked out again. |
| `ToggleTelemetryRecording` | Starts or stops a telemetry recording. |
| `StartNewDrive` | Ends the drive the history is recording and starts another, for example to compare two settings. Only while **Record every drive** is on. |
| `MarkMoment` | Writes this moment into the drive the history is recording, to find it again later. For a button on the wheel; works in a pause too. |
| `SetTruckSteeringLock` / `SetCarSteeringLock` | Sets the MOZA base to the running game's truck / car lock now, until you next change between a truck and a car. Only while **Steering lock** is on; ETS2 has no car lock. |

## Moving from TruckSimulatorPlugin

Both plugins can be installed side by side. Property names after the prefix are the same, so moving a
dashboard over is a find-and-replace of `TruckSimulatorPlugin.` with `DDTruckPlugin.`. Values that
differ because the original had a bug are listed in the [changelog](CHANGELOG.md).

## Drive history

With **Record every drive** on (History tab; off by default), every ETS2 and ATS drive is written to two files:

```
<SimHub>\PluginsData\Common\DevDogs.TruckSimulator\Drives\<ETS2|ATS>\<profile>\<truck id>\
  20261224-183000Z.csv.gz   the drive, 20 rows a second (gzip-compressed CSV, about 25 MB per hour)
  20261224-183000Z.json     what it is: truck, trailers, cargo, mods and versions, length, your note
```

- **A drive** starts when you drive and ends when the game closes, the profile or the truck changes, you change one of the
  game options below or your mods, or you run `StartNewDrive`. A pause writes nothing; a loading screen, a teleport and a
  ferry stay inside the drive and are noted. Less than a minute of driving is not kept.
- **Game options** written with each drive: truck and trailer stability, suspension and cabin suspension stiffness, braking
  intensity, ABS, automatic retarder and engine brake, adaptive transmission, driveshaft torque, and the steering wheel's
  range. When the game saves a change only as it closes, the information file has it under `gameOptionsAtEnd`: some of the
  drive may have run with it.
- **Truck parts:** engine, gearbox, chassis, cab and tyres are read from the game's own saves, which are only read. The game
  saves every few minutes of driving, so a new truck's parts are in the drive after its first autosave. The information file
  says which save they are from and how sure that is. A save proves the parts from the pause before it to the pause after it,
  because parts can only change in a pause; the file names those times (`proven`). `sure` means the whole drive, `likely`
  that the truck may have had others in the rest of it. When no save fits it says `null`. A save with other parts for the
  truck starts a new drive.
- **Marks:** `MarkMoment` on a button writes the time into the drive; *Show* lists them.
- **Wear** of truck and trailer is written at the start and the end of the drive.
- **Show** on a drive's row (or a double click, or Enter) opens the drive over the page: length, distance, top speed, your
  note, truck parts, trailers and cargo, marks, and the mods with their versions. Mods that are new or have another version
  than in the truck's previous drive are marked, with the version before. The arrows go to the next drive in the table.
- **Simulate**, the play button on a row and in the pop-up, starts Navigation Dash's simulator from where the drive started to
  where it ended, without the game. Only those two points are used: Navigation Dash finds its own way between them and drives
  it at its own speeds, so some of it can be other roads than you took. A drive with a teleport, a ferry or a loaded save in
  it is taken from its longest part without one that can be simulated. When a drive cannot be simulated the button is greyed
  out, and pointing at it says why: less than 1 km was driven, it ended where it started, there is no map data for that game,
  or Navigation Dash is not running or older than 2.5.0. Without Navigation Dash there is no button. Design:
  [ADR-0019](docs/adr/ADR-0019-simulate-a-recorded-drive-in-navigation-dash.md).
- **Lock and delete** are on each row. Ctrl or Shift picks several drives to lock or delete together.
- **Your data:** the files stay on this PC and nothing is sent anywhere. The information file names your game profile and
  its active mods, so look at it before you give a drive to somebody.
- **Nothing is deleted by itself**, and there is no size limit; the tab shows the total. Deleting asks first and moves the
  files to the Recycle Bin. Locked drives and the one being recorded are never deleted, and neither is any file that is not
  a drive of this plugin.
- **Another folder:** *Change folder* counts from the next drive on. Drives already recorded stay where they are.
- **After a crash** the drive is readable up to about its last 15 seconds and is closed when SimHub starts again. A damaged
  drive keeps every part that is whole; the damaged file stays beside it as `.damaged` until you delete the drive.

The files open in anything that reads CSV, for example Python: `csv.DictReader(gzip.open(path, "rt", encoding="utf-8"))`.
Look columns up by name. A cell with a value for each wheel has `;` between them; an empty cell means the game or SimHub
did not give the value. A few columns are 0 or empty in every drive because SimHub has no value for them in these games; the
ADR names them and the ones to use instead. Columns and design:
[ADR-0018](docs/adr/ADR-0018-record-every-drive-in-a-history.md).

## Telemetry recording

**Start recording** in the *Advanced* part of the History tab (or the `ToggleTelemetryRecording` action) records every
update's game values while ETS2 or ATS is running, to
`<SimHub>\PluginsData\Common\DevDogs.TruckSimulator\Recordings\*.jsonl.gz` (about 15 MB per hour). The
file is created when the first game data arrives. Recordings replay through the plugin in tests.

## Build

```powershell
dotnet build -c Release                 # needs SimHub installed; override with -p:SimHubPath=<folder>
dotnet test -c Release
./build/Install-DevBuild.ps1            # copy the build into SimHub (SimHub must be closed)
./build/New-ReleasePackage.ps1          # build, test and write artifacts/DevDogs.TruckSimulator-<version>.zip
```

The embedded speed-camera databases are generated from the installed game's archives (base game and DLC), or from
an extracted game (the extraction must include the sign and world models' `.pmg` files); both give the same files:

```powershell
dotnet run --project tools/DevDogs.TruckSimulator.DataTools -- cameras --from-game "<Steam>\steamapps\common\Euro Truck Simulator 2" --out src/DevDogs.TruckSimulator.Core/Radar/Data/ets2
dotnet run --project tools/DevDogs.TruckSimulator.DataTools -- cameras --from-game "<Steam>\steamapps\common\American Truck Simulator" --out src/DevDogs.TruckSimulator.Core/Radar/Data/ats
dotnet run --project tools/DevDogs.TruckSimulator.DataTools -- cameras --base <extracted game root> --game ets2 --out src/DevDogs.TruckSimulator.Core/Radar/Data/ets2
```

The game files are scanned by `src/DevDogs.TruckSimulator.GameData`, through the archive readers in
`src/DevDogs.TruckSimulator.Core/GameFiles`, which credit the works in
[build/THIRD-PARTY-NOTICES.txt](build/THIRD-PARTY-NOTICES.txt).

The same code builds a player's own list: `DevDogs.TruckSimulator.DataBuilder.exe` (in the release zip, needs the .NET
10 Runtime) writes it to `%LOCALAPPDATA%\DevDogs\TruckSimulator\radar\<game>\`
([ADR-0012](docs/adr/ADR-0012-build-the-radar-camera-list-on-the-players-pc.md)):

```powershell
dotnet run --project src/DevDogs.TruckSimulator.DataBuilder -- radar --game-folder "<Steam>\steamapps\common\Euro Truck Simulator 2"
```

SimHub runs on .NET Framework 4.8, so the plugin targets `net48`; it is built and tested with the
.NET 10 SDK ([docs/adr](docs/adr)).

## Credits

This project is a rebuild of **[TruckSimulatorPlugin](https://github.com/sjdawson/TruckSimulatorPlugin)**
by **[Steven John Dawson (sjdawson)](https://github.com/sjdawson)**. The original plugin designed every
property, event and action this plugin starts from: the job status tracking, damage and wear warnings,
peak-torque and crawler-gear indicators, fuel range and consumption conversions, hazard light detection
and city/country localisation. All credit for that design belongs to the original author.

- Original repository: https://github.com/sjdawson/TruckSimulatorPlugin
- Original documentation: https://sjdawson.gitbook.io/trucksimulatorplugin/

The original repository does not carry a license. This project is written as a new code base against
the documented behaviour of the original.

## License

[MIT](LICENSE) © DevDogs
