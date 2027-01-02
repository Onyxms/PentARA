# PentARA

**Pentaborane Advanced Rocketry Applications**, a mod for **Kitten Space Agency (KSA)** that adds
**pentaborane rocket fuel** and engines to burn it.

Pentaborane (B5H9) was a real, high-energy rocket fuel investigated in the 1950s. It is also extremely toxic and
catches fire on its own in air, and this mod takes both seriously. Kittens who stand too close to a firing
pentaborane engine, or walk into the cloud left by a wreck, will not survive.

## What it adds

- **Pentaborane**, a new storable liquid fuel, with thermal properties based on published data.
- **Pentaborane + oxygen**, a new propellant mixture. Its chamber temperature, gamma and molar-mass tables were
  calculated with NASA's CEA equilibrium code across the same mixture-ratio and pressure grid the stock reactions
  use. Stoichiometric O/F is about 3.04, and the default mixture ratio is 2.02.
- **LR91-P Sea** and **LR91-P Vac**, two pentaborane engines with a green plume. They use the game's own LR91 models and
  have the same size, mass and about the same thrust, but burn pentaborane + oxygen. The stock LR91 engines are unchanged.
  The "P" is for pentaborane. Fit one to a stock fuel tank and the tank offers "Pentaborane + Oxygen".

  | Engine | Thrust (vacuum) | Specific impulse (vacuum) | Specific impulse (sea level) |
  | --- | --- | --- | --- |
  | LR91-P Sea | 6,442 kN | 351 s | 324 s |
  | LR91-P Vac | 940 kN | 360 s | 274 s |

  These are for the main nozzle. The stock hydrogen versions reach 433 s and 445 s in vacuum, but pentaborane is far
  denser than liquid hydrogen, so the same tanks hold much more of it.
- **B5-S Verdure**, PentARA's own engine with its own model. It steers by swinging its nozzle up to 5 degrees, and goes on
  the 1 m side of an engine plate. About 6,650 kN in vacuum; specific impulse 342 s in vacuum and 316 s at sea level, all
  nozzles counted. In the vehicle editor, the arrows under Variant in the engine's own window switch between
  the plain engine, a mounting ring for engine plates, and four pipes for hanging it straight under
  a fuel tank (the one ending in 3m is for 3 m tanks).
- **B5-V Venture**, PentARA's own vacuum engine, for upper stages and long trips. It is the most efficient pentaborane engine: specific
  impulse 382 s in vacuum, all nozzles counted, against 342 s for the Verdure. The price is thrust: about 660 kN in vacuum, so it is
  not made for lifting off. It has a large bell and steers by swinging up to 2 degrees. It has the same four variants as the Verdure: plain, with a
  mounting ring, and on pipes for 1 m, 2 m and 3 m tanks.
  In both names B5 is the boron in pentaborane, S is for sea level and V for vacuum.
- **Explosions that match the fuel**: pentaborane explodes green, other fuels explode as usual, and a part with no fuel in
  it is never green. A rocket with both pentaborane and another fuel gets a yellow-green mix. The green one is a yellow-white flash fading to yellow-green, burning-boron embers and pale boric-oxide
  smoke instead of dark soot.
- The hazards below, which need StarMap.

## Hazards

These need StarMap (see Requirements). Only **EVA kittens** are affected. Kittens seated inside any crewed
part are never touched, so capsules from other mods are safe.

- **Toxic exhaust.** A kitten within 5 m of a firing pentaborane nozzle dies at once. Out to 100 m, the dose
  builds up more slowly with distance (2 to 15 seconds to kill), and each kitten is slightly tougher or weaker
  (plus or minus 25%). Away from the exhaust, the dose wears off.
- **Toxic clouds.** When a pentaborane vehicle or part explodes, it leaves a poison cloud on the ground. Its
  size follows the pentaborane released (30 m up to 600 m; a large rocket reaches about 500 m), and it disperses
  over about 60 seconds.
- **Broken tanks.** A pentaborane tank that breaks vents a small green cloud (25 m, 90 seconds) and is emptied. In air, a
  tank with more than 100 kg of pentaborane also goes up in a green fireball, with a poison cloud to match.
