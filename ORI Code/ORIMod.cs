using System.Collections.Concurrent;
using System.Reflection;
using Brutal.Numerics;
using HarmonyLib;
using KSA;
using StarMap.API;

namespace PentARA;

[StarMapMod]
public partial class Mod
{
    // The name players see in the log (PentARA = Pentaborane Advanced Rocketry Applications)
    private const string ModName = "PentARA";

    // The release this build belongs to. "-preview" until it is released.
#if !DEV
    private const string Version = "0.5.0";
#else
    private const string Version = "0.5.0-dev";   // built with -p:Dev=true: has the experimental options
#endif

    // ---- settings you choose ----
    // Static rather than const so the test bridge can change them in a running game (see ORIMod.Bridge.cs).
    // Changes made that way last until the game closes.
    private static double InstantRadius = 5;      // metres: a kitten this close to a firing nozzle dies at once
    private static double Radius = 100;           // metres: beyond this distance a kitten is safe
    private static double NearSeconds = 2;        // seconds to kill a kitten just outside the instant zone
    private static double FarSeconds = 15;        // seconds to kill a kitten at the very edge of the radius
    private static double RecoverRate = 0.1;      // fraction of a lethal dose lost per second when safe
    private static double Variation = 0.25;       // 0 = every kitten identical, 0.25 = each kitten is +/-25% tougher or weaker
    private static bool DryRun = false;           // true = only log "WOULD KILL"
    private static bool LogEveryExplosion = false;   // true = also log the explosions that stay as the game made them

    // ---- performance ----
    private const double TickSeconds = 0.25;       // how often the poison check runs while something is going on
    private const double IdleTickSeconds = 1.0;    // how often it runs when there is no pentaborane vehicle, cloud or fire to watch
    private const double DoseLogSeconds = 1.0;     // log each kitten's dose at most this often (0 = every check)
    private const long PentaRecheckMs = 2000;      // how often a vehicle is looked at again for pentaborane in its tanks and engines

    // ---- toxic clouds: released when a pentaborane vehicle or part explodes or ruptures ----
    private static double CloudMinMassKg = 20;      // kg of pentaborane: releases smaller than this are ignored
    private static double CloudBaseRadius = 30;     // metres, for the smallest release
    private static double CloudScale = 1.7;         // extra metres of radius per square root of kg of pentaborane
    private static double CloudMaxRadius = 600;     // metres, the largest a cloud can get
    private static double CloudSeconds = 60;        // seconds until a cloud has fully dispersed (bigger clouds take longer to thin out)
    private static double CloudKillSeconds = 2;     // seconds to kill a kitten in the heart of a fresh cloud
    private const int MaxClouds = 24;              // safety limit on how many clouds can exist at once

    // ---- venting: a pentaborane tank that fails keeps leaking a smaller, longer-lasting cloud ----
    private static double LeakRadius = 25;          // metres
    private static double LeakSeconds = 90;         // seconds until the leak has stopped
    private static double LeakStrength = 0.6;       // 1 = as deadly as a fresh explosion cloud
    private static bool DrainTanks = true;          // true = a ruptured or exploded pentaborane tank is emptied

    // ---- spontaneous ignition: pentaborane catches fire on contact with air ----
    private static bool IgnitionEnabled = true;     // false = leaks never ignite
    private static double IgnitionMinPressurePa = 1000;   // thinner air than this (very high up, or space) has too little oxygen to ignite
    private static double TankFireballMinKg = 100;  // a broken tank with at least this much pentaborane goes up in a fireball; with less, the leak only burns
    private static double CookOffSeconds = 6;       // seconds from a tank igniting until the fire spreads through the connected tanks and the vehicle goes up

    public bool ImmediateUnload => false;
    private double _timer;                                       // real seconds since the last check
    private double _lastSimTime = double.NaN;                    // the game clock at the last check
    private object? _world;                                      // the loaded system, to notice when another one is loaded
    private static volatile bool _saveLoaded;                    // a save was just loaded (the game keeps the same system object then)
    private static readonly Dictionary<string, DeathCause> _poisoned = new();   // kittens we have queued for removal, and what did it; used to reword their alert
    private readonly HashSet<string> _pending = new();           // kittens already queued, so we never queue one twice
    private readonly Dictionary<string, DeathCause> _causes = new();   // what hurt each exposed kitten most in the last check
    private readonly HashSet<string> _spared = new();            // kittens that would have died if deaths were on

    // Reused every check instead of being created again each time
    private readonly List<Vehicle> _vehicles = new();
    private readonly List<KittenEva> _kittens = new();
    private readonly List<ToxicNozzle> _sources = new();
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

