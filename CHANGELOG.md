# Changelog

All notable changes to PentARA (Pentaborane Advanced Rocketry Applications). Version numbers match the releases on GitHub.

## \[0.5.0] - 2027-01-02

**Chain Reaction**

### Added

* **Slow leaks** (on by default): a pentaborane tank that only just survives a hard knock can leak: a rocket that drops back on the pad, an engine that breaks off beside it, a hard
landing, a blast, or a piece of debris or another craft that runs into it, in space too. The harder the knock, the bigger the chance. Small bumps and docking do nothing, and neither
does your own stage when it touches the tank right after a separation. A knock that is too hard breaks the tank itself, with a warning of its own. After a collision the hole is where it was hit.
The leak sprays out of the tank and poisons kittens close by. In air it catches fire after a while: then a green flame burns out of the hole until the rocket explodes. In space it
never burns: it sprays bright, frozen flakes until the tank is empty. Leaks are kept with the save.
* **Kittens can seal a leak** by staying within 4 m of the tank for 8 seconds. A window shows how far to go and how far it got.
* **Dump any fuel:** the "Fuel tanks" window in flight has a button for every fuel on board, which empties those tanks in a minute through a vent in the side of the lowest one. It works for
pentaborane, for regular rocket fuel (oxygen, hydrogen, methane, kerosene, hydrazine and all the others in the game) and for the fuel of the small thrusters (RCS). A tank that you close in its own window keeps
what is in it. Close the window with its X, and bring it back from the PentARA menu.
* **Every fuel has its own look when it is dumped**, close to real life where that is known: nitrogen tetroxide is red-orange, most others are white mist in air and a fan of shining ice in space, and hydrogen can hardly
be seen there. Pentaborane keeps PentARA's own pale green. In air it burns as a green flare, which is safe above 30 m/s and sets a slower rocket on fire.
* **A tanks window** with the pentaborane left, leaks and the time until they catch fire. It is folded up until something leaks.
* **Blasts reach kittens on foot** (on by default): close by the pressure wave kills them, further away it hurts and throws them. Kittens inside a craft are safe.
* **Incident report** (on by default): when it is all over, a strip at the bottom of the screen says what failed first and what followed, for example hard landing, leak, fire, explosion, kittens lost. A dropped stage that nobody could fly gets no report when it comes down more than 2 km from you, unless you dropped it with its parachutes armed: then you wanted it back.
DETAILS unfolds it: every step with its time, who was lost, and what to do better next time. It knows hard landings, crashes, collisions, blasts, dumped fuel and more, and sums up a whole row of rockets. It only comes after a
fire, an explosion or a death, never while something still leaks or burns, and it stays until you close it. The switch is in the PentARA menu, under Display.
* **Engines need electricity** (off by default, on with Realistic): valves, gimbal and igniter of the Verdure and the Venture draw battery power while they run. Without power they shut down.
With "Override Is Controllable" on in the game's physics debug window, engines keep running without power.
* **102 new death messages and smell jokes**, many with parts that change: some about leaks, dumped fuel, blasts and flat batteries, and some about kittens and pentaborane in general.
* **The presets cover the new dangers:** on Relaxed tanks leak less often and take longer to catch fire, and blasts are weaker. On Realistic it all goes faster, and engines need battery power.
* Test bridge commands `leak`, `dump`, `power`, `attitude`, `breakpart` and `incident`.

### Changed

* **The small windows in flight match the rest:** "Fuel tanks" and "Exposure" have the same frame as the PentARA menu and the game's own windows now. You can fold them up or close them, they no longer open on top of each other, and
they stay where you put them. A closed exposure window comes back when it gets worse.
* In the menu, the hint of the row underneath no longer pops up over an open list.
* "Clear old debris" leaves a stage alone that you dropped with its parachutes armed, also when its engine broke off in the landing.
* **The fuel picture in the PentARA menu fits your rocket now.** It is drawn from the real shape of every part, with wings, panels and boosters where they are. Every stage has one big, round tank for each of its fuels, so
you see at a glance how much is left, and what stands in front of a tank is see-through. The fuels have the same colours as in the game's own Resources window.

## \[0.4.0] - 2026-12-26

**Mix and Match**

### Added

