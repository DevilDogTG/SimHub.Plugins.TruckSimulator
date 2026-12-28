# Changelog

All notable changes to this project. Versions follow [semantic versioning](https://semver.org/).

## [1.22.0] - 2026-12-28

### Added
- **Simulate a recorded drive** (docs/adr/ADR-0019): a play button on each drive of the **History** tab, and *Simulate* in the
  pop-up, start Navigation Dash's simulator from where the drive started to where it ended. Navigation Dash finds its own way
  between the two. Works with every drive already recorded. Needs Navigation Dash 2.5.0 or newer; with an older
  one, and whenever a drive cannot be simulated, the button is greyed out and pointing at it says why.

### Fixed
- A greyed icon in the History tab, such as the bin of a locked drive, was almost invisible.

## [1.21.0] - 2026-12-26

### Added
- **Drive history** (docs/adr/ADR-0018), off until you switch *Record every drive* on, on the new **History** tab. Every
  ETS2 and ATS drive is then recorded by itself, 20 times a second, and kept per game, profile and truck: a table of the
  drive (speed, pedals, body, suspension, wheels, trailers, cab, wheel base; about 25 MB per hour) and an information file
  (truck, trailers, cargo, the active mods with their versions, eleven game options, length and distance). A pause, a loading
  screen, a teleport or a ferry stays inside the drive; another profile or truck, a changed game option or other mods start a
  new one; less than a minute is not kept. After a crash the drive is readable up to about its last 15 seconds and is closed
  at the next start, and a damaged file keeps every part that is whole.
- The **History** tab lists the drives by game, profile and truck, with a filter, the total size, and a lock and delete on
  each row; Ctrl or Shift picks several. Drives are deleted only by you, after a question, and go to the Recycle Bin; locked
  drives and the one being recorded stay. The files stay on this PC; an information file names your profile and its mods.
- **Show** opens a drive over the page: its numbers, your note, the truck's parts, trailers and cargo, marks and mods. Mods
  that are new or have another version than in the truck's previous drive are marked, with the version before.
- Each drive names the truck's **engine, gearbox, chassis, cab and tyres**, read from the game's own saves, with the save they
  are from and how sure that is, or `null`: never a guess. The licence plate that tells two trucks of a model apart is not
  written anywhere. A save with other parts for the truck starts a new drive.
- Action `MarkMoment`, for a button on the wheel: writes the moment into the drive being recorded. *Show* lists a drive's
  marks.
- Each drive has the **wear** of truck and trailers at its start and end.
- `DriveHistory.Recording`: a drive is being recorded. Action `StartNewDrive`: ends the drive and starts another now.

### Changed
- The **Recording** tab is gone: the telemetry recording for tests is in the History tab's *Advanced* part. Its action
  `ToggleTelemetryRecording` and property `Recorder.Recording` are unchanged.

### Fixed
- The learned air tanks and the remembered special transports are written through to the disk before they replace the old
  file, so a power cut leaves the old file or the new one, not an empty one.

## [1.20.1] - 2026-12-24

### Fixed
- **A special transport keeps the company it started from** (docs/adr/ADR-0014 amendment). When SimHub or the game was
  restarted during the job, `Job.Source.Company` could change to another company near the truck. It is now remembered
  for the job. A job SimHub first sees already under way names a company only within 100 m of the truck, and shows
  `Special transport` otherwise.

## [1.20.0] - 2026-12-22

### Added
- **Wheel data for tools** also carries the truck's cab and the driver's head from the game (docs/adr/ADR-0016
  amendment), for logging cab suspension and seat motion: `cabin` (the cab's offset on the chassis in metres and
  degrees, its angular velocity in degrees per second and angular acceleration in degrees per second²) and `head` (the
  driver's head offset in the cab, metres and degrees), after the fields tools already read, which are unchanged. Every
  key is always there, `null` when no game runs. The game gives angles in fractions of a turn; they are served in
  degrees. The cab values are 0 when the truck's cab has no suspension in the game (20 of the 61 cabs in base ATS
  1.62), and ATS 1.62 sends only the seat position as the head (checked in game; README). Corrected after the release:
  this entry said ATS 1.62 sends 0 for every cab value, which came from drives in one truck without cab suspension.

## [1.19.0] - 2026-12-22

### Added
- **Learned air tanks** table on the Settings tab (General, *Air pressure*; docs/adr/ADR-0017 amendment): **Show**
  lists every truck model learned per game with its full pressure, in the game's pressure unit (the Units setting; a
  game not running: ETS2 bar, ATS psi) with the other in brackets, and marks the truck you drive. **Edit** types a
  correction (Enter saves, Esc cancels; play can still raise or lower it); **Forget** sends one model back to the
  game's tank to learn again. Show / Hide is remembered; the count's tooltip no longer lists the values.

