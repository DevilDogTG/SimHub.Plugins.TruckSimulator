# ADR-0014: One job model for every job kind

**Date:** 2026-12-17
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0012 (the radar data builder also builds the company depot list)
**Amended:** 2026-12-18 (every job's status from the game's signals; the end flags flip and stay set); 1.16.0 by ADR-0015
(special transport's company names from the company data); 1.20.1 (special transport's source is remembered across
restarts)

## Context
The plugin's job properties came from SimHub's `JobValues` only: `Job.InProgress` was `SpecialEventsValues.OnJob`,
`Job.Status` the upstream heuristic keyed on the cargo and the company and city ids, `Job.RemainingDeliveryTime.*` and
`L.Job.*` from the same values. Three DLC job kinds do not fit (measured in game on 2026-12-16 with Navigation Dash
1.29.0):

- **Special transport** (ETS2 and ATS): `OnJob` is true and the cities are set, but both company ids and names are
  empty, so a dashboard shows `" -> "`. `JobValues.SpecialJob` is true, and it stays true after the job, into a later
  bus line. The target is only in the profile's save (`player_job.target_placement`); the save names no company and,
  for special transport, no source (`source_company` and `source_placement` are empty in both games).
- **ATS Road Trip car job:** `JobValues` is empty and `OnJob` false. `CarJobValues` is complete (companies, cities,
  cargo, income, time left, the customer's priorities) with the flag `OnCarJob`.
- **ETS2 Coaches bus line:** `JobValues` is empty and `OnJob` false. `BusJobValues` holds the line (income,
  satisfaction, legs, the current leg's stops, times and passengers) with the flag `OnBusJob`.

Car and bus values **and** their flags stay set for minutes after the job ends. The game has end flags
(`JobDelivered/Finished/Cancelled`, `CarJobDelivered/Finished/Cancelled`, `BusJobCompleted/Finished/Cancelled`). They
were first taken for short pulses; they are not (found 2026-12-18): SimHub's reader is RenCloud's `SCSSdkClient`, whose
game plugin flips each flag as a job ends (`jobDelivered ^= true`, `jobFinished ^= true`, `onJob = false` in one
handler) and never clears it, and the owner's SimHub log showed `Delivered, Finished` still set at three profile loads,
~5 minutes after a delivery, with no job.

The freight `Job.Status` was the original heuristic on the route distance: Taken for one update, then Ongoing on any
route, the route to the pickup included; Completed only within 30 m of the destination followed by a job change, a
route at 0 or a route jump, so a pickup could read as a delivery; a job that simply disappeared went to None with no
event. A recorded delivery (2026-10-13) froze at 63 m on the results screen, `OnJob` still true, and never completed.

The Trucker Information dashboard requires this plugin and hid its job panel for car and bus jobs. The owner decided
(2026-12-16) that this plugin publishes one job model for every kind, with special transport's company coming from the
plugin, and the dashboard reads it with `isnull(...)` fallbacks for older plugins. The names were agreed on 2026-12-17.

## Options Considered (special transport's company)

### Option A: the dashboard reads Navigation Dash's `Nav.Destination`
Navigation Dash already resolves the company. Rejected: Navigation Dash is optional, and the dashboard needs only this
plugin.

### Option B: this plugin reads the save, and finds the depot from a depot list it builds from the game
A port of Navigation Dash's save reader (job part only) and a scan of the map sectors' company items, made in the same
run as the radar's camera list (ADR-0012).

### Option C: a library shared with Navigation Dash
None exists; two plugins loading one DLL in SimHub needs a fixed assembly version. The `standalone-app` plan's shared
library is the place for it later.

## Decision
**Option B**, and one job model for every kind:

- **Kind** (`Job.Kind`: `None`, `Freight`, `Special`, `Car`, `Bus`), first match wins:
  1. `OnJob`: `Special` when `JobValues.SpecialJob` is set **and** the destination company id is empty, else `Freight`
     (`SpecialJob` alone stays set into a later bus line, where `OnJob` is false);
  2. `OnCarJob` and the car job's end not latched: `Car`;
  3. `OnBusJob` and the line's end not latched: `Bus`;
  4. otherwise `None`.
- **End flags:** a flag counts when it changed since the last update, either way (it flips at each end and stays so).
  The flags as found on SimHub's first update, or after the game restarted (the plugin's `Timestamp` went back), only
  set the baseline; an update whose `SdkActive` is false, or whose `Timestamp` reads 0 after it read more (the plugin
  starting again), changes nothing. The baseline is kept across a disconnect, so a delivery whose results screen was
  left for the main menu ends the job at the next profile load of the same game run. A job whose end was shown and
  that is seen again later (a save loaded back into it) is taken again.
- **Car and bus end latch:** a car or bus end flag that changes is latched to the job's identity (car: dealers, cities,
  planned km, income, deadline; bus: market, income, planned km, legs, first stop, planned first departure — the
  deadline and the departure tell the same run taken again apart). The job stays ended while the same job is shown;
  another job, or its on-job flag dropping, forgets it. `Delivered` / `Completed` = Completed, `Cancelled` = Abandoned; `Finished` alone only ends
  the job (`Job.InProgress` false) and waits 0.5 s for one of those to change before it counts as Completed. Without an
  end flag the job ends when its flag drops. The same job back after a moment without its flag carries on where it
  was, without new events.
