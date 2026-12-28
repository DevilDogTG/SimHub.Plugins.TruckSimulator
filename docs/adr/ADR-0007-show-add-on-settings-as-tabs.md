# ADR-0007: Show other DevDogs plugins' settings as tabs through an AppDomain slot

**Date:** 2026-11-27
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amended:** 2026-12-09 (1.13.1): one layout for every tab, no page title

## Context
DevDogs.TruckSimulator.NavigationDash needs this plugin (it reads `DDTruckPlugin.*` properties) and has its own
settings page. The owner wants it configurable from this plugin's page, as an add-on, while the two stay separate
plugins: own repositories, releases, properties and settings files (no merge).

SimHub gives each plugin with a settings page its own page: in the left menu when the plugin's "Show in left main
menu" switch (Add/remove features) is on, else under "Additional plugins". Nothing in SimHub puts one plugin's page
inside another's.

Neither plugin may depend on the other's assembly: SimHub loads every DLL in its folder, and a plugin whose types
refer to a missing assembly fails to load, so NavigationDash could no longer say "DevDogs.TruckSimulator is missing".
SimHub loads plugins in no fixed order, and on every game switch it ends both plugins and creates new instances.

A spike (2026-11-27, `1.3.0-spike.1` of both plugins in SimHub 9.13.5) showed the approach below working: the tab
shows NavigationDash's whole page and its Save; NavigationDash's own page keeps working; the tab follows game switches;
NavigationDash with this plugin's 1.2.0 (no tabs) works as before.

## Options Considered

### Option A: merge NavigationDash into this plugin
- **Pros:** one plugin, one page.
- **Cons:** rejected by the owner: separate releases, and most users of this plugin don't need navigation.

### Option B: a shared contract assembly both plugins reference
- **Pros:** typed interface.
- **Cons:** the add-on's plugin class would fail to load without this plugin; two copies of the contract DLL in the
  SimHub folder (one per plugin zip) would overwrite each other.

### Option C: an AppDomain data slot holding BCL and WPF types only
- **Pros:** no assembly reference either way; works in any load order; an add-on that finds no host keeps its own page.
- **Cons:** an untyped contract (string keys), so it is versioned by the slot's name and documented here.

## Decision
Option C.
- **Slot:** AppDomain data `DevDogs.TruckSimulator.AddOns.v1`, a `ConcurrentDictionary<string, object>` (ordinal keys)
  of add-on id to entry. The first add-on creates it, locking on the interned slot name; this plugin only reads it.
- **Entry:** an `IDictionary<string, object>` with `title` (string, the tab header; the id when missing),
  `createSettings` (`Func<System.Windows.Controls.Control>`, required: entries without it are left out) and,
  optionally, `version` (string). Keys this plugin does not know are ignored, so an add-on may send more.
- **Add-on lifecycle:** the add-on sets its entry in `Init` (a new entry object each time) and removes it in `End` only
  while the slot still holds that same object, so the old instance of a game switch cannot remove the new one's entry.
- **This page:** reads the slot when shown and every 2 s while shown; one tab per add-on after Settings / Live
  telemetry / Recording, ordered by id; a changed entry object rebuilds the tab's content; a missing entry removes the
  tab. An exception from `createSettings` shows as a message in that tab.
- Reading the slot is in Core (`AddOns/AddOnSlot`, unit-tested); the tabs are in the plugin (`UI/AddOnTabs`).
- **Updates block** (added 2026-12-08, ADR-0010): an entry may also carry `createUpdates`, a
  `Func<System.Windows.Controls.Control>` for a compact updates block, shown on the Settings tab under UPDATES.
- **Simulating a drive** (added 2026-12-28, ADR-0019): an entry may also carry `simulateDrive` and `simulateProblem`, for the
  History tab's button.
- A breaking change to the entry needs a new slot name (`...AddOns.v2`), read next to v1 for a while.
- **Version line** (added 2026-11-28, 1.4.0): the line at the top of the page (under the page's title until 1.13.1) names each add-on after this plugin's
  version, for example `Version 1.4.0 · Navigation Dash 1.5.1`, refreshed with the tabs. Entries whose ids share the
  part before the first `.` are one add-on with several tabs (NavigationDash's `navigationdash` and
  `navigationdash.reports`): it is named once, by the first entry's title (ordinal id order) and the first `version`
  in the group. An add-on that sends no `version` gets a tab but is not named on the line. The entry is unchanged; an
  add-on with several tabs gives them ids under one root (Core `AddOns/AddOnVersions`, unit-tested).

## Amendment (1.13.1, 2026-12-09): one layout for every tab, no page title
The owner found the page's own title ("DEVDOGS TRUCK SIMULATOR") a repeat of SimHub's page title just above it, and the
tabs each had their own width (Settings 700 px, Recording 640, Live telemetry the full tab; Navigation Dash's Settings
700, its Map reports notice and Simulator 760 with a 16 px margin), so content jumped when switching tabs and a wide
window was left mostly empty. Offered: fill the tab up to 1200 px, fill it with no cap (as SimHub's SDK sample page),
or fill it with compact setting rows; the owner chose the first.

- **No page title.** SimHub's page title and the tab headers name the page. This page starts with the version line,
  then the notices on the bar. An add-on's tab has no title of its own either (Navigation Dash drops "NAVIGATION DASH"
  and "Simulator"); a line it needs, such as its version or status, stays.
- **One layout for every tab**, this plugin's and every add-on's: a `Grid` that fills the tab with one column
  `Width="*"`, `MaxWidth="1200"`, and the content in that column with a 12 px margin. The page grows with the window up
  to 1200 px, stays on the left beyond it, and shrinks on a narrow window; rows, sliders, text, the Build column and
  the update notice column use the width, so their right edges line up. In code:
  `new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 1200 } } }`
  with the content's `Margin = new Thickness(12)`. A `MaxWidth` on a left-aligned panel is not enough: such a panel
  is as wide as its content, so a page whose sections are folded would get narrower.
- A tab whose content lays itself out (a browser page, as Navigation Dash's Map reports) fills the tab; a notice shown
  in its place follows the layout. A scrolling page keeps its `ScrollViewer` outside the grid.
- Nothing in the slot changes: the host does not wrap an add-on's control, so an add-on that keeps its own width still
  shows, only narrower.

## Consequences
**Easier:** any DevDogs plugin can show its page here with a few lines, in any release order: without a host it keeps
its own page, with an older host nothing changes.
**Harder:** the contract is not checked by the compiler; this ADR and `AddOnSlot` are its definition.
**Follow-up:** NavigationDash registers in its 1.3.0 (its own ADR-0007); its own page stays, and users who prefer the
tab can turn off its "Show in left main menu" switch.
