# ADR-0010: Show add-on updates on the Settings tab and offer to install Navigation Dash

**Date:** 2026-12-08
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0007 (a new optional entry key), ADR-0009 ("Not covered": add-ons)
**Amended:** 2026-12-09 (1.13.0): one look for every update block; add-on notices on the bar (`createNotice`); 2026-12-10 (1.14.0): the
Trucker Information dashboard gets a block under UPDATES and a notice on the bar after the add-ons' (ADR-0013); the notice frame is green (`#8051D366`), as on every DevDogs
plugin page

## Context
Navigation Dash 1.19.0 updates itself from its own page (its ADR-0010), reading its `channel.json` in the public
`DevilDogTG/Packages.DevDogs.TruckSimulator`, where every DevDogs.TruckSimulator product publishes its packages
(that repo's `CHANNELS.md`: schema 1, `stable` + `beta`, size and SHA-256 per package). The owner chose
that over this plugin updating its add-ons, and asked for two things on this page:
- Navigation Dash's update controls on the Settings tab too, next to this plugin's own, not only in its tab.
- When Navigation Dash is not installed, a suggestion to install it, with a one-click install.

## Options Considered

### Option A: this plugin reads Navigation Dash's channel and installs its updates
- **Cons:** rejected by the owner (Navigation Dash has its own updater); two updaters for one plugin.

### Option B: Navigation Dash builds its block, this page hosts it; this page does only the first install
- **Pros:** one updater per plugin, the same state wherever its controls show; the contract stays BCL + WPF types
  (ADR-0007). The first install has no running Navigation Dash to ask, so it has to happen here.
- **Cons:** this plugin keeps Navigation Dash's file list for the first install.

## Decision
Option B.
- **Entry key `createUpdates`** (optional, ADR-0007 slot): a `Func<System.Windows.Controls.Control>` that builds the
  add-on's compact updates block. The Settings tab shows one per add-on that sends it, under its UPDATES rows, ordered
  by id; a new entry object rebuilds it; an exception shows as a line. Older add-ons do not send it; older versions of
  this plugin ignore it.
- **Navigation Dash's state** (Core `AddOns/NavigationDashInstall.Presence`): *running* when an entry `navigationdash`
  (or `navigationdash.*`) is in the slot: its own block shows, nothing else; *installed but not running* when
  `DevDogs.TruckSimulator.NavigationDash.dll` is in this plugin's folder without an entry: a hint to turn it on under
  SimHub's Add/remove features; *missing*: the install card, unless the user chose "Not now" (setting
  `SuggestNavigationDash`, on by default).
- **Install card:** "Install Navigation Dash" reads
  `https://raw.githubusercontent.com/DevilDogTG/Packages.DevDogs.TruckSimulator/main/products/navigationdash/channel.json`
  (refused: `schema` above 1, another `product`) and takes `stable`, or on this plugin's Pre-release channel the higher
  of `stable` and `beta`. The package must come from
  `https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/navigationdash-v<version>/`, be at
  most 20 MB, and match the channel's size and SHA-256. Every zip entry must be at the root, at most once, and one of
  Navigation Dash's six files (`DevDogs.TruckSimulator.NavigationDash.dll`, `.Core.dll`, `.GameFiles.dll`,
  `.PackBuilder.exe`, `.INSTALL.txt`, `.LICENSE.txt`), the three DLLs and the builder present.
- **Fresh install only:** refused when any of those six files is already in the folder. Each file is written as
  `<name>.<stamp>.update-new`, then renamed; any failure removes every file written. Then "Restart SimHub"
  (`RequestApplicationExit(true)`, as ADR-0009); after the restart SimHub asks to enable the new plugin.
- One installer per AppDomain (like the updater), so a page built again cannot install twice. Channel reading, the
  package check, the install and the presence are in Core (`AddOns/`, unit-tested); the card is `UI/AddOnUpdates`.
- This plugin's own updates still come from its GitHub releases (ADR-0009); moving them to the packages repo is a
  separate step (done in 1.11.0, ADR-0011).

## Amendment (1.13.0, 2026-12-09): one look for every update block
The owner found the blocks hard to tell apart: this plugin's rows sat in the page's grid, Navigation Dash's block had
its own layout, controls and spacing. The Settings tab is now three foldable SimHub sections (`SHSection`,
`Expandable`, the fold state saved in the settings): GENERAL, DATA BUILDER (the camera lists, ADR-0012) and UPDATES.
UPDATES has one line on where updates come from, then this plugin's block, the add-ons' blocks (by id), then the
Navigation Dash install card or hint.

Every block, this plugin's and each add-on's `createUpdates` block, has the same shape, from `SimHub.Plugins.Styles`:
- An `SHSubSection` whose `Title` is the plain string `"<Name> <version>"`, for example `Navigation Dash 1.21.0`. Plain
  text keeps SimHub's sub-section font; a composite title (a panel of text blocks) loses it.
