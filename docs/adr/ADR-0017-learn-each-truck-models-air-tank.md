# ADR-0017: Learn each truck model's full air pressure in play and keep it across SimHub restarts

**Date:** 2026-12-21
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)

## Context
The Trucker Information dashboard's Air Pressure gauge needs a top. The SCS telemetry gives the air pressure
(`TruckValues.CurrentValues.MotorValues.BrakeValues.AirPressure`, psi) and the warning and emergency levels
(`ConstantsValues.WarningFactorValues`), but not the tank's maximum. The dashboard (2.3.1) used `max(145, peak seen
this SimHub session)`, kept in its JavaScript memory, so it started at 145 psi again after every SimHub restart.

The game's data (1.62, `accessory_chassis_data` `air_tank_pressure`) shows the tank follows the chassis:
- ETS2: 10 bar (145.04 psi) unless a chassis says otherwise; 11.5 bar (166.79 psi) on MAN TGX Euro 6 / TGX 2020,
  Mercedes Actros 2014 and DAF 2021 `8x4m` / `8x4m_xf`.
- ATS: 8.5 bar (123.28 psi) on every truck chassis, so a gauge with a 145 floor never reads full in ATS. The Road Trip
  cars have 0: no air.

The telemetry has the truck model (`ConstantsValues.Id`, `vehicle.<brand>.<model>`) but not its chassis, and a player
can change parts in a garage without anything in the telemetry saying so. The game's files have no compressor
settings (nothing in ETS2 `def/`), so how the compressor fills is known only from play. A dashboard formula cannot
write a file, so a value that outlives a SimHub restart has to come from a plugin.

## Options Considered

### Option A: a table of tanks per chassis from the game files
- **Pros:** exact for the base game before any fill.
- **Cons:** the telemetry has no chassis; modded trucks and parts are unknown; one more table to keep up to date.

### Option B: the highest reading seen, never below the game's default
- **Pros:** simple; right for every base truck.
- **Cons:** a modded tank smaller than the default never reads full; a wrong high value (a glitch, a chassis changed
  since) stays until forgotten by hand.

### Option C: trust what play shows, both ways (chosen)
A reading above the value raises it at once; a completed fill that stops lower lowers it.
- **Pros:** follows parts the player changes and modded tanks; a wrong value heals at the next fill.
- **Cons:** needs a rule for "the tank is full", and thresholds that are checked in game, not in the game's files.

## Decision
Option C, in this plugin (owner, 2026-12-21: "trust value during play").

- **Key:** game + model: the vehicle id lower-cased without `vehicle.` (`man.tgx_euro6`), as the steering lock's car
  list writes it. Per model, not per chassis or owned truck (owner's choice; in the base game only DAF 2021 mixes
  tanks, and its value follows the chassis last filled).
- **Before a model is learned:** the game's tank, ETS2 145.04 psi, ATS 123.28 psi.
- **Up, at once:** a reading above the value becomes the value; a reading counts only when the next update reads at
  least as high (a one-update spike is dropped). Readings of 250 psi or more, 0 or less, or not numbers are ignored.
- **Down, at the end of a fill:** the pressure rose by 1 psi or more with the engine running, then stayed within
  0.1 psi for 10 s of game time with the engine still running: the compressor has stopped, so that level is full. It
  becomes the value of a model not learned yet, and of one whose value is more than 1 psi higher. Game time is the
  telemetry plugin's clock, which stops while the game is paused, so a paused fill never ends; with no clock, no fill
  ends. Flat after braking (no rise first) or with the engine off is not full, so a compressor that waits for a cut-in
  pressure cannot lower the value. A full level under 60 % of the game's tank is ignored.
- **No air:** a vehicle in the ATS car list (the Wheel base section's ATS cars, the Road Trip cars unless changed) has
  no air: `Air.HasAir` false, nothing learned, `Air.TankMax` the game's tank.
- **Properties:** `Air.TankMax` (psi; the learned value, else the game's tank; never 0, registered as 145.04 before
  the first update) and `Air.HasAir` (bool; true while the vehicle is unknown).
- **Storage:** a file of its own, `air-tanks.json` in the plugin's folder of SimHub's common storage
  (`PluginsData\Common\DevDogs.TruckSimulator`, beside `Recordings`), not the plugin's settings: SimHub writes those
  only when it closes, so a crash would lose the learning, and learned values are not settings.
  `{"version":1,"ets2":{"<model>":psi},"ats":{...}}`, values rounded to 0.01 psi. Written whole to a temporary file
  and moved over the old one, off SimHub's data thread: after a change at most every 10 s, at once when the game
  stops or the values are forgotten, and in `End()`. One memory for every plugin instance of a SimHub session. A
  damaged file is logged and read as empty.
- **Forget:** the Settings tab's General section, *Air pressure*: the learned count per game (each value in the
  tooltip) and **Forget all**.

## Consequences
- Trucker Information 2.7.0 reads `isnull([DDTruckPlugin.Air.TankMax], <its own fallback>)`; plugins older than
  1.18.0 have no such property, so the fallback runs only there.
- An ATS gauge reads full at 123.28 psi from the start; an 11.5 bar ETS2 truck rises to 166.79 during its first fill
  and keeps it after a restart.
- The fill thresholds (1 psi rise, 0.1 psi flat, 10 s, 1 psi to lower, 60 % of the game's tank) are first guesses; the
  beta is checked in game (ETS2 MAN TGX, an ATS truck, an ATS Road Trip car) before the release.
- The ATS car list now also decides `Air.HasAir`; a player who adds a modded car to it gets both.

## Amendment (1.19.0, 2026-12-22): a table to edit or forget each model
The owner asked for the learned values in a table, each one to edit or forget, in place of the count's tooltip.
Asked: whether an edit stops learning for that model (pinned) or is a correction that play can still change; which
unit the edit box takes (bar, psi, or the game's); inline under the row or in a window. The owner chose a correction,
the game's units, and inline.

- **Row.** *Learned air tanks*: the count per game, **Show / Hide** (once anything is learned; remembered in the
  setting `AirTanksShown`, hidden for a new install) and **Forget all**. The tooltip says how learning works; the
  table replaces its list of values.
- **Table.** Under the row, as Trucker Information's backups: *Game*, *Truck model*, *Full pressure*, one row per
  learned model (ETS2 first, each game by model). The pressure is in the row's unit, the other in brackets
  (`11.5 bar (166.8 psi)`); the model driven now is marked *now*.
- **Unit per game.** The "Units" setting: Europe bar; UK and USA psi; Auto-detect the running game's profile for that
  game's rows, else the game's own default region (ETS2 Continental Europe, bar; ATS USA, psi), since only the running
  game's profile is read.
- **Edit = a correction.** The pressure becomes a box with the value in the row's unit (`.` or `,` as the decimal
  sign), **Save** / **Cancel**, Enter / Esc. A value must be a tank's (above 0, below 250 psi = 17.2 bar), else a line
  says so and the box stays. Saved to 0.01 psi as a learned value: learning goes on, so a higher reading raises it and
  a fill that stops lower lowers it. Nothing is pinned, so the file keeps its format (`version` 1).
- **Forget (one row).** That model has the game's tank again and learns again as it fills. No confirmation, as Forget
  all.
- Each change is saved at once, off the page's thread, as Forget all.