- **Freight end** (special transport included): the job ends when the game drops it (`OnJob` false) or another job
  takes its place. Completed when `Delivered` changed while it was followed (from its second update on, as the flags
  that change as a job appears belong to the one before), Abandoned when `Cancelled` changed; it waits 0.5 s after it
  is gone for one of them. Without either: Completed if it got within 30 m of its destination with the cargo on and a
  speed limit seen (the old rule; it is what ended an ETS2 special transport on 2026-12-23, which gave no end flag),
  Abandoned if another job took its place, else it is gone
  without an end (kept in case it comes back, which carries on without events). The freight key adds the deadline
  (`JobValues.DeliveryTime`). The route no longer completes a job that is still on.
- **Ended job shown:** any kind keeps its kind and its last values for 2 s with `Job.InProgress` false (as `Job.Status`
  holds Completed or Abandoned), then counts as `None`; a freight job dropped a moment ago, its end not known yet, is
  shown the same way with no outcome.
- **Freight start:** Taken when the job appears; Loading when the route to the pickup ended (a route above 0 was seen,
  then 0 for 2 s) before the cargo is on; Ongoing once the cargo is on the truck: `JobValues.CargoLoaded` and trailer
  0 attached (`TrailerValues[0].Attached`). The SDK reads cargo-market jobs as unloaded until the game loads the
  driver's own trailer and every other job as loaded, so an own trailer counts once loaded, a company trailer once
  attached at the pickup, a quick job at once; without a job market (an older SimHub) attached alone counts. Once
  Ongoing it stays so. A SimHub without trailer values falls back to the route: Loading after a route at 0 for 2 s,
  Ongoing on a route above 0.
- **Properties** (prefix `DDTruckPlugin.`):
  - New: `Job.Kind`, `Job.Source.Company`, `Job.Source.City`, `Job.Destination.Company`, `Job.Destination.City`,
    `Job.Cargo` (name, or id when the game gives none), `Job.Income` (base currency, as `JobValues.Income`),
    `Job.RemainingDeliveryTime.Minutes` (total in-game minutes); `Job.Bus.StopIndex` (current leg + 1),
    `Job.Bus.StopCount`, `Job.Bus.NextStop`, `Job.Bus.NextStopType`, `Job.Bus.MinutesToArrival`,
    `Job.Bus.MinutesToDeparture`, `Job.Bus.PassengersBoarding`, `Job.Bus.PassengersLeaving`, `Job.Bus.Satisfaction`;
    `Job.Car.PrioritizesTime`, `Job.Car.PrioritizesAppearance`, `Job.Car.PrioritizesHandling`.
  - Widened to every kind: `Job.InProgress` (freight: `OnJob`; car and bus: until the end flag), `Job.Status` and its
    events (freight as above; car and bus: Taken, Ongoing once there is a route, Completed or Abandoned from the latch;
    no Loading), `Job.RemainingDeliveryTime.Time.*`, `L.Job.*` / `L.A.Job.*`. With no job, the time
    left and the city labels are empty (they used to show whatever `JobValues` held); a late job's time left stays
    negative, as the game reports it.
  - A bus line's from / to is its **current leg** (this stop to the next stop, stop names in the company fields, no
    city), its time left the time to the next stop's arrival.
- **Special transport's company:**
  - destination: the newest `save/*/game.sii` of the loaded profile, read in the background every 5 s until it holds
    the job (same cargo and planned km); the destination city's depot nearest `target_placement`, within 1 km;
  - source: the source city's depot nearest the truck when the cargo is on the truck, within 1 km: the update it turns
    true (loaded and trailer attached; without trailer values, `CargoLoaded`), or, for a job seen with it on from its
    start, while the route left is still 95% of the planned distance. A job first seen with it on later (SimHub
    restarted mid-job) leaves the source unknown;
    **Amended 1.20.1:** what was found at the start is remembered, and a job first seen with its cargo on names a depot
    only within 100 m. The route test alone let a resumed job through: a route can be much longer than the planned
    distance (603 km for 456 planned), so it held for about 170 km. The same job (Plymouth to Dover) started 20 m from
    Stokes on 2026-12-22 and, resumed 285 m on a day later, named Trameri (256 m; Stokes 266 m). Each game's last special
    transport is kept by the job's key (cargo, cities, planned distance, deadline) in
    `PluginsData\Common\DevDogs.TruckSimulator\special-jobs.json`, with its depot or that none was found, so a
    restart neither changes nor guesses it. A job seen loading (its cargo turns on) keeps the 1 km. 100 m is a choice:
    one start is measured (20 m), and the first five targets measured were 10 to 68 m from their depots;
  - a side not found: `Special transport`.