- **Deadly fireballs.** A kitten inside the fire of a pentaborane explosion dies at once. The deadly area is the fire you see:
  about 55 m for a whole rocket, less for a single tank. "Fireballs kill at once" in the PentARA menu turns it off.
- **Spontaneous ignition.** When a pentaborane tank breaks in air, the leak catches fire. Six seconds later
  the fire has spread through the connected tanks and the whole vehicle explodes, unless it has no pentaborane left.
  Leaks do not catch fire in space, in very thin air, or where the air has no oxygen. A tank with a lot of fuel and oxygen
  in it still explodes there, as any other fuel tank does.

- **Slow leaks.** A pentaborane tank that only just survives a hard knock can leak: after a hard landing, a blast, an engine that breaks off beside it, or a hit by
  debris or another craft. Small bumps never do it, nor does your own
  stage when it touches the tank right after a separation. A knock that is too hard breaks the tank itself. The leak poisons kittens within 15 m. In air
  it catches fire after about 25 seconds; in space it only sprays until the tank is empty. **A kitten can seal it** by staying within 4 m of the tank for 8 seconds: a
  window shows how far to go and how far it got.
- **Dumping fuel.** The "Fuel tanks" window in flight has a button for every fuel on board: pentaborane, regular rocket fuel such as liquid oxygen, kerosene, methane or
  hydrogen, and the fuel of the small thrusters (RCS). Each one empties in about a minute and has its own look. Pentaborane is poisonous, and in air it burns as a
  green flare: safe while the rocket moves faster than 30 m/s, but it sets a slower one on fire after a while. The others only blow out.
- **Blasts.** The pressure wave of an explosion reaches kittens on foot too: close by it kills them, further away it hurts and throws them.
- **Incident report.** When it is all over, a strip at the bottom of the screen says what failed first and what followed. DETAILS unfolds it: every step with its time, who was lost, and what to
  do better next time. It comes after a fire, an explosion or a death, and stays until you close it.
  A dropped stage that nobody could fly gets no report when it comes down more than 2 km from you; a booster with a control part does, and so
  does a stage you dropped with its parachutes armed.
- **Electricity** (off by default, on with the level Realistic). Valves, gimbal and igniter of the Verdure and the Venture draw battery power while the engine runs. Without power it
  shuts down.

Poisoned kittens are removed through the game's own crew-kill path: about half the time the alert
reads "was killed by pentaborane poisoning!", and otherwise something less serious, depending on what got them. The roster
marks them as lost. Before it gets that far, you get a warning on screen, and a small panel lists every exposed kitten as
safe, warning or critical.

## Settings

In game, open **Mods > PentARA**. Your choices are remembered.

The pages are on the left. Point at an option, and the right side of the window tells you what it does, with a drawing and your own numbers. The white mark in front of an option means that you changed it; the button on the right puts it back. To find something quickly, type a word in the search bar on top, such as "kitten" or "sound".

- **Levels** (top right): Relaxed (smaller danger zone, slower poisoning), Normal, and Realistic (larger danger
  zone, poison works twice as fast and takes about three times as long to wear off, tanks leak more easily, and engines need battery power). They change the hazards, not the display.
  In development versions, levels also switch some experimental options.
- **Clear old debris** (off by default): removes wreckage after a few minutes of game time, for when a lot of it slows the game down.
  This goes for all debris, and for fairings and panels you drop in flight. Fuel tanks you separate yourself
  stay. It never removes kittens, crewed or controllable craft, a stage you dropped with its parachutes armed, anything with an engine, RCS
  thrusters or a docking port, or what a camera follows.

- **Display:** show the exposure radius (green around an idle pentaborane engine, red while it fires, plus poison clouds),
  the colours of those zones (with sets for colour-blind players), the exposure panel, the incident report, and the danger zones in the vehicle editor (off by default), which show how far kittens have to stay from the
  engines of the craft you are building.
- **Messages:** exposure warnings, critical warnings, death messages and special death messages, each with its own switch,
  or with one button: All, Warnings, Deaths or None. Special death messages have parts that change, for hundreds of different ones.
- **Smell jokes:** a kitten may smell something odd, like sour milk, just before the first warning. Real pentaborane smells like that too, and by
  then you have had too much.
