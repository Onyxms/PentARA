using Brutal.Numerics;
using KSA;
using Emitter = KSA.Rendering.Particles.ParticleEmitter<KSA.Rendering.Particles.ParticleUpdateData, KSA.Rendering.Particles.ParticleRenderData>;

namespace PentARA;

// What a slow leak looks like: a thin jet of pale vapour and drops out of a hole in the side of the tank. The drops fall and the mist,
// heavier than air, sinks and drifts off. In space it flies straight on. A bigger leak sprays further. Fuel that is dumped on purpose leaves
// through a vent in the side of the lowest tank: a stronger jet of the same, or a green flare where there is oxygen. (The emitters are in OnyxRandomIshExplosions.xml.)
public partial class Mod
{
    private static readonly string[] SprayEmitters = { "PentARA_LeakSpray", "PentARA_LeakDrops", "PentARA_LeakMist" };
    private static readonly string[] SpaceSprayEmitters = { "PentARA_LeakSpaceJet", "PentARA_LeakFlakes" };
    private static readonly string[] DumpEmitters = { "PentARA_DumpJet", "PentARA_DumpMist" }, SpaceDumpEmitters = { "PentARA_DumpSpaceJet", "PentARA_DumpSpaceHalo", "PentARA_DumpSpaceFlakes" }, FlareEmitters = { "PentARA_DumpFlare" };

    private sealed class Spray
    {
        public Vehicle Vehicle = null!;
        public Part Part = null!;
        public bool Burns;                               // a dump: is it the flare?
        public bool Space;                               // a leak: does it freeze?
        public double3 Out;                              // which way the hole points, in the directions the craft is built in
        public readonly List<Emitter.Handle> Emitters = new();
    }

    private static readonly Dictionary<object, Spray> _sprays = new();
    private static int _sprayErrors;
    private static double _sprayAngle = double.NaN;      // set by the test bridge, for pictures from the right side

    private static bool InSpace(Vehicle v) => v.PhysicsEnvironment.AtmosphericPressure < 200;      // Pa, about 45 km up on Earth

    // After every check of the leaks: a spray for each of them, and none for a leak that has stopped
    private static void UpdateSprays()
    {
        if (_leaks.Count == 0 && _dumps.Count == 0 && _fires.Count == 0 && _sprays.Count == 0 || _sprayErrors > 5) return;
        try
        {
            lock (_burning) _fires.RemoveAll(f => f.Part.Tree?.OwningVehicle is not { IsDisposed: false } v || !_burning.ContainsKey(v.Id));
            foreach (var (source, spray) in _sprays.ToArray())
            {
                var on = spray.Vehicle is { IsDisposed: false } && ReferenceEquals(spray.Part.Tree?.OwningVehicle, spray.Vehicle)
                    && source switch { Outflow l => spray.Burns ? _fires.Contains(l) : _leaks.Contains(l) && spray.Space == InSpace(spray.Vehicle), Dump d => _dumps.Contains(d) && d.Burns == spray.Burns && spray.Space == InSpace(spray.Vehicle), _ => false };
                if (!on) { StopSpray(spray); _sprays.Remove(source); }
            }
            foreach (var leak in _leaks)
                if (!_sprays.ContainsKey(leak) && leak.Part.Tree?.OwningVehicle is { IsDisposed: false } v)
                    _sprays[leak] = StartSpray(v, leak.Part, InSpace(v) ? SpaceSprayEmitters : SprayEmitters, Math.Clamp(Math.Sqrt(leak.KgPerSecond / 5), 0.5, 2), leak.Angle, leak.Along);   // 5 kg/s is a full 3 m tank in the usual four minutes
            foreach (var fire in _fires)
                if (!_sprays.ContainsKey(fire) && fire.Part.Tree?.OwningVehicle is { IsDisposed: false } v)
                    _sprays[fire] = StartSpray(v, fire.Part, FlareEmitters, Math.Clamp(Math.Sqrt(fire.KgPerSecond / 100), 0.45, 1), fire.Angle, fire.Along, true);
            foreach (var dump in _dumps)
                if (!_sprays.ContainsKey(dump) && dump.Vehicle is { IsDisposed: false } v && LowestTank(v, dump.Key) is { } tank)
                    _sprays[dump] = StartSpray(v, tank, dump.Burns ? FlareEmitters : InSpace(v) ? SpaceDumpEmitters : DumpEmitters, Math.Clamp(Math.Pow(dump.KgPerSecond / 300, 0.25), 0.4, 2.2), dump.Angle, 0, dump.Burns, dump.Look);
        }
        catch (Exception e) { if (_sprayErrors++ == 0) Log($"leak spray error: {e}"); }
    }

    private static void StopSprays()
    {
        foreach (var s in _sprays.Values) StopSpray(s);
        _sprays.Clear();
    }

    private static void StopSpray(Spray s)
    {
        foreach (var h in s.Emitters) h.TryGet()?.ForceSpawningComplete();      // what is already in the air fades by itself
        s.Emitters.Clear();
    }

