# ADR-0018: Record every drive by itself, in files kept per game, profile and truck

**Date:** 2026-12-25
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)

## Context
Tuning a truck's physics, a wheel base or a motion rig needs drives to compare: the same road before and after a change,
with what was changed written down. Until now that took a Python script started by hand beside SimHub, which reads SimHub's
data over its web interface. A drive nobody thought of recording is lost, and a file does not say which truck, trailer or
mod versions it came from.

The plugin already has a recorder (`ToggleTelemetryRecording`, `Recorder.Recording`). It writes the values this plugin
reads, to replay them in tests; it is started by hand, does not say what was driven, and leaves most of the suspension,
wheel, trailer and cab values out.

Facts that shaped the design (SimHub 9.13):
- `GameRunning` goes false when the game's picture clock stands still for five seconds. A loading screen and the delivery's
  results do that too, so it does not mean that the game was closed.
- .NET Framework's `GZipStream.Flush` writes nothing. A gzip file cut off by a crash can lose far more than the last
  seconds, and nothing says how much.
- The telemetry names the truck's model, not its engine, gearbox, cab or tyres. The game's saves name them all. The game
  saves when a job is taken, every few minutes of driving, and when the game or the profile is left, but not when a truck is
  changed or the workshop is left; and one company can have several trucks of a model with different engines.
- SimHub's types have per-wheel suspension, velocity, steering, lift and surface for the truck and the trailers. Whether the
  games fill them is only seen in a drive.
- Other people use this plugin: a file with somebody's profile name and mod list must not appear without being asked for.

## Options Considered

### Option A: make the existing recording automatic
- **Pros:** one recorder.
- **Cons:** its format is this plugin's own model and changes with it; the replay tests need it as it is; no truck, trailer
  or mods in it.

### Option B: a database (SQLite)
- **Pros:** quick to search, one file.
- **Cons:** a native library in SimHub's folder; a damaged file costs every drive; a drive cannot simply be given to
  somebody or opened in a spreadsheet or in Python.

### Option C: two files per drive, a table and what it is of (chosen)
- **Pros:** opens anywhere; a damaged drive costs that drive; the folders are the index.
- **Cons:** bigger than a binary format (about 25 MB an hour); listing means reading one small file per drive.

## Decision
Option C, off until the player switches it on (*Record every drive* on the History tab).

### What a drive is
- It **starts** with the first game data while driving and **ends** when the game's program is gone, when the profile or the
  truck changes, when a game option or the mods change, when the history is switched off, when SimHub closes, or by the
  action `StartNewDrive`. The same truck with other wheels, gear ratios or axle ratio is another drive too, so the
  values the information file has from the telemetry hold for every row. The truck's parts from a save say how far they do.
- The **game options** are eleven that change the physics or what the telemetry shows, from three files of the game: the
  profile's `config.cfg`, its `config_local.cfg` (braking intensity and the steering wheel's range; for a Steam Cloud
  profile it is not with the profile but in `Documents\<game>\steam_profiles\<same folder name>`), and the game's own
  `config.cfg`. Never another profile's: while the profile is not known, neither are its options.
- Options and mods are taken at the drive's first row and looked at again once a second and after each pause, on the
  recorder's thread. A file is read only when its time or size changed, and only once it stayed the same for two looks, so
  not while the game writes it; after a pause the two looks come at once, so what was changed in the pause holds from the
  next drive's first row. What the game writes while the truck already drives is noticed within about two seconds, and
  those rows stay in the old drive. A value that cannot be read any more is not a change, nor is a mod list with fewer mods
  than it says; the same mods in another load order or version are one. An option the game writes only as it closes cannot be placed in the drive: `gameOptionsAtEnd` then has
  the new value, and says that some of the rows may have run with it.
- When SimHub reports no game, the game's program is looked for. While it runs the drive goes on, up to ten minutes without
  data; then it ends.
