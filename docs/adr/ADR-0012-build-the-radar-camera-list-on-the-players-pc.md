# ADR-0012: Build the radar camera list on the player's PC with a .NET 10 builder

**Date:** 2026-12-08
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0001 (a .NET 10 program ships), ADR-0004 and ADR-0005 (where the camera list comes from), ADR-0009 (the
update allow-list)
**Amended:** 1.15.0 (the archive readers moved to Core)

## Context
The radar's camera list is made by the maintainer: `tools/DevDogs.TruckSimulator.DataTools` (`cameras`) reads an
extracted game, and its `camera_db.csv` + `camera_db.meta.json` are embedded in Core (ADR-0004, ADR-0005). The shipped
lists are for ETS2 1.61.1.9 and ATS 1.61.3.1 while the games are on 1.62, every game update needs a plugin release,
and the list holds only the maintainer's DLC set. Map mods (ProMods and others) are never covered.

Navigation Dash already builds its map data on the player's PC from the installed game: its own HashFS / zip readers,
and a framework-dependent .NET 10 program in its zip, with the .NET 10 Runtime as a prerequisite for building only
(its ADR-0009). It puts this plugin's embedded cameras into its map data as icons. The owner asked that players build
the radar's list from their own game too, that Navigation Dash gets no camera builder of its own but uses this
plugin's list, and that its map build runs the radar build when the list is missing or older than the game.

A spike (2026-12-08, ETS2 1.62.3.3 with every DLC, 117 archives; ATS 1.62.2.2, 74 archives) ported DataTools' camera
scan to netstandard2.0 over Navigation Dash's archive readers and read the installed game's archives directly:

- The CSV was byte-identical to DataTools on the extracted 1.62 games for both games (ETS2 709 cameras; ATS 5 cameras
  and 16 traps), on .NET Framework 4.8 (x86 and x64) and .NET 10.
- DataTools decompresses every sign and world model (ETS2: 18,177 files, 4.6 GB) only to read their locators. The
  locators and hookup names sit at the start of each `.pmg`; reading its first 16 KB (the whole file only when they
  reach past it: ETS2 4 files, ATS 15) cuts that phase from 15.5 s to 2 s.
- Cameras sit in both kinds of sector file: ETS2 701 in `.aux`, 8 in `.base`; ATS all 21 in `.aux`.
- SimHub is a 32-bit (large-address-aware) process. Inside it, on one below-normal thread: ETS2 13.8 s, ATS 9.9 s, a
  peak of about 265 MB private (+200 MB). As a .NET 10 x64 program: ETS2 8.4 s, ATS 5.8 s, about 250 MB, in its own
  process. A framework-dependent single-file build of it is 277 KB.

## Options Considered

### Option A: keep the maintainer-built lists only
- **Pros:** nothing to build or support on players' PCs.
- **Cons:** lists lag every game update by a plugin release; one DLC set for everyone; no map mods ever.

### Option B: build inside SimHub's process (Core, netstandard2.0, a background thread)
- **Pros:** no prerequisite and no new file in the zip.
- **Cons:** about 200 MB more in SimHub's 32-bit process for the build; slower on .NET Framework; a second way of
  building game data next to Navigation Dash's.

### Option C: a .NET 10 builder program, started by the page
- **Pros:** out of SimHub's process and memory; faster; the same model as Navigation Dash's map builder (one
  prerequisite for both, already explained to the same players); the builder and DataTools can share modern code.
- **Cons:** the .NET 10 Runtime (x64) is needed to build; a new file in the zip, which installed versions refuse
  until the allow-list names it.

### Option D: Navigation Dash builds the cameras in its map builder
- **Cons:** the radar would depend on another plugin to get current data; the owner wants one owner of the camera
  list: this plugin.

## Decision
Option C.

- **Builder:** `DevDogs.TruckSimulator.DataBuilder.exe`, `net10.0` with `RollForward` Major (a later major runs it
  when 10 is missing), published for `win-x64` as one framework-dependent file at the root of the plugin zip. The
  .NET 10 Runtime (x64) is a prerequisite for building only and is not bundled. The plugin stays `net48` and Core
  `netstandard2.0` (ADR-0001); without the runtime everything but the build works, on the embedded list.
- **Source:** the installed game's folder (found through Steam: the registry's `SteamPath` and
  `steamapps/libraryfolders.vdf`, or a folder the player picks), every `*.scs` in it mounted by file name with a later
  archive winning (the same winners as an extracted game: checked in the spike). Base game and DLC only in the first
  release; the profile's active mods are a later decision. The game's version is `version.scs` -> `version.sii`,
  `fs_pack_set` `version`.
