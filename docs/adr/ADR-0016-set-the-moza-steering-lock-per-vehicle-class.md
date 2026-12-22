# ADR-0016: Set the MOZA steering lock per vehicle class through the PitHouse UDP control

**Date:** 2026-12-20
**Status:** accepted
**Deciders:** DevilDogTG (maintainer)

## Context
ATS has one steering rotation for every vehicle. Trucks feel right at a long lock (the owner drives them at 1800°
lock to lock), but the Road Trip DLC's cars (ATS 1.62: Ford Crown Victoria, Mustang, Bronco, F-150; Dodge Challenger,
Charger, Viper; Ram 1500) feel slow and vague there; the owner wants about 1080° in a car. The wheel base's lock has
to change when the driven vehicle changes.

The owner drives a MOZA base through the AZOM SimHub plugin (giantorth/AZOM). Checked live on 2026-12-20 with AZOM
1.7.8: AZOM serves the same plain UDP control as MOZA Pit House, on `127.0.0.1:40288` (loopback only, on by default),
and sets the lock exactly and at once without touching its profile or settings file:
- write, PacketId 3, fire and forget, a CBOR map
  `{"Head":{"PacketId":3,"Version":"1.0.0"},"Payload":{"MotSetSteer_MaximumAngle":deg,"MotSetSteer_LimitAngle":deg}}`
  (whole degrees; AZOM keeps 90..2000, in half-degrees, and logs `[PitHouseUdp] PacketId 3 SteerLock write applied`);
- read, PacketId 4, `{"Head":{"PacketId":4,"Version":"1.0.4","ReplyPort":p},"Payload":["MotGetSteer_MaximumAngle","MotGetSteer_LimitAngle"]}`,
  answered to `127.0.0.1:p` with `{"Payload":{"MotGetSteer_MaximumAngle":n,"MotGetSteer_LimitAngle":n}}`.

Two things the test showed: the base keeps the lock in flash, so it must not be written per update; and the UDP
write updates neither AZOM's profile nor its write-on-change cache, so AZOM does not put its own lock back on the next
game start in the same SimHub session. Whoever sets the car lock has to put the truck lock back.

The SCS SDK gives the vehicle's id as `vehicle.<brand>.<model>` for cars too: ATS 1.62's
`def/vehicle/car/ford.victoria_06/data.sii` declares `accessory_truck_data : vehicle.ford.victoria_06`, as
`def/vehicle/truck/peterbilt.579/data.sii` declares `vehicle.peterbilt.579`. Nothing in the telemetry says car or
truck.

## Options Considered

### Option A: a SimHub / AZOM profile per vehicle
- **Pros:** no code.
- **Cons:** SimHub switches profiles on game load, not on a vehicle change within a game, and each profile would copy
  the whole AZOM profile.

### Option B: a standalone script that watches the telemetry and sends the packets
- **Pros:** independent of this plugin.
- **Cons:** another program to start; it has to read the telemetry this plugin already reads.

### Option C: this plugin, with the PitHouse UDP control (chosen)
- **Pros:** the vehicle id is already read (`TruckState.Id`); works with AZOM and with MOZA Pit House; nothing of
  AZOM's is edited; ETS2 gets it for free.
- **Cons:** MOZA only; needs the control's port on.

