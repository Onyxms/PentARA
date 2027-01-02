#!/usr/bin/env python3
"""An MCP server that lets an agent (such as Claude Code) play KSA through PentARA's test bridge.

The mod reads commands from <Documents>/PentARA/bridge/in and answers in .../out ("ORI Code/ORIMod.Bridge.cs").
This turns that folder into tools: status, pause, step, load a save, stage, throttle, rupture a tank, explode a
vehicle, place a poison cloud, change the mod's settings, time the poison check, and take screenshots, which come
back as pictures.

Standard library only, so any Python 3.9+ runs it: MCP is JSON-RPC over stdin and stdout, one message a line.
Runs on Windows, and in WSL beside a Windows game.

    python tools/pentara-mcp/server.py                         # serve MCP on stdio (.mcp.json does this)
    python tools/pentara-mcp/server.py cli status              # one tool from a terminal
    python tools/pentara-mcp/server.py cli step "{\\"seconds\\": 5}"
    python tools/pentara-mcp/server.py cli capture "{\\"label\\": \\"plume\\"}"

Settings (environment variables, all optional):
    PENTARA_BRIDGE   the bridge folder, if not <Documents>/PentARA/bridge
    PENTARA_LAUNCH   the command that starts the game (for example the full path to StarMap.exe), for ksa_launch

docs/TEST-BRIDGE.md explains every tool.
"""

from __future__ import annotations

import base64
import json
import os
import shlex
import shutil
import subprocess
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
PROTOCOL_VERSION = "2025-06-18"


# ------------------------------------------------------------------ where the game's files are

def is_wsl() -> bool:
    try:
        return "microsoft" in Path("/proc/version").read_text().lower()
    except OSError:
        return False


def from_windows(path: str) -> Path:
    """A path the game wrote (C:\\...) as this side reads it."""
    if os.name != "nt" and len(path) > 2 and path[1] == ":" and path[2] in "\\/":
        return Path(f"/mnt/{path[0].lower()}/" + path[3:].replace("\\", "/"))
    return Path(path)


_documents: Path | None = None


def documents() -> Path:
    """The folder .NET calls MyDocuments, which is where the mod writes (OneDrive may have moved it)."""
    global _documents
    if _documents is not None:
        return _documents

    found: Path | None = None
    if os.name == "nt":
        import ctypes
        buf = ctypes.create_unicode_buffer(260)
        if ctypes.windll.shell32.SHGetFolderPathW(None, 5, None, 0, buf) == 0:   # CSIDL_PERSONAL
            found = Path(buf.value)
    elif is_wsl():
        try:
            out = subprocess.run(["powershell.exe", "-NoProfile", "-Command",
                                  "[Environment]::GetFolderPath('MyDocuments')"],
                                 capture_output=True, text=True, timeout=30).stdout.strip()
            if out:
                found = from_windows(out)
        except (OSError, subprocess.TimeoutExpired):
            pass
    _documents = found or Path.home() / "Documents"
    return _documents


def bridge() -> Path:
    override = os.environ.get("PENTARA_BRIDGE")
    return from_windows(override) if override else documents() / "PentARA" / "bridge"


def log_file() -> Path:
    return documents() / "PentARA.log"


# ------------------------------------------------------------------ talking to the mod

class Refused(Exception):
    pass


def send(cmd: str, timeout: float = 30.0, **args) -> dict:
    """One command to the mod, and its reply's data. Raises Refused with the mod's own reason."""
    inbox, outbox = bridge() / "in", bridge() / "out"
    inbox.mkdir(parents=True, exist_ok=True)
    ident = str(time.time_ns())
    body = {"id": ident, "cmd": cmd, **{k: v for k, v in args.items() if v is not None}}

    # written aside and renamed, so the mod never reads half a command
    part = inbox / f"{ident}.json.part"
    part.write_text(json.dumps(body), encoding="utf-8")
    part.replace(inbox / f"{ident}.json")

    reply_path = outbox / f"{ident}.json"
    deadline = time.time() + timeout
    while time.time() < deadline:
        if reply_path.exists():
            try:
                reply = json.loads(reply_path.read_text(encoding="utf-8"))
            except (json.JSONDecodeError, OSError):
                time.sleep(0.05)
                continue
            reply_path.unlink(missing_ok=True)
            if not reply.get("ok"):
                raise Refused(reply.get("error") or "refused")
            return reply.get("data") or {}
        time.sleep(0.05)

    (inbox / f"{ident}.json").unlink(missing_ok=True)
    raise Refused(f"no reply to '{cmd}' in {timeout:.0f} s. Is the game running, with a PentARA build that has the "
                  f"bridge? (bridge folder: {bridge()})")