* **B5-V Venture**, PentARA's own vacuum engine: a modelled engine with a gunmetal body and a large, dark grey bell, and steel pipes and pumps that look like the real thing, for upper stages and long trips.
The most efficient pentaborane engine: 382 s in vacuum, with about 660 kN of thrust. It comes with a mounting ring, or pipes to hang it straight under a tank.
* **Danger zones in the vehicle editor** (off by default): shows how far kittens have to stay from the pentaborane engines of the
craft you are building.
* **A warning when a kitten steps onto contaminated ground** (development versions, with lasting contamination on).
* **A mixed explosion** for rockets that carry both pentaborane and another fuel: one yellow-green fireball, with green embers
among the orange sparks.
* **Green sparks.** When an engine that burns pentaborane starts or stops, the sparks from its nozzle are now green instead of gold. This goes by the fuel, so every boron engine gets them.
* **Deadly fireballs**: a kitten inside the fire of a pentaborane explosion now dies at once, instead of a few seconds later of the poison.
The deadly area is the fire you see, so a big explosion reaches further than a small one. It has its own death messages, and a switch in the PentARA
menu ("Fireballs kill at once").
* **Explosions damage parts** (on by default): a big explosion breaks the parts around it, a smaller one only
what is close by, and a small one nothing. It depends on how much fuel went up, how far away a part is, how strong the part is, and
whether there is air. It works for every fuel, and has a strength slider.
* **Death messages that mix and match**: parts of the sentence change, which makes 400 more of them. Half of the special messages are
mixed, the other half are the whole jokes from before.
* **Warning sounds:** a chime when a kitten is exposed, and an alarm that keeps beeping while one is critical. Each has its own switch in the
PentARA menu, with a volume slider for both that also turns them off. They follow the interface volume in the game's settings as well.
* **Smell jokes:** a kitten notices what pentaborane really smells like, sour milk, just before the first warning. Exhaust smells of bitter smoke and a
spill of something old and sour. The sentences change, which makes about 100 messages. It has its own switch in the PentARA menu.
* **A new menu that looks like the game:** the options are on pages (Poison, Explosions, Messages and so on), with a search bar on top. Point at an option, and the right side shows what it does: a drawing with your own numbers, a few words, and what the levels Relaxed, Normal and Realistic make of it. A white mark shows what you changed, with a button to put it back. Below that, graphs show the last 2 minutes of your rocket: a kitten's poison, the fuel and the battery. On the left is your rocket cut open, with what is left in every tank, solid boosters and thrusters included. Both adapt to the size of the window.
* **A new first-start window:** the basics of pentaborane on the left, and on the right the few choices that matter most: how dangerous it is, which messages and sounds you want, and the danger zone colours, also for colour-blind players. It takes the place of the two windows you got after each other. The page Display in the PentARA menu brings it back. The rocket in its picture is the Vector ID with the Verdure engine, and the kittens beside it look the way they feel there: well, poisoned or dead.
* **A switch for the test bridge** in the PentARA menu.
* **Works with the KSA update 2026.12.16** (tested), and still with 2026.12.7.
* Four tools for modders: `tools/data-check` finds mistakes in the data files, and `tools/fuel-compare` compares pentaborane
with the other fuels. `tools/mesh-thin` takes triangles out of a model that nobody can see, and `tools/texture-pack` turns PNG textures into the compressed kind the game uses.

### Lighter

* The engine textures are stored the way the game stores its own. They look the same, and need less VRAM.

### Bug fixes

* The green flame no longer shows a checkered pattern when it stretches out in thin air, for example during re-entry. The game now looks at it more closely, at no cost you would notice.
* **A rocket that carries pentaborane and peroxide (HTP) explodes green.** The peroxide was counted as a second fuel, so the explosion was mostly orange.
* On a very small game window, the welcome window no longer opens outside the game: it gets a scroll bar instead.
* For people who build the mod themselves: `dotnet build -p:KsaDir="..."` works again. It said that KSA.dll was not found unless the folder ended in a backslash.

## \[0.3.2] - 2026-12-20

### Bug fixes

* Numbers in the settings file that make no sense, such as a danger zone of -100 m, are now put back inside the limits of the menu.
* A damaged settings file is kept as `PentARA.settings.json.broken`, instead of being replaced without a trace.
* One damaged entry in what PentARA keeps with a save no longer loses the entries after it.
* A new kitten with the same name as one that was poisoned now gets its exposure warnings as well.
* A change in the PentARA menu is saved again after a moment when another program, such as a virus scanner, holds the settings file.

