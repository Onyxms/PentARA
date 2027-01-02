using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Brutal.Numerics;
using HarmonyLib;
using KSA;
using StarMap.API;

namespace PentARA;

// The test bridge: commands from outside the game, read from a folder and answered in another, so an agent (or a
// person with a terminal) can run the game and watch the mod work. tools/pentara-mcp/server.py is the other end.
//
// Files, not a network socket: nothing on the network can reach the game through it, and it needs no
// permission prompts. The idea and the folder protocol follow KSArmory's bridge (github.com/LaurensDeV/KSArmory).
//
//   <Documents>/PentARA/bridge/in/<id>.json    {"id": "...", "cmd": "status", ...arguments}
//   <Documents>/PentARA/bridge/out/<id>.json   {"id": "...", "cmd": "status", "ok": true, "error": null, "data": {...}}
//
// One command at a time, oldest first. A command that needs frames (step, load, capture) holds the queue until it
// answers. Game calls that are not needed by the rest of the mod go through KsaReflect, so a KSA update that
// renames one breaks only that command.
public partial class Mod
{
    // false = the bridge never looks at its folder. A setting in the mod menu; the part that flies the vehicle needs a restart.
    private static bool BridgeEnabled = true;
    private const double BridgePollSeconds = 0.1;     // how often the inbox is looked at
    private const double ThrottleTolerance = 0.02;