def game_running() -> bool | None:
    """True or False from the task list on Windows or WSL; None where that cannot be asked."""
    if os.name != "nt" and not is_wsl():
        return None
    try:
        out = subprocess.run(["tasklist.exe"], capture_output=True, text=True, timeout=15).stdout.lower()
    except (OSError, subprocess.TimeoutExpired):
        return None
    return "starmap.exe" in out or "kittenspaceagency" in out or "ksa.exe" in out


def tail(path: Path, lines: int) -> str:
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            text = f.read().splitlines()[-lines:]
    except OSError as e:
        return f"({path}: {e.strerror})"
    return "\n".join(text)


# ------------------------------------------------------------------ tools

def t_status(a):
    return send("status")


def t_vehicles(a):
    return send("vehicles")


def t_pause(a):
    return send("pause")


def t_resume(a):
    return send("resume")


def t_speed(a):
    return send("speed", x=a.get("x", 1))


def t_step(a):
    seconds = float(a.get("seconds", 1))
    speed = float(a.get("speed", 1))
    return send("step", timeout=seconds / max(speed, 0.01) * 20 + 40, seconds=seconds, speed=speed)


def t_load(a):
    return send("load", timeout=120, save=a.get("save"))


def t_save(a):
    return send("save", name=a.get("name"))


def t_saves(a):
    return send("saves")


def t_stage(a):
    return send("stage", vehicle=a.get("vehicle"))


def t_throttle(a):
    return send("throttle", vehicle=a.get("vehicle"), value=a.get("value", 1))


def t_engines(a):
    return send("engines", vehicle=a.get("vehicle"), on=a.get("on", True))


def t_explode(a):
    return send("explode", vehicle=a.get("vehicle"))


def t_rupture(a):
    return send("rupture", vehicle=a.get("vehicle"))


def t_leak(a):
    return send("leak", vehicle=a.get("vehicle"), kg_s=a.get("kg_s"))


def t_dump(a):
    return send("dump", vehicle=a.get("vehicle"), on=a.get("on", True), fuel=a.get("fuel"), angle=a.get("angle"))


def t_pop(a):
    return send("pop", vehicle=a.get("vehicle"), part=a.get("part"), explosion=a.get("explosion"))


def t_menu(a):
    return send("menu", open=a.get("open", True))


def t_camera(a):
    return send("camera", Azimuth=a.get("azimuth"), Elevation=a.get("elevation"), DistancePower=a.get("distance_power"))


def t_cloud(a):
    return send("cloud", vehicle=a.get("vehicle"), radius_m=a.get("radius_m"), seconds=a.get("seconds"),
                strength=a.get("strength"))


def t_dose(a):
    return send("dose", kitten=a.get("kitten"), value=a.get("value"))


def t_settings(a):
    return send("settings", name=a.get("name"), value=a.get("value"), keep=a.get("keep", False))


def t_fuel(a):
    return send("fuel", vehicle=a.get("vehicle"))


def t_perf(a):
    return send("perf", reset=a.get("reset", False))


def t_log(a):
    lines = int(a.get("lines", 60))
    text = tail(log_file(), lines)
    contains = a.get("contains")
    if contains:
        text = "\n".join(l for l in text.splitlines() if contains.lower() in l.lower())
    return {"file": str(log_file()), "text": text}


def t_capture(a):
    frames = int(a.get("frames", 1))
    data = send("capture", timeout=20 * frames + 20, label=a.get("label", "shot"), frames=frames,
                every_frames=a.get("every_frames"), flags=a.get("flags"))
    images = [from_windows(f) for f in data.get("files", [])]
    return {"_images": images, **data}


def t_launch(a):
    try:
        send("status", timeout=3)
        return {"note": "a game is already running with the bridge; using it"}
    except Refused:
        pass
    if game_running():
        raise Refused("KSA is running but the bridge does not answer: it may still be loading, or this PentARA "
                      "build has no bridge. Try ksa_status again in a minute.")

    command = os.environ.get("PENTARA_LAUNCH")
    if not command:
        raise Refused("set PENTARA_LAUNCH to the command that starts the game (for example the full path to "
                      "StarMap.exe), or start the game yourself and call ksa_status")
    parts = shlex.split(command, posix=os.name != "nt")
    exe = Path(parts[0].strip('"'))
    with open(HERE / "launch.log", "w") as out:
        flags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0) | getattr(subprocess, "DETACHED_PROCESS", 0)
        subprocess.Popen(parts, cwd=str(exe.parent) if exe.parent != Path("") else None, stdout=out,
                         stderr=subprocess.STDOUT, creationflags=flags if os.name == "nt" else 0,
                         start_new_session=os.name != "nt")

    deadline = time.time() + float(a.get("wait_s", 240))
    while time.time() < deadline:
        try:
            send("status", timeout=5)
            break
        except Refused:
            time.sleep(3)
    else:
        raise Refused("the game never answered on the bridge. It may be waiting on a dialog (StarMap's mod "
                      f"list, a crash report) or still loading.\n--- PentARA.log ---\n{tail(log_file(), 20)}")

    result = {"note": "launched"}
    if a.get("save"):
        result["load"] = send("load", timeout=120, save=a["save"])
    return result