- **Sounds:** a chime when a kitten is exposed, and an alarm that beeps while one is critical, each with its own switch, and a volume slider for
  both. All the way to the left turns them off. The interface volume in the game's settings counts as well.
- **Hazards:** whether kittens can die, leaks catch fire, ruptured tanks empty, and explosions match the fuel, and how far
  the exhaust is poisonous. **Explosions damage parts** (on by default) makes a big explosion break the parts around
  it and a small one little or nothing, for every fuel, with a slider for how strong. **Explosions hurt kittens on foot** has a switch of its own.
- **Leaks and fuel:** slow leaks and how likely they are, the window for dumping fuel, and whether engines need electricity.

Features that are not finished are only in development versions, built with `-p:Dev=true` (see below).

"Guide" at the bottom opens the basics of pentaborane again. On the page Display, "First-start window" brings back the choices from the first start, and "Everything back to normal" puts every option on every page back.

The menu needs a StarMap version that has a Mods menu (tested with 0.5.4). Without it, the mod uses its normal settings.

## Requirements

- Kitten Space Agency, game update **2026.12.7 or later**.
- **StarMap** (the code mod loader), needed for the hazards. The fuel and explosions are plain data
  and work without it, but nothing will poison or ignite.

## Installation

**With Borea:** find PentARA in the mod list and install it. It may be marked as "testing" for now.

**By hand:**

1. Download the `PentARA` zip from the [latest release](https://github.com/Onyxms/PentARA/releases) and unzip it. Do not
   use Code, then Download ZIP: that is the source code, without the built mod.
2. The unzipped folder must be called `PentARA`, because the mod is identified by its folder name. If you had an older
   version installed as `OnyxRandomIsh`, delete that folder first, so the game does not load the mod twice. Craft built
   with the old placeholder parts will not load them any more.
3. Move it to your KSA mods folder:

   ```
   Documents\My Games\Kitten Space Agency\mods\PentARA
   ```

4. Make sure the folder contains `mod.toml`, the `.xml` files, `PentARA.dll` and `PentARA.deps.json`.
5. Enable the mod the same way as your other mods, and start the game through StarMap.

## Building from source

The code lives in the `ORI Code` folder.

1. Install the **.NET 10 SDK**.
2. Tell the build where your game is (the folder that holds `KSA.dll`). Either set it once, then open a new
   terminal:

   ```
   setx KSA_DIR "C:\Path\To\Kitten Space Agency"
   ```

   or pass it for a single build with `-p:KsaDir="C:\Path\To\Kitten Space Agency"`.
3. In the `ORI Code` folder, run:

   ```
   dotnet build PentARA.csproj -c Release
   ```

   Add `-p:Dev=true` for a development version, which has a few unfinished options more in the menu.

4. Copy `PentARA.dll` and `PentARA.deps.json` from `ORI Code/bin/Release/net10.0/` into the mod folder
   (with the game closed).

The mod writes a log to `PentARA.log` in your Documents folder. Its first line shows the version
(`mod class initialised (v0.5.0, ...)`), which is a quick way to check that the code is running.

## Test bridge (for testing with an AI agent)

The mod includes a small **test bridge**, so an agent such as Claude Code can run the game: pause and step time, load
saves, stage and throttle, rupture a tank, blow a vehicle up, place a poison cloud, read every kitten's dose, time
the poison check, and take screenshots. The idea comes from [KSArmory](https://github.com/LaurensDeV/KSArmory).

It works through files in `Documents\PentARA\bridge`, not the network, and does nothing until something writes a
command there. `tools/pentara-mcp/server.py` turns it into MCP tools. See [docs/TEST-BRIDGE.md](docs/TEST-BRIDGE.md).

## Known limitations

- The exhaust danger zone is a plain sphere around each nozzle.
- Clouds sit where they were released. They do not drift with the wind or spread downhill.
- The LR91-P engines' turbine runs at about 2000 K, hotter than a real one could. The game only runs gas generators
  fuel-rich, and that is the coolest the pentaborane tables go. Their efficiency is lowered to make up for it.
- The combustion tables are ideal-equilibrium chamber values, like the stock ones. The game format has no place
  for condensed boron oxide, so real-world losses from it are not modelled.

## License

[MIT](LICENSE)