        // Average strength over the next so many seconds. It thins out evenly as it disperses, and is nothing once it is gone.
        public double AverageStrength(double seconds)
        {
            var there = Math.Min(seconds, Life - Age);
            return there <= 0 ? 0 : Peak * (1 - (Age + there / 2) / Life) * (there / seconds);
        }
    }
    private static readonly ConcurrentQueue<Cloud> _newClouds = new();   // filled by the explosion patch
    private readonly List<Cloud> _clouds = new();

    // The explosions in the mod's Explosions.xml
    private const string GreenExplosionId = "PentARA_Explosion_ConflagrationGreen";
    private const string MixedExplosionId = "PentARA_Explosion_ConflagrationMixed";   // two fuels in one fireball
    private const double MixedFrom = 0.2, MixedTo = 0.8;   // the share of pentaborane that makes a mixed explosion
    private const string GreenSmallFireId = "PentARA_SmallFireGreen";   // also the fire when a leak ignites
    private const string GreenPopId = "PentARA_PopSmallExplosionGreen";
    private const string VentExplosionId = "PentARA_TankVent";
    private const string FireballId = "Explosion_Conflagration";         // the game's own big fireball

    private const long RecentMilliseconds = 8000;   // how long a released fuel measurement is remembered
    private static readonly Dictionary<string, long> _cloudTimes = new();   // when each vehicle, or tank, last released a cloud
    private static readonly Dictionary<string, double> _burning = new();    // vehicles on fire: id -> game time when the fire started

    // The game's own "explode this vehicle at the next safe moment" method. It is not public, so we find it by name.
    private static readonly MethodInfo? _explodeDeferred =
        typeof(Universe).GetMethod("Explode", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), typeof(string) }, null);
    private static HashSet<string> _pentaVehicles = new();       // ids of vehicles that carry a pentaborane engine

    // The game's own "destroy at the next safe moment" method. It is not public, so we find it by name.
    private static readonly MethodInfo? _destroyDeferred =
        typeof(Universe).GetMethod("Destroy", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string) }, null);
    private readonly Dictionary<string, double> _exposure = new();

    // A second test game at the same time (development builds) gets its own folder for the log and the bridge
#if DEV
    internal static string? TestHome => Environment.GetEnvironmentVariable("PENTARA_TEST_HOME") is { Length: > 0 } h ? h : null;   // a property: fields in other files may be set up first
#else
    internal static string? TestHome => null;
