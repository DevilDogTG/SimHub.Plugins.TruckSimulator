# ADR-0009: Update the plugin from its own page, from GitHub releases

**Date:** 2026-12-08
**Status:** accepted; the update source is amended by ADR-0011 (1.11.0: the channel file in the packages repository);
the allow-list gains `DevDogs.TruckSimulator.DataBuilder.exe` in 1.11.1 (ADR-0012)
**Deciders:** DevilDogTG (maintainer)

## Context
Users install the plugin by closing SimHub and extracting the release zip into the SimHub folder. Most never learn
that a new version exists. The owner wants the plugin page to say when a newer release is out and to install it on
one click.

SimHub has no update API for third-party plugins. What it does offer, checked in SimHub 9.13.11:
- Its installer gives `BUILTIN\Users` full control of the SimHub folder, so a plugin running as the user can write
  there without asking for admin.
- `SimHubWPF.exe` targets .NET Framework 4.8, so HTTPS uses the TLS versions Windows allows; a plugin does not touch
  `ServicePointManager`, which would change it for all of SimHub.
- `PluginManager.RequestApplicationExit(bool restart)` is public. The changelog does not say since when.

SimHub keeps the plugin DLLs loaded until it exits. Under .NET Framework 4.8 (tested with `Assembly.LoadFrom`), a
loaded DLL cannot be overwritten or deleted but can be renamed, a new file can then be written under its old name,
and the loaded code keeps running. SimHub loads every `*.dll` in its folder at start. On a game switch it ends the
plugin and creates a new instance, but the assembly stays loaded.

GitHub's `releases/latest` endpoint returns the newest release that is not a draft or a pre-release, and each asset
carries a `sha256:` digest.

## Options Considered

### Option A: notify only, with a link to the release page
- **Pros:** no file handling in the plugin.
- **Cons:** the user still closes SimHub and extracts the zip by hand; the owner wants one click.

### Option B: a helper process that waits for SimHub to exit, copies the files and starts SimHub
- **Pros:** works even if renaming a loaded DLL were refused.
- **Cons:** a second program to ship or a script to write at run time; it has to find and start SimHub itself.

### Option C: rename the loaded files, write the new ones, restart through SimHub's API
- **Pros:** all inside the plugin; SimHub restarts itself; the old version keeps running until the restart.
- **Cons:** depends on Windows allowing the rename of a loaded DLL; the renamed files can only be deleted after
  the restart.

### Option D: install silently, without asking
- **Cons:** rejected: a major version renames properties and breaks dashboards, and the change would appear at the
  next start without the user knowing.

## Decision
Option C, installed on the user's click.
- **When it checks:** the first time the page opens in a SimHub session (setting "Check for updates when this page
  opens", on by default, because the check sends the user's IP address to GitHub) and on "Check now". Only the page
  shows the result.
- **What it compares:** the tag `vX.Y.Z` of `releases/latest` with the plugin's informational version, by semver
  (`1.6.0-dev.1` is older than `1.6.0`). A newer major version shows a warning that properties were renamed or
  removed.
- **What it installs:** the asset `DevDogs.TruckSimulator-X.Y.Z.zip`, at most 10 MB, with a `sha256:` digest that the
  download must match. Every zip entry must be at the root and named in an allow-list: `DevDogs.TruckSimulator.dll`,
  `DevDogs.TruckSimulator.Core.dll`, `DevDogs.TruckSimulator.INSTALL.txt`, `DevDogs.TruckSimulator.LICENSE.txt`.
  Both DLLs must be there. A prefix check is not enough because Navigation Dash's files start with
  `DevDogs.TruckSimulator.` too. Anything else: the page links the release for a manual install.
- **How it swaps** (in the folder that holds the plugin DLL): write each new file as `<name>.<stamp>.update-new`, then
  for each file rename the current one to `<name>.<stamp>.update-old` and the new one to `<name>`. Any failure rolls
  back: the new files are removed and the old ones renamed back. These names never end in `.dll`, so SimHub does not
  load them.
- **Cleanup:** each `Init` deletes leftover `<allowed name>.<stamp>.update-old` / `.update-new` files; one still
  loaded (a game switch before the restart) is left for the next start.
- **Restart:** after the install the page offers "Restart SimHub", which calls `RequestApplicationExit(true)`. On a
  SimHub without that method the page says to close SimHub from its tray icon and start it again.
- **State** lives in one object per AppDomain, so the plugin instance created by a game switch shows the same state
  and cannot install twice.
- Version comparison, release parsing, the package check, the swap and the cleanup are in Core
  (`Updates/`, unit-tested); the web requests, the restart and the page are in the plugin.
- **Update channels** (added 2026-12-08, 1.7.0): setting "Update channel", **Stable** (default) or **Pre-release**, so
  testers can install dev builds from the page.
  - Stable reads `releases/latest` as above, and also ignores a release whose tag has a pre-release part
    (`v1.7.0-dev.1`) when GitHub does not mark it as a pre-release, so a dev build published by mistake does not
    reach Stable users.
  - Pre-release reads `GET /repos/{owner}/{repo}/releases?per_page=30` (newest first by creation, not by version),
    skips drafts and tags that are not versions, and takes the **highest version**, pre-release or not: a tester on
    `1.7.0-dev.2` is offered `1.7.0` when it ships. Still one request per check. A release without the zip is offered
    with its release page, as on Stable.
  - Neither channel goes back: only a version above the running one is offered. On Stable with a pre-release
    running, a manual check says that no release is newer yet and that the first one that is will be offered.
  - A pre-release (marked by GitHub, or with a pre-release tag) is named "pre-release X.Y.Z-dev.N" in the notice. The
    major-version warning is unchanged.
  - Changing the channel after a check in this SimHub session checks again on the new channel, so the notice always
    matches the setting. Before any check nothing runs until Check now (or the next page open, when the automatic
    check is on).
  - Accepted (owner): a patch release made while a dev line is open (`1.6.2` after `1.7.0-dev.2`) is lower than the
    pre-release, so Pre-release users get the fix only with the next dev build.
  - Dev builds are published as GitHub pre-releases: an annotated tag `vX.Y.Z-dev.N` on the feature-branch commit
    (the tag keeps the commit reachable after the rebase-merge), `--prerelease`, and the same zip as a release
    (`DevDogs.TruckSimulator-X.Y.Z-dev.N.zip`, same file names, same digest check). The first build that has the
    channel is installed by hand: 1.6.x reads only `releases/latest`.

## Consequences
**Easier:** users learn about new releases and update without leaving SimHub. The release process does not change:
the zip name and contents are already fixed by `build/New-ReleasePackage.ps1`.
**Harder:** a release that adds a file needs that name in the allow-list of the release before it, or its notes
tell users to install it by hand once. The GitHub account is now a path to run code on every user's machine that
clicks Install: the digest catches a damaged download, not a malicious release. Signing the zip is a separate,
deferred decision.
**Not covered:** add-ons (Navigation Dash) and the other DevDogs plugins; they may later reuse the Core code or
announce an update source through the ADR-0007 slot.
