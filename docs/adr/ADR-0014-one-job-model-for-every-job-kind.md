# ADR-0014: One job model for every job kind

**Date:** 2026-12-17
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0012 (the radar data builder also builds the company depot list)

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

Car and bus values **and** their flags stay set for minutes after the job ends. The game raises short end flags
(`CarJobDelivered/Finished/Cancelled`, `BusJobCompleted/Finished/Cancelled`); they had not been seen firing yet.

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
- **End latch:** the end flags count on their rising edge (a flag the game leaves raised must not end the next job),
  latched to the job's identity (car: dealers, cities, planned km, income, deadline; bus: market, income, planned km,
  legs, first stop, planned first departure — the deadline and the departure tell the same run taken again apart). The
  job stays ended while the same job is shown; another job, or the flag dropping, forgets it. A latched job keeps its
  kind for 2 s (as `Job.Status` holds Completed), then counts as `None`. `Delivered` / `Completed` = Completed,
  `Cancelled` = Abandoned; `Finished` alone only ends the job (`Job.InProgress` false) and waits 0.5 s for one of those
  to rise before it counts as Completed. Without an end flag the job ends when its flag drops. The same job back after
  a moment without its flag carries on where it was, without new events.
- **Properties** (prefix `DDTruckPlugin.`):
  - New: `Job.Kind`, `Job.Source.Company`, `Job.Source.City`, `Job.Destination.Company`, `Job.Destination.City`,
    `Job.Cargo` (name, or id when the game gives none), `Job.Income` (base currency, as `JobValues.Income`),
    `Job.RemainingDeliveryTime.Minutes` (total in-game minutes); `Job.Bus.StopIndex` (current leg + 1),
    `Job.Bus.StopCount`, `Job.Bus.NextStop`, `Job.Bus.NextStopType`, `Job.Bus.MinutesToArrival`,
    `Job.Bus.MinutesToDeparture`, `Job.Bus.PassengersBoarding`, `Job.Bus.PassengersLeaving`, `Job.Bus.Satisfaction`;
    `Job.Car.PrioritizesTime`, `Job.Car.PrioritizesAppearance`, `Job.Car.PrioritizesHandling`.
  - Widened to every kind, a freight job's values unchanged: `Job.InProgress` (freight: `OnJob`; car and bus: until the
    end flag), `Job.Status` and its events (car and bus: Taken, Ongoing once there is a route, Completed or Abandoned
    from the latch; no Loading), `Job.RemainingDeliveryTime.Time.*`, `L.Job.*` / `L.A.Job.*`. With no job, the time
    left and the city labels are empty (they used to show whatever `JobValues` held); a late job's time left stays
    negative, as the game reports it.
  - A bus line's from / to is its **current leg** (this stop to the next stop, stop names in the company fields, no
    city), its time left the time to the next stop's arrival.
- **Special transport's company:**
  - destination: the newest `save/*/game.sii` of the loaded profile, read in the background every 5 s until it holds
    the job (same cargo and planned km); the destination city's depot nearest `target_placement`, within 1 km;
  - source: the source city's depot nearest the truck when the cargo is loaded, within 1 km: the update
    `CargoLoaded` turns true, or, for a job seen loaded from its start, while the route left is still 95% of the
    planned distance. A job first seen loaded later (SimHub restarted mid-job) leaves the source unknown;
  - a side not found: `Special transport`.
- **Company names:** the depot list's names are the game's own; the loaded profile's active mods win, as in the game
  (added after 1.15.0-dev.1, when a mod's names showed in Navigation Dash but not here). `profile.sii`'s
  `active_mods`; a local mod is `Documents\<game>\mod\<package>.scs|.zip`, a Workshop item the package its
  `versions.sii` names for the game's version; HashFS v1 or v2, zip or folder. Each mod's `company_permanent` units
  (`def/company*.sii`, `def/company/*.sui`) name companies; a `@@key@@` name comes from the same mod's English texts,
  else it is left out. `active_mods[0]`, the top of the game's list, is read last, so it wins. The names are read in
  the background when a special transport job starts, every 5 s until a read succeeds (no profile known yet, a file
  being written), and read again only when the mod list or a mod's file changed (a profile with 11 mods: 72 ms).
  Files are opened without blocking the game's or Steam's writes; a damaged mod leaves out only its own names. The
  archive readers live in Core, as the updater installs only the files it knows.
- **Depot list:** company items (map item type 6) of the sectors' `.base` files, found by company token and checked
  against the item header, at their node; names from the `company_permanent` units of `def/company*`. The radar data
  builder writes `depots.csv` (`company,city,x,z,name`) beside `camera_db.csv` in the same build folder, so a build
  replaces both. The plugin uses a built list when it has one, else the list that comes with it (ETS2 1.62.4.2: 1,894
  depots; ATS 1.62.3.2: 1,980). A depot scan that fails leaves the depot list out, never the camera list.
- **Older SimHub:** members a SimHub may lack (`CarJobValues`, `BusJobValues`, `OnCarJob`, `OnBusJob`, `SpecialJob`,
  `CargoLoaded`, the car and bus end flags) are read in methods that are never inlined and catch
  `MissingMemberException` / `TypeLoadException`; such a SimHub sees freight and special transport only.

## Consequences
**Easier:** one set of properties for any dashboard and any job kind; `Job.Kind` is the switch for per-kind layers;
special transport shows its real companies in both games without Navigation Dash.
**Harder:** the save reader and the mod readers are copies of Navigation Dash's (noted in both repositories until a shared library exists);
the depot list follows the map like the camera list (built-in lists refreshed with the radar's; a new map DLC needs a
build or a release); a dashboard that shows its job panel on `Job.InProgress` alone (Trucker Information 2.4.0) now
shows it, with its raw `JobValues` lines empty, during car and bus jobs until it reads `Job.Kind`.
**Not covered:** the freight job's own end flags (the heuristic stays); a bus line's whole timetable; map mods' depots;
mod names in languages other than English. Moving the archive readers into Core makes the radar data builder carry Core
(its file grows from 285 KB to 867 KB).
**To check in game:** whether the car and bus end flags fire; special transport's cargo name; a bus stop's id and type
and when the leg index moves; the satisfaction's range.