- **Company names:** the depot list's names are the game's own; the loaded profile's active mods win, as in the game
  (added after 1.15.0-dev.1, when a mod's names showed in Navigation Dash but not here). `profile.sii`'s
  `active_mods`; a local mod is `Documents\<game>\mod\<package>.scs|.zip`, a Workshop item the package its
  `versions.sii` names for the game's version; HashFS v1 or v2, zip or folder. Each mod's `company_permanent` units
  (`def/company*.sii`, `def/company/*.sui`) name companies; a `@@key@@` name comes from the same mod's English texts,
  else it is left out. `active_mods` is the game's load order: `active_mods[0]` is mounted first (the bottom of Mod
  Manager's list) and each later mod over it, so the names are read in that order and the last active mod (the top
  of the list) wins, as in the game (1.15.0-dev.2 and dev.3 had it reversed). The names are read in
  the background when a special transport job starts, every 5 s until a read succeeds (no profile known yet, a file
  being written), and read again only when the mod list or a mod's file changed (a profile with 11 mods: 72 ms).
  Files are opened without blocking the game's or Steam's writes; a damaged mod leaves out only its own names. The
  archive readers live in Core, as the updater installs only the files it knows.
  **Amended 1.16.0 (ADR-0015):** the names come from the company data built from the active mods (one set per mod,
  merged in load order, checked every 5 s while a game runs and when a special transport starts); the per-mod read
  above (`ModCompanyNameSource`) is gone. The rule is the same: the mod highest in Mod Manager wins.
- **Depot list:** company items (map item type 6) of the sectors' `.base` files, found by company token and checked
  against the item header, at their node; names from the `company_permanent` units of `def/company*`. The radar data
  builder writes `depots.csv` (`company,city,x,z,name`) beside `camera_db.csv` in the same build folder, so a build
  replaces both. The plugin uses a built list when it has one, else the list that comes with it (ETS2 1.62.4.2: 1,894
  depots; ATS 1.62.3.2: 1,980). A depot scan that fails leaves the depot list out, never the camera list.
- **Older SimHub:** members a SimHub may lack (`CarJobValues`, `BusJobValues`, `OnCarJob`, `OnBusJob`, `SpecialJob`,
  `CargoLoaded`, `Market`, the trailer values, the car and bus end flags) are read in methods that are never inlined
  and catch `MissingMemberException` / `TypeLoadException`; such a SimHub sees freight and special transport only, and
  without trailer values a freight job's start follows the route.

## Consequences
**Easier:** one set of properties for any dashboard and any job kind; `Job.Kind` is the switch for per-kind layers;
special transport shows its real companies in both games without Navigation Dash.
**Harder:** the save reader and the mod readers are copies of Navigation Dash's (noted in both repositories until a shared library exists);
the depot list follows the map like the camera list (built-in lists refreshed with the radar's; a new map DLC needs a
build or a release); a dashboard that shows its job panel on `Job.InProgress` alone (Trucker Information 2.4.0) now
shows it, with its raw `JobValues` lines empty, during car and bus jobs until it reads `Job.Kind`.
**Not covered:** a delivery reaches SimHub only after its results screen (the game holds the job until then), or at
the next profile load when that screen was left for the main menu; quitting the game from there loses the delivery (a
restart only sets the flags' baseline), unless the truck had got within 30 m of the destination; a bus line's whole
timetable; map mods' depots;
mod names in languages other than English. Moving the archive readers into Core makes the radar data builder carry Core
(its file grows from 285 KB to 867 KB).
**To check in game:** whether the car and bus end flags flip like the freight ones (two car jobs or bus lines in one
game session); a freight-market job (Taken to the trailer, Loading there, Ongoing on attach, Completed after the
results screen), a cargo-market job, a quick job, a cancelled job, two deliveries in one session, a results screen left
for the menu; that a company-trailer job cannot start with another trailer attached; special transport's trailer and
cargo name; a bus stop's id and type and when the leg index moves; the satisfaction's range. The plugin logs each job's
start, cargo on the truck, end and end-flag change in SimHub's log for these checks.