    private static readonly string BridgeRoot =
        TestHome != null ? Path.Combine(TestHome, "bridge") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ModName, "bridge");
    private static string Inbox => Path.Combine(BridgeRoot, "in");
    private static string Outbox => Path.Combine(BridgeRoot, "out");

    private static readonly JsonSerializerOptions BridgeJson = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,   // NaN and infinity instead of a crash
    };

    // The settings in ORIMod.cs the "settings" command may read and change
    private static readonly string[] Tunables =
    {
        nameof(InstantRadius), nameof(Radius), nameof(NearSeconds), nameof(FarSeconds), nameof(RecoverRate),
        nameof(Variation), nameof(DryRun), nameof(LogEveryExplosion), nameof(CloudMinMassKg), nameof(CloudBaseRadius), nameof(CloudScale),
        nameof(CloudMaxRadius), nameof(CloudSeconds), nameof(CloudKillSeconds), nameof(LeakRadius),
        nameof(LeakSeconds), nameof(LeakStrength), nameof(DrainTanks), nameof(IgnitionEnabled),
        nameof(IgnitionMinPressurePa), nameof(CookOffSeconds), nameof(TankFireballMinKg), nameof(FuelAwareExplosions),
        nameof(ContaminationEnabled), nameof(ContaminationHours), nameof(ContaminationKillSeconds), nameof(ContaminationRadiusScale),
        nameof(ExposureWarnings), nameof(CriticalWarnings), nameof(DeathMessages), nameof(WarningDose), nameof(CriticalDose), nameof(SuitProtectionEnabled), nameof(SuitProtection),
        nameof(LifetimeExposureEnabled), nameof(LifetimeEffect), nameof(DirectionalExhaust), nameof(ExhaustReach),
        nameof(ExhaustSideReach), nameof(ExhaustConeDegrees), nameof(SpecialDeathMessages), nameof(ShowExposureRadius), nameof(ZoneColors), nameof(GuideSeen), nameof(SetupDone), nameof(SmellJokes), nameof(ExposureSound), nameof(CriticalSound), nameof(SoundVolume),
        nameof(ShowExposurePanel), nameof(IncidentReport), nameof(ClearOldDebris), nameof(DebrisMinutes), nameof(BlastEnabled), nameof(BlastHurtsKittens), nameof(BlastStrength), nameof(DeadlyFireballs), nameof(ShowEditorZones), nameof(BridgeEnabled),
        nameof(SlowLeaksEnabled), nameof(SlowLeakMinutes), nameof(SlowLeakFireSeconds), nameof(SlowLeakRepairSeconds), nameof(RepairReach), nameof(SlowLeakChance), nameof(HardLandingSpeed),
        nameof(DumpEnabled), nameof(DumpSeconds), nameof(DumpSafeSpeed), nameof(DumpFireSeconds), nameof(ContaminationTrails), nameof(TrailHeight), nameof(ShowContaminatedGround),
        nameof(ExposureLevelsMatter), nameof(LifetimeFadeDays), nameof(TankWindowX), nameof(TankWindowY), nameof(ExposureWindowX), nameof(ExposureWindowY),
        nameof(ElectricityEnabled), nameof(EngineWatts), nameof(IgniterWatts),
    };

    private double _bridgePoll;
    private bool _bridgeCleaned;
    private BridgeRequest? _current;
    private Func<double, double, BridgeReply?>? _running;   // a command that takes frames, asked each frame until it answers
    private readonly PerfStats _perf = new();                  // the poison check
    private static readonly PerfStats _perfDraw = new();       // the windows and danger zones, per frame
    private static readonly PerfStats _perfExplosion = new();  // what the explosion patches add to each explosion

    private sealed record BridgeReply(bool Ok, string? Error, Dictionary<string, object?> Data);

    private static BridgeReply Done(Dictionary<string, object?>? data = null) => new(true, null, data ?? new());
    private static BridgeReply Failed(string why) => new(false, why, new());

    // ---------------------------------------------------------------- frame loop

    // Runs every frame, in menus and with the interface hidden. StarMap takes one method per hook, so the poison
    // check (ORIMod.cs) is called from here too.
    [StarMapAfterOnFrame]
    public void OnAfterFrame(double playerTime, double dtPlayer)
    {
        HazardUpdate(dtPlayer);
        SettingsUpdate(dtPlayer);
        if (!BridgeEnabled) return;
        try
        {
            BridgeUpdate(dtPlayer);
        }
        catch (Exception e)
        {
            if (_current != null) Answer(_current, Failed($"threw: {e.GetType().Name}: {e.Message}"));
            else Log($"bridge: {e.Message}");
        }
    }

    private void BridgeUpdate(double dtPlayer)
    {
        if (_running != null && _current != null)
        {
            var reply = _running(dtPlayer, SimStepSeconds(dtPlayer));
            if (reply != null) Answer(_current, reply);
            return;
        }

        _bridgePoll += dtPlayer;
        if (_bridgePoll < BridgePollSeconds) return;
        _bridgePoll = 0;

        if (!Directory.Exists(Inbox)) return;

        // Commands left over from an earlier session are not run in this one
        if (!_bridgeCleaned)
        {
            _bridgeCleaned = true;
            foreach (var old in Directory.GetFiles(Inbox, "*.json"))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromSeconds(60)) File.Delete(old);
        }

        var files = Directory.GetFiles(Inbox, "*.json");
        if (files.Length == 0) return;
        Array.Sort(files, StringComparer.Ordinal);
        var next = files[0];

        var text = File.ReadAllText(next);
        File.Delete(next);

        if (!BridgeRequest.TryParse(text, out var request, out var trouble))
        {
            Log($"bridge: refused {Path.GetFileName(next)}: {trouble}");
            return;
        }
        Start(request!);
    }

    private void Start(BridgeRequest command)
    {
        _current = command;
        Log($"bridge: {command.Name} ({command.Id})");

        BridgeReply? now = command.Name switch
        {
            "status" => Status(),
            "vehicles" => Vehicles(),
            "pause" => SetSpeed(0, out var whyPause) ? Done(SpeedData()) : Failed($"the game would not pause: {whyPause}"),
            "resume" => SetSpeed(1, out var whyResume) ? Done(SpeedData()) : Failed($"the game would not resume: {whyResume}"),
            "speed" => SetSpeed(command.Number("x", 1), out var whySpeed) ? Done(SpeedData()) : Failed($"speed refused: {whySpeed}"),
            "step" => BeginStep(command),
            "load" => BeginLoad(command),
            "save" => SaveGame(command),
            "saves" => Saves(),
            "capture" => BeginCapture(command),
            "stage" => Stage(command),
            "throttle" => Throttle(command),
            "engines" => Engines(command),
            "explode" => Explode(command),
            "rupture" => Rupture(command),
            "incident" => IncidentReply(command),
            "leak" => Leak(command),
            "dump" => DumpCommand(command),
            "power" => VehicleNamed(command.String("vehicle")) is { } pv ? Done(new() { ["vehicle"] = pv.Id, ["engines"] = PowerOf(pv) }) : Failed("no such vehicle (and none being flown)"),
            "pop" => Pop(command),
            "cloud" => PlaceCloud(command),
            "dose" => SetDose(command),
            "settings" => Settings(command),
            "fuel" => Fuel(command),
            "perf" => Perf(command),
            "menu" => Menu(command),
            "camera" => MoveCamera(command),
            "lookat" => LookAt(command),
            "gimbal" => Gimbals(command),
            "engine" => EngineNumbers(command),
            "breakpart" => BreakPart(command),
            "attitude" => Attitude(command),
            "key" => Key(command),
            _ => Failed($"no command '{command.Name}'"),
        };

        if (now != null) Answer(command, now);
    }

    private void Answer(BridgeRequest command, BridgeReply reply)
    {
        _running = null;
        _current = null;

        Directory.CreateDirectory(Outbox);
        var body = new Dictionary<string, object?>
        {
            ["id"] = command.Id,
            ["cmd"] = command.Name,
            ["ok"] = reply.Ok,
            ["error"] = reply.Error,
            ["data"] = reply.Data,
        };

        // written aside and then moved, so the other end never reads half a reply
        var final = Path.Combine(Outbox, command.Id + ".json");
        var partial = final + ".part";
        File.WriteAllText(partial, JsonSerializer.Serialize(body, BridgeJson));
        File.Move(partial, final, overwrite: true);

        if (!reply.Ok) Log($"bridge: {command.Name} ({command.Id}) failed: {reply.Error}");
    }

    // ---------------------------------------------------------------- the game, through reflection

    private static Vehicle? Controlled()
    {
        try { return KsaReflect.GetStatic("Program", "ControlledVehicle") as Vehicle; }
        catch { return null; }
    }

    private static bool? IsPaused()
    {
        try { return KsaReflect.CallStatic("Universe", "IsPaused") as bool?; }
        catch { return null; }
    }

    private static double Speed()
    {
        try { return KsaReflect.Number(KsaReflect.GetStatic("Universe", "SimulationSpeed")); }
        catch { return double.NaN; }
    }

    private static bool SetSpeed(double speed) => SetSpeed(speed, out _);

    private static bool SetSpeed(double speed, out string why)
    {
        why = "";
        if (!double.IsFinite(speed) || speed < 0) { why = "the speed must be 0 or more"; return false; }
        try
        {
            var simSpeed = Activator.CreateInstance(KsaReflect.GameType("SimSpeed"), speed);
            KsaReflect.CallStatic("Universe", "SetSimulationSpeed", simSpeed);
            return true;
        }
        catch (Exception e)
        {
            why = Inner(e).Message;
            Log($"bridge: could not set the speed: {why}");
            return false;
        }
    }

    private static Dictionary<string, object?> SpeedData() => new() { ["paused"] = IsPaused(), ["speed"] = Speed() };

    // Simulated seconds the last frame advanced: the game's own figure, or the frame time times the speed
    private static double SimStepSeconds(double dtPlayer)
    {
        try
        {
            var step = KsaReflect.CallStatic("Universe", "GetLastSimStep");
            var seconds = KsaReflect.Number(step == null ? null : KsaReflect.Get(step, "DeltaTime"));
            if (double.IsFinite(seconds)) return Math.Max(seconds, 0);
        }
        catch { }
        var speed = Speed();
        return double.IsFinite(speed) ? dtPlayer * speed : 0;
    }

    private static Exception Inner(Exception e) => e is TargetInvocationException { InnerException: { } inner } ? inner : e;

    // Every vehicle and EVA kitten in the system, in one pass
    private static void Census(List<Vehicle> vehicles, List<KittenEva> kittens)
    {
        vehicles.Clear();
        kittens.Clear();
        var system = Universe.CurrentSystem;
        if (system == null) return;
        foreach (var a in system.All.UnsafeAsList())
        {
            if (a is KittenEva k) kittens.Add(k);
            else if (a is Vehicle v) vehicles.Add(v);
        }
    }

    private readonly List<Vehicle> _bridgeVehicles = new();
    private readonly List<KittenEva> _bridgeKittens = new();

    // A vehicle by its id, or the one being flown when none is named
    private Vehicle? VehicleNamed(string id)
    {
        if (string.IsNullOrEmpty(id)) return Controlled();
        Census(_bridgeVehicles, _bridgeKittens);
        foreach (var v in _bridgeVehicles) if (v.Id == id) return v;
        foreach (var k in _bridgeKittens) if (k.Id == id) return (object)k as Vehicle;
        return null;
    }

    // Where a vehicle's pentaborane nozzles are and which way they blow, firing or not (used by the poison check and the
    // danger zones too). Nozzles of engines that burn something else are not toxic, even on the same rocket.
    private static void PentaboraneNozzles(Vehicle v, bool firing, List<ToxicNozzle> into)
    {
        var origin = v.GetPositionEcl();
        var height = double.NaN;        // over the ground, only looked at when the zone follows the plume
        var up = double3.Zero;
        foreach (var m in v.Parts.RocketNozzles.ModulesAndAllStates)
        {
            if (m.State.ThrustFraction > 0 != firing || !IsPentaboraneReaction(m.Module.Core?.Reaction)) continue;
            var locAsmb = v.PosAsmbToBody(m.State.ThrustLocationVehicleAsmb);
            var offset = double3.Unpack(in locAsmb, 0).Transform(v.Body2Cce);
            var exhaust = m.State.FxExhaustDirectionVehicleAsmb;
            var way = double3.Unpack(in exhaust, 0).Transform(v.Asmb2Cce);
            var splash = 0.0;
            if (DirectionalExhaust && v.Parent is Celestial ground)
            {
                if (double.IsNaN(height)) { height = v.GetRadarAltitude(); up = origin - ground.GetPositionEcl(); up /= Math.Max(up.Length(), 1); }
                splash = SplashAt(height + double3.Dot(offset, up), -double3.Dot(way, up));
            }
            into.Add(new ToxicNozzle(origin + offset, way, Engine: m.Module.Parent?.FullPart, Splash: splash));
        }
    }

    private static double Round(double x, int digits = 2) => double.IsFinite(x) ? Math.Round(x, digits) : x;

    // ---------------------------------------------------------------- commands: looking

    private BridgeReply Status()
    {
        Census(_bridgeVehicles, _bridgeKittens);
        var controlled = Controlled();

        var clouds = new List<object?>();
        foreach (var c in _clouds)
        {
            double? distance = null;
            if (controlled != null && ReferenceEquals(controlled.Parent, c.Parent))
            {
                var at = c.PosCcf.Transform(c.Parent.GetCcf2Cci());
                distance = Round((controlled.GetPositionCci() - at).Length(), 1);
            }
            clouds.Add(new Dictionary<string, object?>
            {
                ["radius_m"] = Round(c.Radius, 1),
                ["age_s"] = Round(c.Age, 1),
                ["life_s"] = Round(c.Life, 1),
                ["strength"] = Round(c.Peak * (1 - c.Age / c.Life), 3),
                ["distance_from_controlled_m"] = distance,
            });
        }

        var burning = new Dictionary<string, object?>();
        var now = Universe.CurrentSystem != null ? Universe.GetElapsedSeconds() : 0;
        lock (_burning)
            foreach (var kv in _burning)
                burning[kv.Key] = Round(CookOffSeconds - (now - kv.Value), 1);

        var doses = new Dictionary<string, object?>();
        foreach (var kv in _exposure) doses[kv.Key] = Round(kv.Value, 3);

        return Done(new()
        {
            ["mod_version"] = Version,
            ["dry_run"] = DryRun,
            ["in_flight"] = Universe.CurrentSystem != null,
            ["controlled"] = controlled?.Id,
            ["paused"] = IsPaused(),
            ["speed"] = Speed(),
            ["vehicles"] = _bridgeVehicles.Count,
            ["eva_kittens"] = _bridgeKittens.Select(k => k.Id).ToList(),
            ["pentaborane_vehicles"] = _pentaVehicles.ToList(),
            ["clouds"] = clouds,
            ["clouds_queued"] = _newClouds.Count,
            ["contaminated_sites"] = SiteReport(controlled),
            ["mod_menu"] = _menuAdded,
            ["leaks"] = LeakList(),
            ["sprays"] = _sprays.Count,
            ["dumping"] = _dumps.Where(d => !d.Vehicle.IsDisposed).Select(d => (object?)d.Vehicle.Id).ToList(),
            ["burning_seconds_to_cook_off"] = burning,
            ["doses"] = doses,
            ["kittens_being_removed"] = _pending.ToList(),
            ["check_idle"] = _idle,
            ["perf"] = _perf.Report(),
            ["control_hook"] = _controlHookInstalled,
        });
    }

    private static List<object?> SiteReport(Vehicle? controlled)
    {
        var now = Universe.CurrentSystem != null ? Universe.GetElapsedSeconds() : 0;
        lock (_sites)
            return _sites.Select(s => (object?)new Dictionary<string, object?>
            {
                ["body"] = s.Parent.Id,
                ["radius_m"] = Round(s.Radius, 1),
                ["age_h"] = Round((now - s.Born) / 3600, 2),
                ["strength"] = Round(s.Strength(now), 3),
                ["distance_from_controlled_m"] = controlled != null && ReferenceEquals(controlled.Parent, s.Parent)
                    ? Round((controlled.GetPositionCci() - s.PosCcf.Transform(s.Parent.GetCcf2Cci())).Length(), 1) : null,
            }).ToList();
    }

    private BridgeReply Vehicles()
    {
        Census(_bridgeVehicles, _bridgeKittens);
        var controlled = Controlled();
        var origin = controlled?.GetPositionEcl();
        var nozzles = new List<ToxicNozzle>();
        var list = new List<object?>();

        foreach (var v in _bridgeVehicles)
        {
            var engines = 0;
            var active = 0;
            var penta = 0;
            var reactions = new List<string?>();
            foreach (var e in v.Parts.Modules.Get<EngineController>())
            {
                engines++;
                if (e.IsActive) active++;
                if (BurnsPentaborane(e)) penta++;
                foreach (var rocket in e.Rockets)
                    foreach (var core in rocket.Cores) reactions.Add(core.Reaction?.Id);
            }
            var tanks = 0;
            foreach (var t in v.Parts.Modules.Get<Tank>()) if (HoldsPentaborane(v, t)) tanks++;

            var mine = new List<ToxicNozzle>();
            PentaboraneNozzles(v, true, mine);
            nozzles.AddRange(mine);

            double throttle;
            try { throttle = v.GetManualThrottle(); }
            catch { throttle = double.NaN; }

            double pressure;
            try { pressure = v.PhysicsEnvironment.AtmosphericPressure; }
            catch { pressure = double.NaN; }

            list.Add(new Dictionary<string, object?>
            {
                ["id"] = v.Id,
                ["controlled"] = ReferenceEquals(v, controlled),
                ["pentaborane"] = VehicleHasPentaborane(v),
                ["engines"] = engines,
                ["engines_active"] = active,
                ["pentaborane_engines"] = penta,
                ["engine_reactions"] = reactions,
                ["pentaborane_tanks"] = tanks,
                ["firing_pentaborane_nozzles"] = mine.Count,
                ["throttle"] = Round(throttle, 3),
                ["air_pressure_pa"] = Round(pressure, 0),
                ["distance_from_controlled_m"] = origin is { } o ? Round((v.GetPositionEcl() - o).Length(), 1) : null,
                ["burning"] = BurningNow(v.Id),
            });
        }

        var kittens = new List<object?>();
        foreach (var k in _bridgeKittens)
        {
            var pos = k.GetPositionEcl();
            var nearest = double.PositiveInfinity;
            foreach (var n in nozzles) nearest = Math.Min(nearest, (pos - n.Position).Length());
            _exposure.TryGetValue(k.Id, out var dose);
            kittens.Add(new Dictionary<string, object?>
            {
                ["id"] = k.Id,
                ["dose"] = Round(dose, 3),
                ["level"] = LevelOf(dose).ToString(),
                ["vulnerability"] = Round(Vulnerability(k.Id), 3),
                ["lifetime_doses"] = Round(_lifetime.TryGetValue(k.Id, out var past) ? past : 0, 3),
                ["nearest_firing_nozzle_m"] = double.IsFinite(nearest) ? Round(nearest, 1) : null,
                ["distance_from_controlled_m"] = origin is { } o ? Round((pos - o).Length(), 1) : null,
                ["being_removed"] = _pending.Contains(k.Id),
            });
        }

        return Done(new() { ["vehicles"] = list, ["eva_kittens"] = kittens });
    }

    private static bool BurningNow(string id)
    {
        lock (_burning) return _burning.ContainsKey(id);
    }

    // Opens or closes the mod's settings window, for a screenshot of it
    private BridgeReply Menu(BridgeRequest command)
    {
        if (command.String("preset") is { Length: > 0 } wanted)
        {
            if (Presets.FirstOrDefault(p => p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is not { } preset) return Failed($"no preset '{wanted}'");
            ApplyPreset(preset);
        }
        _menuOpen = command.Flag("open", true);
        _menuCentre = command.Flag("centre", false);
        if (command.String("search") is { } search) SearchMenu(search);
        if (command.String("page") is { Length: > 0 } page) ShowPage(page, command.String("option"));
        _menuScroll = (float)command.Number("scroll", -1);
        return Done(new() { ["open"] = _menuOpen, ["in_mods_menu"] = _menuAdded, ["interface_failed"] = _guiErrors >= MaxGuiErrors });
    }

    // The orbit camera round the craft being followed: angles in radians, DistancePower on the game's own zoom scale. Anything left out stays as it is.
    private static BridgeReply MoveCamera(BridgeRequest command)
    {
        try
        {
            var viewport = KsaReflect.GetStatic("Program", "MainViewport") ?? throw new InvalidOperationException("no viewport");
            var orbit = KsaReflect.Get(viewport, "OrbitController") ?? throw new InvalidOperationException("no orbit camera");
            var data = new Dictionary<string, object?>();
            foreach (var target in new[] { KsaReflect.Get(orbit, "View"), orbit })
            {
                if (target == null) continue;
                foreach (var name in new[] { "Azimuth", "Elevation", "DistancePower" })
                {
                    FieldInfo? field = null;
                    for (var t = target.GetType(); t != null && field == null; t = t.BaseType)
                        field = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (field == null) continue;
                    var value = command.Number(name, double.NaN);
                    if (!double.IsNaN(value)) field.SetValue(target, value);
                    data[name] = field.GetValue(target);
                }
            }
            data["distance"] = KsaReflect.Number(KsaReflect.Get(orbit, "LastDistance"));
            return Done(data);
        }
        catch (Exception e) { return Failed($"the camera is not reachable: {Inner(e).Message}"); }
    }

    private BridgeReply Perf(BridgeRequest command)
    {
        var report = _perf.Report();
        report["drawing"] = _perfDraw.Report();
        report["explosions"] = _perfExplosion.Report();
        report["managed_mb"] = new Dictionary<string, object?> { ["in_use"] = GC.GetTotalMemory(command.Flag("collect", false)) / 1048576, ["reserved"] = GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576 };
        if (command.Flag("reset", false)) { _perf.Reset(); _perfDraw.Reset(); _perfExplosion.Reset(); }
        return Done(report);
    }

    private static BridgeReply Settings(BridgeRequest command)
    {
        var all = typeof(Mod).GetFields(BindingFlags.NonPublic | BindingFlags.Static)
                             .Where(f => IsSetting(f.Name))
                             .ToDictionary(f => f.Name);

        var name = command.String("name");
        if (name.Length > 0)
        {
            if (!all.TryGetValue(name, out var field)) return Failed($"no setting '{name}' (try: {string.Join(", ", Tunables.Where(IsSetting))})");
            if (command.TryRaw("value", out var value))
            {
                try
                {
                    object parsed = field.FieldType == typeof(bool) ? value.GetBoolean() : value.GetDouble();
                    field.SetValue(null, parsed);
                    if (command.Flag("keep", false)) SettingChanged(name);   // as if changed in the menu: saved for the next session
                    Log($"bridge: setting {name} = {parsed}");
                }
                catch (Exception e) { return Failed($"{name} needs a {field.FieldType.Name}: {e.Message}"); }
            }
        }

        var data = new Dictionary<string, object?>();
        foreach (var n in Tunables) if (all.TryGetValue(n, out var f)) data[n] = f.GetValue(null);
        return Done(data);
    }

    // What an explosion of this vehicle (or one part) would release, and the raw tank entries it was read from
    private BridgeReply Fuel(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");

        var tanks = new List<object?>();
        var parts = v.Parts.Parts;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            foreach (var tank in part.Modules.Get<Tank>())
            {
                var entries = new List<object?>();
                foreach (var mole in tank.Moles) entries.Add(DescribeMole(v, mole));
                tanks.Add(new Dictionary<string, object?>
                {
                    ["part"] = part.Id,
                    ["mix"] = MeasureFuel(v, part).ToString(),
                    ["entries"] = entries,
                });
            }
        }

        var whole = MeasureFuel(v, null);
        return Done(new()
        {
            ["vehicle"] = v.Id,
            ["whole_vehicle"] = whole.ToString(),
            ["pentaborane_share"] = Round(whole.PentaShare, 3),
            ["counted_as_pentaborane_vehicle"] = IsPentaVehicle(v),
            ["tanks"] = tanks,
        });
    }

    // ---------------------------------------------------------------- commands: time and saves

    // Runs the world this many simulated seconds and pauses it again
    private BridgeReply? BeginStep(BridgeRequest command)
    {
        var seconds = command.Number("seconds", 1);
        var speed = command.Number("speed", 1);
        if (!(seconds > 0) || !double.IsFinite(seconds) || !(speed > 0)) return Failed("seconds and speed must be positive");
        if (seconds / speed > 3600) return Failed("that takes more than an hour; use a higher speed");
        if (!SetSpeed(speed, out var why)) return Failed($"the world would not start: {why}");

        var advanced = 0.0;
        var waited = 0.0;
        _running = (dtPlayer, dtSim) =>
        {
            waited += dtPlayer;
            advanced += dtSim;
            if (advanced >= seconds)
            {
                SetSpeed(0);
                return Done(new() { ["advanced_s"] = Round(advanced, 3), ["took_s"] = Round(waited, 2) });
            }
            if (waited <= seconds / speed * 20 + 30) return null;
            SetSpeed(0);
            return Failed($"only {advanced:F2} s passed");
        };
        return null;
    }

    private BridgeReply? BeginLoad(BridgeRequest command)
    {
        if (Program.IsEditorOpen) return Failed("the vehicle editor is open; close it or launch first");   // the game refuses, and the reply would never come
        var save = command.String("save");
        if (save.Length == 0) return Failed("load needs a save (the 'saves' command lists them)");
        try
        {
            // the game only logs an error for a save it cannot find, and the old world would pass for the new one
            if (KsaReflect.GetStatic("GameSaves", "SaveFolderPath") is string folder && Directory.Exists(folder) && !Directory.Exists(Path.Combine(folder, save)))
                return Failed($"no save '{save}' (the 'saves' command lists them)");
        }
        catch { }   // not there in this version of the game: just try
        try
        {
            // a save folder that was copied in while the game runs is not on its list yet
            if (KsaReflect.CallStatic("GameSaves", "Find", save) == null) KsaReflect.CallStatic("GameSaves", "Refresh");
        }
        catch { }

        try { KsaReflect.CallStatic("GameSaves", "LoadSaveGame", save); }
        catch (Exception e) { return Failed($"could not load '{save}': {Inner(e).Message}"); }

        var waited = 0.0;
        _running = (dtPlayer, _) =>
        {
            waited += dtPlayer;
            // a few seconds past the craft appearing, for the world to settle round it
            if (waited > 3 && Controlled() is { } craft) return Done(new() { ["controlled"] = craft.Id, ["paused"] = IsPaused() });
            return waited > 90 ? Failed("no craft 90 s after loading") : null;
        };
        return null;
    }

    private static BridgeReply SaveGame(BridgeRequest command)
    {
        var name = command.String("name");
        if (name.Length == 0) return Failed("a save needs a name");
        try { KsaReflect.CallStatic("GameSaves", "MakeUncompressedSave", name); }
        catch (Exception e) { return Failed($"could not save: {Inner(e).Message}"); }
        return Done(new() { ["name"] = name });
    }

    private static BridgeReply Saves()
    {
        string? folder;
        try { folder = KsaReflect.GetStatic("GameSaves", "SaveFolderPath") as string; }
        catch (Exception e) { return Failed($"could not find the save folder: {Inner(e).Message}"); }
        if (folder == null || !Directory.Exists(folder)) return Failed($"no save folder at '{folder}'");

        var saves = new DirectoryInfo(folder).GetDirectories()
                                             .OrderByDescending(d => d.LastWriteTimeUtc)
                                             .Select(d => (object?)new Dictionary<string, object?>
                                             {
                                                 ["name"] = d.Name,
                                                 ["written"] = d.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                                             })
                                             .ToList();
        return Done(new() { ["folder"] = folder, ["saves"] = saves });
    }

    // ---------------------------------------------------------------- commands: pictures

    // Screenshots through the game's own capture (the F12 / "screenshot" one). It names files to the second, so each is
    // moved into the reply's folder before the next is asked for.
    private BridgeReply? BeginCapture(BridgeRequest command)
    {
        var label = new string(command.String("label", "shot").Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        var frames = Math.Clamp((int)command.Number("frames", 1), 1, 60);
        var everyFrames = Math.Max((int)command.Number("every_frames", 10), 1);
        var flags = command.String("flags");   // passed to the game as is, such as "ui" to include the interface

        object? capture;
        string shots;
        try
        {
            var program = KsaReflect.GetStatic("Program", "Instance") ?? throw new InvalidOperationException("no Program.Instance");
            capture = KsaReflect.Get(program, "_screenshotCapture") ?? throw new InvalidOperationException("no screenshot capture yet");
            var documents = KsaReflect.GetStatic("Constants", "DocumentsFolderPath") as string
                            ?? throw new InvalidOperationException("no Constants.DocumentsFolderPath");
            shots = Path.Combine(documents, "exports", "screenshots");
        }
        catch (Exception e) { return Failed($"screenshots are not reachable: {Inner(e).Message}"); }

        var folder = Path.Combine(Outbox, command.Id);
        Directory.CreateDirectory(folder);

        var taken = new List<object?>();
        var index = 0;
        var waiting = false;
        var sinceFrames = everyFrames;   // the first picture is asked for straight away
        var waited = 0.0;
        var askedAt = DateTime.UtcNow;

        _running = (dtPlayer, _) =>
        {
            if (!waiting)
            {
                if (++sinceFrames < everyFrames) return null;
                askedAt = DateTime.UtcNow.AddSeconds(-0.5);
                try { KsaReflect.Call(capture!, "Request", 1, flags); }
                catch (Exception e) { return Failed($"the game would not take a screenshot: {Inner(e).Message}"); }
                waiting = true;
                waited = 0;
                return null;
            }

            waited += dtPlayer;
            if (waited > 15) return Failed($"screenshot {index} never arrived in {shots}");

            var file = Directory.Exists(shots)
                ? new DirectoryInfo(shots).GetFiles("ksa_*.png")
                                          .Where(f => f.LastWriteTimeUtc >= askedAt && f.Length > 0)
                                          .OrderByDescending(f => f.LastWriteTimeUtc)
                                          .FirstOrDefault()?.FullName
                : null;
            if (file == null) return null;

            var target = Path.Combine(folder, $"{index:D2}-{label}.png");
            try { File.Move(file, target, overwrite: true); }
            catch (IOException) { return null; }   // still being written: try again next frame

            taken.Add(target);
            index++;
            waiting = false;
            sinceFrames = 0;
            return index >= frames ? Done(new() { ["folder"] = folder, ["files"] = taken, ["paused"] = IsPaused() }) : null;
        };
        return null;
    }

    // ---------------------------------------------------------------- commands: flying

    // Writes to a vehicle's controls only last when made just before the game prepares that vehicle's physics worker
    // (KSArmory found this the hard way), so these are queued and applied in a prefix on Vehicle.PrepareWorker.
    private static readonly object _controlLock = new();
    private static readonly HashSet<Vehicle> _stageQueue = new();
    private static readonly Dictionary<Vehicle, (double Want, long Until)> _throttleQueue = new();
    private static readonly Dictionary<Vehicle, string> _pressQueue = new();     // a key to press this window
    private static readonly Dictionary<Vehicle, string> _releaseQueue = new();   // and to let go of in the next
    private static volatile bool _controlPending;
    private static bool _controlHookInstalled;

    private static void InstallBridgePatch(Harmony harmony)
    {
        if (!BridgeEnabled) return;
        try
        {
            var original = AccessTools.Method(typeof(Vehicle), "PrepareWorker");
            if (original == null) { Log("could not find Vehicle.PrepareWorker: bridge controls are applied directly"); return; }
            var prefix = typeof(Mod).GetMethod(nameof(BeforePrepareWorker), BindingFlags.NonPublic | BindingFlags.Static);
            harmony.Patch(original, prefix: new HarmonyMethod(prefix));
            _controlHookInstalled = true;
            Log("bridge control patch installed");
        }
        catch (Exception e) { Log($"bridge control patch failed: {e}"); }
    }

    private static void BeforePrepareWorker(Vehicle __instance)
    {
        if (!_controlPending) return;   // the usual case, and the only cost when nothing is queued
        try
        {
            lock (_controlLock) ApplyControls(__instance);
        }
        catch (Exception e) { Log($"bridge control error: {Inner(e).Message}"); }
    }

    // With the control patch missing, the queued controls are applied from the bridge's own frame hook instead.
    private static void ApplyControlsDirectly(Vehicle v)
    {
        if (_controlHookInstalled) return;
        try
        {
            lock (_controlLock) ApplyControls(v);
        }
        catch (Exception e) { Log($"bridge control error: {Inner(e).Message}"); }
    }

    private static void ApplyControls(Vehicle v)
    {
        if (_releaseQueue.Remove(v, out var release)) KsaReflect.Press(v, release, false);
        if (_pressQueue.Remove(v, out var press))
        {
            KsaReflect.Press(v, press, true);
            _releaseQueue[v] = press;
        }

        if (_stageQueue.Remove(v))
        {
            v.Parts.SequenceList.ActivateNextSequence(v);
            Log($"bridge: staged {v.Id}");
        }

        if (_throttleQueue.TryGetValue(v, out var t))
        {
            var have = v.GetManualThrottle();
            var up = have < t.Want - ThrottleTolerance;
            var down = have > t.Want + ThrottleTolerance;
            var expired = Environment.TickCount64 > t.Until;
            KsaReflect.Press(v, "MainEngineThrottleUp", up && !expired);
            KsaReflect.Press(v, "MainEngineThrottleDown", down && !expired);
            if ((!up && !down) || expired) _throttleQueue.Remove(v);
        }

        _controlPending = _stageQueue.Count > 0 || _throttleQueue.Count > 0 || _pressQueue.Count > 0 || _releaseQueue.Count > 0;
    }

    private void Queue(Action write, Vehicle v)
    {
        lock (_controlLock)
        {
            write();
            _controlPending = true;
        }
        ApplyControlsDirectly(v);
    }

    private BridgeReply Stage(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        Queue(() => _stageQueue.Add(v), v);
        return Done(new() { ["vehicle"] = v.Id, ["applied"] = _controlHookInstalled ? "next physics frame" : "now" });
    }

    private BridgeReply Throttle(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        var want = Math.Clamp(command.Number("value", 1), 0, 1);
        Queue(() => _throttleQueue[v] = (want, Environment.TickCount64 + 30000), v);
        return Done(new() { ["vehicle"] = v.Id, ["throttle_wanted"] = want, ["note"] = "the throttle moves at the game's own rate" });
    }

    private BridgeReply Engines(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        var on = command.Flag("on", true);

        // the part's Active box on every engine, then the main engine key, as a player would
        var engines = v.Parts.Modules.Get<EngineController>();
        for (var i = 0; i < engines.Length; i++) engines[i].SetIsActive(v, on);   // by index, as KSArmory does: works for a struct too
        var switched = engines.Length;
        Queue(() => _pressQueue[v] = on ? "MainEngineStartup" : "MainEngineShutdown", v);
        return Done(new() { ["vehicle"] = v.Id, ["engines"] = switched, ["on"] = on });
    }

    // ---------------------------------------------------------------- commands: making things go wrong

    private BridgeReply Explode(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        if (_explodeDeferred == null) return Failed("the game's Universe.Explode(string, string) was not found");
        _explodeDeferred.Invoke(null, new object?[] { v.Id, null });   // the same call the cook-off uses
        return Done(new() { ["vehicle"] = v.Id, ["pentaborane"] = VehicleHasPentaborane(v) });
    }

    // The explosion the game shows when one part is destroyed, on a part whose id contains the given text. Only the
    // explosion: the part itself stays. Without a match it lists the parts.
    private BridgeReply Pop(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        var wanted = command.String("part");
        var effect = command.String("explosion", "PopSmallExplosion");
        var parts = v.Parts.Parts;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (wanted.Length == 0 || !part.Id.Contains(wanted, StringComparison.OrdinalIgnoreCase)) continue;
            var before = MeasureFuel(v, part);
            SpawnEffect(effect, v, part);
            return Done(new() { ["vehicle"] = v.Id, ["part"] = part.Id, ["explosion"] = effect, ["held"] = before.ToString() });
        }
        var ids = new List<string>();
        for (var i = 0; i < parts.Length; i++) ids.Add(parts[i].Id);
        return Failed($"no part with '{wanted}' in its id; parts: {string.Join(", ", ids)}");
    }

    // A pentaborane tank failing, through the same code a real failure runs (the part stays attached)
    private BridgeReply Rupture(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");

        var parts = v.Parts.Parts;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            foreach (var tank in part.Modules.Get<Tank>())
            {
                if (!HoldsPentaborane(v, tank)) continue;
                var pressure = v.PhysicsEnvironment.AtmosphericPressure;
                PentaTankFailed(v, part);
                DrainPart(v, part);
                return Done(new()
                {
                    ["vehicle"] = v.Id,
                    ["part"] = part.Id,
                    ["air_pressure_pa"] = Round(pressure, 0),
                    ["outside_air"] = v.GetOutsideAir().ToString(),
                    ["ignites"] = IgnitionEnabled && CanIgnite(v),
                });
            }
        }
        return Failed($"{v.Id} has no tank holding pentaborane");
    }

    private static List<object?> LeakList()
    {
        lock (_leaks)
            return _leaks.Where(l => l.Part.Tree?.OwningVehicle != null).Select(l => (object?)new Dictionary<string, object?>
            {
                ["spray"] = SprayOf(l),
                ["vehicle"] = l.Part.Tree!.OwningVehicle!.Id, ["part"] = l.Part.Id, ["kg"] = Round(PentaboraneIn(l.Part.Tree.OwningVehicle, l.Part), 1),
                ["kg_per_s"] = Round(l.KgPerSecond, 2), ["fire_in_s"] = Round(l.FireAfter - l.InAir, 1), ["sealed"] = Round(l.Repair / SlowLeakRepairSeconds, 2),
            }).ToList();
    }

    private BridgeReply Leak(BridgeRequest command)
    {
        if (!SlowLeaksEnabled) return Failed("slow leaks are switched off (SlowLeaksEnabled)");
        _sprayAngle = command.Number("angle", double.NaN);
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        if (command.Flag("lowest", false)) return LowestTank(v) is { } low && StartLeak(v, low, command.Number("kg_s", 0), "test bridge") ? Done(new() { ["vehicle"] = v.Id, ["part"] = low.Id }) : Failed("the lowest tank cannot leak");
        var parts = v.Parts.Parts;
        for (var i = 0; i < parts.Length; i++)
            if (StartLeak(v, parts[i], command.Number("kg_s", 0), "test bridge")) return Done(new() { ["vehicle"] = v.Id, ["part"] = parts[i].Id });
        return Failed($"{v.Id} has no other tank holding pentaborane");
    }

    private BridgeReply DumpCommand(BridgeRequest command)
    {
        if (!DumpEnabled) return Failed("dumping is switched off (DumpEnabled)");
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        if (command.Number("angle", double.NaN) is var angle && double.IsFinite(angle)) _sprayAngle = angle;
        // "fuel": the start of its name or its key, such as "RCS" or "Kerosene", or "all". Without it: the boron fuels
        var supplies = SuppliesOf(v);
        var fuel = command.String("fuel") ?? "";
        var picked = supplies.Where(s => fuel == "all" || (fuel == "" ? s.Boron : s.Key.StartsWith(fuel, StringComparison.OrdinalIgnoreCase) || s.Name.StartsWith(fuel, StringComparison.OrdinalIgnoreCase))).ToList();
        if (picked.Count == 0 && fuel != "?") return Failed(fuel == "" ? $"{v.Id} holds no pentaborane" : $"{v.Id} holds no {fuel}, only {string.Join(", ", supplies.Select(s => s.Name))}");
        foreach (var s in picked) SetDump(v, s, command.Flag("on", true));
        return Done(new() { ["vehicle"] = v.Id, ["kg"] = Round(PentaboraneIn(v, null), 1), ["fuels"] = supplies.Select(s => (object?)new Dictionary<string, object?> { ["name"] = s.Name, ["kg"] = Round(s.Kg, 2), ["dumping"] = DumpOf(v, s.Key) != null }).ToList() });
    }

    private BridgeReply PlaceCloud(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle (and none being flown)");
        if (v.Parent is not Celestial) return Failed($"{v.Id} is not near a planet or moon");
        var radius = command.Number("radius_m", 50);
        if (!(radius > 0)) return Failed("radius_m must be more than 0");
        var seconds = command.Number("seconds", CloudSeconds);
        var strength = Math.Clamp(command.Number("strength", 1), 0, 1);
        AddCloud(v, radius, seconds, strength, "placed by the bridge");
        _idle = false;
        return Done(new() { ["vehicle"] = v.Id, ["radius_m"] = radius, ["seconds"] = seconds, ["strength"] = strength });
    }

    // Sets an EVA kitten's dose directly, 0 to 1 (1 = lethal at the next check)
    private BridgeReply SetDose(BridgeRequest command)
    {
        var id = command.String("kitten");
        Census(_bridgeVehicles, _bridgeKittens);
        if (!_bridgeKittens.Any(k => k.Id == id))
            return Failed($"no EVA kitten '{id}' (on EVA now: {string.Join(", ", _bridgeKittens.Select(k => k.Id))})");
        var value = Math.Clamp(command.Number("value", 0.5), 0, 1);
        _exposure[id] = value >= 1 ? 2 : value;   // well past lethal, or it would fade below 1 before the next check
        _idle = false;
        return Done(new() { ["kitten"] = id, ["dose"] = value });
    }

    // ---------------------------------------------------------------- helpers

    // How long the poison check takes, for finding slow spots
    private sealed class PerfStats
    {
        private long _count;
        private double _total, _max, _last;
        private readonly long _since = Environment.TickCount64;
        private long _resetAt = Environment.TickCount64;

        public void Add(double ms)
        {
            _count++;
            _total += ms;
            _last = ms;
            if (ms > _max) _max = ms;
        }

        public void Reset()
        {
            _count = 0;
            _total = _max = _last = 0;
            _resetAt = Environment.TickCount64;
        }

        public Dictionary<string, object?> Report() => new()
        {
            ["checks"] = _count,
            ["check_ms_avg"] = _count > 0 ? Math.Round(_total / _count, 4) : 0,
            ["check_ms_max"] = Math.Round(_max, 4),
            ["check_ms_last"] = Math.Round(_last, 4),
            ["seconds_measured"] = Math.Round((Environment.TickCount64 - _resetAt) / 1000.0, 1),
            ["seconds_since_load"] = Math.Round((Environment.TickCount64 - _since) / 1000.0, 1),
        };
    }

    private sealed class BridgeRequest
    {
        public string Id = "";
        public string Name = "";
        private JsonElement _root;

        public static bool TryParse(string text, out BridgeRequest? request, out string trouble)
        {
            request = null;
            trouble = "";
            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement.Clone();
                if (root.ValueKind != JsonValueKind.Object) { trouble = "not a JSON object"; return false; }

                var id = root.TryGetProperty("id", out var i) ? i.ToString() : "";
                // the id becomes a file name: only letters, digits, - and _
                if (id.Length == 0 || id.Length > 64 || !id.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
                {
                    trouble = "missing or unsafe id";
                    return false;
                }

                request = new BridgeRequest
                {
                    Id = id,
                    Name = root.TryGetProperty("cmd", out var c) ? c.ToString() : "",
                    _root = root,
                };
                return true;
            }
            catch (JsonException e)
            {
                trouble = e.Message;
                return false;
            }
        }

        public bool TryRaw(string name, out JsonElement value) => _root.TryGetProperty(name, out value);

        public string String(string name, string fallback = "")
            => TryRaw(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : fallback;

        public double Number(string name, double fallback)
        {
            if (!TryRaw(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            return v.ValueKind == JsonValueKind.String
                   && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;
        }

        public bool Flag(string name, bool fallback)
        {
            if (!TryRaw(name, out var v)) return fallback;
            return v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => v.GetString() is "true" or "1" or "on" or "yes",
                JsonValueKind.Number => v.GetDouble() != 0,
                _ => fallback,
            };
        }
    }
}
