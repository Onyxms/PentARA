using System.Collections.Concurrent;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// Kittens hurt by blasts (v0.5): the pressure wave of an explosion reaches kittens on foot, not only parts.
// A kitten inside a capsule is safe, as it is from the poison. The limits are those for people in the open
// (US Army FM 8-9 and the National Academies' blast review): eardrums from about 22 kPa, lungs from about
// 70 kPa, and death from about 190 to 260 kPa.
public partial class Mod
{
    private static bool BlastHurtsKittens = true;
    internal const double KittenKnockPa = 22000;    // knocked over and thrown, nothing lasting
    internal const double KittenHurtPa = 70000;     // hurt: part of a deadly dose of poison, so the next breath of it counts double
    internal const double KittenKillPa = 250000;    // dead
    internal const double KittenThrowMax = 20;      // m/s: the most a pressure wave throws a kitten

    private readonly Dictionary<string, (double3 Where, double Time)> _thrown = new();
    private readonly Dictionary<string, (string Id, double Pascals, double3 AwayPhys)> _strongest = new();
    private static readonly ConcurrentQueue<(string Id, double Pascals, double3 AwayPhys)> _blastKittens = new();

    // The game keeps these to itself, so they are reached by name
    private const System.Reflection.BindingFlags AnyInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
    private static readonly System.Reflection.FieldInfo? _kinematicField = typeof(Vehicle).GetField("_kinematicStates", AnyInstance);
    private static readonly System.Reflection.MethodInfo? _sameBubble = typeof(Vehicle).GetMethod("IsInSameBubbleAs", AnyInstance);
    private static KinematicStates? Kinematic(Vehicle v) => _kinematicField?.GetValue(v) as KinematicStates?;
    private static bool SameBubble(Vehicle a, Vehicle b) => _sameBubble?.Invoke(a, new object[] { b }) is true;

    // How fast a kitten is thrown: nothing at the knock-over limit, the most just short of the deadly one
    internal static double KittenThrowSpeed(double pascals) =>
        Math.Clamp((pascals - KittenKnockPa * 0.7) / (KittenKillPa - KittenKnockPa * 0.7), 0, 1) * KittenThrowMax;

    // How much of a deadly dose a blast is worth: none below the hurt limit, nine tenths just short of the deadly one
    internal static double KittenBlastHurt(double pascals) =>
        pascals < KittenHurtPa ? 0 : Math.Min(0.3 + 0.6 * (pascals - KittenHurtPa) / (KittenKillPa - KittenHurtPa), 0.9);

    // Called by Blast: every kitten on foot the wave reaches is noted, with the way it is thrown
    private static void BlastKittens(Vehicle source, double tntKg, double3 centreEcl, double airPa)
    {
        if (!BlastHurtsKittens || Universe.CurrentSystem is not { } system) return;
        foreach (var a in system.All.UnsafeAsList())
        {
            if (a is not KittenEva k || k.IsDisposed) continue;
            var metres = (k.GetPositionEcl() - centreEcl).Length();
            var pascals = BlastPressure(tntKg, Math.Max(metres, BlastMinMetres), airPa);
            if (pascals < KittenKnockPa) continue;
            var away = double3.Zero;
            try
            {
                if (!source.IsDisposed && SameBubble(k, source) && Kinematic(k) is { } ks && Kinematic(source) is { } ss)
                {
                    var d = ks.PositionPhys - ss.PositionPhys;
                    if (d.Length() > 0.01) away = d / d.Length();
                }
            }
            catch { }   // without a direction the kitten is only hurt, not thrown
            _blastKittens.Enqueue((k.Id, pascals, away));
        }
    }

