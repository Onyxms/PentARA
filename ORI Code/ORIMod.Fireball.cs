using System.Reflection;
using Brutal.Numerics;
using HarmonyLib;
using KSA;
using KSA.Rendering.Particles;

namespace PentARA;

// Deadly fireballs. The game's explosions are only for show, so a kitten in the middle of one used to die of the poison a few
// seconds later. With this on, the fire of a pentaborane explosion kills every kitten it reaches, at once. Outside the fire
// the poison cloud still does its own work (ORIMod.cs).
//
// The deadly part is the fireball you see: its place and size come from the same functions the game draws it with.
public partial class Mod
{
    private static bool DeadlyFireballs = true;

    private const string FireVolumes = "PentARA_Fireball";   // every fireball in the mod's Explosions.xml starts with this; the game's own are left alone
    private const double FireShare = 0.5;                    // share of the time a fireball glows in which it kills; after that it is mostly smoke
    private const double FlameShare = 0.8;                   // the flames end about this far out; the rest of the game's radius is thin, ragged edge

    private sealed class Fireball
    {
        public Celestial Parent = null!;
        public double3 PosCcf;      // fixed to the ground
        public ExplosionVolumeTemplate Look = null!;
        public float Expansion;     // the game draws it larger in thin air
        public double Scale;
        public double LifeSeconds;  // of the whole effect, smoke included
        public double Deadly;       // seconds
        public double Born;         // game time

        public double Reach(double now)
        {
            var age = now - Born;
            return age < 0 ? 0 : Look.EvaluateRadius((float)(Math.Min(age, Deadly) / LifeSeconds), Expansion) * Scale;
        }
    }

    private static readonly List<Fireball> _fireballs = new();
    private static MethodInfo? _fireballPlace;   // the game's method that finds where a fireball goes

    private static void InstallFireballPatch(Harmony harmony)
    {
        _fireballPlace = AccessTools.Method(typeof(ExplosionSystem), "TryResolveVolumeSpawnPoint");
        Patch(harmony, typeof(ExplosionSystem), "FireVolumeStage", null, nameof(FireballPostfix), "fireball patch");
    }

    // Right after the game puts a fireball or a puff of smoke in the world. The names are those of the game's own method.
    private static void FireballPostfix(ExplosionVolumeRef stage, float intensity, float ambientPressurePa, Vehicle? vehicle, Part? part,
                                        ref BubbleOrigin anchor, float4x4? localOffsetOverride, Vehicle? overrideVehicle)
    {
        try
        {
            if (!DeadlyFireballs || stage.Ref?.StartsWith(FireVolumes, StringComparison.Ordinal) != true || stage.Value is not { } look) return;
            var args = new object?[] { vehicle, part, anchor, localOffsetOverride, overrideVehicle, null, null, null };
            if (_fireballPlace?.Invoke(null, args) is not true || args[5] is not Celestial parent || args[6] is not double3 place) return;

            var strength = Math.Clamp(intensity, 0.05f, 100f);   // the limits the game uses
            var ball = new Fireball
            {
                Parent = parent,
                PosCcf = place,
                Look = look,
                Expansion = look.GetPressureExpansion(ambientPressurePa),
                Scale = Math.Cbrt(strength) * FlameShare,
                LifeSeconds = Math.Max(look.GetScaledLifeSeconds(strength, ambientPressurePa), 0.1),
                Deadly = look.GetScaledGlowSeconds(strength) * FireShare,
                Born = Universe.GetElapsedSeconds(),
            };
            lock (_fireballs) _fireballs.Add(ball);
            Log($"fireball {stage.Ref}: deadly up to {ball.Reach(ball.Born + ball.Deadly):F0} m, for {ball.Deadly:F1} s");
        }
        catch (Exception e) { Log($"fireball patch error: {e}"); }
    }

    // Has the fire reached this kitten since the last check? A fireball only grows, so its size at the end of that time is
    // enough, also when fast time warp skips most of it.
    private static bool InFireball(KittenEva kitten, double now)
    {
        lock (_fireballs)
        {
            if (_fireballs.Count == 0) return false;
            var at = kitten.GetPositionCci();
            foreach (var f in _fireballs)
                if (ReferenceEquals(kitten.Parent, f.Parent) && (at - f.PosCcf.Transform(f.Parent.GetCcf2Cci())).Length() <= f.Reach(now)) return true;
        }
        return false;
    }

    // Called after the kittens were checked, so one that burned out since the last check has still been counted. Returns how many are left.
    private static int AgeFireballs(double now)
    {
        lock (_fireballs)
        {
            if (!DeadlyFireballs) _fireballs.Clear();   // switched off in the menu
            _fireballs.RemoveAll(f => now > f.Born + f.Deadly || now < f.Born);
            return _fireballs.Count;
        }
    }
}