## \[0.3.1] - 2026-12-20

### Changed

* **The Verdure is now called B5-S Verdure** instead of PV-1 Verdure. B5 is the boron in pentaborane, and S is for sea level. Rockets you already built with it
keep working.

### Smaller

* **The Verdure has 72% fewer triangles and looks the same.** Most of them were inside the engine, where nobody can see them. Its textures are half the
size as well, so it needs less graphics memory and the download is smaller.

## \[0.3.0] - 2026-12-19

**Going Green**

### Added

* **PV-1 Verdure**, PentARA's own pentaborane engine, with its own model and textures. It steers: the nozzle gimbals up to
5 degrees in every direction. It is sized for the 1 m side of
the game's engine plates: 6,650 kN in vacuum, specific impulse 342 s in vacuum and 316 s at sea level.
* **Two options for the Verdure**: a mounting ring that fills the gap in an engine mount, or four pipes with a plate on top that
hold the engine below a fuel tank, so that it no longer sinks into the round end. The pipes come in two heights: one for
1 m and 2 m tanks, one for 3 m tanks. Select the engine in the vehicle editor and switch with
the arrows under Variant.
* **Difficulty presets** in the PentARA menu: Relaxed, Normal and Realistic. Realistic has a larger danger
zone, and poison that works twice as fast and wears off slowly.
* **A switch for each kind of message**: exposure warnings, critical warnings, death messages and special death messages, with
buttons for all, only warnings, only deaths or none.
* **Clear old debris**, a new option in the PentARA menu (off by default): removes wreckage after 5 minutes, or any time you set from 1 to
60 minutes. It goes for all wreckage, also pieces that broke off in a crash, and not only from pentaborane rockets, and for fairings and
panels you drop in flight. Fuel tanks you separate yourself stay. It never removes kittens, crewed or controllable craft, anything with
an engine, RCS thrusters or a docking port, or what a camera follows.
* 24 more special death messages.
* **Distance labels** on the danger zones, in metres.
* **Danger zone colours for colour-blind players:** eight sets, sorted under red-green (green-weak, red-weak, green-blind, red-blind),
blue-yellow (blue-weak, blue-blind) and complete colour blindness (no colour vision, blue cones only). The usual colours stay as they are.
* **An explanation for every option** in the PentARA menu: hold the mouse over the (?) beside it.
* **A truer pentaborane flame:** white-hot at the nozzle, then green.
* **A short guide** when you first open a world: what pentaborane does, and how far away is safe. Tick "Don't show this again" to keep it away. You can
open it again from the PentARA menu.
* The test bridge has new commands: `lookat`, `gimbal`, `engine` and `key`.

### Changed

* Pentaborane + oxygen tanks are now filled at a mixture ratio of 2.02 instead of 2.0, so that both run out together.

### Bug fixes

* The exposure panel no longer opens partly outside the game's window.
* With several engines side by side, only the first one showed its danger zone. Every engine now shows its own small zone, and the
large zone goes round all of them.

## \[0.2.4] - 2026-12-17

### Changed

* **The experimental options are now only in development versions**, until they are finished. If you had one switched on, it is
off in this version. All other settings stay as you left them.

### Bug fixes

* **A full pentaborane tank that breaks now explodes.** It was emptied before the game measured it, so it vanished with the tiny
pop of an empty tank. In air it now goes up in a green fireball and leaves a poison cloud, both sized by what was in it.
* When several tanks break at almost the same moment, each one leaves its poison cloud, not just the first.
* **A tank that breaks no longer empties its neighbour** when the rocket is coming apart. The wrong tank lost its fuel, and then
broke with a tiny pop.
* **Pieces that break off a burning rocket go on burning**, and cook off like the rest.
* **An almost empty tank that breaks no longer blows up the rocket.** A few grams of leftover pentaborane made a full poison cloud and
set everything on fire. Less than 1 kg in a tank now counts as empty.
* The title of the exposure panel is no longer cut off.
* The exposure radius now also shows when you load a save and pause straight away.
* An error that keeps repeating no longer fills the log.