## Decision
Option C, off by default (it writes to the player's hardware).

- **Class.** A vehicle is a car when an entry of the car list names it (`ford.victoria_06`, with or without
  `vehicle.`) or its brand (`ford`); every other vehicle is a truck. The list for a new install names the 8 Road Trip
  cars one by one, not their brands, so a modded Ford, Dodge or Ram truck stays a truck. An empty id keeps the last
  class.
- **When to write.** The lock wanted (the class's lock from the settings, within 90..2000) is asked for when it
  differs from the last one asked for: on a class change or a settings change, never per update. Requests go to one
  background worker (the data thread never waits on the network); a request waits 1 s and the latest wins, so typing
  a number writes once. The worker reads the base first and writes only when it is not at the lock already (a degree
  either way counts as there: AZOM keeps half-degrees), then reads it back for the log. When nothing answers the read
  (Pit House or AZOM off, or its UDP control off) it writes anyway, and says once in the log that the lock cannot be
  checked.
- **Putting the truck lock back.** When the game stops (SimHub reports no ETS2/ATS running), when the setting is
  turned off, and when SimHub closes (`End()`: written at once, without a read), whenever the base's lock as last read
  or written is not the truck lock, or a request is still waiting. Nothing is written when the plugin never touched
  the base.
- **Actions** `SetTruckSteeringLock` / `SetCarSteeringLock` set a lock now, until the next class change; only while
  the setting is on. **Properties** `SteeringLock.VehicleClass`, `SteeringLock.Target`, `SteeringLock.Applied`.
- **CBOR** is written and read by a small codec of its own (Core is netstandard2.0, without
  `System.Formats.Cbor`); the write packet's bytes equal those of the tool used in the live test.

## Consequences
- With the setting on, the base's lock follows the vehicle in ATS; in ETS2 nothing is in the default list, so the
  truck lock holds.
- A Road Trip car added in a later ATS version is a truck until it is added to the list (or the list names its brand).
- The truck lock setting, not AZOM's profile, is what the plugin puts back. A player whose AZOM profile lock differs
  from the truck lock gets the truck lock after a game.
- A crash of SimHub while in a car leaves the car lock on the base until the plugin next writes it (the next vehicle
  seen, with the setting on) or the player sets it in AZOM / Pit House.

## Amendment 2026-12-20: force feedback per vehicle class through AZOM's step actions
**Context.** In the Road Trip cars the wheel has almost no weight at low speed and little at high speed (owner: "like
a cheap joystick"); trucks feel right. ATS builds the wheel force from tyre load and speed, so a ~1.9 t car gets far
less than a truck, mod changes to the car's steering geometry gave no felt change, and the game's FFB sliders are
global. The owner asked for a truck set and a car set of wheel base FFB values, switched like the lock.

What can set them live (AZOM v1.7.9 source, checked on the owner's PC; nothing written):
- the PitHouse UDP control on 40288: the steering lock only (two handlers, PacketId 3 / 4);
- AZOM's CoAP "MOZA SDK" emulation on 40266 (`/MOZARacing/ProductDevice/{id}/FfbStrength`, `NaturalDamper`,
  `NaturalFriction`, `SpringStrength`, `NaturalInertia`; POST 4-byte LE int): five of the six, no game effects. It is
  AZOM's `SdkEmulationEnabled`, off by default and off on the owner's PC; turning it on also starts a stand-in
  `MOZA Pit House.exe` and points `HKCU\Software\MOZA\PitHouse\path` at it, and its writes go around AZOM's profile and
  its own damper logic;
- AZOM's SimHub properties `MozaPlugin.AZOM.<Name>` (the Base tab's units, -1 when not supported) and step actions
  `MozaPlugin.AZOM.<Name>{Up,Down,UpCoarse,DownCoarse}`, which SimHub's `PluginManager.TriggerAction` fires: all six
  (`FfbStrength`, `Damper`, `Friction`, `Spring`, `NaturalInertia`, `GameDamper` / `GameFriction` / `GameInertia` /
  `GameSpring`). A step is AZOM's slider path: it writes the base and saves AZOM's profile.

**Decision.** AZOM's step actions (owner: "AZOM, i never run moza pit house (except upgrading firmware)").
- A second setting, off by default, with the same car list and class as the lock. Two sets in the settings: FFB
  strength, damper, friction, spring, steering wheel inertia (`NaturalInertia`), game effects (the four game gains
  together). Truck set = the owner's AZOM ATS profile (100 % / 35 % / 15 % / 0 % / 1500 / 100 %); car set = damper 50 %,
  friction 20 %, spring 30 %, the rest as trucks.
- The same worker rules as the lock (one shared worker class: 1 s settle, latest wins, off the data thread). Each
  setting is read and stepped, coarse while the gap allows and then fine, read again after each step; a step that
  changes nothing or overshoots stops that setting with a log line; nothing is stepped while
  `MozaPlugin.AZOM.BaseConnected` is false or AZOM is not there.
- It always starts from AZOM's values, never from memory: AZOM's profile holds the car values while in a car, so after a
  crash there the next truck seen steps back to the truck set. The truck set is put back on game stop, when the setting
  is turned off, and in `End()` (where AZOM may already have stopped: its profile then keeps the car values until the
  next truck).
- The section becomes `VehicleSetupSection`; the property names stay `SteeringLock.*`.

**Consequences.** AZOM only (Pit House users get the lock, not the FFB sets). Values move in AZOM's steps (5 %, 50 for
the inertia). A switch is a few base writes and AZOM profile saves (truck to car with the starting sets: 6). The truck
set in the plugin wins over AZOM's own slider in a truck, so the player tunes the truck set in the plugin.

## Amendment 2026-12-20: re-check after stepping, wheel data for tools
**Re-check.** In the owner's first drive with 1.17.0-dev.2 the car set logged `Damper 35 -> 50`, but the game-stop
restore found the damper at 45. Most likely the base's answer to the first of the two quick damper writes (35 -> 45)
landed after the second (45 -> 50), and AZOM took that old answer as the setting's value. The force feedback writer now
waits 150 ms between steps and, 500 ms after the last step, reads every setting it reached again and steps again any
that moved back (once; the log names it). A setting AZOM would not move is not retried.

**Wheel data for tools.** The ATS physics work needs the force feedback numbers next to its telemetry (owner: "I want
you help to log FFB value to suggest me too"). SimHub's `GetGameData` API has no plugin properties, so the plugin serves
them: with a setting on (off by default), `GET http://127.0.0.1:8891/wheel` (port setting; 8890 is WebDevices', 8893
Navigation Dash's) answers one JSON object: time, game, vehicle id and class, steering lock asked and applied, the force
feedback set asked, and the AZOM plugin's properties by AZOM's names, both measured (`CurrentTorque` /
`CurrentTorqueRaw` Nm at AZOM's 5 Hz, `MaxTorque`, `SteeringAngle`, `SteeringPosition`, temperatures, `BaseState`,
`BaseConnected`) and settings (`FfbStrength`, `Torque`, `Rotation`, `Damper`, `Friction`, `Inertia`, `Spring`,
`NaturalInertia`, `Game*`, `SpeedDamping`, `SpeedDampingPoint`, `RoadSensitivity`, `TorqueLimit`). A plain socket
listener on 127.0.0.1 (no URL reservation or administrator rights), GET only, one answer per connection, built on the
listener's thread from the section's snapshot and SimHub's property values. A JSON endpoint over a CSV file, so a tool
polling SimHub's API can read both in the same loop.

## Amendment 2026-12-21: a Wheel base section, one set per game and vehicle
**Context.** With the lock, the FFB sets, the car list and the wheel data, the "Trucks and cars (MOZA)" sub-section had
grown into the longest part of GENERAL, and one set served both games. The owner asked for its own place, per game, and
marked AZOM only for now ("it per game and can use only for AZOM (in future maybe support MOZA PIT House too)").
Offered: A, a foldable section on the Settings tab with the games side by side; B, a tab of its own with a game switch.
Owner: "Go with A".

**Decision.**
- A fourth foldable section, **WHEEL BASE**, between GENERAL and DATA BUILDER (fold state `WheelBaseSectionExpanded`,
  folded for a new install). Rows: *Control through* AZOM, with a status line (AZOM not found / base not connected /
  connected, with the base's lock from AZOM's `Rotation`); *Set for each vehicle*, the two existing switches; one table
  with a column per set, **ETS2 trucks**, **ATS trucks**, **ATS cars**, and a row per value (lock, then the six FFB
  values); the column in use marked *now*; the ATS car list as a one-line summary with *Edit list*; *Wheel data for
  tools* under *Advanced*. All values in sight at once, so the games can be compared; a tab would hide one game behind
  a switch and split the settings over two tabs.
- Settings: `WheelSet` (`LockDegrees`, `ForceFeedback`) as `WheelEts2Trucks`, `WheelAtsTrucks`, `WheelAtsCars`, and
  `WheelAtsCarList` (saved under the old key `SteeringLockCars`). ETS2 has no car column: every ETS2 vehicle takes the
  ETS2 trucks set (a column can come when a mod brings cars). The single set of 1.17.0-dev.1 to dev.3 is read once into
  them: its truck values into both games' trucks, its car values into ATS cars; the old keys are never written again.
- The section takes the set from the telemetry's game and the class; an unknown game asks nothing. It keeps the last
  game, so the game stop, the switches turned off and `End()` put back that game's truck set. The actions use the last
  game's sets; ETS2's car lock and any action before a game has run log and set nothing.
- AZOM only on the page. The lock goes through port 40288, which MOZA Pit House also serves, so Pit House users keep the
  lock; FFB through Pit House would be a second route behind *Control through*, not a second section. No greyed option
  until it exists.

**Consequences.** Two truck sets to tune instead of one (they start equal, from the old set). The section is folded for
new installs, so players without a MOZA base never see the table.

## Amendment 2026-12-22: the cab and the driver's head in the wheel data (1.20.0)
**Context.** The DriveDogs Vehicles physics work goes on to the cab suspension and the driver's seat and head (its
`physics.sii` cabin keys and `physics_interior_camera.sii`), fitted to measured data. Its logger reads SimHub's
`GetGameData`, which has no cab or head values (and its suspension values are 0 for ATS), and this endpoint already.
SimHub's ETS2/ATS reader has them: `TruckValues.Positioning.CabinOffset` / `.HeadOffset` (SDK `truck.cabin.offset`,
`truck.head.offset`) and `TruckValues.CurrentValues.AccelerationValues.CabinAngularVelocity` /
`.CabinAngularAcceleration` (`truck.cabin.velocity.angular`, `truck.cabin.acceleration.angular`), the SDK's raw floats.

**Decision.**
- Two objects after `azom`, so every field a tool reads stays as it was: `cabin` (`x`, `y`, `z`, `heading`, `pitch`,
  `roll`, `angularVelocityX/Y/Z`, `angularAccelerationX/Y/Z`) and `head` (`x`, `y`, `z`, `heading`, `pitch`, `roll`).
  Flat keys, as `azom`'s, so a logger's two-level paths reach them. Every key is always written, `null` when no game
  runs or a value is missing (or not a number); 5 decimals.
- Metres as the SDK gives them; angles and rates turned from the SDK's fractions of a turn (`scssdk_value.h`: heading
  0..1, pitch -0.25..0.25, roll -0.5..0.5; rates in rotations per second and per second²) into degrees, the heading
  wrapped to -180..180 so a small turn to the right is a small negative number. Axes and signs are the SDK's (x right,
  y up, z backwards); the SDK does not spell out the rates' signs, so the README gives the right-hand rule and asks for
  a braking test before fitting.
