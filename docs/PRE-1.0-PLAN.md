# Plans before 1.0

Everything wanted before the 1.0 release that has **no version decided yet**. What is planned for the next big update is
in `V0.3-PLAN.md`; what waits until after 1.0 is in `POST-1.0-PLAN.md`. Based on Onyx's 1.0 target list.

When an item gets a version, move it to that version's plan.

Items marked **built, not tested** are in the work folder `release/pre-1.0-work`, a copy of v0.3 preview 5 with these changes on
top. Fixes made to v0.3 after that have to be copied over.

| Item | State |
| --- | --- |
| Four modelled engines (2 sea level, 2 vacuum) | 1 sea level in the game (PV-1 Verdure, v0.3); 1 vacuum modelled |
| Textures | In progress (Onyx) |
| Fuel mass and tank capacity balancing | Done: balanced as it is, checked in the game |
| Gimbal | Stand-in engines use the stock LR91 values |
| More special death messages | First nine are in v0.2.3, 24 more in v0.3, 400 mixed ones built for pre-1.0 |
| Lasting contamination: how long, and how players see it | Works since v0.2.3 as an experimental option, only in development versions |
| Danger zones in the vehicle editor | Built and tested |
| Mixed-colour explosion for two fuels | Built and works in the game, by day and night |
| Switch for the test bridge | Built and tested |
| Checker for the data files | Done |
| Optimisation | Ongoing |
| Different pentaborane engines on one rocket, tested in game | Done: three pentaborane engines and a hydrolox one fire together |

## Four engines of its own

1.0 should have two sea level and two vacuum engines with their own models. The PV-1 Verdure is the first (v0.3). The
LR91-P Sea and Vac stand in until then.

**Each engine needs:** a model with the node named after the part id, textures, an entry in `PentARAEngines.xml`, the
green plume, a gimbal range, and a role no other engine has (for example: small upper stage, large first stage).

**Needed from Onyx:** the vacuum engine exported from Blender as a `.glb`. `Project Aqua50.glb` in the Finished folder is an older
Verdure, not the vacuum engine. `tools/engine-bake` turns the export into what the game loads.

**To decide**
- What happens to the LR91-P engines once there are enough of our own. Removing a part breaks every craft and save that
  uses it, so keeping them, or marking them as old for a release or two first, is kinder to players.
- Names. PV-1 sets the pattern: PV-2, PV-3 and so on.

## Fuel mass and tank capacity

Tanks currently take pentaborane through the game's own mixture system, with the density in
`OnyxRandomIshVolatiles.xml` (about 0.62 g/cm3, the real figure).

**Calculated** with `tools/fuel-compare`, from the game's own fuel data, with the same ideal engine for every fuel (120 bar, area
ratio 16) and the 42 m3 stock tank. Delta-v with 10 t on top:

| Fuel | Vacuum impulse | Same tank | Same fuel mass (30 t) |
| --- | --- | --- | --- |
| Pentaborane | 346 s | 4,778 m/s | 4,227 m/s |
| Hydrolox | 424 s | 3,283 m/s | 4,955 m/s |
| Methalox | 328 s | 4,377 m/s | 4,008 m/s |
| Kerolox | 322 s | 4,767 m/s | 3,951 m/s |
| MMH + NTO | 313 s | 4,968 m/s | 3,856 m/s |

The goal was: beat hydrolox for a given tank **size**, lose to it for a given **mass**. It does both, so nothing has to change.
Kerolox and MMH + NTO are denser and pass it in the same tank when the load on top is heavy. Pentaborane is strongest in small
and upper stages.

**Checked in the game** (17 Dec 2026): the 3 m tank (LF3W6HA) with one engine, from the fuel mass and impulse the vehicle editor shows. The stock
game has no kerolox engine to compare with.

| Engine | Fuel in the tank | Vacuum impulse | Delta-v, full tank + 10 t | Delta-v, 40 t of fuel + 10 t |
| --- | --- | --- | --- | --- |
| LR91-P Vac (pentaborane) | 116.1 t | 360 s | 8,470 m/s | 5,270 m/s |
| LR91-AJ-3 (hydrolox) | 43.6 t | 426 s | 6,170 m/s | 5,900 m/s |

**Known flaw in the fuel table:** below a mixture ratio of about 1 the figures look too good (401 s at 0.3), probably because solid
boron is left out of the exhaust. Every engine's main chamber runs at 2.1, where the table is sound. Never give an engine
a main chamber ratio below 1 until that part of the table has been calculated again.

## Gimbal

The LR91-P engines copy the stock LR91 gimbal. For our own models the pivot has to sit at the real gimbal point of the
mesh, or the nozzle swings through its own mount. Check at full deflection in game, from the side.

## Special death messages

The lists are in `ORI Code/ORIMod.Exposure.cs`: general ones, and others for the exhaust, a cloud or contaminated ground.
Each line replaces "killed in action" after the kitten's name, and about half of all deaths get one. Adding one is a single
line.

## Lasting contamination

Moved here from the v0.3 plan. It already works and is off by default, except on the Realistic preset.

**To decide**
- How long a site stays poisonous. It is 24 game hours now, and the menu can change it.
- Whether the warning on screen when a kitten walks in (built and tested) is enough to show contaminated ground, or whether it
  also needs discoloured ground or a faint haze.
- Whether it should be on by default.

## Danger zones in the vehicle editor

A switch in the menu under Display, off by default. Each pentaborane engine of the craft being built gets its instant-death circle,
the first one also the full exposure radius, and a line of text that says how far to keep kittens away (up close the
big circle is mostly off the screen). Parts that are not attached to the craft are left out.

**Tested:** the circles sit on the nozzles, also after turning the camera; four engines share one circle; other engines get none.
The text now sits above the circle, because beside the nozzle the Engineering panel covered it.

## Mixed-colour explosion

When a rocket carried two fuels, the game drew the green and the orange fireball as one, and the orange one hid the green. Now a
mixture of 20% to 80% pentaborane makes one explosion of its own (`PentARA_Explosion_ConflagrationMixed`): a yellow flash, a
fireball halfway between the two, and green embers among the orange sparks. Outside that range, and for small fires and pops,
it is still both at once.

**Onyx to judge:** the colours. They are a first guess.

## Explosions that damage parts

Built (pre-1.0, experimental, off by default). Every explosion sends out a pressure wave worked out from the fuel that went up and
the distance (5% of the propellant counts as TNT, less in a vacuum). A part breaks at a quarter of the pressure KSA lets it survive
in a crash. A tank that breaks explodes with its own fuel, so a blast can set off the next one.

Tested on an 86-part rocket, for the first blast: 10 kg breaks nothing, 100 kg breaks 17 parts, 10,000 kg breaks 24, a full tank
breaks 60 and takes the whole vehicle. Still open: how strong it should feel (the menu has a slider), and whether kittens on foot
should be hurt by a blast too.

## Optimisation

The poison check took about 0.05 ms in a busy scene and 0.005 ms when idle in v0.2.2, so it is not a problem today.
Measure again with `ksa_perf` whenever something is added to it. The next places to look are the danger zone drawing (it
only runs while the zones are shown) and the number of particles in the green explosion.

## Must be true for 1.0

- Every engine, tank failure, explosion and death tested in game on the current KSA version.
- Old saves and craft from v0.3 onwards still load.
- README, changelog, Borea description and forum post match what the mod does.
- `tools/data-check` finds no problems. It checks the data files without starting the game, also that no part from an earlier
  release has gone missing.
- The test bridge is a switch in the menu now (For testing). It is still on by default; decide whether 1.0 ships with it off.
