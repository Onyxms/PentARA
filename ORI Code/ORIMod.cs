using System.Collections.Concurrent;
using System.Reflection;
using Brutal.Numerics;
using HarmonyLib;
using KSA;
using StarMap.API;

namespace OnyxRandomIsh;

[StarMapMod]
public class Mod
{
    // The name players see in the log (PentARA = Pentaborane Advanced Rocketry Applications)
    private const string ModName = "PentARA";

    // The latest release on GitHub. "-dev" means this build has changes that are not in a release yet.
    private const string Version = "0.1.1-dev";

    // ---- settings you choose ----
    private const double InstantRadius = 5;      // metres: a kitten this close to a firing nozzle dies at once
    private const double Radius = 100;           // metres: beyond this distance a kitten is safe
    private const double NearSeconds = 2;        // seconds to kill a kitten just outside the instant zone
    private const double FarSeconds = 15;        // seconds to kill a kitten at the very edge of the radius
    private const double RecoverRate = 0.1;      // fraction of a lethal dose lost per second when safe
    private const double Variation = 0.25;       // 0 = every kitten identical, 0.25 = each kitten is +/-25% tougher or weaker
    private const bool DryRun = false;           // true = only log "WOULD KILL"

    // ---- performance ----
    private const double TickSeconds = 0.25;       // how often the poison check runs while something is going on
    private const double IdleTickSeconds = 1.0;    // how often it runs when there is no pentaborane vehicle, cloud or fire to watch
    private const double DoseLogSeconds = 1.0;     // log each kitten's dose at most this often (0 = every check)
    private const long PentaRecheckMs = 2000;      // how often a vehicle is looked at again for pentaborane in its tanks and engines

    // ---- toxic clouds: released when a pentaborane vehicle or part explodes or ruptures ----
    private const double CloudMinMassKg = 50;      // releases smaller than this are ignored
    private const double CloudBaseRadius = 30;     // metres, for the smallest release
    private const double CloudScale = 1.0;         // extra metres of radius per square root of kg of propellant
    private const double CloudMaxRadius = 600;     // metres, the largest a cloud can get
    private const double CloudSeconds = 60;        // seconds until a cloud has fully dispersed (bigger clouds take longer to thin out)
    private const double CloudKillSeconds = 2;     // seconds to kill a kitten in the heart of a fresh cloud
    private const int MaxClouds = 24;              // safety limit on how many clouds can exist at once

    // ---- venting: a pentaborane tank that fails keeps leaking a smaller, longer-lasting cloud ----
    private const double LeakRadius = 25;          // metres
    private const double LeakSeconds = 90;         // seconds until the leak has stopped
    private const double LeakStrength = 0.6;       // 1 = as deadly as a fresh explosion cloud
    private const bool DrainTanks = true;          // true = a ruptured or exploded pentaborane tank is emptied

    // ---- spontaneous ignition: pentaborane catches fire on contact with air ----
    private const bool IgnitionEnabled = true;     // false = leaks never ignite
    private const double IgnitionMinPressurePa = 1000;   // thinner air than this (very high up, or space) has too little oxygen to ignite
    private const double CookOffSeconds = 6;       // seconds from a tank igniting until the fire spreads through the connected tanks and the vehicle goes up

    public bool ImmediateUnload => false;
    private double _timer;
    private static readonly HashSet<string> _poisoned = new();   // kittens we have queued for removal; used to reword their alert
    private readonly HashSet<string> _pending = new();           // kittens already queued, so we never queue one twice

    // Reused every check instead of being created again each time
    private readonly List<Vehicle> _vehicles = new();
    private readonly List<KittenEva> _kittens = new();
    private readonly List<double3> _sources = new();
    private readonly List<KittenEva> _victims = new();
    private readonly List<string> _due = new();
    private readonly List<string> _stale = new();
    private readonly HashSet<string> _present = new();
    private readonly HashSet<string> _pentaBuild = new();
    private readonly Dictionary<string, long> _lastDoseLog = new();
    private readonly Dictionary<string, PentaInfo> _pentaCache = new();   // what each vehicle carries, looked at every PentaRecheckMs
    private long _tick;
    private bool _idle = true;

