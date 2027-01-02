using Brutal.Numerics;
using KSA;

namespace PentARA;

// Blast damage. The game's explosions are only for show: nothing near one is harmed. With this on, every explosion sends out
// a pressure wave that gets weaker with distance, and a part breaks when the pressure is too much for it. So a big
// explosion takes the rocket with it, a smaller one only the parts close by, and a small one nothing at all.
// On by default; the switch is in the menu.
public partial class Mod
{
    private static bool BlastEnabled = true;
    private static double BlastStrength = 1;              // 1 = as calculated, 2 = twice the pressure

    private const double BlastYield = 0.05;               // kg of TNT that 1 kg of propellant counts as: most of it burns instead of detonating
    private const double BlastShareOfCrash = 0.25;        // the game knows how hard a hit a part survives; a pressure wave all round it needs less
    private const double BlastInVacuum = 0.3;             // share of the pressure that is left with no air to carry it
    private const double BlastMinMetres = 1;              // the formula goes wild any closer
    private const double BlastMinPascals = 25000;         // the weakest part the game can have breaks at this, so nothing further out is looked at
    private const int BlastPartsPerFrame = 6;             // breaking parts off is slow work for the game, so a big blast takes a few frames

    private sealed class BlastDamage
    {
        public Vehicle Vehicle = null!;      // as it was when the blast hit
        public bool WholeVehicle;
        public readonly List<Part> Parts = new();
    }

    private static readonly Queue<BlastDamage> _blastDamage = new();
    private static readonly HashSet<Part> _blastHit = new();   // already broken or about to be, so one part does not break twice

    // Pressure in pascals this far from an explosion (Mills' formula for TNT, the usual one for structures)
    private static double BlastPressure(double tntKg, double metres, double airPa)
    {
        var z = Math.Max(metres, BlastMinMetres) / Math.Cbrt(tntKg);
        var kPa = 1772 / (z * z * z) - 114 / (z * z) + 108 / z;
        return Math.Max(kPa, 0) * 1000 * BlastStrength * (BlastInVacuum + (1 - BlastInVacuum) * Math.Clamp(airPa / 101325, 0, 1));
    }

    // Beyond this nothing can break
    private static double BlastReach(double tntKg, double airPa)
    {
        double near = 0, far = 5000;
        if (BlastPressure(tntKg, BlastMinMetres, airPa) < BlastMinPascals) return 0;
        for (var i = 0; i < 24; i++)
        {
            var middle = (near + far) / 2;
            if (BlastPressure(tntKg, middle, airPa) > BlastMinPascals) near = middle; else far = middle;
        }
        return far;
    }

    // Is this part, or this craft, breaking because of another explosion?
    private static bool BrokenByBlast(Vehicle vehicle, Part? part)
    {
        if (_blastHit.Count == 0) return false;
        if (part != null) return _blastHit.Contains(part);
        foreach (var p in vehicle.Parts.Parts) if (_blastHit.Contains(p)) return true;
        return false;
    }

    // Called when the game queues an explosion. Everything is still where it was then, so what breaks is decided here; it is
    // only broken in the next frames (BlastPostfix), because the game is halfway through taking a vehicle apart.
    private static void Blast(Vehicle vehicle, Part? part, double propellantKg, double airPa)
    {
        if (!BlastEnabled) return;
        var tnt = propellantKg * BlastYield;
        if (!(tnt > 0) || Universe.CurrentSystem is not { } system) return;
        var reach = BlastReach(tnt, airPa);
        if (reach <= 0) return;

        var owner = part?.Tree?.OwningVehicle ?? vehicle;
        var centre = part != null ? PartCentre(owner, part, out _) : owner.GetPositionEcl();
        if (part != null) _blastHit.Add(part);
        BlastKittens(owner, tnt, centre, airPa);

        int broken = 0, looked = 0;
        foreach (var a in system.All.UnsafeAsList())
        {
            if (a is not Vehicle v || v is KittenEva || v.IsDisposed) continue;
            if (part == null && ReferenceEquals(v, owner)) continue;   // it is gone already
            if ((v.GetPositionEcl() - centre).Length() > reach + v.BoundingSphereRadiusBody + 10) continue;

            BlastDamage? damage = null;
            var parts = v.Parts.Parts;
            for (var i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                looked++;
                if (_blastHit.Contains(p)) continue;
                var pressure = BlastPressure(tnt, DistanceToPart(v, p, centre), airPa);
                if (pressure < p.CrashTolerancePascals * BlastShareOfCrash)
                {
                    if (SlowLeaksEnabled && p.Modules.Get<Tank>().Length > 0)       // it held, but maybe only just
                        MayLeak(v, p, KnockChance(pressure / (p.CrashTolerancePascals * BlastShareOfCrash)), "blast");
                    continue;
                }
                (damage ??= new BlastDamage { Vehicle = v }).Parts.Add(p);
            }
            if (damage == null) continue;
            foreach (var p in damage.Parts) _blastHit.Add(p);
            broken += damage.Parts.Count;
            // the game's own rule for a crash: with half of the parts gone, the vehicle is
            damage.WholeVehicle = damage.Parts.Count >= 2 && damage.Parts.Count >= parts.Length * 0.5;
            _blastDamage.Enqueue(damage);
        }
        Log($"blast at {owner.Id}: {propellantKg:F0} kg of propellant like {tnt:F1} kg of TNT, reaches {reach:F0} m, breaks {broken} of {looked} part(s) near it");
    }

