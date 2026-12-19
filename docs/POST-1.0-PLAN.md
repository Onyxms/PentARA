# Plans after 1.0

Features for after the 1.0 release, from Onyx's target list. Nothing here has a version or a date. Several already have a
foundation in the code, marked **started**: those work today as experimental switches in the PentARA menu of development versions, off by default,
so they can be tried and balanced long before 1.0. They can also move earlier if wanted.

| Item | State |
| --- | --- |
| Suit and helmet protection | Started: one protection level for every EVA suit |
| Exposure levels (safe, warning, critical, fatal) | Started: levels, warnings and a panel |
| Lifetime exposure | Started: counted and saved per kitten |
| Directional exhaust danger zone | Started |
| Long-lasting ground contamination | Started for explosions; plume trails not started |
| Tank leaks and ruptures | Failed tanks vent and burn; slow leaks not started |
| More fuel mixtures | Started: the hazards recognise any pentaborane mixture; the mixtures themselves need data |
| Special pentaborane suits and equipment | Not started |
| Career penalty for toxic parts | Waiting for a career mode in KSA |
| Crew doctor role | Waiting for crew roles in KSA |
| Realistic electricity use | Not started |
| Ignition and reusability limits | Not started |
| Overheating in prolonged firing | Not started |
| More engines, tanks and death messages | Ongoing |
| KSArmory addon | Not started |
| Telemetry addon | Not started |

## Exposure and protection

**Suits.** Every kitten on EVA in KSA wears a suit and helmet, so "if the kitten wears a helmet" is always true today. The
foundation is therefore one number: the share of the poison a suit keeps out. If KSA lets kittens take the helmet off, it
can become two numbers.

**Pentaborane suits** would be a better number for chosen kittens. This needs a way to pick the suit: an item in the
vehicle's storage is the most natural one, since KSA already has EVA cargo.

**Lifetime exposure.** Each dose adds to a running total per kitten, kept with the save. The foundation makes later doses
stronger. Alternatives worth trying: a kitten is grounded above a limit, or recovers slowly between missions.

**Doctor role.** When KSA has crew roles: a doctor nearby speeds up recovery, and can save a kitten in the critical level.

## Contamination

Explosions near the ground already leave a site that is worst at ground zero and fades over time (24 game hours by
default). Still to do:

- **Plume trails:** a low, slow rocket should leave a strip of poisoned ground. Many small sites would be slow, so store
  them as line segments with a width.
- **Something to see:** tinted ground or a faint haze, so players are not killed by something invisible.
- **Cleaning it up:** rain, or a decontamination part.

## More fuel mixtures

| Mixture | Why |
| --- | --- |
| Pentaborane + fluorine | Extremely high performance, and even more toxic |
| Pentaborane + nitrogen tetroxide | Storable and hypergolic: no ignition limits, good for long missions |
| Pentaborane + hydrogen peroxide | Storable, denser, less toxic oxidiser |

KSA needs a table for each one: chamber temperature, gamma and molar mass over a range of pressures and mixture ratios,
like the one in `OnyxRandomIshReactions.xml`. **These must come from a real chemistry program (NASA CEA), not from
guesses.** Fluorine and peroxide also need adding as substances; nitrogen tetroxide is already in the game.

The hazards need no changes: any reaction containing pentaborane counts as toxic. Fluorine would deserve a stronger
poison than the others.

## Leaks

Today a tank fails completely. A **slow leak** would lose fuel over minutes, leave a small cloud that follows the vehicle,
and could be noticed and dealt with before it ignites. It needs a cause (a hard landing, heat, age) and a repair.

## Engine realism

- **Electricity:** pumps, valves and ignition draw power; more for larger engines.
- **Ignition limits:** pentaborane and oxygen need an igniter, so a limited number of starts is realistic. Boron deposits
  are a good reason for a short life.
- **Overheating:** long burns build up boron oxide and heat. Efficiency drops first, then the engine fails.

Make each of these a switch. They add realism, but also things that can go wrong on a long flight.

## Addons

Separate mods that need PentARA, so nobody has to install the other mod to use this one.

- **KSArmory:** pentaborane gas bombs, pentaborane missiles, a pentaborane detector. The detector could simply read the
  clouds and sites PentARA already tracks.
- **Telemetry:** a green pentaborane layout, toxicity levels, and warnings for tank ruptures and high exposure.

Both need PentARA to share its data with other mods: clouds, sites and doses, read-only. StarMap has a service for mods to
offer things to each other, which looks like the right way. **Build that first;** it makes both addons small.

## Open questions

- Which started items should move forward into a version before 1.0?
- Should contamination, suits and lifetime exposure be on by default once balanced, or stay a choice?