## [1.18.0] - 2026-12-22

### Added
- **Air pressure** (docs/adr/ADR-0017): `Air.TankMax`, the full air pressure of the truck you drive, in psi, for a
  dashboard's air gauge (the game reports the pressure but not what the tank holds). Learned per game and truck model
  as you drive and kept after SimHub restarts: a higher reading raises it at once, and a fill that stops lower (the
  pressure rose with the engine running, then stayed level for 10 seconds of play) lowers it, so it follows parts you
  change. Until a model is learned it is the game's tank: ETS2 10 bar (145.04 psi), ATS 8.5 bar (123.28 psi), so an
  ATS gauge reads full. Readings of 250 psi or more and one-update spikes are ignored; nothing is learned while paused.
- `Air.HasAir`: false for the ATS cars (the Wheel base section's **ATS cars** list: the Road Trip cars, which have no
  air), true otherwise.
- **Learned air tanks** on the Settings tab (General, *Air pressure*): how many truck models each game has learned
  (each value in the tooltip), and **Forget all**. Kept in `PluginsData\Common\DevDogs.TruckSimulator\air-tanks.json`.
- `Truck.AirPressure` on the Live telemetry tab and in recordings.

## [1.17.0] - 2026-12-21

### Added
- **Wheel base** section on the Settings tab (docs/adr/ADR-0016; folded until you open it): sets a MOZA wheel base for
  what you drive, through the AZOM plugin for SimHub, from one set per game and vehicle: **ETS2 trucks**, **ATS trucks**
  and **ATS cars** (such as the ATS Road Trip cars), side by side in one table; the column in use is marked *now*. A
  line beside *Control through AZOM* says whether AZOM and the base are there and the base's lock.
- **Steering lock** (off by default): the set's lock to lock (trucks 1800°, ATS cars 1080° to start), through the UDP
  control AZOM serves on this PC (port 40288). Written only when the lock must change, and the game's truck lock is
  put back when the game stops, when the setting is turned off and when SimHub closes.
- **Force feedback** (off by default): the set's FFB strength, damper, friction, spring, steering wheel inertia and
  game effects (ATS cars start with damper 50 %, friction 20 %, spring 30 %, for weight at any speed), through AZOM's
  own step buttons: only the values that differ are changed, the game's truck values are put back as for the lock, and
  after a crash in a car the next truck gets them back. It waits a moment between steps and reads the values again
  afterwards, stepping again any that an old answer of the base moved back.
- **ATS cars** lists the ATS vehicles that take the ATS cars set (game vehicle ids or whole brands); it starts with the
  8 Road Trip cars of ATS 1.62. Every ETS2 vehicle takes the ETS2 trucks set.
- **Wheel data for tools** (Wheel base, Advanced; off by default): `GET http://127.0.0.1:8891/wheel` (port setting)
  gives one JSON object with the game, the vehicle and its class, the steering lock, AZOM's force feedback settings and
  what the wheel base measures (torque, wheel angle, temperatures), for logging tools on this PC.
- Properties `SteeringLock.VehicleClass`, `SteeringLock.Target` and `SteeringLock.Applied`; actions
  `SetTruckSteeringLock` and `SetCarSteeringLock` (the running game's sets).
- **Backups** of the Trucker Information dashboard (Settings, Updates, its block; docs/adr/ADR-0013): how many
  `Trucker Information_<date>_<time>.zip` backups updates have kept in SimHub's `DashTemplates`, and their size; **Show**
  lists them, newest first, with the version each holds, the date and size, and **Restore** / **Delete** per backup;
  **Delete all** stays. Restore puts the backup in place as an update would, keeping the dashboard you had as a new
  backup; Delete moves zips to the Recycle Bin. Only zips named exactly so count; the installed dashboard stays.

## [1.16.0] - 2026-12-18

### Added
- Company data from the mods active in your loaded profile (docs/adr/ADR-0015): the company names and logos mods such
  as DriveDogs: World or Real Companies give, as the game shows them (the mod higher in Mod Manager wins). Read
  automatically while the game runs, about a second for a mod not seen before, and kept per mod in
  `%LOCALAPPDATA%\DevDogs\TruckSimulator\companies`.
- A **Company data** card in the Settings tab's Data builder section: per game, the mods read on this PC, whether each
  is in use, not in use or no longer found, with **Delete** and **Delete unused**. No build button.
- Navigation Dash can read the company data, names and logos, through the slot `DevDogs.TruckSimulator.Companies.v1`;
  its Simulator tab can also pick company mods (any installed one, used in the game or not) without changing what the
  real dash shows.

### Changed
- Special transport's company names come from the company data (same rule as 1.15.0: the mod higher in Mod Manager
  wins). It needs the game's folder: a game outside your Steam libraries needs its folder chosen on the Speed-camera
  lists card.