def _vehicle(desc="The vehicle's id (from ksa_status or ksa_vehicles). Leave out for the one being flown."):
    return {"vehicle": {"type": "string", "description": desc}}


TOOLS = {
    "ksa_status": (t_status, "What is going on: the flown vehicle, pause and speed, pentaborane vehicles, EVA kittens "
                   "and their doses, poison clouds, fires about to cook off, and how long the poison check takes. "
                   "Call this first.", {}),
    "ksa_vehicles": (t_vehicles, "Every vehicle (engines, pentaborane tanks, firing nozzles, throttle, air pressure, "
                     "distance) and every EVA kitten (dose, tolerance, distance to the nearest firing pentaborane "
                     "nozzle).", {}),
    "ksa_pause": (t_pause, "Pause the world.", {}),
    "ksa_resume": (t_resume, "Run the world at normal speed.", {}),
    "ksa_speed": (t_speed, "Set the simulation speed (1 = normal, 0 = paused, below 1 = slow motion).",
                  {"x": {"type": "number"}}),
    "ksa_step": (t_step, "Run the world for this many simulated seconds, then pause it. The safest way to watch "
                 "something happen.", {"seconds": {"type": "number"},
                                       "speed": {"type": "number", "description": "Speed while stepping (default 1)."}}),
    "ksa_load": (t_load, "Load a save by name (ksa_saves lists them) and wait for the craft to appear.",
                 {"save": {"type": "string"}}),
    "ksa_save": (t_save, "Save the game under this name.", {"name": {"type": "string"}}),
    "ksa_saves": (t_saves, "List the saves, newest first.", {}),
    "ksa_stage": (t_stage, "Fire the next stage, as the space bar does.", _vehicle()),
    "ksa_throttle": (t_throttle, "Move the main throttle to a value from 0 to 1 (at the game's own rate).",
                     {**_vehicle(), "value": {"type": "number"}}),
    "ksa_engines": (t_engines, "Switch every engine on a vehicle on or off (the Active box and the main engine key).",
                    {**_vehicle(), "on": {"type": "boolean"}}),
    "ksa_explode": (t_explode, "Blow a vehicle up (the same call the cook-off uses). Tests the green explosion and "
                    "the poison cloud.", _vehicle()),
    "ksa_rupture": (t_rupture, "Make a vehicle's first pentaborane tank fail through the mod's own failure code: "
                    "vent cloud, ignition in air, cook-off timer, tank emptied. The part stays attached.", _vehicle()),
    "ksa_leak": (t_leak, "Start a slow leak in a pentaborane tank. Needs SlowLeaksEnabled.",
                 {**_vehicle(), "kg_s": {"type": "number", "description": "Kilograms per second (default: empty in SlowLeakMinutes)."}}),
    "ksa_dump": (t_dump, "Start or stop dumping fuel. Needs DumpEnabled. Without fuel: pentaborane.",
                 {**_vehicle(), "on": {"type": "boolean"}, "fuel": {"type": "string", "description": "Start of its name, such as RCS or Kerosene, or all. ? only lists them."},
                  "angle": {"type": "number", "description": "Which side of the tank, in radians."}}),
    "ksa_pop": (t_pop, "Show the explosion of one part (the part stays), to check that it matches the fuel inside. "
                "Leave part out to list the parts.",
                {**_vehicle(), "part": {"type": "string", "description": "Text in the part's id."},
                 "explosion": {"type": "string", "description": "Stock explosion id (default PopSmallExplosion)."}}),
    "ksa_menu": (t_menu, "Open or close the mod's settings window, for a screenshot of it.",
                 {"open": {"type": "boolean"}}),
    "ksa_camera": (t_camera, "Turn the orbit camera round the flown craft. Anything left out stays as it is.",
                   {"azimuth": {"type": "number"}, "elevation": {"type": "number"},
                    "distance_power": {"type": "number", "description": "Distance as a multiple of the craft's size."}}),
    "ksa_cloud": (t_cloud, "Place a poison cloud at a vehicle, to test the poisoning.",
                  {**_vehicle(), "radius_m": {"type": "number"}, "seconds": {"type": "number"},
                   "strength": {"type": "number", "description": "0 to 1 (default 1)"}}),
    "ksa_dose": (t_dose, "Set an EVA kitten's dose directly, 0 to 1 (1 kills it at the next check unless DryRun).",
                 {"kitten": {"type": "string"}, "value": {"type": "number"}}),
    "ksa_settings": (t_settings, "Read the mod's settings, or change one for this session (name and value). "
                     "DryRun=true stops kittens from actually being removed.",
                     {"name": {"type": "string"}, "value": {"description": "A number, or true/false."},
                      "keep": {"type": "boolean", "description": "Also save it, as if changed in the menu."}}),
    "ksa_fuel": (t_fuel, "What an explosion of a vehicle would release: pentaborane and other propellant, per tank, "
                 "with the raw tank entries the masses were read from. For the fuel-aware explosions work.", _vehicle()),
    "ksa_perf": (t_perf, "How long the poison check takes (average, worst, last), optionally starting a new "
                 "measurement.", {"reset": {"type": "boolean"}}),
    "ksa_log": (t_log, "The end of PentARA.log, optionally only lines containing some text.",
                {"lines": {"type": "integer"}, "contains": {"type": "string"}}),
    "ksa_capture": (t_capture, "Take screenshots through the game's own capture and return them as pictures.",
                    {"label": {"type": "string"}, "frames": {"type": "integer"},
                     "every_frames": {"type": "integer", "description": "Frames between pictures (default 10)."},
                     "flags": {"type": "string", "description": "Passed to the game's screenshot command as is."}}),
    "ksa_launch": (t_launch, "Start the game with PENTARA_LAUNCH if it is not running, wait for the bridge, and "
                   "optionally load a save. Never starts a second game.",
                   {"save": {"type": "string"}, "wait_s": {"type": "number"}}),
}


