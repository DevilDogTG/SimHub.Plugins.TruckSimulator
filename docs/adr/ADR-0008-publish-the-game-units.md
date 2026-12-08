# ADR-0008: Publish the game's display units and currency

**Date:** 2026-12-07
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)

## Context
The SCS telemetry is metric (speed in m/s, mass in kg, temperature in °C, volume in litres, air pressure in psi)
and money is in the game's native currency (EUR in ETS2, USD in ATS). The game shows these in the units the player
picks in Options, Regional settings, and the Trucker Information dashboard should show them the same way. Neither the
SDK nor SimHub's game reader carries those options; SimHub's own unit setting is global and does not follow the game.

The options sit in the profile's `config.cfg` (ADR-0006). Their values, checked in the 1.62.3 game files
(`locale/en_us/localization.sui` order, `def/regional_settings/profiles/*.sii` presets):
`g_mph` 0 km / 1 miles; `g_pounds` `kg` / `lb` (long tons) / `lb_short` (short tons) / `lb_only`; `g_fahrenheit` 0/1;
`g_psi` 0 bar / 1 psi; `g_gallon` 0 litres / 1 US / 2 imperial; `g_mpg` 0 default (follows volume) / 1 mpg US /
2 mpg imperial / 3 km per litre; `g_currency` an index into `def/economy_data.sii` `currency_code[]` of the game.

## Options Considered

### Option A: publish converted values (speed in mph, odometer in miles, ...)
- **Pros:** dashboards bind a ready value.
- **Cons:** one property per telemetry value a dashboard may show; most come from SimHub or raw telemetry, not
  from this plugin.

### Option B: publish each unit with a factor (and label), dashboards multiply
- **Pros:** a small, fixed set of properties covers any value; NCalc formulas stay one multiplication; the labels
  match the game's choice.
- **Cons:** temperature needs an offset (a bool instead of a factor); fuel economy is not linear in consumption.

## Decision
Option B, read from the loaded profile through the ADR-0006 watcher: `Units.<X>Unit` + `Units.<X>Factor` for
speed, distance, short distance, weight, volume and pressure; `Units.TemperatureUnit` + `Units.Fahrenheit`;
`Units.FuelEconomy` (the value, latched like `Drivetrain.FuelRangeStable`) + `Units.FuelEconomyUnit`; currency as
code, ratio, prefix and suffix from tables copied from both games' `economy_data.sii` (embedded, Core).
- Unknown (game not running, no profile, no keys) gives the "Continental Europe" preset: metric, native currency,
  which is what dashboards showed before.
- A key the file leaves out takes the Europe preset's value (ETS2's preset has no `g_psi`).
- `g_mpg` 0 gives mpg for US or imperial gallons and L/100km for litres.
- Setting "Units": Auto-detect, Europe, UK, USA (the game's own presets); ATS's UK preset keeps dollars.
- The clock option (`g_clock_24`) is left out: the owner's dashboard stays 24-hour.
- `Dashboard.DisplayUnitMetric` and `SwitchDisplayUnit` (from TruckSimulatorPlugin) stay unchanged. Amended in
  1.8.0, see below.

## Consequences
**Easier:** any dashboard can follow the game's units with one property pair per value.
**Harder:** a game update that adds a currency or reorders `currency_code[]` needs the table updated (a data
update, patch version); until then an index past the end shows the native currency.
**Follow-up:** Trucker Information dashboard 2.4.0 converts its values (plan `game-units` there).

## Amendment (2026-12-08): dashboard units follow "Units" (1.8.0)
Keeping `Dashboard.DisplayUnitMetric` on its own checkbox left two answers to one question: the checkbox was off
(imperial) by default, so with a metric game on Auto-detect `Units.*` said km while `Dashboard.DisplayUnitMetric`
said imperial and `Radar.Distance` was in miles.
- `Dashboard.DisplayUnitMetric` is true when the resolved units use km (`g_mph` 0), false for miles. Unknown is
  the Europe preset, so metric.
- `Radar.Distance` follows it (metres or miles), as before with the checkbox.
- `SwitchDisplayUnit` turns the value over for the SimHub session only; the switch ends when the resolved units
  change, so a new choice in the game or the setting is never shown the other way round.
- The checkbox ("Display dash units in metric", `DashUnitMetric`) is removed; a saved value is ignored.
- No property or action is renamed or removed, so this is a minor version.

## Amendment (2026-12-08): an over-speed margin per speed unit (1.9.0)
The over-speed margin was a single number in mph (`SpeedMph` against `SpeedLimitMph` + margin) whatever "Units" said.
Speed has only two units, so there is a margin for each rather than one number read in the unit in use: both stay
round numbers, a saved value needs no conversion, and switching the game's units keeps each margin as set.
- Settings `OverSpeedMarginKmh` (default 5, -15..15) and `OverSpeedMarginMph` (default 3, -10..10), one page row.
  The mph margin keeps the old saved key `OverSpeedMargin`, so a saved margin keeps its meaning (it was mph).
- `Job.OverSpeedLimit`, `Job.OverSpeedLimitPercentage` and `Radar.OverSpeed` use the margin for the resolved speed
  unit (`g_mph`, or the preset; unknown is Europe, so km/h), compared in mph: the km/h margin is divided by
  1.609344.
- The margin follows the "Units" setting, not `Dashboard.DisplayUnitMetric`: `SwitchDisplayUnit` must not change
  which margin applies.
