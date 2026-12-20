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