    private sealed class PentaInfo
    {
        public bool HasPenta;     // pentaborane in a tank or an engine that burns it
        public bool HasEngine;    // an engine that burns it
        public long Checked;      // when it was last looked at
        public long Seen;         // the last check that saw this vehicle
    }

    private sealed class Cloud
    {
        public Celestial Parent = null!;   // the planet or moon the cloud is sitting on
        public double3 PosCcf;             // position fixed to that body, so the cloud stays put as it rotates
        public double Radius;
        public double Age;
        public double Life;                // seconds until fully dispersed
        public double Peak;                // strength when fresh, 0 to 1
    }
    private static readonly ConcurrentQueue<Cloud> _newClouds = new();   // filled by the explosion patch
    private readonly List<Cloud> _clouds = new();

    // The explosions in OnyxRandomIshExplosions.xml
    private const string GreenExplosionId = "PentARA_Explosion_ConflagrationGreen";
    private const string GreenSmallFireId = "PentARA_SmallFireGreen";   // also the fire when a leak ignites
    private const string GreenPopId = "PentARA_PopSmallExplosionGreen";
    private const string VentExplosionId = "PentARA_TankVent";

    // A delayed explosion can lose track of which vehicle it came from, so remember when a pentaborane vehicle last went up
    private static long _lastPentaDestruction = long.MinValue / 2;   // Environment.TickCount64 at that moment
    private const long RecentMilliseconds = 8000;
    private static readonly Dictionary<string, long> _cloudTimes = new();   // when each vehicle last released a cloud
    private static readonly Dictionary<string, long> _burning = new();      // vehicles on fire: id -> when the fire started