- **Rules:** exactly DataTools' (ADR-0005 and its updates, the per-model facing corrections included). The scan moves
  to one implementation that reads either an extracted folder (DataTools, for the embedded lists) or the installed
  archives (the builder); both must give the same CSV for the same game. Only the first 16 KB of a model file is read
  unless its locators or hookup names reach past it. The scan and the game file readers live in
  `src/DevDogs.TruckSimulator.GameData` (netstandard2.0). The readers were moved there from Navigation Dash's
  `GameFiles` (owner, 2026-12-08: this repo is Navigation Dash's parent, and Navigation Dash may use them from here):
  HashFS v2, CityHash and GDeflate, without HashFS v1, zip and texture reading, which only mods and Navigation Dash
  need. **Amended 1.15.0:** the archive readers live in Core (`GameFiles/`), as the plugin itself reads mods and the
  updater installs only the files it knows (ADR-0014); GameData keeps the scan. Their credits are in
  `build/THIRD-PARTY-NOTICES.txt`, which goes into the zip's license file with the builder.
- **Store:** `%LOCALAPPDATA%\DevDogs\TruckSimulator\radar\<game>\camera_db.csv` + `camera_db.meta.json`, the embedded
  format; the meta adds `source: built`, the build time, the builder version and the archives it read. A build writes
  to a temporary folder and moves the files in place only when complete, so a failed or cancelled build leaves the
  previous list.
- **Use:** the radar uses the player-built list of the running game when there is one and it reads, else the embedded
  list; a new build is picked up without restarting SimHub. A list whose game version is below the one the game last
  ran (its `game.log.txt`) is reported as older than the game (built or embedded); a game updated but not run since is
  noticed at its next run.
- **Page:** a Radar data card on the plugin page: the list in use (built from your game X / built-in Y), a notice when
  it is older than the game, *Build camera data*, progress, Cancel, and a link to the .NET 10 download when the runtime
  is missing. The builder runs as its own process at below-normal priority and reports progress on its output; one
  build at a time.
- **Navigation Dash:** an AppDomain slot `DevDogs.TruckSimulator.Radar.v1` holding BCL types only, as ADR-0007's:
  *describe* a game (where the list in use comes from, its game version), *export* the list in use to a folder (instead
  of Navigation Dash reading this plugin's embedded resources), and *build* a game's list (progress, cancel; a second
  caller joins a running build). Navigation Dash's *Build map data* runs *build* first when the list is not
  player-built or is older than the game; a failed radar build never stops the map build, which goes on with the
  list in use and says so. With an older plugin that has no slot, Navigation Dash keeps reading the embedded list.
  The contract (Core `Radar/RadarSlot`, unit-tested through the delegates as Navigation Dash calls them):
  - **Slot:** AppDomain data `DevDogs.TruckSimulator.Radar.v1`, a read-only `IDictionary<string, object>` (ordinal
    keys). This plugin sets a new one in `Init` and clears the slot in `End` only while it still holds that object
    (ADR-0007's rule, with the host writing and the add-on reading). The delegates work on the plugin's shared lists and
    runner, so any instance's entry serves. Game ids are `ets2` / `ats` in any case; another id is no game. Null
    arguments throw `ArgumentNullException`.
  - `version`: string, this plugin's version (`X.Y.Z`, or `X.Y.Z-dev.N` for a dev build).
  - `describe`: `Func<string, IDictionary<string, object>>`, the list a game uses now, looking at the store first:
    `source` (`built`, `built-in` or `none`), `gameVersion` (string, empty for none), `cameras` and `traps` (int) and,
    when they apply, `builtAt` (`yyyy-MM-ddTHH:mm:ssZ`) and `problem` (why a built list in the store is not used).
  - `export`: `Func<string, string, string?>` (game, folder): writes the list in use as
    `<folder>\<game>\camera_db.csv` and `camera_db.meta.json` (the layout Navigation Dash's `CameraExport` writes),
    the text the radar read, UTF-8 without a byte order mark; returns the CSV's path, or null when the game has no list.
    It throws `IOException` / `UnauthorizedAccessException` when it cannot write.
  - `build`: `Func<string, string, Action<double, string>?, CancellationToken, Task<IDictionary<string, object>>>`
    (game, game folder, progress, cancel). It checks first and starts nothing when a check fails: the game id, the
    builder next to the plugin, the .NET runtime, that the folder is that game's (`version.scs` and its executable).
    A running build of the game is joined (its progress at once); a running build of the other game is waited for,
    then this one starts. Progress is the fraction (0 to 1) and the builder's text, on a worker thread. Cancel stops
    the build when this call started it, and only stops waiting when it joined one. The task never faults; it ends
    with `state` (`done`, `failed` or `cancelled`), `text` (what to show) and `describe`'s keys for the list in use
    after it. `cancelled` also comes back when the player cancels the build on the plugin page (its Cancel stops any
    running build), so it does not by itself mean the caller's own user cancelled. A `.scs` in the game folder that is
    not HashFS v2 (a mod put there) is left out with a `note:` line, not a failure.
  - A breaking change needs a new slot name (`...Radar.v2`), set next to v1 for a while.
- **Embedded lists stay** as the fallback and keep being refreshed by the maintainer with DataTools (ETS2 1.62.3.3 and
  ATS 1.62.2.2 in the release that ships the builder).
- **Rollout:** 1.11.1 adds `DevDogs.TruckSimulator.DataBuilder.exe` to the update allow-list (ADR-0009) and changes
  nothing else, so the release that ships the builder installs from the page on 1.11.1 and later. 1.6.0 to 1.11.0
  refuse that zip ("which this version does not install") and link its release page; its notes say to install it by
  hand once.

## Consequences
**Easier:** the radar matches the player's game and DLC right after a game update, without waiting for a plugin
release; Navigation Dash's map icons and the radar use the same list; one place for the camera rules.
**Harder:** building needs the .NET 10 Runtime (the same prerequisite as Navigation Dash's map builder); the zip gains
a file; a game update that changes the file formats makes builds fail until a builder fix is released (the previous
list keeps working). The allow-list rule of ADR-0009 still applies to any later new file.
**Not covered:** map mods. They need the profile's active mods, mounted in the game's order, and are a later decision.

## Amendment (1.15.0, 2026-12-17): the builder also builds the company depot list
The same run reads the map sectors' company items and the companies' names and writes `depots.csv` beside
`camera_db.csv` in the build folder, so one build replaces both (docs/adr/ADR-0014). The `done` line gains the count
(`done <n> cameras, <m> traps, <d> depots -> <folder>`). A depot scan that fails or finds nothing leaves `depots.csv`
out and is reported as a `note:` line; the camera list is built as before. No new file in the release zip.