## [1.15.0] - 2026-12-18

### Added
- One job model for every job kind: a freight job, a special transport, an **ATS Road Trip car job** and an **ETS2
  Coaches bus line** (docs/adr/ADR-0014). New properties: `Job.Kind` (`None`, `Freight`, `Special`, `Car`, `Bus`),
  `Job.Source.Company` / `.City`, `Job.Destination.Company` / `.City`, `Job.Cargo`, `Job.Income` and
  `Job.RemainingDeliveryTime.Minutes`; for a bus line `Job.Bus.StopIndex`, `.StopCount`, `.NextStop`, `.NextStopType`,
  `.MinutesToArrival`, `.MinutesToDeparture`, `.PassengersBoarding`, `.PassengersLeaving` and `.Satisfaction`; for a
  car job `Job.Car.PrioritizesTime`, `.PrioritizesAppearance` and `.PrioritizesHandling`.
- A special transport names its companies: the destination from your game's save (the depot nearest where the job
  ends), the source from where you load the cargo, named as your profile's active mods name them (a mod that renames
  companies, for example to real brands, as the game shows them; when two mods rename the same company, the one higher
  in Mod Manager wins, as in the game). Until they are known, they read `Special transport`.
- The radar data builder also lists your game's company depots; lists for ETS2 1.62.4.2 and ATS 1.62.3.2 come with the
  plugin.

### Changed
- `Job.InProgress`, `Job.Status` (and the job events), `Job.RemainingDeliveryTime.Time.*` and the `L.Job.*` city names
  now follow car jobs and bus lines too. A car job or bus line ends when the game ends it, although the game keeps its
  values for minutes afterwards. Without a job, the time left and the city names are empty. A dashboard that shows its
  job panel on `Job.InProgress` alone now shows it during car jobs and bus lines; use `Job.Kind` to tell them apart.
- `Job.Status` and the job events follow the game's own signals for a freight job or special transport, no longer the
  route distance alone: `Taken` while you drive to the cargo (it used to turn `Ongoing` at once), `Loading` at the
  pickup, `Ongoing` once the cargo is on the truck (your own trailer loaded, or a company trailer attached), and
  `Completed` or `Abandoned` when the game delivers or cancels the job. A delivery used to go from `Ongoing` to `None`
  with no `JobCompleted`, and a pickup close to the trailer could read as a delivery. The job keeps its kind and values
  for the 2 seconds `Completed` or `Abandoned` shows, as car jobs and bus lines do. On a SimHub without trailer values
  the start follows the route as before.

## [1.14.0] - 2026-12-10

