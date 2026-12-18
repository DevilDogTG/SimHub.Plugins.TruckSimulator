# ADR-0015: Company data from the profile's active mods, shared with Navigation Dash

**Date:** 2026-12-18
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)
**Amends:** ADR-0014 (special transport's company names come from this data)
**Reviewed:** 2026-12-18 (independent review: any failure of one mod stays that mod's, a minute before a failed mod is
tried again, the game's version is part of a check, texts never leak from one mod to another, a higher mod's definition
with the game's name wins)

## Context
Company mods (DriveDogs: World, Real European Companies Reloaded, Real Companies for ATS) rename the game's companies
and bring real logos. Two places showed company names:

- **Navigation Dash** (from 1.9.0) built a *company set* from **one mod the player picked** on its settings page:
  the mod mounted over the game, keeping what it changes (`company-set.json` + `logos.bin` under
  `%LOCALAPPDATA%\DevDogs\NavigationDash\companies`), with a Build / Delete button per mod, a picker per game, and
  warnings when the picked mod was not the one active in the game.
- **This plugin** (1.15.0) read the loaded profile's **active mods** automatically for special transport's names
  (`profile.sii` `active_mods`, local and Workshop), names only, no logos, no store.

Navigation Dash always requires this plugin. The owner decided (2026-12-17/18) that company data moves here, follows
the active mods with no picker and no Build button, stays as a list the player can clean, and is shared with Navigation
Dash; no backward compatibility is kept for Navigation Dash's own sets. Map data stays in Navigation Dash. Trucker
Information shows text only.

Facts it rests on (checked 2026-12-18): `profile.sii`'s `active_mods` is the game's load order, `active_mods[0]`
mounted first (the bottom of Mod Manager), and a later mount hides the same path in an earlier one (fixed in 1.15.0).
Navigation Dash builds World 1.8.1 in 0.58 s inside SimHub's process (270 companies, 262 logos; 40-60 MB managed
while building). On the owner's ETS2 this plugin builds DriveDogs: World 2.0.2 in 0.4 s with names identical to
Navigation Dash's set and all 262 logos pixel-identical; ATS World 2.0.0 the same (172 names, 209 logos); Real
European Companies Reloaded 1.50 gives 167 renamed and 216 logos, as Navigation Dash's builder counted it.

## Options Considered
### What is stored: one set per mod, or one per combination of mods
- **Per mod** (chosen): each mod built over the game alone; the active mods' sets merged in load order. The player
  sees and deletes one row per mod; a mod's set is not rebuilt when another mod changes. It differs from the game only
  when one mod points into another (a `@@key@@` only another mod's texts define, a `.mat` naming another mod's
  texture).
- **Per combination:** exact in every case, but an entry is a set of mods (hard to read in a list) and is rebuilt
  whenever any company mod changes.

### How Navigation Dash gets it
- **AppDomain slot** (chosen), like `DevDogs.TruckSimulator.Radar.v1` (ADR-0012): BCL types only, no assembly
  reference either way, a breaking change gets a new name.
- **Files in this plugin's store:** the format becomes a contract and Navigation Dash would merge the sets itself.
- **SimHub properties:** cannot carry logos.
- **A shared library:** none exists (ADR-0014's option C).

## Decision
- **Store:** `%LOCALAPPDATA%\DevDogs\TruckSimulator\companies\<ets2|ats>\<package>\` with `company-set.json` (format
  1: game, game version, built at / with; the mod: package, display name, version, author, Workshop id, path, file
  stamp; companies: token, name when the mod renames or adds it, added, logo) and `logos.bin` (`DDCL`, PNG by token).
  The logos are written first, the set last.
- **Build (Core `Companies/CompanySetBuilder`):** the game's HashFS v2 archives (every `*.scs` of the game folder, by
  name) are mounted once per check and read for the game's names; each mod is mounted on top, read, and taken off.
  Names are the companies the game loads, read as the game reads them, once for the game alone and once with the mod
  on top: `def/company.sii` first, then the suffixed `def/company.<suffix>.sii` (DLC, mods) by name, their own
  `company_permanent` units and the files they `@include` (relative or absolute), each from the archive that wins for
  it. A `.sui` no definition file includes is left out, as the game leaves it (Real European Companies Reloaded 1.50
  ships 38 such files, for DLC file names the game no longer uses and for removed companies). A `@@key@@` comes from
  the mod's English texts, then the game's own texts (never another mod's). A company the mod's own file defines keeps
  that file's name even when it is the game's, so a higher mod that keeps a name hides a lower mod's rename, as the
  game shows it; such a company is not counted as renamed. A logo
  is the mod's when it has the logo's `.mat` (`material/ui/company/small/<token>.mat`) or the texture the game's `.mat`
  names. Textures: HashFS v2 image entries, `.tobj` -> `.dds` elsewhere; BC1-BC3, BC7, BGRA/RGBA, R8/R8G8; PNG
  written by our own code (copied from Navigation Dash's GameFiles; BC7 tables as in DirectXTex, MIT).
- **When:** the plugin checks the running game's profile every 5 s off SimHub's threads (and when a special transport
  starts). A check reads `profile.sii`, the active mods' file stamps (size and time; a folder package its own
  time) and the game's version from `game.log.txt`; when none changed since the last check, it stops there. Otherwise each active mod
  with company files (or company logos) uses its stored set when fresh, else gets one built: missing, the file stamp
  changed, the Workshop package changed (another path), the game's minor version changed, or an older format. One check
  at a time per game. A mod that cannot be read or built, for any reason, is that mod's problem only: it is left out
  (its last stored set kept, if any) and tried again after a minute, or at once when its file changes; a check never
  leaves the data marked as building.
- **Merge (`CompanyData`):** the active mods' sets in load order, lowest first: for each company the name of the
  highest mod that names it and the logo of the highest mod that brings one. A stamp (16 hex digits from the sets and
  the merged content; `game` when the mods change nothing) changes whenever the merged data changes.
- **List (Settings tab, Data builder section, "Company data"):** per game, the stored sets with **In use**, **Not in
  use**, **Mod not found** (its file is gone) or **Not checked yet** (no profile of that game seen this session);
  **Delete** per set and **Delete unused** (Not in use and Mod not found only). No Build button. A deleted set the
  profile still uses is built again on the next check.
- **Slot `DevDogs.TruckSimulator.Companies.v1`** (Core `Companies/CompanySlot`), set in `Init` and cleared in `End`
  only while it holds this instance's entry. Game ids `ets2` / `ats` in any case; another id is no game.
  - `version`: string, this plugin's version.
  - `describe`: `Func<string, IDictionary<string, object>>`: `state` (`ready`, `building` or `none`), `stamp`
    (string), `mods` (`string[]`, the mods that change companies, lowest priority first) and `problem` (string, only
    when there is one).
  - `companies`: `Func<string, IReadOnlyList<IDictionary<string, object>>>`: per company the mods change: `token`,
    `name` (the name to show: the top defining mod's, which can be the game's; absent when the mods only bring its
    logo), `added` (bool: the game has no such company), `logo` (bool).
  - `logo`: `Func<string, string, byte[]?>` (game, token): the PNG (8-bit RGBA, the game's size), a copy, or null.
  - Only what the mods change: Navigation Dash keeps the game's own names and logos from its map data.
- **Mods given one by one** (for tools; owner 2026-12-18, Navigation Dash's simulator): `CompanyData.RefreshMods(game,
  mods, gameFolder, gameVersion)` takes the mods in load order, lowest first, instead of `profile.sii`, each a
  `.scs` / `.zip` file, a mod folder, a Workshop item's folder (or a file or package folder in one, which keeps the
  item's package name so two items' `universal.zip` stay apart), a Workshop item's id, or a package name found as the
  game finds it. A mod never used in the game is built from its file like any other, with the same rules and the same
  data afterwards (`View`, `Logo`, the slot). A tool uses its own store, so its builds do not appear on the player's
  Company data card. Navigation Dash's dev host loads `DevDogs.TruckSimulator.Core.dll` from the SimHub folder,
  builds with it and registers the real `Companies.v1` slot.
- **Navigation Dash's Simulator tab** (owner 2026-12-18, "Build the picker"): the slot adds two keys from
  1.16.0-dev.3, additive, so still `v1`. `mods` (game) lists the installed mods that can change companies (the game's
  `mod` folder and its library's Workshop items; name from the manifest, else the game log's active Workshop line,
  else the package; `mod`, `package`, `name`, `version` when known, `workshop`), opening each new mod once (about
  10 ms). `simulate` (game, mods lowest first) builds them with `RefreshMods` into the simulator's own `CompanyData`
  (the same store, so the Company data card lists those sets) and returns that data's `describe` / `companies` /
  `logo`; the data that follows the profile, and so the real dash, does not change. Both are called off a UI thread.
- **Special transport** (ADR-0014): names from the merged data in place of 1.15.0's per-mod read (`ModCompanyNameSource`
  removed).
- **Packaging:** everything is in `DevDogs.TruckSimulator.Core.dll`; the update's allowed files do not change.

## Consequences
**Easier:** one source of company names for every dashboard and Navigation Dash, as the game shows them, with no
picker, no Build button and no mismatch warnings; profiles with different mods follow by themselves; logos for
Navigation Dash without its own builder.
**Harder:** the archive and texture readers are copies of Navigation Dash's, which keeps its own for map data (noted in
both repositories until a shared library exists); the data exists only after this plugin saw the game's profile in
this SimHub session (state `none` before), so Navigation Dash shows the game's names until then; a mod rebuilt while
the game runs is read before the game loads it.
**Not covered:** one mod pointing into another (above); names in languages other than English; a folder package's
inner changes (its stamp is the folder's own time); map mods' depots. A game this plugin cannot find (not in a Steam
library and no folder chosen on the Speed-camera lists card) gets no company data, since every set is built over the
game's own files; 1.15.0 named special transport's companies from local mods without it.
**To check:** in SimHub with the game: the card, a build when a mod is activated, Delete of a set in use, Delete
unused; two company mods active together in both orders (World and Real European Companies Reloaded); ATS.
