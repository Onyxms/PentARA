# Changelog

All notable changes to PentARA (Pentaborane Advanced Rocketry Applications). Version numbers match the releases on GitHub.

## [Unreleased] - planned for 0.2

Changes made since v0.1.1. The version number and README are updated when the next release is announced.

### Added
- **Toxic clouds.** When a pentaborane vehicle or piece explodes, it leaves a cloud on the ground that poisons EVA
  kittens. Its size follows the propellant released and it disperses over about 60 seconds.
- **Tank vents.** When a pentaborane tank breaks off a rocket, it vents a smaller cloud (25 m, 90 seconds).
- **A visible green cloud** leaves a ruptured pentaborane tank.
- **Green small fires and green pops.** The smaller explosion effects now match the big fireball.
- **Burning-boron embers**: 500 small yellow-green glowing particles (0.04 to 0.25 m) thrown out of the fireball,
  instead of one big round green fire cloud. This is a test of finer embers and can be changed back to the earlier
  400 larger ones (0.08 to 0.5 m).
- Ruptured and exploded pentaborane tanks are **emptied**, so a wrecked tank no longer reads full.
- **Spontaneous ignition.** Pentaborane catches fire on contact with air. When a pentaborane tank ruptures in air, the
  leak ignites with a green fire. Six seconds later the fire has spread through the connected tanks and the whole
  vehicle explodes, unless that tank was the only pentaborane on board. Nothing ignites in space or very thin air,
  where there is no oxygen.
- The log now shows the release version (`0.1.1-dev`) instead of an internal build number.

### Changed
- **The mod is now called PentARA** (Pentaborane Advanced Rocketry Applications). Only the name players see has changed:
  the mod name, the log prefix and log file, and the explosion ids. Part ids and the mod folder name stay the same, so
  existing craft and saves still load.
- **Updated every mod file to KSA's new XML data format** (game updates 2026.11.10 and 2026.11.25). Parts, substance,
  reactions, exhaust and explosions now use the new wrapped lists, `Ref` references, `Key`s and `Modify="Patch"`. No
  value in the substance, reaction table or exhaust was changed by the conversion.
- **The engine is now declared as a pressure-fed rocket**, the engine cycle introduced in 2026.11.25. Its chamber
  pressure (125 bar), mixture ratio (2.0), efficiencies and nozzle shape are the same as before. The gimbal now has the
  20 degrees per second rate limit the stock engines have.
- **Parts and engines carry the PentARA name:** "PentARA Tank 1m", "PentARA Engine 1" and "PentARA Engine 1A" (the
  engines are named PentARA-E-1 and PentARA-E-1A), and the exhaust template is `PentARA_Exhaust`. Part ids are
  unchanged.
- **The code works with the 2026.11.25 game:** an engine's cores moved from `engine.Cores` to
  `engine.Rockets[].Cores`, which the mod uses to find pentaborane engines.
- **Building no longer needs a personal path.** The project file reads the game folder from the `KSA_DIR` setting (or
  `-p:KsaDir=`), and a missing or wrong folder gives one clear message instead of 26 build errors.
- **Bigger poison clouds from explosions.** The cloud radius is now 30 m plus one metre per square root of the
  propellant released, up to 600 m (it was 15 m, half a metre and 250 m), and clouds last 60 seconds. A full rocket
  now poisons out to about 450 m.
- **Explosion look, based on how boron actually burns.** A yellow-white ignition flash fading to yellow-green
  (BO2 emission), a dimmer glow, and **pale boric-oxide smoke instead of dark soot**.
- The big round green ball (a separate fire-cloud particle) is no longer part of the explosion.

### Removed
- The unrelated practice engine ("KittenEngineAssets.xml" and "KittenEngineGameData.xml", a copy of the stock LR91 engine
  from early learning work) is no longer loaded by the mod.

### Optimisation
- The poison check walked the whole system's object list four times on every check (vehicles, kittens, "who is still
  here", and the cook-off search). It now walks it once.
- The check created new lists and sets (nozzle positions, vehicle list, kitten list, victims, present kittens) on every
  run, four times a second. They are now reused, so it no longer produces garbage.
- Every vehicle's tanks and engines were searched for pentaborane on every check. A vehicle is now looked at again only
  every 2 seconds, and only vehicles with a pentaborane engine are asked about their nozzles.
- Nozzle positions are no longer worked out when no kitten is on EVA.
- The kitten loop is skipped when there is no firing nozzle, no cloud and nobody still recovering.
- With no pentaborane vehicle, cloud, fire or poisoned kitten, the check now runs once a second instead of four times a
  second.
- The list of pentaborane vehicles that the explosion patch reads is only rebuilt when it actually changes.
- The mod's log file was opened, written and closed for every line. It is now opened once and kept open.
- Each kitten's dose line was logged four times a second. It is now logged once a second.
- Records of released clouds and of looked-at vehicles for vehicles that no longer exist are cleared every 10 seconds
  instead of piling up.

### Fixed
- A kitten that boarded a vehicle while poisoned kept its dose record for the rest of the session, which also stopped
  the check from ever slowing down. Records of kittens that have left are now removed.
- Removing a poisoned kitten no longer depends on a game method whose signature changed in the new KSA version.
- Explosions caused by a crash or structural failure sometimes stayed **orange with black smoke** and left no toxic
  cloud. The mod lost track of which vehicle had exploded. Pentaborane is now recognised from the vehicle's tanks
  as well as its engines, and at the moment the explosion is queued.

## [0.1.1] - 2026-11-01

### Added
- **Green explosion** for pentaborane vehicles (green flash, smoke, fire cloud and sparks), in
  `OnyxRandomIshExplosions.xml`.
- **Death message:** poisoned kittens read "was killed by pentaborane poisoning!" instead of "killed in action".

### Changed
- **Toxic exhaust.** A kitten within 5 m of a firing pentaborane nozzle dies at once. Out to 100 m it takes longer
  with distance (2 to 15 seconds), and each kitten has a slightly different tolerance (plus or minus 25%).
- Kittens are removed through the game's own safe removal queue, which fixes an occasional physics error.

## [0.1.0a] - 2026-10-31

First public release.

### Added
- **Pentaborane** fuel and the **pentaborane + oxygen** reaction (tables calculated with NASA CEA).
- Parts: **ORI 1m** tank, **ORI Engine 1A** engine and **ORI Engine 1** (integrated tank and engine).
- Green exhaust plume.
- Toxic exhaust: EVA kittens within 50 m of a firing pentaborane nozzle are poisoned. Kittens inside a capsule are
  never affected.