- A **pause** writes no rows and does not end the drive. A **load, teleport or ferry** is noted in `jumps`: a step longer
  than the speed allows, or the game's own clock going back.
- The action `MarkMoment` writes the time of a moment into the running drive (`marks`), also in a pause; it is on the disk
  at once.
- **Less than a minute** of driving is not kept. Until then the drive is only in memory, so there is nothing to clean up.

### The truck's parts, from the game's saves
The newest save of the profile is read on the recorder's thread, at the drive's first row, every few seconds after that and
as the drive ends: shared, once per save, and never written to. It is taken only when it is of the truck being driven: a
wrong engine in a file is worse than none.

Parts are changed, and another save is loaded, only while the game sends no driving data. So the plugin keeps the
**stretches** of driving without a gap (three seconds or less; a pause, a workshop or a loading screen is longer) and the
saves it has seen. A save proves the parts for every row of the stretch it was written in, and nothing beyond a gap.

| The save | Counts |
|---|---|
| Of another truck model, or not readable | never |
| Written in a stretch the drive has rows in | always; with another licence plate than the telemetry's it proves nothing |
| Written in a pause of the drive | unless the licence plate is another one: it can be the truck driven before a quick job |
| Written before the drive or after it | only with the same licence plate |
| Older than a change the telemetry showed (gear or axle ratios, wheels) | never, until SimHub is restarted |

`proven` names the stretches of the drive a save proves, as first and last time in the drive's clock: every row in them ran
with these parts. `certainty` is **`sure`** when that is every row of the drive, otherwise **`likely`**: the other rows can
have run with other parts. Where no save counts, `parts` is `null`. A drive that a crash cut off is `likely` when it has rows
from after the last time the information file was written.

The game saves about every five minutes of driving, so a drive without a pause is `sure` after its first save, and one with
short stretches between pauses mostly stays `likely`. Two saves with the same parts do not prove a stretch without a save
between them: an older save, a quick job's truck or another engine tried for some minutes can be in it.

When a save names other parts than the ones before it:
- it was written in the stretch the drive started in: the drive had these parts from its first row on, and the older save was
  from before the change;
- otherwise the drive ends (`truck-changed`) and has the new parts as `partsAtEnd`; there `certainty` is about the drive's last
  row, and `proven` names the rows that ran with them, up to about five minutes at its end. The next drive has the new parts
  too, when the save counts for it. When the old drive's own parts were only known from a save made before it, they are
  `null`: the change can have been made on either side of its start.

Times are compared on a clock of the plugin's own. A save's place on it is worked out when the plugin first sees the save;
when the PC's clock was set since the look before, the save proves nothing.

The licence plate is compared in memory; it is not written to a file or to the log. Gear ratios are not compared with the
save: it names the gearbox's file, not its ratios.

### The files
`<folder>/<ETS2|ATS>/<profile>/<truck id>/<yyyyMMdd-HHmmss>Z.csv.gz` and the same name with `.json`; the time is UTC. The
folder is `PluginsData\Common\DevDogs.TruckSimulator\Drives` in SimHub's folder unless the player picks another. Characters
that Windows does not allow become `_`. Two profiles can then share a folder; the real name is in the information file, and
the page goes by that.

**Data file**: a gzip-compressed CSV, UTF-8, `,` between and `.` in numbers, one header line, 20 rows a second. An empty cell
means the value was not there. Yes/no values are `true`/`false` in the first group and `1`/`0` in the others. A cell with a
value for each wheel has `;` between them, in the game's own order of the wheels.