### Added
- The Settings tab offers to install the **Trucker Information** dashboard when it is not in SimHub, and keeps it up
  to date once it is: under **Updates** it has a block like the plugins' (its name and installed version, the notice,
  **Install**), and its news shows on the bar above the tabs. It follows this plugin's *Check for updates when this
  page opens* and *Update channel*, and **Check now** checks it too. The page downloads the dashboard from the
  DevDogs.TruckSimulator packages repo, checks its size and SHA-256, and puts it into SimHub's `DashTemplates`
  folder; SimHub shows it at once, without a restart. The copy you had is kept next to it as
  `Trucker Information_<date>_<time>.zip`, as SimHub's own import does. Fonts the dashboard brings that SimHub does
  not have yet are added to SimHub's `DashFonts` folder, and only then is a restart asked for. A dashboard folder that
  links to another folder (a developer's copy) is never changed. **Not now** hides the install card
  (docs/adr/ADR-0013).

### Changed
- The frame around update notices is green (SimHub's toggle green) instead of orange, as on every DevDogs
  plugin page.
- Navigation Dash's install reads its channel the same way, and now says so when GitHub refuses a check because too
  many came from your network.

## [1.13.1] - 2026-12-09

### Changed
- The plugin page no longer repeats its name in a heading of its own (SimHub's page title already shows it); the
  version line is now at the top.
- Every tab uses the window's width: its content starts 12 px in from the tab and grows with the window up to 1200 px
  (it was 700 px on Settings, 640 px on Recording), and shrinks on a narrow window. Every tab follows the same layout,
  so content no longer moves sideways when switching tabs; Navigation Dash's tabs do too from Navigation Dash 1.22.1,
  which also drops its own page titles (docs/adr/ADR-0007).

## [1.13.0] - 2026-12-09

### Added
- Add-ons can show their update notice on the bar above the tabs too, under this plugin's own and in the same frame,
  so it is seen from every tab (add-on slot key `createNotice`, docs/adr/ADR-0010). Navigation Dash 1.22.0 does so
  when it has a newer version. Each notice on the bar names its plugin ("Truck Simulator version 1.13.1 is
  available."); in the plugin's block under **Updates** the text stays short, as the block's title names it. An
  add-on whose notice cannot be shown is left off the bar, with the reason in SimHub's log.

### Changed
- The Settings tab is now three sections in SimHub's own style, each of which can be folded away (the page remembers
  which): **General** (over speed margin, wear warning level, automatic high beams, units, and the speed-camera
  radar settings), **Data builder** (the speed-camera lists built from your game) and **Updates**. Slider values show
  their unit (`350 m`, `25°`, `10 %`), and on/off settings are switches. In **Data builder**, each game's **Build**
  button (**Cancel** while it builds) sits in a column of its own on the right, the progress under the game's text.
- Under **Updates**, every plugin has a block of the same shape: its name and version, the check-on-open switch and
  **Check now**, the update channel, and beside them, in a column of their own, the update notice with **Install** and
  **What's new**. This plugin's notice shows there and, as before, above the tabs. Navigation Dash's block has the
  same shape from Navigation Dash 1.22.0 (docs/adr/ADR-0010), and so do the Navigation Dash install card and hint.

## [1.12.0] - 2026-12-09

### Added
- The radar can use a speed camera list built from your own game: on the Settings tab, under the radar settings,
  **Build from my game** for ETS2 or ATS reads the installed game and its DLC with the new
  `DevDogs.TruckSimulator.DataBuilder.exe` (needs the .NET 10 Runtime, x64) and the radar switches to it without a
  restart. The card says which list is in use and when it is older than the game you last ran
  (docs/adr/ADR-0012). Games outside Steam can be picked by their folder.
- `Radar.Debug.ListSource`: `built` (from your game) or `built-in`.
- For Navigation Dash: the radar's camera list in use, and building it from your game, through the AppDomain slot
  `DevDogs.TruckSimulator.Radar.v1` (contract in docs/adr/ADR-0012), so its map can show the same cameras as the
  radar. A Navigation Dash release that uses it follows; until then it keeps reading the built-in list.

### Changed
- The built-in camera lists are now read from ETS2 1.62.3.3 (709 cameras: 2 new ones in Norway) and ATS 1.62.2.2
  (the same 5 cameras and 16 police traps as 1.61).
- The release zip holds a fifth file, `DevDogs.TruckSimulator.DataBuilder.exe`; its license file now ends with the
  third-party notices (the works the game file readers follow, and the .NET app host the builder runs in). Versions
  1.6.0 to 1.11.0 cannot install this release from the plugin page: install it by hand once (1.11.1 and later can).

## [1.11.1] - 2026-12-08

### Changed
- The plugin page's update can install `DevDogs.TruckSimulator.DataBuilder.exe`, the radar data builder a later
  release adds, so that release installs from the page (docs/adr/ADR-0012). Nothing else changes. Versions 1.6.0 to
  1.11.0 refuse a release that holds the builder: install that one by hand.

## [1.11.0] - 2026-12-08

### Changed
- The plugin page looks for updates in the [DevDogs.TruckSimulator packages
  repo](https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator) (its update channel file) instead of this
  repository's releases, and installs from there. No GitHub API calls, so its rate limit no longer applies; the same
  size and checksum checks as before. Stable and Pre-release work as before (docs/adr/ADR-0011).

## [1.10.0] - 2026-12-08

### Added
- Add-on updates on the Settings tab, under UPDATES: an add-on that offers them (Navigation Dash 1.19.0 or newer)
  shows its own update controls there (docs/adr/ADR-0010).
- While Navigation Dash is not installed, the Settings tab suggests it with a one-click install from the
  DevDogs.TruckSimulator packages page (size and checksum checked), then offers to restart SimHub; "Not now" hides the
  suggestion. When it is installed but not running, the tab says how to turn it on.

## [1.9.0] - 2026-12-08

### Added
- An over-speed margin in km/h (default 5), next to the one in mph (default 3), in one row of the Settings tab.

### Changed
- `Job.OverSpeedLimit`, `Job.OverSpeedLimitPercentage` and `Radar.OverSpeed` use the margin for the speed unit of
  the "Units" setting (the game's own on Auto-detect): km/h or mph. Before, the single margin was always mph. A saved
  margin is kept as the mph one; on a metric game the km/h margin (5 km/h unless changed) applies.

## [1.8.0] - 2026-12-08

### Changed
- `Dashboard.DisplayUnitMetric` and `Radar.Distance` follow the "Units" setting: metric when it (or, on
  Auto-detect, the game) uses km, imperial when it uses miles. Before, they followed their own checkbox, which was
  off (imperial) by default and could disagree with `Units.*`.
- `SwitchDisplayUnit` turns the dashboard units over for the SimHub session only, until the units change; it is no
  longer saved.

### Removed
- Setting "Display dash units in metric": the "Units" setting decides (docs/adr/ADR-0008).

## [1.7.0] - 2026-12-08

### Added
- Setting "Update channel": Stable (default) offers releases only, as before; Pre-release also offers
  pre-releases (dev builds published as GitHub pre-releases) and the release that follows them. The update notice
  names a pre-release as one. Neither channel installs an older version. Changing the channel after a check checks
  again on the new one (docs/adr/ADR-0009).

### Changed
- Stable no longer offers a release whose tag is a pre-release version (`v1.7.0-dev.1`), even when GitHub does not
  mark it as a pre-release.

## [1.6.1] - 2026-12-08

### Changed
- The plugin page's tabs (and the add-on tabs) use SimHub's own tab style, the one SimHub's Dash Studio page has.

## [1.6.0] - 2026-12-08

### Added
- Updates from the plugin page: the first time the page opens in a SimHub session it asks GitHub for the newest
  release and, when there is a newer one, shows a notice with a What's new link and an Install button. Install
  downloads the release zip, checks GitHub's SHA-256, replaces the plugin files while SimHub runs, and offers
  Restart SimHub. A new major version warns that properties were renamed or removed. Nothing installs without a
  click (docs/adr/ADR-0009).
- Setting "Check for updates when this page opens" (on by default) and a Check now button.

## [1.5.0] - 2026-12-07

### Added
- `Units.*`: the units and currency the game shows values in (Options, Regional settings: length, weight,
  temperature, volume, fuel consumption, pressure, currency), each with a factor to convert the metric
  telemetry, plus `Units.FuelEconomy` in the chosen consumption unit. Read from the loaded profile's
  `config.cfg` like `Lights.AutoHighBeam`; metric with the native currency when unknown (docs/adr/ADR-0008).
- Setting "Units": Auto-detect (default), Europe (metric), UK or USA, the game's own region presets.

## [1.4.0] - 2026-11-28

### Added
- The version line under the page's title also names each add-on and its version, for example
  `Version 1.4.0 · Navigation Dash 1.5.1`, so the page shows which add-on versions are loaded. An add-on with
  several tabs (Navigation Dash's settings and Map reports) is named once (docs/adr/ADR-0007).

## [1.3.0] - 2026-11-27

### Added
- Add-on tabs: other DevDogs plugins can show their settings page as a tab on this plugin's page (after
  Recording), for example Navigation Dash 1.3.0. They register through an AppDomain slot, so neither plugin needs
  the other's DLL (docs/adr/ADR-0007).

## [1.2.0] - 2026-11-25

### Added
- `Lights.AutoHighBeam`: the game's "Automatic high beams" option is on, so a dashboard can show that
  the game may dim the high beams while the switch (`LightsValues.BeamHigh`) stays on. Read from the
  loaded profile's `config.cfg` (Steam Cloud or local profiles; the profile comes from `game.log.txt`) and
  updated as soon as the option is applied in game. `false` when the game is not running or the profile
  can't be found.
- Setting "Automatic high beams": Auto-detect (default), Always on or Always off, for when the plugin
  can't find the profile or picks the wrong one.

### Changed
- SimHub shows the plugin's author as DevilDogTG (was DevDogs), as in the other DevDogs plugins.
  Property names and the plugin name are unchanged.

## [1.1.0] - 2026-11-07

### Added
- Radar for ATS: the 5 fining speed cameras and the 16 police speed traps (parked police cars that
  check your speed) on the ATS 1.61.3.1 map. Traps alert from either direction.
- `Radar.Kind` (`Camera` / `Trap`) and `Radar.TrapAhead`, so dashboards can tell a police trap from a
  camera. `Radar.CameraAhead` and the radar events fire for both.

### Changed
- The data tool also finds cameras and traps placed as world models (how ATS places them), and writes
  a `kind` column. The ETS2 database is unchanged.

## [1.0.1] - 2026-11-01

### Fixed
- Speed-camera radar: the 32 small roadside cameras on Italian motorways (`speedcamera_small_01_it`)
  were 180° off. With "Only cameras facing my direction" on, the radar alerted for the camera across
  the road and stayed silent for the one on your side.

## [1.0.0] - 2026-11-01

First stable release. From here on, versions are major (breaking property changes), minor (features)
and patch (fixes and data updates).

### Fixed
- Speed-camera radar: cameras built facing the other way no longer swap with the camera across the
  road. With "Only cameras facing my direction" on, a camera could fine you with no alert while the
  radar showed the camera for the other carriageway (Finland, Lithuania, Belgium, the UK and Italian
  motorways: 124 cameras).
- Speed-camera radar: 85 cameras built side-on (Italy, Spain, Portugal, Estonia) were 90° off and never
  alerted with the facing filter on.
- Speed-camera radar: cameras that fine both directions (Denmark and France motorways, Serbia, Russia,
  Luxembourg, Turkey: 19 cameras) now alert from either side.

### Changed
- Camera database rebuilt for ETS2 1.61.1.9 (same 707 cameras). The data tool takes each camera's
  facing from the model's camera locator and the game's hookup definitions, not only the sign's
  orientation (ADR-0005 update).

## [0.1.0] - 2026-10-11

First release: a rebuild of sjdawson's TruckSimulatorPlugin for SimHub 9.x, built with the .NET 10 SDK.

### Added
- All of the original plugin's properties, events and actions, under the `DDTruckPlugin.` prefix
  (job status, speeding, rest and delivery time, damage and wear, peak torque, crawler gear label,
  fuel range and consumption, hazard lights, navigation time, city and country names).
- ATS support for city and country name properties (the original was ETS2 only).
- Plugin page with Settings, Live telemetry and Recording tabs; listed in SimHub's left menu as
  **Truck Simulator** with its own icon.
- Live telemetry tab showing only this plugin's input values (with their SimHub sources), published
  values and recent events.
- Opt-in telemetry recording (`ToggleTelemetryRecording`), including the truck's world position and
  heading and any fines, for replaying real drives in tests.
- Speed-camera radar for ETS2 (`DDTruckPlugin.Radar.*`, `RadarCameraAhead` / `RadarCameraPassed`): alerts
  for cameras ahead that face your direction of travel, with distance, camera model and an over-speed
  warning; settings for alert distance, cone angle and the facing filter; an example test dashboard.
- `tools/DevDogs.TruckSimulator.DataTools`: generates the camera database, including each camera's
  facing, from an extracted game.

### Changed
- Properties use the `DDTruckPlugin.` prefix instead of `TruckSimulatorPlugin.`, so both plugins can be
  installed together; settings are stored separately (`DDTruckPluginSettings`).
- `Job.Status` is published as text (`Ongoing`) rather than an enum value.
- City and country names are looked up by city id and fall back to the name the game reports; they
  clear when there is no job instead of keeping the last job's cities.

### Fixed (compared with the original plugin)
- Miles per gallon divided by consumption instead of multiplying it: 0.35 L/km now shows about 8 mpg
  (UK) instead of about 1.
- `Job.NextRestWarning` uses total hours: 1 day 0 h 30 min until rest no longer counts as under an hour.
- `DamageIncrease` no longer fires on start-up when the truck is already worn.
- ATS section updates no longer run while the game isn't running (operator-precedence bug).
- `Job.OverSpeedLimitPercentage` ramps smoothly with a negative over-speed margin instead of jumping
  from 0 to 1.
- A missing or unexpected game value no longer stops every property from updating: values are read
  safely, and a failing section is logged once while the others keep running.