    // The game's own "explode this vehicle at the next safe moment" method. It is not public, so we find it by name.
    private static readonly MethodInfo? _explodeDeferred =
        typeof(Universe).GetMethod("Explode", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
    private static HashSet<string> _pentaVehicles = new();       // ids of vehicles that carry a pentaborane engine

    // The game's own "destroy at the next safe moment" method. It is not public, so we find it by name.
    private static readonly MethodInfo? _destroyDeferred =
        typeof(Universe).GetMethod("Destroy", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string) }, null);
    private readonly Dictionary<string, double> _exposure = new();

    private static readonly string LogPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"{ModName}.log");

    static Mod() => Log($"mod class initialised (v{Version}, DryRun={DryRun})");

    private static readonly object _logLock = new();
    private static StreamWriter? _logWriter;

    private static void Log(string msg)
    {
        var line = $"{ModName}: {msg}";
        Console.WriteLine(line);
        lock (_logLock)
        {
            try
            {
                // opened once and kept open, instead of opening and closing the file for every line
                _logWriter ??= new StreamWriter(new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                _logWriter.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
            }
            catch { }
        }
    }

    // A fixed number per kitten, so the same kitten always has the same tolerance
    private static double Susceptibility(string id)
    {
        var h = 17;
        foreach (var c in id) h = unchecked(h * 31 + c);
        var unit = (h & 0xFFFF) / 65535.0;          // 0 to 1
        return 1.0 + Variation * (unit * 2 - 1);    // 1 +/- Variation
    }

    [StarMapAllModsLoaded]
    public void OnFullyLoaded()
    {
        Log("loaded");
        InstallPatches();
    }

    private static void InstallPatches()
    {
        var harmony = new Harmony("pentara.patches");

        // 1. reword the "killed in action" alert for kittens we have poisoned
        try
        {
            var alertType = typeof(Universe).Assembly.GetType("KSA.TimedAlert");
            var original = alertType?.GetMethod("CreateWarning", new[] { typeof(string), typeof(double) });
            if (original == null) { Log("could not find TimedAlert.CreateWarning"); }
            else
            {
                var prefix = typeof(Mod).GetMethod(nameof(AlertPrefix), BindingFlags.NonPublic | BindingFlags.Static);
                harmony.Patch(original, prefix: new HarmonyMethod(prefix));
                Log("death message patch installed");
            }
        }
        catch (Exception e) { Log($"death message patch failed: {e}"); }

        // 2. swap the big orange explosion for the green one on pentaborane vehicles
        try
        {
            var original = AccessTools.Method(typeof(ExplosionSystem), "SpawnPresetInternal");
            if (original == null) { Log("could not find ExplosionSystem.SpawnPresetInternal"); }
            else
            {
                var prefix = typeof(Mod).GetMethod(nameof(ExplosionPrefix), BindingFlags.NonPublic | BindingFlags.Static);
                harmony.Patch(original, prefix: new HarmonyMethod(prefix));
                Log("green explosion patch installed");
            }
        }
        catch (Exception e) { Log($"green explosion patch failed: {e}"); }

        // 3. remember which vehicles are pentaborane vehicles when their destruction is queued
        try
        {
            var original = AccessTools.Method(typeof(ExplosionSystem), "SpawnForDestruction");
            if (original == null) { Log("could not find ExplosionSystem.SpawnForDestruction"); }
            else
            {
                var prefix = typeof(Mod).GetMethod(nameof(DestructionPrefix), BindingFlags.NonPublic | BindingFlags.Static);
                harmony.Patch(original, prefix: new HarmonyMethod(prefix));
                Log("destruction patch installed");
            }
        }
        catch (Exception e) { Log($"destruction patch failed: {e}"); }

        // 4. a failed pentaborane tank vents a lingering cloud
        try
        {
            var original = AccessTools.Method(typeof(PartFailureEvent), "Apply");
            if (original == null) { Log("could not find PartFailureEvent.Apply"); }
            else
            {
                var prefix = typeof(Mod).GetMethod(nameof(FailurePrefix), BindingFlags.NonPublic | BindingFlags.Static);
                harmony.Patch(original, prefix: new HarmonyMethod(prefix));
                Log("tank vent patch installed");
            }
        }
        catch (Exception e) { Log($"tank vent patch failed: {e}"); }
    }

    // A pentaborane vehicle: known from the last check, or looked at directly (a piece that broke off a moment ago is not in the list yet)
    private static bool IsPentaVehicle(Vehicle v) => _pentaVehicles.Contains(v.Id) || VehicleHasPentaborane(v);

    // The green version of each stock explosion we recolour, or null for effects we leave alone
    private static string? GreenIdFor(string id) => id switch
    {
        "Explosion_Conflagration" => GreenExplosionId,
        "SmallFire" => GreenSmallFireId,
        "PopSmallExplosion" => GreenPopId,
        _ => null,
    };

    // Does this engine burn pentaborane? (In KSA 2026.11.25 an engine holds rockets, and each rocket holds its cores.)
    private static bool BurnsPentaborane(EngineController engine)
    {
        foreach (var rocket in engine.Rockets)
            foreach (var core in rocket.Cores)
                if (core.Reaction?.Id == "Pentaborane") return true;
        return false;
    }

    // Does this tank hold pentaborane?
    private static bool HoldsPentaborane(Tank tank)
    {
        foreach (var mole in tank.Moles)
        {
            var name = mole.SubstancePhase?.Name;
            if (name != null && name.Contains("B5H9")) return true;
        }
        return false;
    }

    // Is this vehicle a pentaborane vehicle? True for a rocket with a pentaborane engine, and also for any
    // piece (like a broken-off tank) that still holds pentaborane
    private static bool VehicleHasPentaborane(Vehicle v)
    {
        foreach (var tank in v.Parts.Modules.Get<Tank>())
            if (HoldsPentaborane(tank)) return true;
        foreach (var engine in v.Parts.Modules.Get<EngineController>())
            if (BurnsPentaborane(engine)) return true;
        return false;
    }

    // Is there still pentaborane in any tank of this vehicle?
    private static bool TanksHoldPentaborane(Vehicle v)
    {
        foreach (var tank in v.Parts.Modules.Get<Tank>())
            if (HoldsPentaborane(tank)) return true;
        return false;
    }

    // A ruptured tank should not still read full: empty its pentaborane
    private static void DrainTank(Vehicle v, Tank tank)
    {
        if (!DrainTanks || !HoldsPentaborane(tank)) return;
        tank.Deplete(v.Parts.Moles);
    }

    private static void DrainPart(Vehicle v, Part? part)
    {
        if (part == null) return;
        foreach (var tank in part.Modules.Get<Tank>()) DrainTank(v, tank);
    }

    private static void DrainVehicle(Vehicle v)
    {
        foreach (var tank in v.Parts.Modules.Get<Tank>()) DrainTank(v, tank);
    }

    // Runs when the game queues the explosion of a destroyed vehicle. The vehicle is still known here; by the time the
    // delayed fireball is spawned, the game may already have forgotten it.
    private static void DestructionPrefix(ref ExplosionContext __0)
    {
        try
        {
            var vehicle = __0.Vehicle;
            if (vehicle == null || !IsPentaVehicle(vehicle)) return;

            _lastPentaDestruction = Environment.TickCount64;
            ReleaseCloud(vehicle, __0.PropellantMassKg);   // measured now, while the tanks are still full
            if (__0.Part != null) DrainPart(vehicle, __0.Part);
            else DrainVehicle(vehicle);
        }
        catch (Exception e) { Log($"destruction patch error: {e}"); }
    }

    // Runs just before the game spawns an explosion. __0 is the explosion id, __1 says what exploded.
    private static void ExplosionPrefix(ref string __0, ref ExplosionContext __1)
    {
        try
        {
            var green = GreenIdFor(__0);
            if (green == null) return;   // not one of the effects we recolour

            var vehicle = __1.Vehicle;
            var penta = vehicle != null && IsPentaVehicle(vehicle);
            if (!penta && Environment.TickCount64 - _lastPentaDestruction > RecentMilliseconds) return;

            if (penta)
            {
                ReleaseCloud(vehicle!, __1.PropellantMassKg);
                if (__1.Part != null) DrainPart(vehicle!, __1.Part);
                else DrainVehicle(vehicle!);
            }
            Log($"green explosion {__0} -> {green}");
            __0 = green;
        }
        catch (Exception e) { Log($"explosion patch error: {e}"); }
    }

    // Any explosion on a pentaborane vehicle (a ruptured tank, a failed part, the whole rocket) leaves a toxic cloud
    private static void ReleaseCloud(Vehicle vehicle, double massKg)
    {
        if (massKg < CloudMinMassKg) return;

        // one explosion can report several times, so release one cloud per vehicle at a time
        var now = Environment.TickCount64;
        lock (_cloudTimes)
        {
            if (_cloudTimes.TryGetValue(vehicle.Id, out var last) && now - last < 1500) return;
            _cloudTimes[vehicle.Id] = now;
        }

        var radius = Math.Min(CloudMaxRadius, CloudBaseRadius + CloudScale * Math.Sqrt(massKg));
        AddCloud(vehicle, radius, CloudSeconds, 1.0, $"explosion, {massKg:F0} kg");
    }

    // Puts a cloud on the ground where the vehicle is
    private static void AddCloud(Vehicle vehicle, double radius, double life, double peak, string what)
    {
        if (_newClouds.Count >= MaxClouds) return;
        if (vehicle.Parent is not Celestial parent) return;

        var posCcf = vehicle.GetPositionCci().Transform(parent.GetCci2Ccf());   // fix it to the ground
        _newClouds.Enqueue(new Cloud { Parent = parent, PosCcf = posCcf, Radius = radius, Life = life, Peak = peak });
        Log($"toxic cloud at {vehicle.Id} ({what}, radius {radius:F0} m, lasts {life:F0} s)");
    }

    // Shows an effect from OnyxRandomIshExplosions.xml at a part, the same way the Explosion Editor's "At Part" test fire does
    private static void SpawnEffect(string effectId, Vehicle vehicle, Part part)
    {
        try
        {
            var ctx = new ExplosionContext
            {
                Vehicle = vehicle,
                Part = part,
                Anchor = default,
                IntensityJ = ExplosionSystem.ReferenceExplosionEnergyJ,
                PropellantMassKg = 0f,
                AmbientPressurePa = 101325f,
                Cause = VehicleDestructionCause.Collision,
            };
            ExplosionSystem.SpawnPreset(effectId, ref ctx);
        }
        catch (Exception e) { Log($"effect error ({effectId}): {e}"); }
    }

    // Runs just before the game applies a part failure (a part breaking off). __instance lists the failed parts.
    private static void FailurePrefix(PartFailureEvent __instance, Vehicle __0)
    {
        try
        {
            if (__instance.DestroyWholeVehicle) return;   // a whole-rocket explosion makes its own cloud
            if (__0 == null) return;

            foreach (var part in __instance.FailedParts)
            {
                var holdsPentaborane = false;
                foreach (var tank in part.Modules.Get<Tank>())
                    if (HoldsPentaborane(tank)) holdsPentaborane = true;
                if (!holdsPentaborane) continue;

                AddCloud(__0, LeakRadius, LeakSeconds, LeakStrength, "tank vent");

                // pentaborane ignites on contact with air: the leak burns, and the fire starts to spread
                var air = __0.PhysicsEnvironment.AtmosphericPressure >= IgnitionMinPressurePa;
                if (IgnitionEnabled && air)
                {
                    SpawnEffect(GreenSmallFireId, __0, part);
                    lock (_burning)
                    {
                        if (!_burning.ContainsKey(__0.Id))
                        {
                            _burning[__0.Id] = Environment.TickCount64;
                            Log($"pentaborane ignites at {__0.Id}; the fire will spread in {CookOffSeconds:F0} s");
                        }
                    }
                }
                SpawnEffect(VentExplosionId, __0, part);   // the vapour and smoke leaving the tank
                DrainPart(__0, part);
            }
        }
        catch (Exception e) { Log($"part failure patch error: {e}"); }
    }

    // Runs just before the game shows an alert. __0 is the alert text.
    private static void AlertPrefix(ref string __0)
    {
        if (__0 == null || !__0.Contains("killed in action")) return;
        foreach (var name in _poisoned)
        {
            if (!__0.Contains(name)) continue;
            __0 = __0.Replace("killed in action", "killed by pentaborane poisoning");
            _poisoned.Remove(name);
            return;
        }
    }

    [StarMapBeforeGui]
    public void OnBeforeUi(double dt)
    {
        try
        {
            _timer += dt;
            if (_timer < (_idle ? IdleTickSeconds : TickSeconds)) return;
            var step = _timer;
            _timer = 0;
            Check(step);
        }
        catch (Exception e) { Log($"{e}"); }
    }

    private void Check(double step)
    {
        var system = Universe.CurrentSystem;
        if (system == null) return;
        var all = system.All.UnsafeAsList();
        var now = Environment.TickCount64;
        _tick++;

        // 1. one pass over everything in the system: kittens on EVA, and every other vehicle
        _vehicles.Clear();
        _kittens.Clear();
        foreach (var a in all)
        {
            if (a is KittenEva k) _kittens.Add(k);
            else if (a is Vehicle v) _vehicles.Add(v);
        }

        // 2. which vehicles carry pentaborane, and where the firing nozzles are
        _sources.Clear();
        _pentaBuild.Clear();
        foreach (var v in _vehicles)
        {
            var info = PentaInfoFor(v, now);
            if (!info.HasPenta) continue;
            _pentaBuild.Add(v.Id);
            if (!info.HasEngine || _kittens.Count == 0) continue;   // nozzle positions only matter when a kitten could be near

            var burning = false;
            foreach (var engine in v.Parts.Modules.Get<EngineController>())
            {
                if (!engine.IsActive) continue;
                if (BurnsPentaborane(engine)) { burning = true; break; }
            }
            if (!burning) continue;

            var origin = v.GetPositionEcl();
            foreach (var m in v.Parts.RocketNozzles.ModulesAndAllStates)
            {
                if (m.State.ThrustFraction <= 0) continue;
                var locAsmb = v.PosAsmbToBody(m.State.ThrustLocationVehicleAsmb);
                var offset = double3.Unpack(ref locAsmb, 0).Transform(v.Body2Cce);
                _sources.Add(origin + offset);
            }
        }
        // the list the explosion patch reads is only replaced when it actually changed
        if (!_pentaVehicles.SetEquals(_pentaBuild)) _pentaVehicles = new HashSet<string>(_pentaBuild);
        if (_tick % 40 == 0) PurgeCaches();

        // clouds: add new ones, age them all, drop the ones that have dispersed
        while (_newClouds.TryDequeue(out var fresh)) _clouds.Add(fresh);
        for (var i = _clouds.Count - 1; i >= 0; i--)
        {
            _clouds[i].Age += step;
            if (_clouds[i].Age >= _clouds[i].Life) _clouds.RemoveAt(i);
        }

        // forget kittens that are gone (boarded a vehicle, or already removed)
        if (_pending.Count > 0 || _exposure.Count > 0)
        {
            _present.Clear();
            foreach (var k in _kittens) _present.Add(k.Id);
            if (_pending.Count > 0)
            {
                _stale.Clear();
                foreach (var n in _pending) if (!_present.Contains(n)) _stale.Add(n);
                foreach (var n in _stale) _pending.Remove(n);
            }
            if (_exposure.Count > 0)
            {
                _stale.Clear();
                foreach (var kv in _exposure) if (!_present.Contains(kv.Key)) _stale.Add(kv.Key);
                foreach (var n in _stale) { _exposure.Remove(n); _lastDoseLog.Remove(n); }
            }
        }

        // 3. each EVA kitten's dose (skipped entirely when nothing can hurt anyone and nobody is recovering)
        _victims.Clear();
        if (_kittens.Count > 0 && (_sources.Count > 0 || _clouds.Count > 0 || _exposure.Count > 0))
        {
            foreach (var kitten in _kittens)
            {
                var id = kitten.Id;
                if (_pending.Contains(id)) continue;    // already queued for removal

                var nearest = double.MaxValue;
                if (_sources.Count > 0)
                {
                    var pos = kitten.GetPositionEcl();
                    foreach (var s in _sources) nearest = Math.Min(nearest, (pos - s).Length());
                }

                // how strongly the nearest toxic cloud reaches this kitten, 0 to 1
                var cloudRate = 0.0;
                if (_clouds.Count > 0)
                {
                    var kittenCci = kitten.GetPositionCci();
                    foreach (var c in _clouds)
                    {
                        if (!ReferenceEquals(kitten.Parent, c.Parent)) continue;
                        var cloudPos = c.PosCcf.Transform(c.Parent.GetCcf2Cci());
                        var d = (kittenCci - cloudPos).Length();
                        if (d >= c.Radius) continue;
                        var strength = c.Peak * (1 - c.Age / c.Life);   // thins out as it disperses
                        cloudRate = Math.Max(cloudRate, strength * (1 - d / c.Radius));
                    }
                }

                // dose: 0 = unharmed, 1 = lethal
                _exposure.TryGetValue(id, out var dose);
                var exposed = false;
                if (nearest <= InstantRadius)
                {
                    dose = 1;   // right next to a nozzle: instant death
                    exposed = true;
                }
                else if (nearest < Radius)
                {
                    // time to kill grows from NearSeconds to FarSeconds across the zone
                    var killTime = NearSeconds + (FarSeconds - NearSeconds) * (nearest - InstantRadius) / (Radius - InstantRadius);
                    dose += step / killTime * Susceptibility(id);
                    exposed = true;
                }
                if (cloudRate > 0)
                {
                    dose += step * cloudRate / CloudKillSeconds * Susceptibility(id);
                    exposed = true;
                }
                if (!exposed) dose = Math.Max(0, dose - RecoverRate * step);

                if (dose > 0)
                {
                    _exposure[id] = dose;
                    LogDose(id, dose, nearest, cloudRate, now);
                }
                else
                {
                    _exposure.Remove(id);        // fully recovered: nothing left to track
                    _lastDoseLog.Remove(id);
                }
                if (dose >= 1) _victims.Add(kitten);
            }
        }

        // 4. fires: after a delay the fire has spread through the connected tanks and the whole vehicle goes up
        _due.Clear();
        lock (_burning)
        {
            if (_burning.Count > 0)
            {
                foreach (var kv in _burning)
                    if (now - kv.Value >= CookOffSeconds * 1000) _due.Add(kv.Key);
                foreach (var id in _due) _burning.Remove(id);
            }
        }
        foreach (var id in _due)
        {
            Vehicle? target = null;
            foreach (var v in _vehicles)
                if (v.Id == id) { target = v; break; }

            if (target == null || !TanksHoldPentaborane(target)) continue;   // already gone, or no fuel left to burn
            Log($"the fire has spread: {id} cooks off");
            if (_explodeDeferred != null) _explodeDeferred.Invoke(null, new object?[] { id, null });   // queued for the game's next safe moment
        }

        // 5. queue the victims for removal (never change the list while looping)
        foreach (var kitten in _victims)
        {
            Log($"{(DryRun ? "WOULD KILL" : "KILLING")} {kitten.Id}");
            _exposure.Remove(kitten.Id);
            _lastDoseLog.Remove(kitten.Id);
            if (DryRun) continue;

            _poisoned.Add(kitten.Id);
            _pending.Add(kitten.Id);
            if (_destroyDeferred != null)
                _destroyDeferred.Invoke(null, new object[] { kitten.Id });   // removed at the game's next safe moment
            else
                Log($"cannot remove {kitten.Id}: the game's removal method was not found");
        }

        // with nothing to watch, the next checks come less often
        bool burningNow;
        lock (_burning) burningNow = _burning.Count > 0;
        _idle = _pentaBuild.Count == 0 && _clouds.Count == 0 && _newClouds.IsEmpty && !burningNow && _exposure.Count == 0 && _pending.Count == 0;
    }

    // What a vehicle carries. Looked at again only every PentaRecheckMs, because tanks and engines rarely change.
    private PentaInfo PentaInfoFor(Vehicle v, long now)
    {
        if (!_pentaCache.TryGetValue(v.Id, out var info))
        {
            info = new PentaInfo { Checked = long.MinValue / 2 };
            _pentaCache[v.Id] = info;
        }
        info.Seen = _tick;
        if (now - info.Checked >= PentaRecheckMs)
        {
            info.Checked = now;
            var engine = false;
            foreach (var e in v.Parts.Modules.Get<EngineController>())
            {
                if (BurnsPentaborane(e)) { engine = true; break; }
            }
            info.HasEngine = engine;
            info.HasPenta = engine || TanksHoldPentaborane(v);
        }
        return info;
    }

    // Drops bookkeeping for vehicles that no longer exist
    private void PurgeCaches()
    {
        _stale.Clear();
        foreach (var kv in _pentaCache) if (kv.Value.Seen != _tick) _stale.Add(kv.Key);
        foreach (var n in _stale) _pentaCache.Remove(n);

        var now = Environment.TickCount64;
        lock (_cloudTimes)
        {
            _stale.Clear();
            foreach (var kv in _cloudTimes) if (now - kv.Value > 60000) _stale.Add(kv.Key);
            foreach (var n in _stale) _cloudTimes.Remove(n);
        }
    }

    // One line per kitten per DoseLogSeconds, and the text is only built when it is going to be written
    private void LogDose(string id, double dose, double nearest, double cloudRate, long now)
    {
        if (DoseLogSeconds > 0 && _lastDoseLog.TryGetValue(id, out var last) && now - last < DoseLogSeconds * 1000) return;
        _lastDoseLog[id] = now;
        var shown = nearest == double.MaxValue ? "none" : $"{nearest:F1} m";
        Log($"{id} dose {dose:P0} (nearest nozzle {shown}, cloud {cloudRate:F2})");
    }
}