| Group | Columns |
|---|---|
| The first 84, named as the maintainer's telemetry logger names them, with its units and signs | `t` (seconds since the start) to `truck_roll_raw`, `trailer_attached`, `trailer_roll`, `trailer_pitch`: speed, pedals, gear, acceleration, body angles, four suspension corners, position, wheel base torque and settings, cab and head, retarder, cargo |
| Truck's wheels | `truck_susp` (m), `truck_on_ground`, `truck_wheel_vel` (turns/s), `truck_wheel_steer` (turns), `truck_lift` (0 to 1), `truck_surface` (place in `substances`) |
| Truck's body | `truck_heading` (turns), `lin_acc_*`, `lin_vel_*`, `ang_vel_*`, `ang_acc_*` (the game's own axes and units), `air_psi`, `fuel_l`, `diff_lock`, `cruise_on`, `game_brake`, `game_steer`, `game_clutch` |
| Up to three trailers: `trailer_`, `trailer2_`, `trailer3_` | `id`, `heading`, `pitch`, `roll` (turns), `x`, `y`, `z` (m, in the axes of the truck's `x`, `y`, `z`: `z` is the height), `susp`, `on_ground`, `wheel_vel`, `wheel_steer`, `lift`, `surface` |
| Added in 1.21.0-dev.4, at the end | `wipers` (1/0), `game_time_min` (whole minutes since the start of the game's calendar) |

`Drives/DriveColumns.cs` is the full list. A reader looks columns up by name: later versions can add some, always at the end.
Earlier builds of 1.21.0 wrote the first 149.

**Information file** (`"format": "ddtruck-drive", "version": 1`): plugin and game version, profile, start and end, why it
ended (`endReason`: `game-closed`, `no-data`, `profile-changed`, `truck-changed`, `options-changed`, `mods-changed`,
`new-drive`, `switched-off`, `simhub-closed`, `write-failed`, `interrupted`), `complete`, rows and dropped rows, driving
time, distance, top speed, the truck with its wheels, gear and axle ratios, trailers and cargo with the time each was first
seen, the active mods with their versions, the game options (`gameOptions`, and `gameOptionsAtEnd` when some differed at
the end), the surfaces' names, the jumps, the marks, the player's `note` and `locked`. A value not known is `null`.

Added in 1.21.0-dev.4. The version stays 1: a reader that does not know them passes them over.

| Field | Holds |
|---|---|
| `truck.parts`, `truck.partsAtEnd` | `null`, or `chassis`, `cab`, `engine`, `transmission` (the game's own path, such as `/def/vehicle/truck/<model>/engine/<engine>.sii`, or `null`), `tyres` (`path`, and `offset` as the save has it: it counts within the front tyres and within the rear ones, two for each axle), `certainty` (`sure`, `likely`), `proven` (a list of `[from, to]` in the drive's clock, empty when no save proves a row), `plateMatches` (`null` when one of the plates is not known), `save` |
| `save` in both | `slot` (the save's folder), `writtenAt` (UTC), `t` (the same in the drive's clock; negative before the drive), `gameTimeMin` |
| `truck.wear` | `null`, or `start` and `end`, each with `engine`, `transmission`, `cab`, `chassis`, `wheels` (0 to 1) |
| `trailers[].wear` | the same with `body`, `chassis`, `wheels`, `cargo`; from when the trailer was coupled |
| `marks` | the times of `MarkMoment`, in seconds since the start |

### Never slow SimHub, never lose a drive
- SimHub's thread fills a row that is used again and puts it in a queue of at most 600 (half a minute). It never waits for
  the disk: a row that finds no place is dropped and counted. Everything else is done by one background thread.
- The data file is a chain of **complete gzip members**, one for each 15 seconds, each with its length in its header (as
  BGZF does it) and written through to the disk. Any gzip reader reads the chain as one file. After a crash all members but
  the last are whole.
- A drive that a crash cut off is closed at the next start: the data file is cut after its last whole member, its rows are
  counted, and the reason is `interrupted`.
- **Damage in the middle** costs the damaged member only: the data file is written again from its whole members, and the
  damaged one stays beside it as `.csv.gz.damaged`. The rows before and after the gap are a jump apart. A member with a
  length of 0 or over 16 MB is damaged: after a power cut the end of a file can be zeros.
  So is one whose compressed data does not say where it ends, even when its rows are right: other readers stop there.
- The information file is written to disk under another name before it takes the old one's place. When it is missing or
  unreadable all the same, it is made again from the data file at the next start; the mods, the options and the profile's
  exact name are then `null` or the folder's. An unreadable one with something in it stays as `.json.damaged`. When the data
  file is no use either, both stay as they are and SimHub's log names them.
- A drive whose information file is in use as it ends is finished in the background once it is free. The next drive does not
  wait for it.
- A value SimHub does not have leaves its columns empty. A failure is logged once and ends at most that drive; the plugin's
  other sections do not notice.

### The page
- The table has what tells one drive from another, and *Show*, a lock and delete on each row. Everything else about a drive is
  in a pop-up over the tab. It is part of the tab and not a window, which could get lost behind SimHub's.
- The pop-up marks the mods that are new or have another version than in the newest earlier drive of the same game, profile and
  truck whose mods are known, names those that are gone, and says which drive it compares with. A version that is not known in
  one of the two is not called a change.
- A note that was typed is saved when the pop-up closes or goes to another drive.
- The table is filled again only when a drive changed, so a row does not move away under a click.

### Deleting
Nothing is deleted by itself, and no size limit deletes. On the page one, several or all shown drives of a truck are moved
to the Recycle Bin, after a question that names the count and the size. A locked drive and the one being recorded are never
deleted.

The folder is the player's choice and can hold anything. So a file is only touched when all of this holds at that moment: it
is three folders below the history's folder under `ETS2` or `ATS`, not through a link; its name is a drive's; its information
file is of this format; its data file begins as this format does. Where a drive has no Recycle Bin (a network folder)
Windows asks before a file is gone for good. The `.damaged` files of a drive go with it.

### The telemetry recording
Stays as it is, with its property and action, for the replay tests. Its controls are in the History tab's Advanced part.

## Consequences
- The information file names the profile and its mods. The page says so, and that the files stay on the PC.
- **Checked in game** before 1.21.0, in 17 drives with 1.21.0-dev.4 and dev.6 (12 in ETS2 1.62, 5 in ATS 1.62; 4.2 hours of
  driving): every drive complete, no row dropped, all eleven game options known. The columns of the truck's wheels and body and
  of the trailers are filled in both games, with up to three trailers in ATS and two in ETS2.
- Some of the first 84 columns have no value in these games: `handbrake`, `engine_brake`, `susp_*`, `slip_*` and `lock_fl` /
  `lock_rl` are always 0 and `steer_game_deg` is always empty. Use `motor_brake` and `retarder_level`, `truck_susp`,
  `truck_wheel_vel` and `steer_deg`.
- About 25 MB an hour (18 to 27 in those drives). There is no limit, so the page shows the total size.
- SimHub does not give the wear that cannot be repaired, the wear of a single wheel, or the wipers' speed.
- The telemetry gives the licence plate in a form that compares with the save's: it matched in all 17 drives. Where a plate
  is not known, a save from outside the drive says nothing; one from within it counts all the same.
- Most drives have a pause, so `likely` is the usual `certainty` (16 of the 17); `proven` says which rows are certain.
- On a quick job the save made as the job is taken still has the truck driven before. When that is the same model and the
  telemetry gives no licence plate, the drive goes on with the old truck's parts as `likely` until the first save on the road.
- That the game sends no driving data while the truck is in a workshop is an assumption nobody has checked. If it
  does send some, `proven` can name rows from before a change of parts.
- A truck without an id is not recorded, and a drive whose profile is not known is in the folder `unknown`.
- A drive already recorded stays where it is when another folder is chosen.
- Changing a game option on the road splits the drive there. When the game writes a changed option to its file is
  not known for each option. In one of the 17 drives a change was only in the file as the game closed (`gameOptionsAtEnd`), and
  none of them was split by an option.
- `gameOptions` of drives recorded by 1.21.0-dev.1 lack the braking intensity and the steering wheel's range, and the other
  values are only certain for their first minute.
