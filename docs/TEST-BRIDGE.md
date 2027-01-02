# The test bridge

PentARA has a small bridge that lets something outside the game drive it: an AI agent such as Claude Code, or you
from a terminal. It exists to find bugs and slow spots in the mod without flying every test by hand. The design
follows [KSArmory](https://github.com/LaurensDeV/KSArmory)'s bridge.

## How it works

```
Claude Code ──MCP──▶ tools/pentara-mcp/server.py ──files──▶ Documents\PentARA\bridge\in\<id>.json
                                                 ◀─files── Documents\PentARA\bridge\out\<id>.json ◀── the mod, in game
```

- **The mod side** is `ORI Code/ORIMod.Bridge.cs`. Every frame (in menus too, and with the interface hidden) it looks
  at `bridge\in` about ten times a second, runs the oldest command, and writes the answer to `bridge\out`.
- **Files, not a network port.** Nothing on the network can reach the game through it. With no command files it only
  checks whether a folder exists, a few times a second.
- **The other side** is `tools/pentara-mcp/server.py`: Python's standard library only, no packages to install. It
  is an MCP server (registered in `.mcp.json`) and also a command-line tool.
- Game calls that only the bridge needs (pause, speed, saves, screenshots, key presses) are made **by name at run
  time** (`ORI Code/KsaReflect.cs`). After a KSA update that renames one, that one command answers with what is
  missing, and the rest of the mod still builds and runs.
- Writes to a vehicle's controls (stage, throttle, engine keys) are applied in a Harmony prefix on
  `Vehicle.PrepareWorker`. KSArmory found that this is the only moment such a write is not overwritten.

**Switching it off:** PentARA menu, System, Test bridge. Restart the game after changing it.

## Setting it up

1. Build and install the mod as in the README (the bridge is part of `PentARA.dll`).
2. Install **Python 3.9 or newer** on the PC that runs the game (or in WSL on it).
3. Optional: set `PENTARA_LAUNCH` to the command that starts the game (usually the full path to `StarMap.exe`) so
   the agent can start it with `ksa_launch`. Otherwise start the game yourself.
4. Check that it answers, with the game running:

   ```
   python tools/pentara-mcp/server.py cli status
   ```

5. **Claude Code on the same PC** picks up `.mcp.json` when opened in this folder and gets the `ksa_*` tools.
   In WSL, change `"python"` to `"python3"` in `.mcp.json`.
6. **Claude Code in the cloud** cannot see your PC directly. Connect it with Remote Control (Claude desktop app:
   Settings, Claude Code, Remote Control, and share this repository's folder). It then runs the same
   `server.py cli ...` commands on your PC.

## Tools

| Tool | What it does |
| --- | --- |
| `ksa_status` | The flown vehicle, pause and speed, pentaborane vehicles, EVA kittens and doses, clouds, fires about to cook off, timing |
| `ksa_vehicles` | Every vehicle (engines, pentaborane tanks, firing nozzles, throttle, air pressure, distance) and every EVA kitten (dose and its level, vulnerability, lifetime doses, nearest firing nozzle) |
| `ksa_pause`, `ksa_resume`, `ksa_speed` | Time control |
| `ksa_step` | Run the world a set number of simulated seconds, then pause |
| `ksa_saves`, `ksa_load`, `ksa_save` | List, load and write saves |
| `ksa_stage`, `ksa_throttle`, `ksa_engines` | Fly: next stage, throttle to a value, engines on or off |
| `ksa_rupture` | A pentaborane tank fails through the mod's own failure code: vent cloud, ignition in air, cook-off timer. Without the fireball of a real failure |
| `ksa_leak` | A slow leak in a tank (needs `SlowLeaksEnabled`; `kg_s` sets how fast) |
| `ksa_dump` | Start or stop dumping fuel (needs `DumpEnabled`; `on` = false stops). `fuel` is the start of its name, such as `RCS` or `Kerosene`, or `all`; `?` only lists them. Without it: pentaborane. `angle` (radians): which side of the tank |
| `ksa_pop` | The explosion of a single part (the part stays), to check it matches the fuel inside |
| `ksa_menu` | Open or close the mod's settings window, for a picture of it (`flags` = `ui` in `ksa_capture`) From the bridge also `centre`, in the middle of the screen, `scroll`, in pixels, and `search`, as if typed in the search bar |
| `ksa_camera` | Turn the camera round the flown craft (azimuth, elevation, distance) |
| `ksa_explode` | Blow a vehicle up (green explosion and poison cloud) |
| `ksa_cloud` | Place a poison cloud at a vehicle |
| `ksa_dose` | Set an EVA kitten's dose directly |
| `ksa_settings` | Read or change the mod's settings for this session, such as `DryRun`, `Radius` or `CookOffSeconds`. With `keep` it is also saved, as if changed in the menu. The experimental ones are only there in a development version |
| `ksa_fuel` | What an explosion would release (pentaborane and other propellant, per tank), with the raw tank fields |
| `ksa_perf` | How long the poison check takes: average, worst and last, in milliseconds |
| `ksa_log` | The end of `PentARA.log`, optionally filtered |
| `ksa_capture` | Screenshots through the game's own capture, returned as pictures |
| `ksa_launch` | Start the game if it is not running and wait for the bridge (never starts a second one) |

For the jet engines and planes there are bridge commands without a tool of their own. Write them to the bridge as a file, like the tools do:

| Command | What it does |
| --- | --- |
| `swivel` | J6 nozzles: `deg` (0 back to 98), `hold`, `climb` (m/s), `level`, `keys` (holds steering keys down, -1 lets go). Answers with the balance, the errors and `flaps_left` (roll, pitch, yaw: 1 = all flaps still there) |
| `attitude` | Autopilot to a `pitch` and `heading`, in degrees |
| `press` | A key through the game's own keyboard path: `key` and `do` (`tap`, `press`, `release`), or `scroll` for the mouse wheel. `ask` with the name of a key setting waits for a new key, like its button in the menu |
| `wheels` | Load, spring and brakes of every wheel; `brake` sets them |
| `leak` | A pentaborane tank starts to leak: `part` (a piece of its name) or `lowest` (the lowest tank), `kg_s`, `angle` (radians: which side of the tank). `ksa_status` counts the `sprays` |
| `lookat` | Points the camera at an engine nozzle: `nozzle`, `metres`, `back`. With `stay` the camera stays where it is now, also when the craft is gone. `off` lets go |
| `engine` | Numbers of every engine: thrust, spool, air, speed, height |
| `breakpart` | Breaks the parts that have `part` in their name, the way a crash does |
| `incident` | What the incident report says: the `strip`, all `lines`, what was `lost`, the `tips`, and whether it is `on_screen`. `details` (true or false) unfolds or folds it, `close` closes it |
| `wear` | Starts used, heat, minutes burned and thrust left of every pentaborane engine (needs `EngineWearEnabled` or `OverheatEnabled`); `heat`, `burned` and `starts` set them |

From a terminal, drop the `ksa_` and pass the arguments as JSON:

```
python tools/pentara-mcp/server.py cli load "{\"save\": \"Pad test\"}"
python tools/pentara-mcp/server.py cli settings "{\"name\": \"DryRun\", \"value\": true}"
python tools/pentara-mcp/server.py cli rupture
python tools/pentara-mcp/server.py cli step "{\"seconds\": 8}"
python tools/pentara-mcp/server.py cli capture "{\"label\": \"cookoff\"}"
```

Pictures from the command line are written to `tools/pentara-mcp/last/`. That folder is emptied on every call, so
copy out anything you want to keep.

## A good first test session

A save with a pentaborane rocket on the pad and a kitten on EVA nearby makes most of the mod testable. The mod has no
engine of its own until Verdure arrives in v0.3, so until then use any engine that burns the pentaborane + oxygen
reaction:

1. `ksa_settings` with `DryRun = true`, so no kitten is really lost while testing.
2. `ksa_engines` on, `ksa_throttle` 1, `ksa_step` 5: the kitten's dose should rise in `ksa_vehicles`, faster closer in.
3. `ksa_rupture`, then `ksa_step` 8: a vent cloud, a green fire, and the vehicle cooking off after `CookOffSeconds`.
4. `ksa_perf` before and after, to see what a busy scene costs.

## Still to check in game

- **The poison check with the interface hidden (F2).** It now runs from the after-frame hook, so it should keep going.
  Test: dose a kitten, hide the interface, wait, and compare.

## Safety

- Only commands written to `Documents\PentARA\bridge\in` are run, and only while the game is running. Commands
  more than a minute old are deleted unread when the game starts.
- To turn the bridge off completely, set `BridgeEnabled = false` at the top of `ORI Code/ORIMod.Bridge.cs` and
  rebuild.

Do not minimise the game while testing: KSA itself crashes when its window has no size (seen in 2026.12.7.6067). Leave it
behind other windows instead.