- Read on SimHub's data thread, only while the wheel data is served, into an immutable `CabMotion` the listener's
  thread puts in the next answer. A SimHub whose reader lacks the values (missing member) gets `null` and is not asked
  again, as the job kinds are read (ADR-0014).

**Consequences.** The endpoint is no longer only the wheel's, but its name and path stay: tools already poll it, and a
second endpoint would mean a second request per sample. The cab values come at SimHub's data rate; a tool polling
faster gets the same values twice.

**Checked in game (2026-12-22).** Three drives in ATS 1.62 with 1.20.0-dev.1 and a read-only recorder on SimHub's
shared memory (`Local\SHSCSTelemetry`): the DriveDogs Vehicles physics (a cab with 2 degrees of pitch and 0.09 m of
travel), the same with the VR option `g_hmd_reduced_cabin_movement` off, and stock physics. Through stops of up to 1 g,
every cab value stayed exactly 0 while the truck's own accelerations moved; the head offset held only the seat position
(-0.10 m, -3 degrees). SimHub's game plugin registers the four channels at the same offsets and with the same flags and
store as the channels that work, so the game sends 0. The fields stay (a later game version may fill them); the README
says what ATS 1.62 sends.

## Amendment 2026-12-22: the cab values are 0 only for a cab without suspension (corrects the 1.20.0 check)
**Context.** The check above concluded that ATS 1.62 sends 0 for every cab value. That was wrong: all its drives used one
truck, the 2014 Volvo VNL day cab, whose base game file `/def/vehicle/truck/volvo.vnl/cabin/duty.sii` has
`suspension: false`. The game then fixes the cab to the frame, so 0 was the true value, with modded and stock physics
alike.

**Checked in game (2026-12-22).** The same cab with `suspension: true` and `suspension_type: hinge2air` set by a test
mod, and the plugin's unchanged 1.20.0 fields, 2,200 samples: `cabin.pitch` -2.21 to +2.31 degrees, `cabin.roll` -1.65 to
+2.46 degrees, `cabin.x/y/z` up to about 3 cm, and angular rates that are not 0. Braking at 0.55 to 0.59 g read
`cabin.pitch` -0.41 to -0.43 degrees, so negative is the front down, as documented. `head` still held only the seat
position.

In base ATS 1.62, 20 of the 61 cabs have `suspension: false`: every cab of `volvo.vnl`, `kenworth.t680`,
`peterbilt.389`, `peterbilt.579`, `intnational.9900i`, `westernstar.5700xe` and `westernstar.57x`. The other trucks' cabs
use `hinge2air`; they have not been logged yet, and ETS2 has not been checked.

**Decision.** No code change: the fields were right and stay as they are. The README and the 1.20.0 changelog entry now
say when the cab values are 0.

**Consequences.** A tool that reads only zeros from `cabin` should look at the truck's cab file before it takes the data
as missing.