- The content is a `Grid` of two columns: the rows on the left (`Auto`), the notice on their right (`*`).
- The rows: a `Grid` aligned to the top, rows 40 px high, the label (`TextBlock`, centred) in a 248 px column and the
  controls in a 200 px column. The sub-section indents its content 12 px, so the controls start 260 px from the
  section's edge, as in GENERAL, and the notice column starts at the same place in every block.
  1. "Check for updates when this page opens": an `SHToggleCheckbox` without content, then an `SHButtonSecondary`
     "Check now" (`MinWidth` 90, 16 px to its left).
  2. "Update channel": a `ComboBox`, 200 px wide, left-aligned, "Stable" / "Pre-release"; what they mean goes in the
     tooltip, not a line under it.
- The notice column (24 px to the left, centred against the rows), only when there is something to say: the notice (a
  wrapping `TextBlock`, the add-on's `UpdateNotice` text), then (8 px) a `WrapPanel` with `SHButtonPrimary`
  "Install", `SHButtonSecondary` "Restart SimHub" (each `MinWidth` 90, 12 px to its right) and the "What's new" /
  "Release page" link; the panel is collapsed when none of them shows. A long notice makes the block taller; the rows
  stay at the top. (Owner, after 1.13.0-dev.2: the notice beside the rows, as Data builder's Build button sits beside
  its game; 1.13.0-dev.1 and -dev.2 had it under the rows.)
- No title line or explanation of its own: the sub-section title names the add-on, and UPDATES says where updates
  come from.

This plugin's notice shows in its block and, as before, above the tabs (ADR-0009), where it is seen from every tab.
The Navigation Dash install card and the "turn it on" hint are `SHSubSection`s titled "Navigation Dash", with
`SHButtonPrimary` "Install Navigation Dash" and `SHButtonSecondary` "Not now" / "Restart SimHub".

The slot contract does not change (`createUpdates` is still a `Func<Control>`): a Navigation Dash from before this
look shows its old block, with its own title line, until it is updated, and this plugin before 1.13.0 shows the new
block under its old rows. A block is loaded while the Settings tab is shown, UPDATES folded or not (folding only hides
it), and unloaded when another tab is chosen, so an add-on that checks for updates when its block loads checks when
the Settings tab is opened (this plugin checks when the page loads).

## Amendment (1.13.0, 2026-12-09): add-on notices on the bar (`createNotice`)
Asked from the Navigation Dash session (owner: "can navdash update notify on bar too?"): an add-on's update notice
also on the bar above the page's tabs, under this plugin's own, which is seen from every tab. Only this plugin can
place something there. The owner chose this plugin to draw the frame, so the look is defined once.
- **Entry key `createNotice`** (optional, ADR-0007 slot): a `Func<System.Windows.Controls.Control>` that returns a new
  control on every call. Each page builds its own, and an entry registered again (a new entry object) is built again.
- **Host:** the add-on refresh reads it next to `createUpdates`. Each notice goes under this plugin's notice, ordered by
  id, inside a `Border` with the style of this plugin's notice (`UpdateNoticeFrame`: 1 px `#8051D366`, green since 1.14.0, was orange `#80FFA000`, corner radius
  3, padding 10,6, 8 px above). The frame's `Visibility` follows the control's. A delegate that throws, returns
  `null`, is not a `Func<Control>`, or returns a control already placed elsewhere puts nothing on the bar; the
  add-on's block under UPDATES still has its notice.
- **The add-on's control:** no frame, margin or padding of its own. It starts collapsed and shows itself only while
  there is something to say (the same notices as its block). Its layout is that of this plugin's notice: a
  `DockPanel`, on the right `SHButtonPrimary` "Install" and `SHButtonSecondary` "Restart SimHub" (`MinWidth` 90, 12 px
  to the left of each), on the left the wrapping notice text with the "What's new" / "Release page" link under it
  (2 px). Its own name goes in the text (for example "Navigation Dash version 1.22.0 is available."), since the bar
  holds the notices of more than one plugin. An add-on may keep its bar to news (a newer version, installing,
  installed, install failed) and leave a manual check's result in its block, next to the button that asked for it;
  Navigation Dash does (owner, 2026-12-09).
- **This plugin's notice on the bar names it too** (owner, 2026-12-09): `UpdateNotice.Text(status, "Truck Simulator")`
  ("Truck Simulator version 1.13.0 is available.", "You have the latest Truck Simulator version (1.13.0)."). In its
  block under UPDATES the text stays short, since the block's title names the plugin. It keeps showing a manual
  check's result on the bar, as since ADR-0009.
- An older host ignores the key; an add-on that does not send it shows no notice on the bar.

## Consequences
**Easier:** players see every DevDogs plugin's updates on one tab, and find and install Navigation Dash without
leaving SimHub.
**Harder:** a Navigation Dash release that adds a file needs this plugin's list updated for first installs (later
updates are Navigation Dash's own). The checksum proves an undamaged download from the packages repo, not who made it,
as in ADR-0009.