## \[0.2.3] - 2026-12-17

### Added

* **A PentARA menu**, under Mods in the game's menu bar. Your choices are remembered.
* **Show pentaborane exposure radius**: draws the danger zone of pentaborane engines, poison clouds and contaminated ground.
* **Exposure levels** (safe, warning, critical), with warnings on screen and a panel listing exposed kittens.
* **Special death messages**, about as serious as they should be. About half of all deaths get one, and some depend on what
did it: the exhaust, a cloud or contaminated ground. They can be switched off.
* Experimental options, all off to begin with: exhaust danger that follows the plume, lasting contamination after
explosions, suits that protect, and lifetime exposure.
* Plans for before and after 1.0 (`docs/PRE-1.0-PLAN.md`, `docs/POST-1.0-PLAN.md`).
* The test bridge has three new commands: `pop`, `menu` and `camera`.

### Changed

* **Explosions match the fuel.** Pentaborane explodes green and other fuels explode as usual. If both go up together, you get
both.
* Poison clouds are sized by the pentaborane released, not by all the propellant.
* Any fuel mixture containing pentaborane now counts as toxic, ready for more mixtures.

### Bug fixes

* **Capsules, decouplers and empty tanks no longer explode green**, and neither do other vehicles' explosions nearby.
* A pentaborane tank that breaks off a rocket now pops green. It was emptied a moment too early and popped like an empty one.
* **Fast time warp can no longer skip a poison cloud.** A cloud that disperses within one warp step still poisons kittens in it.
* With deaths switched off, exposure stays at its worst level instead of dropping back to zero over and over.
* Switching off "Leaks catch fire in air" now also puts out fires that are already burning.
* The limit of 24 poison clouds at once now works.
* Warnings for several kittens at once are shown as one line, instead of filling the screen.
* One drawing error no longer switches off PentARA's windows until the game restarts.
* **Leaks no longer catch fire in air without oxygen**, such as on Venus or Titan.

### Optimisation

* Exploding parts without pentaborane take less checking, and no longer fill the log during a crash.
* The exposure panel and danger zones do less work per frame, and skip vehicles that are too far away to see.
* `PentARA.log` no longer grows forever: above 2 MB it starts again, keeping one older file.

## \[0.2.2] - 2026-12-16

### Added

* **Two pentaborane engines: LR91-P Sea and LR91-P Vac.** They use the stock LR91 models, size and mass, with about the
same thrust, and burn pentaborane + oxygen at a lower specific impulse than the stock hydrogen versions. The stock LR91
engines are unchanged. They stand in until the PV-1 Verdure is ready.
* **The green exhaust plume is back**, on both new engines.
* A description for Borea (`docs/BOREA-DESCRIPTION.md`).
* The test bridge's `vehicles` command lists what each engine burns.

### Bug fixes

* **The download now contains the mod's code.** The v0.2.1 download was missing `PentARA.dll`, so the hazards (poison,
leaks and ignition) and the green explosions never ran.
* **Tank vents, spontaneous ignition and cook-off now work.** The mod never recognised a pentaborane tank, because it
looked for the fuel's chemical formula in the wrong place. Only engines were recognised, so ruptured tanks did not
leak, did not catch fire and were not emptied, and a broken-off tank could explode orange instead of green.
* **Poison no longer follows you into another save.** Clouds, fires and doses stayed behind when a save was loaded, so
kittens could die, or an undamaged rocket explode, moments after loading.
* **Nothing happens while the game is paused.** Doses, clouds and the cook-off countdown now follow game time: they stop
while paused and speed up with time warp.
* The hazards no longer depend on the interface being drawn, so they should keep working when it is hidden (F2).
* On a rocket with several kinds of engine, only the pentaborane engines' exhaust is poisonous.
* The poisoning message can no longer go to the wrong kitten when one name is part of another, such as Kat and Katie.
* Leaks and fires now use the real air pressure around the vehicle for their effects, instead of always sea level.

### Changed

* Explosion lines in `PentARA.log` now show the real mass of pentaborane and other propellant released, on one line.
* Each poisoning message is also written to the log.

## \[0.2.1] - 2026-12-16

### Added