#endif
    private static readonly string LogPath = TestHome != null ? Path.Combine(TestHome, $"{ModName}.log") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"{ModName}.log");

    static Mod()
    {
        TrimLog();
        Log($"mod class initialised (v{Version}, DryRun={DryRun})");
    }

    private const long MaxLogBytes = 2 * 1024 * 1024;

    // The log goes on for ever, so a big one is put aside when the game starts (one older log is kept)
    private static void TrimLog()
    {
        try
        {
            if (new FileInfo(LogPath) is { Exists: true, Length: > MaxLogBytes })
                File.Move(LogPath, Path.ChangeExtension(LogPath, ".old.log"), overwrite: true);
        }
        catch { }
    }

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
        LoadSettings();
        Log("loaded");
        InstallPatches();
    }

    private static void InstallPatches()
    {
        var harmony = new Harmony("pentara.patches");

        // 1. reword the "killed in action" alert for kittens we have poisoned
        Patch(harmony, typeof(Universe).Assembly.GetType("KSA.TimedAlert"), "CreateWarning", nameof(AlertPrefix), null, "death message patch");

        // 2. make the explosion match the fuel that was released: green for pentaborane
        Patch(harmony, typeof(ExplosionSystem), "SpawnPresetInternal", nameof(ExplosionPrefix), nameof(ExplosionPostfix), "green explosion patch");

        // 3. measure what a vehicle holds when its destruction is queued, while the tanks are still full
        Patch(harmony, typeof(ExplosionSystem), "SpawnForDestruction", nameof(DestructionPrefix), null, "destruction patch");

        // 4. a failed pentaborane tank vents a lingering cloud
        Patch(harmony, typeof(PartFailureEvent), "Apply", nameof(FailurePrefix), nameof(FailurePostfix), "tank vent patch");
        Patch(harmony, typeof(PartFailure), "Detect", null, nameof(KnockPostfix), "knocks");
        InstallCollisions(harmony);
        InstallDebrisPatch(harmony);   // and pieces that come off are remembered (ORIMod.Debris.cs)

        // 4b. parts that a blast hits are broken at the game's own safe moment (ORIMod.Blast.cs)
        Patch(harmony, typeof(InputEvents), "ApplyInputEvents", null, nameof(BlastPostfix), "blast damage patch");

        InstallFireballPatch(harmony);   // 4c. the fire of an explosion kills (ORIMod.Fireball.cs)
        InstallKittenPushPatch(harmony);   // 4d. a blast throws kittens on foot (ORIMod.BlastKittens.cs)
        InstallSparksPatch(harmony);     // 4d. green sparks when a boron engine starts or stops (ORIMod.Sparks.cs)

        // 5. loading a save starts with a clean slate, then gets back what the mod kept with that save
        Patch(harmony, typeof(Universe), "DeserializeSave", null, nameof(SaveLoadedPostfix), "save load patch");
        InstallSavePatches(harmony);

        InstallPowerPatch(harmony);   // and engines that need electricity (ORIMod.Power.cs)

        // 6. the test bridge's control window (stage, throttle and engines), see ORIMod.Bridge.cs
        InstallBridgePatch(harmony);
    }

    // Each patch on its own, so a game update that breaks one leaves the rest working
    private static void Patch(Harmony harmony, Type? type, string method, string? prefix, string? postfix, string label)
    {
        try
        {
            var original = type == null ? null : AccessTools.Method(type, method);
            if (original == null) { Log($"{label}: could not find {type?.Name}.{method}"); return; }
            HarmonyMethod? Mine(string? name) => name == null ? null : new HarmonyMethod(typeof(Mod).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
            harmony.Patch(original, prefix: Mine(prefix), postfix: Mine(postfix));
            Log($"{label} installed");
        }
        catch (Exception e) { Log($"{label} failed: {e}"); }
    }

    private static void SaveLoadedPostfix() => _saveLoaded = true;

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

    // Any reaction with pentaborane in it counts, whatever it burns with, so new mixtures are hazardous without code changes
    private static bool IsPentaboraneReaction(Reaction? reaction) =>
        reaction != null && _pentaReactions.GetOrAdd(reaction, static r => ContainsPentaborane(r));

    private static readonly ConcurrentDictionary<Reaction, bool> _pentaReactions = new();   // asked for every nozzle, and it never changes

    private static bool IsBoronFuel(string? id) => id?.StartsWith("B5H9", StringComparison.Ordinal) == true;

    private static bool ContainsPentaborane(Reaction reaction)
    {
        if (reaction.Id == "Pentaborane") return true;
        if (reaction.ReactantPhases is { } phases)
            foreach (var p in phases)
                if (IsBoronFuel(p?.Id)) return true;
        return false;
    }

    // Does this engine burn pentaborane? (In KSA 2026.11.25 an engine holds rockets, and each rocket holds its cores.)
    private static bool BurnsPentaborane(EngineController engine)
    {
        foreach (var rocket in engine.Rockets)
            foreach (var core in rocket.Cores)
                if (IsPentaboraneReaction(core.Reaction)) return true;
        return false;
    }

    // Is this tank entry pentaborane? The game's id for it is "B5H9(l)" or "B5H9(g)"; its Name is the display name.
    private static bool IsPentaborane(Mole mole) =>
        IsBoronFuel(mole.SubstancePhase?.Id);

    // Does this tank hold pentaborane right now? An emptied tank keeps its entry, with no mass left in it, and the last few grams
    // of a burnt-out stage are not worth a poison cloud or a fire.
    private static bool HoldsPentaborane(Vehicle v, Tank tank)
    {
        foreach (var mole in tank.Moles)
            if (IsPentaborane(mole) && MassOf(v, mole) >= MinGreenKg) return true;
        return false;
    }

    // Is this vehicle a pentaborane vehicle? True for a rocket with a pentaborane engine, and also for any
    // piece (like a broken-off tank) that still holds pentaborane
    private static bool VehicleHasPentaborane(Vehicle v)
    {
        if (TanksHoldPentaborane(v)) return true;
        foreach (var engine in v.Parts.Modules.Get<EngineController>())
            if (BurnsPentaborane(engine)) return true;
        return false;
    }

    // Is there still pentaborane in any tank of this vehicle?
    private static bool TanksHoldPentaborane(Vehicle v)
    {
        foreach (var tank in v.Parts.Modules.Get<Tank>())
            if (HoldsPentaborane(v, tank)) return true;
        return false;
    }

    // A ruptured tank should not still read full: empty its pentaborane
    private static void DrainTank(Vehicle v, Tank tank)
    {
        if (!DrainTanks || !HoldsPentaborane(v, tank)) return;
        tank.Deplete(v.Parts.Moles);
    }

    // Only while the part still belongs to this vehicle. The game numbers the tanks of each vehicle, so after a break-up the old
    // number points at a neighbour, and that one would lose its fuel.
    private static void DrainPart(Vehicle v, Part? part)
    {
        if (part == null || !ReferenceEquals(part.Tree?.OwningVehicle, v)) return;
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
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var vehicle = __0.Vehicle;
            if (vehicle == null) return;

            RememberReleasedFuel(vehicle, __0.Part);        // measured now, while the tanks are still full (ORIMod.FuelMix.cs)
            TellExplosion(__0, IsPentaVehicle(vehicle) ? PentaboraneReleased(vehicle, __0.Part, __0.PropellantMassKg) : 0, BrokenByBlast(vehicle, __0.Part));      // before the blast, so that comes after it in the story
            Blast(vehicle, __0.Part, __0.PropellantMassKg, __0.AmbientPressurePa);   // any fuel (ORIMod.Blast.cs)
            // most parts hold no pentaborane, so they stop here without a look at the rest of the vehicle
            if (ReleasedFuel(vehicle, __0.Part) is { MassKnown: true } mix ? mix.PentaboraneKg <= 0 : !IsPentaVehicle(vehicle)) return;
            if (__0.Part == null) ReleaseCloud(vehicle, null, PentaboraneReleased(vehicle, null, __0.PropellantMassKg));
            else if (GoesUpInFlames(vehicle, __0.Part))
            {
                // the game gives a broken tank a small pop, however full it was
                __0.RoutedExplosionId = FireballId;
                ReleaseCloud(vehicle, __0.Part, PentaboraneReleased(vehicle, __0.Part, __0.PropellantMassKg));
            }
            if (__0.Part != null) DrainPart(vehicle, __0.Part);
            else DrainVehicle(vehicle);
        }
        catch (Exception e) { Log($"destruction patch error: {e}"); }
        finally { _perfExplosion.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds); }
    }

    // Does this broken tank burn all at once? It needs air, and enough pentaborane. Otherwise the game picks the explosion
    // by how much was in the tank, as for any fuel.
    private static bool GoesUpInFlames(Vehicle vehicle, Part part) =>
        IgnitionEnabled && CanIgnite(vehicle) && ReleasedFuel(vehicle, part) is { MassKnown: true } mix && mix.PentaboraneKg >= TankFireballMinKg;

    // Kilograms of pentaborane in an explosion, and no more than the propellant the game says exploded. If the tanks could not be read, a third of the propellant, its usual share.
    private static double PentaboraneReleased(Vehicle vehicle, Part? part, double propellantKg)
    {
        var mix = ReleasedFuel(vehicle, part);
        return mix is { MassKnown: true } known ? Math.Min(known.PentaboraneKg, propellantKg) : propellantKg / 3;
    }

    // Runs just before the game spawns an explosion. __0 is the explosion id, __1 says what exploded. __state hands the
    // original numbers to the postfix, which puts them back, because the game may use the same record again.
    private static void ExplosionPrefix(ref string __0, ref ExplosionContext __1, out (float Intensity, float Propellant)? __state)
    {
        __state = null;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var green = GreenIdFor(__0);
            if (green == null) return;   // not one of the effects we recolour

            var vehicle = __1.Vehicle;
            var part = __1.Part;

            // Only the big fireball can lose track of its vehicle; a nameless pop or small fire is somebody else's
            if (vehicle == null && __0 != FireballId) return;
            var fuel = ReleasedFuel(vehicle, part);
            if (fuel == null) return;

            var share = fuel.Value.PentaShare;
            if (!FuelAwareExplosions) share = vehicle == null || IsPentaVehicle(vehicle) ? 1 : 0;
            else if (double.IsNaN(share)) share = vehicle != null && IsPentaVehicle(vehicle) ? 1 : 0;   // unreadable tanks: go by the vehicle
            else if (fuel.Value.PentaboraneKg < MinGreenKg) share = 0;

            // two big fireballs on one spot hide each other, so a fairly even mixture gets a single one in between
            var mixed = __0 == "Explosion_Conflagration" && share is >= MixedFrom and <= MixedTo;

            if (share > 0 || LogEveryExplosion)
                Log($"explosion {__0} -> {(share <= 0 ? "unchanged" : share >= 0.98 ? green : mixed ? $"{MixedExplosionId} ({share:P0} pentaborane)" : $"both ({share:P0} green)")} on {vehicle?.Id ?? "(no vehicle)"} part {part?.Id ?? "(whole vehicle)"}: released {fuel}");
            if (share <= 0) return;

            if (vehicle != null)
            {
                // a tank that only leaks has the smaller cloud of its leak
                if (part == null || __0 == FireballId) ReleaseCloud(vehicle, part, PentaboraneReleased(vehicle, part, __1.PropellantMassKg));
                if (part != null) DrainPart(vehicle, part);
                else DrainVehicle(vehicle);
            }

            if (share >= 0.98) { __0 = green; return; }
            if (mixed) { __0 = MixedExplosionId; return; }

            // both fuels: the green explosion for the pentaborane, and the game's own for the rest, each sized by its share
            var mine = __1;
            mine.IntensityJ *= (float)share;
            mine.PropellantMassKg *= (float)share;
            ExplosionSystem.SpawnPreset(green, in mine);
            __state = (__1.IntensityJ, __1.PropellantMassKg);
            __1.IntensityJ *= (float)(1 - share);
            __1.PropellantMassKg *= (float)(1 - share);
        }
        catch (Exception e) { Log($"explosion patch error: {e}"); }
        finally { _perfExplosion.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds); }
    }

    private static void ExplosionPostfix(ref ExplosionContext __1, (float Intensity, float Propellant)? __state)
    {
        if (__state is not { } was) return;
        __1.IntensityJ = was.Intensity;
        __1.PropellantMassKg = was.Propellant;
    }

    // Any explosion on a pentaborane vehicle (a ruptured tank, a failed part, the whole rocket) leaves a toxic cloud
    private static void ReleaseCloud(Vehicle vehicle, Part? part, double massKg)
    {
        if (massKg < CloudMinMassKg) return;

        // one explosion can report several times, so each broken tank, and the whole vehicle, releases one cloud
        var now = Environment.TickCount64;
        var key = FuelKey(vehicle, part);
        lock (_cloudTimes)
        {
            if (_cloudTimes.TryGetValue(key, out var last) && now - last < 1500) return;
            _cloudTimes[key] = now;
        }

        var radius = Math.Min(CloudMaxRadius, CloudBaseRadius + CloudScale * Math.Sqrt(massKg));
        AddCloud(vehicle, radius, CloudSeconds, 1.0, $"explosion, {massKg:F0} kg of pentaborane");
        Contaminate(vehicle, radius);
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

    // Shows an effect from the mod's Explosions.xml at a part, the same way the Explosion Editor's "At Part" test fire does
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
                AmbientPressurePa = (float)vehicle.PhysicsEnvironment.AtmosphericPressure,
                Cause = VehicleDestructionCause.Collision,
            };
            ExplosionSystem.SpawnPreset(effectId, in ctx);
        }
        catch (Exception e) { Log($"effect error ({effectId}): {e}"); }
    }

    // Runs just before the game applies a part failure (a part breaking off). __instance lists the failed parts.
    private static void FailurePrefix(PartFailureEvent __instance, Vehicle __0)
    {
        try
        {
            _failing.Clear();
            _besideFailed.Clear();
            // a vehicle that is breaking up is wreckage from now on, so the pieces it splits into while this failure is applied count as
            // wreckage too, not as stages dropped on purpose (ORIMod.Debris.cs)
            _breaking = __0 != null;
            if (__0 is { } whole && (whole.Parts.Controls.NumModules > 0 || OnParachutes(whole))) { lock (_flyable) _flyable.RemoveWhere(v => v.IsDisposed); Remember(_flyable, whole); }
            if (__0 != null && !__instance.DestroyWholeVehicle) RememberWreckage(__0);
            if (__instance.DestroyWholeVehicle) return;   // a whole-rocket explosion makes its own cloud
            if (__0 == null) return;
            NoteBesideFailed(__instance.FailedParts);

            foreach (var part in __instance.FailedParts)
            {
                // it can be on a piece that came loose since the game noticed the failure
                var vehicle = part.Tree?.OwningVehicle ?? __0;
                if (vehicle.IsDisposed) continue;
                if (!_failing.Contains(vehicle.Id)) _failing.Add(vehicle.Id);
                var holdsPentaborane = false;
                foreach (var tank in part.Modules.Get<Tank>())
                    if (HoldsPentaborane(vehicle, tank)) holdsPentaborane = true;
                if (!holdsPentaborane) continue;
                RememberReleasedFuel(vehicle, part);   // before its explosion empties it (DestructionPrefix), so that is still green
                PentaTankFailed(vehicle, part);
            }
        }
        catch (Exception e) { Log($"part failure patch error: {e}"); }
    }

    private static readonly List<string> _failing = new();   // the vehicles that lose parts in the failure being applied
    private static readonly FieldInfo? _failureFragments = AccessTools.Field(typeof(PartFailureEvent), "_fragments");

    // Runs after a part failure. The pieces that broke off a burning vehicle go on burning; each is a vehicle of its own now.
    private static void FailurePostfix(PartFailureEvent __instance, Vehicle __0)
    {
        _breaking = false;
        try
        {
            if (_failureFragments?.GetValue(__instance) is not List<Vehicle> pieces) return;
            foreach (var piece in pieces) RememberWreckage(piece);   // for Clear old debris (ORIMod.Debris.cs)
            RememberWreckage(__0);   // and what is left of it, which counts only when nobody can fly it
            ShakeBesideFailed();
            if (_failing.Count == 0) return;
            lock (_burning)
            {
                var from = _failing.Find(id => _burning.ContainsKey(id));
                if (from == null) return;
                var since = _burning[from];
                foreach (var piece in pieces)
                {
                    if (piece.IsDisposed || !TanksHoldPentaborane(piece) || !_burning.TryAdd(piece.Id, since)) continue;
                    Log($"{piece.Id} broke off {from} and goes on burning");
                }
            }
        }
        catch (Exception e) { Log($"part failure patch error: {e}"); }
    }

    // Is there enough air, with oxygen in it, for pentaborane to catch fire? Venus and Titan have plenty of air and no oxygen.
    private static bool CanIgnite(Vehicle vehicle) =>
        vehicle.PhysicsEnvironment.AtmosphericPressure >= IgnitionMinPressurePa
        && vehicle.GetOutsideAir() is not (OutsideAir.NoOxygen or OutsideAir.NoAtmosphere);

    // A pentaborane tank has failed: it vents a cloud, and ignites if there is air. It is not emptied here: the game still
    // has to measure it for the size of its explosion.
    // Also called by the test bridge's "rupture" command, which leaves out the explosion.
    private static void PentaTankFailed(Vehicle vehicle, Part part)
    {
        AddCloud(vehicle, LeakRadius, LeakSeconds, LeakStrength, "tank vent");
        TellBroken(vehicle);

        // pentaborane ignites on contact with air: the leak burns, and the fire starts to spread
        if (IgnitionEnabled && CanIgnite(vehicle))
        {
            SpawnEffect(GreenSmallFireId, vehicle, part);
            var started = false;
            lock (_burning)
            {
                if (!_burning.ContainsKey(vehicle.Id))
                {
                    _burning[vehicle.Id] = Universe.GetElapsedSeconds();
                    Log($"pentaborane ignites at {vehicle.Id}; the fire will spread in {CookOffSeconds:F0} s");
                    started = true;
                }
            }
            if (started) TellTankFire(vehicle, BrokenByBlast(vehicle, part));
        }
        SpawnEffect(VentExplosionId, vehicle, part);   // the vapour and smoke leaving the tank
    }

    // Runs just before the game shows an alert. __0 is the alert text. False = the game does not show it.
    private static bool AlertPrefix(ref string __0)
    {
        if (__0 == null || !__0.Contains("killed in action")) return true;
        // the longest name that matches as a whole word, so "Kat" is not mistaken for "Katie"
        string? best = null;
        foreach (var name in _poisoned.Keys)
            if ((best == null || name.Length > best.Length) && ContainsWord(__0, name)) best = name;
        if (best == null) return true;   // died of something else, the game's own message is right
        __0 = DeathMessage(best, _poisoned[best]);
        _poisoned.Remove(best);
        Log(DeathMessages ? $"death message: {__0}" : $"death message (switched off): {__0}");
        return DeathMessages;
    }

    private static bool ContainsWord(string text, string word)
    {
        if (word.Length == 0) return false;
        for (var i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
        {
            var end = i + word.Length;
            if ((i == 0 || !char.IsLetterOrDigit(text[i - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
        }
        return false;
    }

    // Called every frame, also with the interface hidden (from OnAfterFrame in ORIMod.Bridge.cs). How OFTEN the check
    // runs goes by real time; how much dose, cloud age and fire it adds goes by the game clock, so a paused game
    // hurts nobody and time warp counts in full.
    private void HazardUpdate(double dtPlayer)
    {
        try
        {
            if (_saveLoaded || !ReferenceEquals(_world, Universe.CurrentSystem)) ForgetWorld();
            if (Program.ControlledVehicle is { } flying) _flown = flying;

            _timer += dtPlayer;
            if (_timer < (_idle ? IdleTickSeconds : TickSeconds)) return;
            _timer = 0;
            if (_world == null) return;

            var simTime = Universe.GetElapsedSeconds();
            var step = double.IsNaN(_lastSimTime) ? 0 : simTime - _lastSimTime;
            _lastSimTime = simTime;
            if (step <= 0)   // paused
            {
                // a save that loads paused still gets its danger zones
                if (!_scanned) FindPentaborane(Environment.TickCount64);
                return;
            }

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            Check(step);
            ClearDebris(simTime, Environment.TickCount64);   // last: the check above works with the vehicles it found
            _perf.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception e)
        {
            // an error that keeps coming back is logged once a minute, not at every check
            var now = Environment.TickCount64;
            if (e.Message == _lastError && now - _lastErrorAt < 60000) return;
            _lastError = e.Message;
            _lastErrorAt = now;
            Log($"{e}");
        }
    }

    private string? _lastError;
    private long _lastErrorAt;
    private bool _scanned;   // the vehicles have been looked at since this world was loaded

    // Another save or system was loaded: clouds, fires and doses from the old one must not follow into it
    private void ForgetWorld()
    {
        _saveLoaded = false;
        _world = Universe.CurrentSystem;
        _lastSimTime = double.NaN;
        _blastDamage.Clear();
        _blastHit.Clear();
        lock (_fireballs) _fireballs.Clear();
        _clouds.Clear();
        _newClouds.Clear();
        _exposure.Clear();
        _lastDoseLog.Clear();
        _pending.Clear();
        _poisoned.Clear();
        _pentaCache.Clear();
        _pentaVehicles = new HashSet<string>();
        _vehicles.Clear();
        _scanned = false;
        _announced.Clear();
        _smelled.Clear();
        _onSite.Clear();
        _toWarnGround.Clear();
        _toWarn.Clear();
        _spared.Clear();
        _causes.Clear();
        _debrisSince.Clear();
        lock (_wreckage) _wreckage.Clear();
        lock (_dropped) _dropped.Clear();
        lock (_leftBehind) _leftBehind.Clear();
        lock (_flyable) _flyable.Clear();
        ForgetLeaks();
        ForgetIncident();
        ForgetPower();
        _trails.Clear();
        _near.Clear();
        _trend.Clear();
        _savedDoses.Clear();
        _dosesToRestore.Clear();
        _lifetime.Clear();
        lock (_sites) _sites.Clear();
        lock (_burning) _burning.Clear();
        lock (_cloudTimes) _cloudTimes.Clear();
        lock (_releasedFuel) { _releasedFuel.Clear(); _lastReleased = default; }
        _idle = true;
        if (_world != null) ReadSaveData();
    }

    // Fills _vehicles, _kittens, _sources and _pentaVehicles
    private bool FindPentaborane(long now)
    {
        var system = Universe.CurrentSystem;
        if (system == null) return false;
        var all = system.All.UnsafeAsList();
        _tick++;
        _scanned = true;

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

            PentaboraneNozzles(v, true, _sources);
        }
        // the list the explosion patch reads is only replaced when it actually changed
        if (!_pentaVehicles.SetEquals(_pentaBuild)) _pentaVehicles = new HashSet<string>(_pentaBuild);
        return true;
    }

    private void Check(double step)
    {
        var now = Environment.TickCount64;
        if (!FindPentaborane(now)) return;
        if (_tick % 40 == 0) PurgeCaches();

        // clouds: add new ones (the oldest make way). They are aged after the doses, so one that disperses within a single
        // step of fast time warp still poisons whoever stood in it.
        while (_newClouds.TryDequeue(out var fresh)) _clouds.Add(fresh);
        if (_clouds.Count > MaxClouds) _clouds.RemoveRange(0, _clouds.Count - MaxClouds);
        var gameNow = Universe.GetElapsedSeconds();
        AgeSites(gameNow);
        bool fire;
        lock (_fireballs) fire = _fireballs.Count > 0;
        LeaveTrails(gameNow);
        UpdateOutflows(step, now);
        UpdatePower(gameNow, now);
        FadeLifetime(step);
        if (_dosesToRestore.Count > 0)
        {
            foreach (var (id, dose) in _dosesToRestore) _exposure[id] = dose;
            _dosesToRestore.Clear();
        }
        bool sites;
        lock (_sites) sites = ContaminationEnabled && _sites.Count > 0;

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
                foreach (var n in _stale) { _exposure.Remove(n); _lastDoseLog.Remove(n); _announced.Remove(n); _smelled.Remove(n); _onSite.Remove(n); _toWarn.Remove(n); _spared.Remove(n); _causes.Remove(n); }
            }
        }

        // 3. each EVA kitten's dose (skipped entirely when nothing can hurt anyone and nobody is recovering)
        _victims.Clear();
        if (_kittens.Count > 0 && (_sources.Count > 0 || _clouds.Count > 0 || _fumes.Count > 0 || sites || fire || _exposure.Count > 0))
        {
            foreach (var kitten in _kittens)
            {
                var id = kitten.Id;
                if (_pending.Contains(id)) continue;    // already queued for removal

                var nearest = double.MaxValue;
                if (_sources.Count > 0)
                {
                    var pos = kitten.GetPositionEcl();
                    foreach (var s in _sources) nearest = Math.Min(nearest, ToxicDistance(pos, s));
                }

                // how strongly the worst toxic cloud reached this kitten during this step, 0 to 1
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
                        cloudRate = Math.Max(cloudRate, c.AverageStrength(step) * (1 - d / c.Radius));
                    }
                }

                var fumes = _fumes.Count > 0 ? FumesRate(kitten.GetPositionEcl()) : 0;
                var leak = fumes > cloudRate;
                cloudRate = Math.Max(cloudRate, fumes);

                var siteRate = sites ? SiteRate(kitten, gameNow) : 0;
                NoteGround(id, siteRate);

                // dose: 0 = unharmed, 1 = lethal
                _exposure.TryGetValue(id, out var dose);
                var before = dose;
                var weakness = Vulnerability(id);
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
                    dose += step / killTime * weakness;
                    exposed = true;
                }
                if (cloudRate > 0)
                {
                    dose += step * cloudRate / CloudKillSeconds * weakness;
                    exposed = true;
                }
                if (siteRate > 0)
                {
                    dose += step * siteRate / ContaminationKillSeconds * weakness;
                    exposed = true;
                }
                var burned = fire && InFireball(kitten, gameNow);
                if (burned)
                {
                    dose = Math.Max(dose, 1);   // inside the fire: nothing to wait for
                    exposed = true;
                }
                if (exposed && dose > before) _lifetime[id] = (_lifetime.TryGetValue(id, out var past) ? past : 0) + Math.Min(dose, 1) - Math.Min(before, 1);
                if (exposed)
                {
                    var exhaustRate = nearest < Radius ? 1 / NearSeconds : 0;   // inside an exhaust zone the engine is to blame
                    var fromCloud = cloudRate / CloudKillSeconds;
                    var fromGround = siteRate / ContaminationKillSeconds;
                    _causes[id] = exhaustRate > 0 && exhaustRate >= fromCloud ? DeathCause.Exhaust
                        : fromCloud >= fromGround ? leak ? DeathCause.Leak : DeathCause.Cloud : DeathCause.Ground;
                    if (burned) _causes[id] = DeathCause.Fire;
                }
                else dose = Math.Max(0, dose - RecoverRate * RecoveryAt(dose) * step);
                if (step > 0) _trend[id] = (dose - before) / step;

                if (DryRun && dose >= 1)
                {
                    // deaths are off: the kitten stays at the worst level instead of starting again from nothing
                    dose = 1;
                    if (_spared.Add(id)) Log($"WOULD KILL {id}");
                }
                else if (dose < CriticalDose) _spared.Remove(id);

                if (dose > 0)
                {
                    _exposure[id] = dose;
                    LogDose(id, dose, nearest, cloudRate, siteRate, now);
                }
                else
                {
                    _exposure.Remove(id);        // fully recovered: nothing left to track
                    _lastDoseLog.Remove(id);
                }
                Announce(id, dose);
                if (dose >= 1 && !DryRun) _victims.Add(kitten);
            }
        }

        for (var i = _clouds.Count - 1; i >= 0; i--)
        {
            _clouds[i].Age += step;
            if (_clouds[i].Age >= _clouds[i].Life) _clouds.RemoveAt(i);
        }

        _savedDoses.Clear();
        foreach (var (id, dose) in _exposure) _savedDoses[id] = dose;

        var fires = AgeFireballs(gameNow);

        ShowWarnings(now);

        // 4. fires: after a delay the fire has spread through the connected tanks and the whole vehicle goes up
        _due.Clear();
        lock (_burning)
        {
            if (!IgnitionEnabled) _burning.Clear();   // switched off in the menu: fires go out too
            if (_burning.Count > 0)
            {
                var simNow = Universe.GetElapsedSeconds();
                foreach (var kv in _burning)
                    if (simNow - kv.Value >= CookOffSeconds) _due.Add(kv.Key);
                foreach (var id in _due) _burning.Remove(id);
            }
        }
        foreach (var id in _due)
        {
            Vehicle? target = null;
            foreach (var v in _vehicles)
                if (v.Id == id) { target = v; break; }

            if (target == null || !TanksHoldPentaborane(target))
            {
                Log($"the fire is out: {id} is gone or has no pentaborane left");
                continue;
            }
            Log($"the fire has spread: {id} cooks off");
            if (!CookOffTanks(target) && _explodeDeferred != null) _explodeDeferred.Invoke(null, new object?[] { id, null });   // queued for the game's next safe moment
        }

        BlastKittensUpdate();   // blasts: deaths join the others below

        // 5. queue the victims for removal (never change the list while looping)
        foreach (var kitten in _victims)
        {
            Log($"KILLING {kitten.Id} ({(_causes.TryGetValue(kitten.Id, out var why) ? why : DeathCause.Cloud)})");
            TellDeath(kitten.Id, _causes.TryGetValue(kitten.Id, out var how) ? how : DeathCause.Cloud);
            _exposure.Remove(kitten.Id);
            _lastDoseLog.Remove(kitten.Id);
            _lifetime.TryRemove(kitten.Id, out _);
            _poisoned[kitten.Id] = _causes.TryGetValue(kitten.Id, out var cause) ? cause : DeathCause.Cloud;
            _causes.Remove(kitten.Id);
            _announced.Remove(kitten.Id); _smelled.Remove(kitten.Id); _onSite.Remove(kitten.Id);   // a new kitten can get the same name, and is warned again
            _pending.Add(kitten.Id);
            if (_destroyDeferred != null)
                _destroyDeferred.Invoke(null, new object[] { kitten.Id });   // removed at the game's next safe moment
            else
                Log($"cannot remove {kitten.Id}: the game's removal method was not found");
        }

        // with nothing to watch, the next checks come less often
        bool burningNow;
        lock (_burning) burningNow = _burning.Count > 0;
        _idle = _pentaBuild.Count == 0 && _leaks.Count == 0 && _dumps.Count == 0 && _clouds.Count == 0 && _newClouds.IsEmpty && !burningNow && !sites && fires == 0 && _exposure.Count == 0 && _pending.Count == 0;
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
        lock (_releasedFuel)
        {
            _stale.Clear();
            foreach (var kv in _releasedFuel) if (now - kv.Value.At > 60000) _stale.Add(kv.Key);
            foreach (var n in _stale) _releasedFuel.Remove(n);
        }
    }

    // One line per kitten per DoseLogSeconds, and the text is only built when it is going to be written
    private void LogDose(string id, double dose, double nearest, double cloudRate, double siteRate, long now)
    {
        if (DoseLogSeconds > 0 && _lastDoseLog.TryGetValue(id, out var last) && now - last < DoseLogSeconds * 1000) return;
        _lastDoseLog[id] = now;
        var shown = nearest == double.MaxValue ? "none" : $"{nearest:F1} m";
        Log($"{id} dose {dose:P0} (nearest nozzle {shown}, cloud {cloudRate:F2}, ground {siteRate:F2})");
    }
}