    private static double3 PartCentre(Vehicle v, Part part, out double3 half)
    {
        var (a, b) = part.BoundingBoxVehicleAsmb;
        half = new double3(Math.Abs(b.X - a.X) / 2, Math.Abs(b.Y - a.Y) / 2, Math.Abs(b.Z - a.Z) / 2);
        var middle = (a + b) * 0.5;
        return v.GetPositionEcl() + v.PosAsmbToBody(middle).Transform(v.Body2Cce);
    }

    // From a point to the nearest side of the box round a part
    private static double DistanceToPart(Vehicle v, Part part, double3 point)
    {
        var to = point - PartCentre(v, part, out var half);
        var turn = v.Asmb2Cce;
        double Outside(double3 axis, double size) => Math.Max(Math.Abs(double3.Dot(to, axis.Transform(turn))) - size, 0);
        var x = Outside(new double3(1, 0, 0), half.X);
        var y = Outside(new double3(0, 1, 0), half.Y);
        var z = Outside(new double3(0, 0, 1), half.Z);
        return Math.Sqrt(x * x + y * y + z * z);
    }

    // Right after the game carries out its own queued explosions and removals. That is the one moment in a frame when vehicles
    // may be taken apart: at any other, they can still be moving in the physics.
    private static void BlastPostfix()
    {
        try { DrainOutflows(); BlastUpdate(); }
        catch (Exception e) { _blastDamage.Clear(); Log($"blast error: {e}"); }
    }

    // Break what the blasts hit, a few parts at a time
    private static void BlastUpdate()
    {
        if (_blastDamage.Count == 0)
        {
            if (_blastHit.Count > 0) _blastHit.Clear();
            return;
        }
        var left = BlastPartsPerFrame;
        while (left > 0 && _blastDamage.Count > 0)
        {
            var damage = _blastDamage.Peek();
            if (damage.WholeVehicle && !damage.Vehicle.IsDisposed)
            {
                _blastDamage.Dequeue();
                new PartFailureEvent { DestroyWholeVehicle = true, FailedParts = damage.Parts }.Apply(damage.Vehicle);
                return;
            }
            // one vehicle at a time: an earlier break can have put the parts on different pieces
            Vehicle? on = null;
            var now = new List<Part>();
            for (var i = damage.Parts.Count - 1; i >= 0 && now.Count < left; i--)
            {
                var owner = damage.Parts[i].Tree?.OwningVehicle;
                if (owner == null || owner.IsDisposed || !owner.Parts.Contains(damage.Parts[i])) { damage.Parts.RemoveAt(i); continue; }
                on ??= owner;
                if (!ReferenceEquals(owner, on)) continue;
                now.Add(damage.Parts[i]);
                damage.Parts.RemoveAt(i);
            }
            if (damage.Parts.Count == 0) _blastDamage.Dequeue();
            if (on == null) continue;
            left -= now.Count;
            new PartFailureEvent { DestroyWholeVehicle = false, FailedParts = now }.Apply(on);
        }
    }

    // The fire has reached the tanks. Without blast damage the whole vehicle goes up; with it each tank does, and what that
    // breaks depends on how much was in them.
    private static bool CookOffTanks(Vehicle v)
    {
        if (!BlastEnabled) return false;
        var damage = new BlastDamage { Vehicle = v };
        var parts = v.Parts.Parts;
        for (var i = 0; i < parts.Length; i++)
            foreach (var tank in parts[i].Modules.Get<Tank>())
                if (HoldsPentaborane(v, tank) && _blastHit.Add(parts[i])) { damage.Parts.Add(parts[i]); break; }
        if (damage.Parts.Count > 0) _blastDamage.Enqueue(damage);
        return true;
    }
}

// For tests: the bridge command "breakpart" breaks the parts whose name has "part" in it, in the way a blast or a crash does.
public partial class Mod
{
    private BridgeReply BreakPart(BridgeRequest command)
    {
        if (VehicleNamed(command.String("vehicle")) is not { } v) return Failed("no such vehicle");
        if (command.String("part") is not { Length: > 0 } name) return Failed("say which part");
        var damage = new BlastDamage { Vehicle = v };
        foreach (var p in v.Parts.Parts) if (p.Template.Id.Contains(name, StringComparison.OrdinalIgnoreCase)) damage.Parts.Add(p);
        if (damage.Parts.Count == 0) return Failed("no part with that name");
        _blastDamage.Enqueue(damage);
        return Done(new() { ["breaks"] = damage.Parts.Select(p => p.Template.Id).ToArray() });
    }
}