    // In the regular check: deaths go the usual way, the rest are thrown and told
    private void BlastKittensUpdate()
    {
        if (_thrown.Count > 0)
            foreach (var k in _kittens)
                if (_thrown.TryGetValue(k.Id, out var t) && Universe.GetElapsedSeconds() - t.Time >= 0.2)
                {
                    Log($"{k.Id} moves at {k.GetSurfaceVelocityCci().Length():F1} m/s over the ground after the blast");
                    _thrown.Remove(k.Id);
                }
        if (_thrown.Count > 20) _thrown.Clear();
        // several tanks going off at once: each kitten feels the strongest wave, once
        _strongest.Clear();
        while (_blastKittens.TryDequeue(out var q))
            if (!_strongest.TryGetValue(q.Id, out var had) || q.Pascals > had.Pascals) _strongest[q.Id] = q;
        foreach (var b in _strongest.Values)
        {
            KittenEva? kitten = null;
            foreach (var k in _kittens) if (k.Id == b.Id) { kitten = k; break; }
            if (kitten == null || kitten.IsDisposed || _pending.Contains(b.Id)) continue;
            Log($"blast reaches {b.Id}: {b.Pascals / 1000:F0} kPa");
            if (b.Pascals >= KittenKillPa)
            {
                if (DryRun) continue;
                _causes[b.Id] = DeathCause.Blast;
                _victims.Add(kitten);
                continue;
            }
            var speed = KittenThrowSpeed(b.Pascals);
            if (speed > 0 && b.AwayPhys.Length() > 0.5)
            {
                try
                {
                    {
                        _pushes[kitten] = (b.AwayPhys, speed, Universe.GetElapsedSeconds() + KittenPushSeconds);
                        Log($"{b.Id} thrown at {speed:F1} m/s");
                        _thrown[b.Id] = (kitten.GetPositionEcl(), Universe.GetElapsedSeconds());
                    }
                }
                catch (Exception e) { Log($"could not throw {b.Id}: {e.Message}"); }
            }
            var hurt = KittenBlastHurt(b.Pascals);
            if (hurt > 0 && !DryRun)
            {
                _exposure[b.Id] = Math.Min(_exposure.GetValueOrDefault(b.Id) + hurt, 0.95);
                TellHurt(b.Id);
                if (ExposureWarnings) TimedAlert.CreateWarning($"{b.Id}: HURT by the blast", 6);
            }
            else if (ExposureWarnings) TimedAlert.CreateWarning($"{b.Id}: knocked over by the blast", 5);
        }
    }
}

// The push itself: the game moves a kitten from its own physics, which would undo a speed set from outside, so the throw
// is added the way the game adds drag and buoyancy, as a short hard push (a tenth of a second) in its physics step.
public partial class Mod
{
    private const double KittenPushSeconds = 0.1;
    private static readonly ConcurrentDictionary<Vehicle, (double3 AwayPhys, double Speed, double Until)> _pushes = new();

    private static void InstallKittenPushPatch(HarmonyLib.Harmony harmony)
    {
        try
        {
            var m = typeof(PhysicsStates).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .FirstOrDefault(x => x.Name == "ComputeDerivatives" && x.GetParameters().Length == 11);
            if (m == null) { Log("kitten push patch: could not find PhysicsStates.ComputeDerivatives"); return; }
            harmony.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(Mod), nameof(KittenPushPostfix)));
            Log("kitten push patch installed");
            Patch(harmony, typeof(PhysicsBubble), "KittenWantsWake", null, nameof(KittenWakePostfix), "kitten wake patch");
        }
        catch (Exception e) { Log($"kitten push patch failed: {e.Message}"); }
    }

    // A kitten that stands still for a second falls asleep: the game then skips its physics, and a push with it. So while it is
    // being pushed, it answers yes when the game asks whether it wants to wake up.
    private static void KittenWakePostfix(VehicleUpdateState __0, ref bool __result)
    {
        if (!__result && !_pushes.IsEmpty && _pushes.TryGetValue(__0.ReadOnlyVehicle, out var p) && Universe.GetElapsedSeconds() <= p.Until) __result = true;
    }

    private static void KittenPushPostfix(ref Disturbances __result, ref BubbleOrigin origin, ref KinematicStates kinematic, PartTree parts)
    {
        if (_pushes.IsEmpty || parts?.OwningVehicle is not KittenEva k || !_pushes.TryGetValue(k, out var p)) return;
        if (Universe.GetElapsedSeconds() > p.Until) { _pushes.TryRemove(k, out _); return; }
        var g = origin.GetGravitationPhys(kinematic.PositionPhys);
        var up = g.Length() > 0.1 ? -g / g.Length() : double3.Zero;
        var dir = p.AwayPhys + up * 0.5;   // a blast on the ground throws things up as well as away
        dir /= Math.Max(dir.Length(), 1e-6);
        __result.AddAccelPhys(dir * (p.Speed / KittenPushSeconds));
    }
}
