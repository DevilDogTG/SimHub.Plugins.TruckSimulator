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
- `Dashboard.DisplayUnitMetric` and `SwitchDisplayUnit` (from TruckSimulatorPlugin) stay unchanged.

## Consequences
**Easier:** any dashboard can follow the game's units with one property pair per value.
**Harder:** a game update that adds a currency or reorders `currency_code[]` needs the table updated (a data
update, patch version); until then an index past the end shows the native currency.
**Follow-up:** Trucker Information dashboard 2.4.0 converts its values (plan `game-units` there).
