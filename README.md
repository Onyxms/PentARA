# Onyx-Random-Ish

A mod for **Kitten Space Agency (KSA)** that adds **pentaborane rocket fuel**, new engines to burn it, and a
realistic-ish consequence: pentaborane is lethally toxic, and it burns green.

Pentaborane (B5H9) was a real, high-energy rocket fuel studied in the 1950s. It also ignites spontaneously in
air and is extremely poisonous, so this mod makes kittens pay attention.

## What it adds

**Fuel and parts**
- **Pentaborane**, a storable liquid fuel, with thermal data taken from published sources.
- **Pentaborane + oxygen**, a propellant mixture. Its chamber temperature, gamma and molar-mass tables were
  calculated with NASA's CEA equilibrium code, on the same grid the stock reactions use. Stoichiometric O/F is
  about 3.04 and the default mixture ratio is 2.0.
- **Parts:** ORI 1m (tank), ORI Engine 1A (engine) and ORI Engine 1 (integrated tank and engine).

**Looks**
- A **green exhaust plume** (boron burns green).
- A **green explosion** (green flash, smoke, fire cloud and sparks) when a pentaborane vehicle blows up.

**Toxicity** (needs StarMap, see Requirements)
- **Exhaust.** An EVA kitten within 5 m of a firing pentaborane nozzle dies at once. Out to 100 m it takes
  longer the further away the kitten is, from 2 seconds up to 15 seconds. Each kitten has a slightly different
  tolerance (plus or minus 25%), so deaths are staggered.
- **Toxic clouds.** When a pentaborane vehicle or piece explodes, it leaves a cloud sitting on the ground. The
  size follows the propellant (about 15 m for a small release up to 250 m for a full rocket) and it disperses
  over 40 seconds. The closer to the middle, the faster it kills.
- **Tank vents.** When a pentaborane tank breaks off a rocket, it vents a smaller cloud (25 m, lasting 90
  seconds).
- **Empty tanks.** A pentaborane tank that explodes or ruptures is emptied, so a wrecked tank no longer reads
  full.
- **Death message.** Poisoned kittens show "was killed by pentaborane poisoning!" instead of "killed in action".
- **Kittens inside a capsule are never affected.** Only kittens outside on EVA can be poisoned.

## Requirements

- Kitten Space Agency
- **StarMap** (the code mod loader). The fuel, parts, plume and green explosion are plain data and work without
  it, but the toxicity, clouds and message need it. StarMap provides the Harmony patching library the mod uses.

## Installation

1. Download this repository (Code, then Download ZIP) and unzip it.
2. **Rename the folder to `OnyxRandomIsh`.** The mod is identified by its folder name, and the zip unpacks as
   `Onyx-Random-Ish-main`, which will not work.
3. Move it to your KSA mods folder:

   ```
   Documents\My Games\Kitten Space Agency\mods\OnyxRandomIsh
   ```

4. Make sure the folder contains `mod.toml`, the `.xml` files (including `OnyxRandomIshExplosions.xml`),
   `OnyxRandomIsh.dll`, `OnyxRandomIsh.deps.json`, and the `Meshes` and `Textures` folders.
5. Enable the mod like your other mods and start the game through StarMap.

## Settings

The toxicity numbers are constants at the top of `ORI Code/ORIMod.cs`. Change them and rebuild.

| Setting | Default | What it does |
|---|---|---|
| `InstantRadius` | 5 m | within this of a firing nozzle, a kitten dies at once |
| `Radius` | 100 m | beyond this, exhaust is harmless |
| `NearSeconds` / `FarSeconds` | 2 s / 15 s | time to kill just outside the instant zone / at the edge |
| `RecoverRate` | 0.1 per s | how fast a safe kitten recovers |
| `Variation` | 0.25 | per-kitten tolerance, plus or minus 25% |
| `CloudBaseRadius` / `CloudScale` / `CloudMaxRadius` | 15 m / 0.5 / 250 m | cloud size from the propellant released |
| `CloudSeconds` | 40 s | how long an explosion cloud lasts |
| `CloudKillSeconds` | 2 s | time to kill in the middle of a fresh cloud |
| `LeakRadius` / `LeakSeconds` / `LeakStrength` | 25 m / 90 s / 0.6 | the tank vent |
| `DrainTanks` | true | empty ruptured or exploded pentaborane tanks |
| `DryRun` | false | true = only log "WOULD KILL", never remove anyone |

The mod writes a log to `OnyxRandomIsh.log` in your Documents folder.

## Building from source

The code lives in the `ORI Code` folder.

1. Install the **.NET 10 SDK**.
2. In `ORI Code/PentaboraneHazard.csproj`, set `KsaDir` to the folder that holds your `KSA.dll`, ending in a
   backslash:

   ```xml
   <KsaDir>C:\Path\To\Kitten Space Agency\</KsaDir>
   ```

3. In the `ORI Code` folder, run `dotnet build -c Release`.
4. With the game closed, copy `OnyxRandomIsh.dll` (and `OnyxRandomIsh.deps.json` if it changed) from
   `ORI Code/bin/Release/net10.0/` into the mod folder.

## Known limitations

- Venting is invisible: there is no drawn hole or jet, only the toxic cloud.
- Clouds and vents appear at the vehicle's centre, not at the exact broken part.
- Only the large fireball is green. The small explosion effects (small fires, metal bursts, pops) are still orange.
- Only EVA kittens are affected, and only by vehicles carrying pentaborane.

## Changelog

- **v10** Pieces that break off a rocket are recognised as pentaborane by their tanks, so natural explosions
  make clouds too. Ruptured and exploded pentaborane tanks are now emptied.
- **v9** Tank vents.
- **v8** Toxic clouds from explosions and ruptures.
- **v7** Green explosion for pentaborane vehicles.
- **v6** Kills use the game's safe removal queue; custom death message.
- **v4 and v5** Instant kill near the nozzle, slower and varied kills further out.
- **v1 to v3** Fuel, reaction tables, parts, green plume, and the first toxic exhaust.

## License

[MIT](LICENSE)
