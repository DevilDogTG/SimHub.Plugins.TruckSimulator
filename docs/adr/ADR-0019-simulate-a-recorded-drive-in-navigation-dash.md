# ADR-0019: Simulate a recorded drive in Navigation Dash, from its start to its end

**Date:** 2026-12-28
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)

## Context
Navigation Dash has a simulator that drives a route on its dash without the game, at its own speeds, for a random job between
two companies. The drive history (ADR-0018) knows where the player really drove. The maintainer wants to use a recorded drive
for a simulator run, and only where it started and ended: not its speeds, stops, job or any other value.

Facts that shaped the design, from 52 recorded drives (629 km, both games) and Navigation Dash 2.3.14's own routing:
- 46 of the 52 can be used. The other six are shorter than 1 km or have no part that long without a jump.
- 11 drives have a jump in them: a teleport, a ferry or a loaded save. No route leads across one.
- The way Navigation Dash finds between start and end covers 87 % of the road that was driven. For 24 drives it is the same
  road (95 % or more); the others were driven another way than the fastest.
- Only 22 of 54 trips end in a company's lot.
- The two plugins share no assembly (ADR-0007), and either can be updated without the other.

## Options Considered

### Option A: Navigation Dash reads the drive files
- **Pros:** nothing to hand over but a path.
- **Cons:** two plugins that read one format, and every change to it in two repositories; Navigation Dash would have to know
  jumps, damaged files and the history's folder.

### Option B: replay the recorded values as if they came from the game
- **Pros:** the same speeds, stops and road as in the drive.
- **Cons:** not wanted. The history does not have the job, the speed limits or the lights the dash shows either.

### Option C: this plugin finds the two points and asks Navigation Dash to drive between them (chosen)
- **Pros:** every drive already recorded works; the files stay this plugin's own; a small contract.
- **Cons:** where the player did not take the fastest way, the simulator takes another.

### Option D: as C, with passing points on the road that was driven
- **Pros:** with up to four of them, 95 % of the road instead of 87 %.
- **Cons:** more than was asked for. The contract has room for it.

## Decision
Option C.

### The contract
Two optional keys in Navigation Dash's entry (`navigationdash`) of `DevDogs.TruckSimulator.AddOns.v1`, of BCL types only:

| Key | Type | Meaning |
|---|---|---|
| `simulateDrive` | `Func<IDictionary<string, object>, string>` | starts the trip; `null` when it started, else one sentence for the player |
| `simulateProblem` | `Func<string, string>` | given `ets2` or `ats`: `null`, or one sentence why no drive of that game can be simulated now |

`simulateDrive` gets `game` (`ets2` or `ats`), `title` (string), and as `double` `startX`, `startZ`, `startHeading`, `endX`, `endZ`:
the game's own map metres, and the heading as the game gives it (0 to 1, counter-clockwise, 0 looks to -z). It ignores keys it
does not know, so more can be added. It is called on a pool thread; `simulateProblem` on the page's, twice a second while the
tab is shown. What either throws is shown as its message.

That the key is there says that this version can do it: no version numbers are compared.

### Which trip a drive is
- From the first to the last row with a position. A row without one has 0 for all three coordinates, or empty cells.
- A drive with jumps is its **longest part without one** that can be simulated. The parts are cut at the jumps the recorder
  noted, not judged again from the rows: rows lost to a slow disk look like a jump, and a save loaded on the same spot is none.
- It can be simulated from 1 km on, and when start and end are at least 200 m apart: a drive around the block has no way to
  find between the two.
- Without jumps only the first and the last blocks of the file are read, with jumps all of it, one block at a time. SimHub is
  a 32-bit program, so a drive is never in memory as a whole. What was found is kept until the file changes.

### The button
- A play button on the row and *Simulate* in the pop-up. When it cannot be used it **stays, greyed out, and its tooltip says
  why**: the maintainer wants to see that a drive cannot be simulated and what is in the way, before a click.
- What is in the way of every drive of a game comes first (Navigation Dash is off, too old, or says what it lacks), then what is
  in the way of this one (still being recorded, too short, a damaged file).
- Without Navigation Dash there is no button: the Settings tab offers to install it.
- The drives are looked at in the background, newest first, and only while Navigation Dash can use them.

## Consequences
**Easier:** a real trip can be driven again on the dash without the game, also one recorded long ago.
**Harder:** the two keys and the names in the dictionary cannot change any more; new ones can be added.
**Follow-up:** Navigation Dash needs a start by points in its simulator and the two keys; until that version the button is greyed
out. Passing points (Option D) when the other way turns out to bother.
