# ADR-0013: Install and update the Trucker Information dashboard from the plugin page

**Date:** 2026-12-10
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0010 (a dashboard under UPDATES, next to the add-ons)

## Context
Trucker Information is the family's SimHub dashboard (repository `DevilDogTG/SimHub.Dashboards.TruckerInfomation`). It
needs this plugin (its values come from `DDTruckPlugin.*`), and it is published in the packages repo as package
`truckerinformation`, like the plugins (`CHANNELS.md`: `products/truckerinformation/channel.json`, schema 1, asset
`Trucker.Information.vX.Y.Z.simhubdash`). The owner asked for this page to offer to install it and to keep it up to
date, the way it updates this plugin.

A dashboard runs no code, so unlike Navigation Dash (ADR-0010) it cannot update itself: this plugin does the first
install and every update.

What SimHub does (seen in SimHub 9.13.11, 2026-12-10, with a throwaway copy of its stock `Example` dashboard):
- A dashboard is a folder `<SimHub>\DashTemplates\<name>\` holding `<name>.djson` and `<name>.djson.metadata`, whose
  `DashboardVersion` is the dashboard's version. A `.simhubdash` is a zip of that folder (entries under `<name>/`).
- A new folder shows in SimHub's dashboard list at once, without a restart. A folder whose name is not the name of its
  `.djson` (`<name>.<stamp>.update-new`) is not listed.
- After a folder is replaced by renames, SimHub keeps the dashboard it had read until a file in the folder changes
  (`SimHub.Plugins.dll` watches the folder with a `FileSystemWatcher` and reloads a dashboard from its path); setting
  a file's write time is enough.
- SimHub's own import (`ImportDashWindow`) asks before overwriting, keeps the old folder as
  `DashTemplates\<name>_<yyyyMMdd_HHmmss>.zip` (its files at the zip's root), and can copy the dashboard's
  `_SHFonts\*.ttf` into `<SimHub>\DashFonts\`, which "requires a SimHub restart".
- A developer can make `DashTemplates\<name>` a junction to a repository (the dashboard repo's
  `scripts/Install-SimHubLink.ps1`, used on the maintainer's PC). Writing through it would rewrite the repository.

## Options Considered

### Option A: download and check the package, then hand it to SimHub's import window
- **Pros:** SimHub's own code writes the folder, backs it up and installs the fonts.
- **Cons:** two steps (a click here, then SimHub's dialog with its own questions); no API for it, only opening the
  file, which depends on the `.simhubdash` file association.

### Option B: this plugin writes the dashboard folder itself, as SimHub's import does
- **Pros:** one click, like this plugin's own update and Navigation Dash's install; the same backup SimHub makes. A
  plugin writing into `DashTemplates` is a known pattern (`MozaPlugin.dll` has a `DashTemplateInstaller`).
- **Cons:** this plugin repeats what SimHub's import does, and has to make SimHub notice the change.

The owner chose Option B (2026-12-10), and chose that the dashboard has no update settings of its own.

## Decision
Option B.
- **Presence** (Core `AddOns/DashboardInstall.Presence`): *missing* when `DashTemplates\Trucker Information` does not
  exist; *installed* with the `DashboardVersion` of its `.djson.metadata` (unknown when absent or not X.Y.Z);
  *linked* when the folder is a reparse point (junction or symbolic link): never written to, no check, a line says
  why. Read again every 2 s while the Settings tab is shown, since the user can install, remove or edit it meanwhile.
- **Settings:** none of its own. The dashboard is checked when this plugin is (when the page opens, if *Check for
  updates when this page opens* is on, and on *Check now*), on this plugin's *Update channel*: Stable takes `stable`,
  Pre-release the higher of `stable` and `beta` (as ADR-0010). Changing the channel checks again, as for this plugin.
- **Offered:** a missing dashboard gets an install card ("Install Trucker Information", "Not now", setting
  `SuggestTruckerInformation`, on by default); an installed one gets a release newer than its version, or any release
  when its version is unknown.
- **Package check** (Core `DashboardInstall.Read`): from `releases/download/truckerinformation-v<version>/` only, at
  most 20 MB, the channel's size and SHA-256 (`PackageChannel.Verify`, shared with Navigation Dash's install). Every
  entry inside `Trucker Information/`, a plain relative path (no `..`, `.`, drive, empty or trailing-dot name), at
  most once (case ignored), at most 2,000 files, 40 MB a file and 100 MB in all whatever the zip's headers say. The
  `.djson` and `.djson.metadata` present, and `DashboardVersion` equal to the channel's version, `-dev.N` included.
- **Install** (Core `DashboardInstall.Install`), refused for a linked folder:
  1. the files go to `DashTemplates\Trucker Information.<stamp>.update-new`;
  2. an installed folder is zipped to `DashTemplates\Trucker Information_<yyyyMMdd_HHmmss>.zip` (local time, files at
     the root, as SimHub's backups; `_2`, `_3` when taken), then renamed to `….<stamp>.update-old`;
  3. the new folder is renamed into place and the old one deleted. A failure before this step leaves the installed
     dashboard as it was (the zip is removed again); a failure here renames the old folder back;
  4. every file's write time is set, so SimHub reads the new dashboard (no restart);
  5. each `_SHFonts\*.ttf` / `*.otf` that `DashFonts` does not have is copied there, never replacing one; only when
     one was added does the notice ask for a restart (with **Restart SimHub**). A font that cannot be copied is named
     in the notice; the dashboard stays installed.
  Leftover `….update-new` / `.update-old` folders of this dashboard are removed before an install and when the plugin
  starts.
- **One updater per AppDomain** (`DashboardUpdater`, like the plugin's own `Updater`), so a page built again cannot
  install twice. Check and install run in Core (unit-tested), the block in `UI/DashboardUpdates`.
- **On the page:** under UPDATES after the add-ons, a block titled `Trucker Information <version>` in ADR-0010's shape
  with one row, *Update settings: Same as Truck Simulator*, and the notice column (Install / Restart SimHub / What's
  new). The bar above the tabs shows its news (a newer version, installing, installed, install failed) in the
  `UpdateNoticeFrame` after the add-ons' notices, naming the dashboard; a check's result stays in its block. A result
  that no longer fits the folder (installed or removed by hand since) is not shown.

## Consequences
**Easier:** players find, install and update the dashboard without leaving SimHub, and a dashboard update no longer
needs a download and an import by hand. The copy they had is kept, so their own edits are not lost.
**Harder:** a dashboard update replaces the folder, so edits made in Dash Studio are only in the backup zip; the
notice says where it is. If Dash Studio has the dashboard open, the folder cannot be replaced and the install fails
with nothing changed. The dashboard's releases must keep the package layout and the `DashboardVersion` rule above (the
dashboard repo's release procedure says so). As in ADR-0009, the checksum proves an undamaged download, not who made it.

## Amendment 2026-12-21: backups, restored or deleted from the page
**Context.** Every update keeps the replaced dashboard as a zip in `DashTemplates`, so they pile up (the owner had 8
Trucker Information zips, 2.4.0 to 2.6.2-dev.1, and 7 of System Monitor, from the SystemInfo plugin, after a week of dev
builds). Owner: "please make a function to clear old dashboard too (both this and system monitor in another plugin)",
then, on 1.17.0-dev.5's one-line "Old copies": "backup versions show as a table instead and has action column to easy
install too (delete all function still stays)".

**Decision.**
- A backup is a file named exactly `<Name>_<yyyyMMdd>_<HHmmss>.zip` or `..._<n>.zip`, the names this plugin's backup and
  SimHub's own import backup give; any case of the name, a valid date and time. Never another dashboard's zip, a
  look-alike (`Truck Information Test_...`, `Trucker Information Old_...`), a folder or the installed dashboard. Its
  version is the `DashboardVersion` in the zip's own `<Name>.djson.metadata` ("unknown" without one).
- The dashboard's block gets a second row, **Backups**: count and size (`None`, `1 backup, 660 KB`, `8 backups, 5.2 MB`),
  **Show** / **Hide** (saved, hidden for a new install) and **Delete all**. Shown, a table under the block's rows, newest
  first: Version (tagged when it is the installed version), Backed up (`21 Dec 2026 15:51`), Size, and **Restore** /
  **Delete** per row. The rows' value column may widen past 200 px for the row (as SystemInfo's).
- **Restore** goes through the install's own steps (`DashboardUpdater.Restore`): the zip's files are read with the
  package's checks (plain paths, each once, size limits, the `.djson` present; `DashboardInstall.ReadBackup`), the
  installed dashboard is kept as a new backup, then the backup is put in place and its fonts added. So a restore is
  undone by restoring that new backup: no confirmation. It shares the install's stage (Installing -> Installed /
  InstallFailed, `DashboardStatus.Restored` set), so it never runs beside a check or an install; its notice stays in
  the block (not on the bar), and a failed restore offers no Install button. After restoring an older version, the
  update check offers the newest again; nothing pins a version.
- **Delete** (a row) and **Delete all** move zips to the Recycle Bin (`Microsoft.VisualBasic`'s `FileSystem.DeleteFile`,
  `SendToRecycleBin`; Windows shows a dialog only when it cannot); a zip that cannot be moved stays, and a line under
  the table says why (as SystemInfo).
- Read again when the block reads the dashboard's folder (page open, each check, install or restore) and after Delete.
  Every backup button is greyed while a check, an install or a restore runs. Only in the block of an installed
  dashboard: not on the install card or the linked line.
- Nothing automatic: an update still keeps its backup, and nothing limits how many stay.
- The SystemInfo plugin has the one-line form for System Monitor (its 1.4.0); the table follows there.

**Consequences.** Players clear backups in one click, and go back to an earlier version or their own edited copy in one
click, the one they had kept. Backups made by hand with other names stay where they are.