    // The pentaborane tank furthest to the back, or the one with the fuel that is dumped
    private static Part? LowestTank(Vehicle v, string? dump = null)
    {
        Part? best = null;
        var lowest = double.MaxValue;
        foreach (var p in v.Parts.Parts)
        {
            if (dump == null ? PentaboraneIn(v, p) < 0.1 : !HoldsDumped(v, p, dump)) continue;
            var (a, b) = p.BoundingBoxVehicleAsmb;
            if (Math.Min(a.X, b.X) is var x && x < lowest) { lowest = x; best = p; }
        }
        return best;
    }

    private static bool HoldsDumped(Vehicle v, Part p, string dump)
    {
        foreach (var tank in p.Modules.Get<Tank>())
            foreach (var mole in tank.Moles)
                if (DumpKeyOf(tank, mole) == dump && MassOf(v, mole) > 0) return true;
        return false;
    }

    private static Spray StartSpray(Vehicle v, Part tank, string[] emitters, double power, double angle, double along, bool burns = false, DumpLook? look = null)
    {
        if (double.IsFinite(_sprayAngle)) angle = _sprayAngle;
        var spray = new Spray { Vehicle = v, Part = tank, Burns = burns, Space = InSpace(v), Out = new double3(0, Math.Cos(angle), Math.Sin(angle)) };
        var hole = HoleIn(v, tank, spray.Out, along);
        var strength = (float)power;
        foreach (var id in emitters)
        {
            if (!Program.Instance.ParticleSystem.GetAndInitializeEmitters(id, out var handles)) continue;
            foreach (var h in handles)
            {
                if (h.TryGet() is not { } e) continue;
                e.ParticleInfo.Velocity *= strength;
                e.ParticleInfo.VelocityVariation *= strength;
                e.ParticleInfo.Size *= 0.6f + 0.4f * strength;
                if (look != null) Stream(e);
                if (look != null && !burns) Colour(e, look, spray.Space);
                // lower graphics settings allow fewer particles: then a steady stream of fewer, bigger ones instead of one that stops and starts
                var steady = 0.95f * e.MaximumParticleCount / Math.Max(e.ParticleInfo.Lifespan.X, e.ParticleInfo.Lifespan.Y);
                if (e.SpawnRate > steady) { e.ParticleInfo.Size *= Math.Min(MathF.Sqrt(e.SpawnRate / steady), 1.8f); e.SpawnRate = steady; }
                var way = float3.Pack(spray.Out);
                way.GetOrthonormalBasis(out var side, out var up);
                e.LocalOffset = new float3x3(way, side, up).ToFloat4x4() * float4x4.CreateTranslation(float3.Pack(hole));
                e.Context.Vehicle = v;
                e.Context.Part = tank;
                e.Origin = v.BubbleOrigin;
                v.AddEmitter(h);
                spray.Emitters.Add(h);
            }
        }
        return spray;
    }

    // A point on the side of the tank, or on the skin round it when the tank is inside something, such as the body of a plane
    private static double3 HoleIn(Vehicle v, Part tank, double3 way, double along)
    {
        var (a, b) = tank.BoundingBoxVehicleAsmb;
        var middle = (a + b) * 0.5;
        middle.X += along * 0.5 * Math.Abs(b.X - a.X);
        var out_ = Math.Min(Math.Abs(b.Y - a.Y), Math.Abs(b.Z - a.Z)) / 2;
        var most = out_ + 1.5;
        for (var again = 0; again < 3; again++)
            foreach (var p in v.Parts.Parts)
            {
                if (ReferenceEquals(p, tank)) continue;
                var (lo, hi) = p.BoundingBoxVehicleAsmb;
                var at = middle + way * out_;
                if (at.X < Math.Min(lo.X, hi.X) || at.X > Math.Max(lo.X, hi.X)) continue;
                double Edge(double from, double dir, double l, double h) => Math.Abs(dir) < 1e-6 ? double.MaxValue : ((dir > 0 ? Math.Max(l, h) : Math.Min(l, h)) - from) / dir;
                bool inside = at.Y > Math.Min(lo.Y, hi.Y) && at.Y < Math.Max(lo.Y, hi.Y) && at.Z > Math.Min(lo.Z, hi.Z) && at.Z < Math.Max(lo.Z, hi.Z);
                if (inside && Math.Min(Edge(middle.Y, way.Y, lo.Y, hi.Y), Edge(middle.Z, way.Z, lo.Z, hi.Z)) is var skin && skin <= most) out_ = Math.Max(out_, skin);
            }
        return middle + way * (out_ + 0.02);
    }
}

// For the test bridge: how many particles each spray has in the air
public partial class Mod
{
    private static string SprayOf(object source) => !_sprays.TryGetValue(source, out var s) ? "none"
        : string.Join(" ", s.Emitters.Select(h => h.TryGet() is { } e ? $"{e.ActiveParticles}/{e.MaximumParticleCount}{(e.IsActive ? "" : " done")} {e.SpawnMode} {e.SpawnRate}/s" : "gone"));
}