* **Test bridge** for running the game from outside it, so an AI agent such as Claude Code can play-test the mod.
It works through files in `Documents\PentARA\bridge`, not the network. `tools/pentara-mcp/server.py` turns it into
MCP tools: status, time control and stepping, saves, staging and throttle, tank rupture, explosions, poison clouds,
doses, live settings, timing of the poison check, and screenshots. Based on KSArmory's bridge. See
`docs/TEST-BRIDGE.md`.
* The poison check is timed, and the bridge's `perf` command reports its average and worst cost.
* Groundwork for **fuel-aware explosions**: each explosion's released fuel (pentaborane and other propellant) is
measured before the tanks are emptied, and every green explosion now logs why it turned green and what it released.
The bridge's `fuel` command shows the same. Explosions themselves are unchanged for now.
* A description for the KSA forums (`docs/FORUM-POST.txt`).
* The model for the **PV-1 Verdure**, the new pentaborane engine planned for v0.3 (not in the game yet; see `docs/V0.3-PLAN.md`).

### Changed

* **The mod folder, mod id and DLL are now `PentARA`** (they were `OnyxRandomIsh`). Install into
`mods\PentARA` and delete any old `mods\OnyxRandomIsh` folder.
* The mod's settings (radius, timings, `DryRun` and so on) can be changed while the game runs, through the bridge.
* A pentaborane tank failure now runs through one shared method, which the bridge's `rupture` command also uses.

### Removed

* **The placeholder parts:** PentARA Tank 1m, PentARA Engine 1 (PentARA-E-1) and PentARA Engine 1A (PentARA-E-1A),
with their meshes and textures. They were only stand-ins until a real engine was ready, and Verdure replaces them.
**Craft that use these parts will lose them**, so remove them from your craft before updating.
* **The green exhaust plume** (`PentARA_Exhaust`), which only those engines used.
* The fuel, the reaction, the green explosions and every hazard stay. Until Verdure arrives, the hazards apply to any
engine that burns the pentaborane + oxygen reaction.

### Known issues

* **Parts with no pentaborane can explode green**, such as the capsule of a pentaborane rocket. The green effect is
chosen for the whole vehicle, not for what the exploding part holds, and for 8 seconds after a pentaborane vehicle
is destroyed, every small explosion nearby turns green too. A later update will size the green explosion by the
pentaborane actually released, and play the normal explosion alongside it for other fuels.

## \[0.2] - 2026-12-12

### Added

* **Toxic clouds.** When a pentaborane vehicle or piece explodes, it leaves a cloud on the ground that poisons EVA
kittens. Its size follows the propellant released and it disperses over about 60 seconds.
* **Tank vents.** When a pentaborane tank breaks off a rocket, it vents a smaller cloud (25 m, 90 seconds).
* **A visible green cloud** leaves a ruptured pentaborane tank.
* **Green small fires and green pops.** The smaller explosion effects now match the big fireball.
* **Burning-boron embers**: 500 small yellow-green glowing particles (0.04 to 0.25 m) thrown out of the fireball,
instead of one big round green fire cloud. This is a test of finer embers and can be changed back to the earlier
400 larger ones (0.08 to 0.5 m).
* Ruptured and exploded pentaborane tanks are **emptied**, so a wrecked tank no longer reads full.
* **Spontaneous ignition.** Pentaborane catches fire on contact with air. When a pentaborane tank ruptures in air, the
leak ignites with a green fire. Six seconds later the fire has spread through the connected tanks and the whole
vehicle explodes, unless that tank was the only pentaborane on board. Nothing ignites in space or very thin air,
where there is no oxygen.
* The log now shows the release version (`0.2.1`) instead of an internal build number.

### Changed