def run_tool(name: str, args: dict) -> tuple[list[dict], bool]:
    """MCP content for one tool call, and whether it is an error."""
    if name not in TOOLS:
        return [{"type": "text", "text": f"no tool {name}"}], True
    try:
        result = TOOLS[name][0](args or {})
    except Refused as e:
        return [{"type": "text", "text": f"refused: {e}"}], True
    except Exception as e:  # noqa: BLE001 -- any failure goes back to the agent as text
        return [{"type": "text", "text": f"{type(e).__name__}: {e}"}], True

    images = result.pop("_images", []) if isinstance(result, dict) else []
    content = [{"type": "text", "text": json.dumps(result, indent=1, default=str)}]
    for image in images:
        try:
            content.append({"type": "image", "mimeType": "image/png",
                            "data": base64.b64encode(Path(image).read_bytes()).decode()})
        except OSError as e:
            content.append({"type": "text", "text": f"could not read {image}: {e}"})
    return content, False


# ------------------------------------------------------------------ MCP over stdio

def serve() -> None:
    def reply(msg_id, result=None, error=None):
        out = {"jsonrpc": "2.0", "id": msg_id}
        if error is not None:
            out["error"] = error
        else:
            out["result"] = result
        sys.stdout.write(json.dumps(out) + "\n")
        sys.stdout.flush()

    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            msg = json.loads(line)
        except json.JSONDecodeError:
            continue
        method, msg_id, params = msg.get("method"), msg.get("id"), msg.get("params") or {}
        if msg_id is None:
            continue   # a notification, such as notifications/initialized

        if method == "initialize":
            reply(msg_id, {"protocolVersion": params.get("protocolVersion", PROTOCOL_VERSION),
                           "capabilities": {"tools": {}},
                           "serverInfo": {"name": "pentara-ksa", "version": "0.1.0"}})
        elif method == "ping":
            reply(msg_id, {})
        elif method == "tools/list":
            reply(msg_id, {"tools": [{"name": n, "description": d,
                                      "inputSchema": {"type": "object", "properties": p}}
                                     for n, (_, d, p) in TOOLS.items()]})
        elif method == "tools/call":
            content, is_error = run_tool(params.get("name", ""), params.get("arguments") or {})
            reply(msg_id, {"content": content, "isError": is_error})
        else:
            reply(msg_id, error={"code": -32601, "message": f"no method {method}"})


def cli(argv: list[str]) -> int:
    if not argv or argv[0] not in TOOLS and f"ksa_{argv[0]}" not in TOOLS:
        print("tools: " + ", ".join(n.removeprefix("ksa_") for n in TOOLS))
        return 2
    name = argv[0] if argv[0] in TOOLS else f"ksa_{argv[0]}"
    args = json.loads(argv[1]) if len(argv) > 1 else {}
    content, is_error = run_tool(name, args)

    last = HERE / "last"   # pictures an MCP client would be shown inline; emptied on every call
    shutil.rmtree(last, ignore_errors=True)
    for i, c in enumerate(content):
        if c["type"] == "text":
            print(c["text"])
        else:
            last.mkdir(exist_ok=True)
            path = last / f"{i:02d}.png"
            path.write_bytes(base64.b64decode(c["data"]))
            print(f"picture: {path}")
    return 1 if is_error else 0


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "cli":
        sys.exit(cli(sys.argv[2:]))
    serve()