* **The mod is now called PentARA** (Pentaborane Advanced Rocketry Applications). Only the name players see has changed:
the mod name, the log prefix and log file, and the explosion ids. Part ids and the mod folder name stay the same, so
existing craft and saves still load.
* **Updated every mod file to KSA's new XML data format** (game updates 2026.11.10 and 2026.11.25). Parts, substance,
reactions, exhaust and explosions now use the new wrapped lists, `Ref` references, `Key`s and `Modify="Patch"`. No
value in the substance, reaction table or exhaust was changed by the conversion.
* **The engine is now declared as a pressure-fed rocket**, the engine cycle introduced in 2026.11.25. Its chamber
pressure (125 bar), mixture ratio (2.0), efficiencies and nozzle shape are the same as before. The gimbal now has the
20 degrees per second rate limit the stock engines have.
* **Parts and engines carry the PentARA name:** "PentARA Tank 1m", "PentARA Engine 1" and "PentARA Engine 1A" (the
engines are named PentARA-E-1 and PentARA-E-1A), and the exhaust template is `PentARA\_Exhaust`. Part ids are
unchanged.
* **The code works with the 2026.11.25 game:** an engine's cores moved from `engine.Cores` to
`engine.Rockets\[].Cores`, which the mod uses to find pentaborane engines.
* **Building no longer needs a personal path.** The project file reads the game folder from the `KSA\_DIR` setting (or
`-p:KsaDir=`), and a missing or wrong folder gives one clear message instead of 26 build errors.
* **Bigger poison clouds from explosions.** The cloud radius is now 30 m plus one metre per square root of the
propellant released, up to 600 m (it was 15 m, half a metre and 250 m), and clouds last 60 seconds. A full rocket
now poisons out to about 450 m.
* **Explosion look, based on how boron actually burns.** A yellow-white ignition flash fading to yellow-green
(BO2 emission), a dimmer glow, and **pale boric-oxide smoke instead of dark soot**.
* The big round green ball (a separate fire-cloud particle) is no longer part of the explosion.

### Removed

* The unrelated practice engine ("KittenEngineAssets.xml" and "KittenEngineGameData.xml", a copy of the stock LR91 engine
from early learning work) is no longer loaded by the mod.

### Optimisation

* The poison check walked the whole system's object list four times on every check (vehicles, kittens, "who is still
here", and the cook-off search). It now walks it once.
* The check created new lists and sets (nozzle positions, vehicle list, kitten list, victims, present kittens) on every
run, four times a second. They are now reused, so it no longer produces garbage.
* Every vehicle's tanks and engines were searched for pentaborane on every check. A vehicle is now looked at again only
every 2 seconds, and only vehicles with a pentaborane engine are asked about their nozzles.
* Nozzle positions are no longer worked out when no kitten is on EVA.
* The kitten loop is skipped when there is no firing nozzle, no cloud and nobody still recovering.
* With no pentaborane vehicle, cloud, fire or poisoned kitten, the check now runs once a second instead of four times a
second.
* The list of pentaborane vehicles that the explosion patch reads is only rebuilt when it actually changes.
* The mod's log file was opened, written and closed for every line. It is now opened once and kept open.
* Each kitten's dose line was logged four times a second. It is now logged once a second.
* Records of released clouds and of looked-at vehicles for vehicles that no longer exist are cleared every 10 seconds
instead of piling up.

### Fixed

* A kitten that boarded a vehicle while poisoned kept its dose record for the rest of the session, which also stopped
the check from ever slowing down. Records of kittens that have left are now removed.
* Removing a poisoned kitten no longer depends on a game method whose signature changed in the new KSA version.
* Explosions caused by a crash or structural failure sometimes stayed **orange with black smoke** and left no toxic
cloud. The mod lost track of which vehicle had exploded. Pentaborane is now recognised from the vehicle's tanks
as well as its engines, and at the moment the explosion is queued.

## \[0.1.1] - 2026-11-01

### Added

* **Green explosion** for pentaborane vehicles (green flash, smoke, fire cloud and sparks), in
`OnyxRandomIshExplosions.xml`.
* **Death message:** poisoned kittens read "was killed by pentaborane poisoning!" instead of "killed in action".

### Changed

* **Toxic exhaust.** A kitten within 5 m of a firing pentaborane nozzle dies at once. Out to 100 m it takes longer
with distance (2 to 15 seconds), and each kitten has a slightly different tolerance (plus or minus 25%).
* Kittens are removed through the game's own safe removal queue, which fixes an occasional physics error.

## \[0.1.0a] - 2026-10-31

First public release.

### Added

* **Pentaborane** fuel and the **pentaborane + oxygen** reaction (tables calculated with NASA CEA).
* Parts: **ORI 1m** tank, **ORI Engine 1A** engine and **ORI Engine 1** (integrated tank and engine).
* Green exhaust plume.
* Toxic exhaust: EVA kittens within 50 m of a firing pentaborane nozzle are poisoned. Kittens inside a capsule are
never affected.

