using System.Reflection;
using KSA;

namespace PentARA;

// Fuel-aware explosions: what an explosion released decides how it looks. Pentaborane burns green, sized by how much of it
// there was; other fuels keep the game's own explosion, sized by their share; a part with neither explodes as stock.
//
// The fuel is measured when the game queues a destruction, before the tanks are emptied, because by the time the
// fireball spawns the tanks are empty or the vehicle is gone.
public partial class Mod
{
    // What an explosion released, measured from the tanks of the part that failed, or of the whole vehicle
    internal readonly record struct FuelMix(double PentaboraneKg, double OtherKg, double OxidiserKg, int PentaTanks, int OtherTanks, bool MassKnown)
    {
        // Of the fuel that burns (oxidisers feed whichever fuel is there): 0 = no pentaborane, 1 = only pentaborane.
        // NaN when the masses could not be read.
        public double PentaShare => !MassKnown ? double.NaN : PentaboraneKg + OtherKg > 0 ? PentaboraneKg / (PentaboraneKg + OtherKg) : 0;

        public override string ToString() => MassKnown
            ? $"pentaborane {PentaboraneKg:F0} kg, other fuel {OtherKg:F0} kg, oxidiser {OxidiserKg:F0} kg ({PentaShare:P0} pentaborane)"
            : $"{PentaTanks} tank(s) with pentaborane, {OtherTanks} without (masses unknown)";
    }

    private static bool FuelAwareExplosions = true;   // false = as before v0.2.3: anything on a pentaborane vehicle explodes green
    private const double MinGreenKg = 1;             // less pentaborane than this counts as none: no green explosion, leak or fire

    // One part, or a whole vehicle -> what it released, and when
    private static readonly Dictionary<string, (FuelMix Mix, long At)> _releasedFuel = new();
    private static (FuelMix Mix, long At) _lastReleased;     // the latest whole vehicle, for a fireball that lost track of its vehicle

    // The part itself, not its id: every tank of one type has the same id
    private static string FuelKey(Vehicle vehicle, Part? part) =>
        part != null ? "part " + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(part) : "vehicle " + vehicle.Id;

    // Things a fuel burns with, and things that do not burn at all: neither decides the colour
    private static readonly string[] NotFuel = { "O2(", "N2O4(", "H2O2(", "HTP(", "F2(", "LOX(", "N2(", "He(", "Ar(", "Xe(", "Kr(", "Ne(", "H2O(", "CO2(" };

    private static bool IsFuel(Mole mole)
    {
        var id = mole.SubstancePhase?.Id ?? "";
        foreach (var n in NotFuel) if (id.StartsWith(n, StringComparison.Ordinal)) return false;
        return true;
    }

    private static FuelMix MeasureFuel(Vehicle vehicle, Part? part)
    {
        if (part?.Tree?.OwningVehicle is { } owner) vehicle = owner;   // a part that broke off is measured where it is now
        double penta = 0, other = 0, oxidiser = 0;
        int pentaTanks = 0, otherTanks = 0;
        var known = true;

        var tanks = part != null ? part.Modules.Get<Tank>() : vehicle.Parts.Modules.Get<Tank>();
        foreach (var tank in tanks)
        {
            var hasPenta = false;
            var hasOther = false;
            foreach (var mole in tank.Moles)
            {
                var isPenta = IsPentaborane(mole);
                var kg = MassOf(vehicle, mole);
                if (double.IsNaN(kg)) known = false;
                else if (isPenta) penta += kg;
                else if (IsFuel(mole)) other += kg;
                else oxidiser += kg;
                if (isPenta) hasPenta = true; else hasOther = true;
            }
            if (hasPenta) pentaTanks++;
            else if (hasOther) otherTanks++;
        }
        return new FuelMix(penta, other, oxidiser, pentaTanks, otherTanks, known);
    }

    private static void RememberReleasedFuel(Vehicle vehicle, Part? part)
    {
        try
        {
            var mix = MeasureFuel(vehicle, part);
            lock (_releasedFuel)
            {
                // one explosion can report twice; the first time is the one with the tanks still full
                var key = FuelKey(vehicle, part);
                if (_releasedFuel.TryGetValue(key, out var had) && Environment.TickCount64 - had.At < RecentMilliseconds
                    && had.Mix.PentaboraneKg + had.Mix.OtherKg > mix.PentaboraneKg + mix.OtherKg) return;
                _releasedFuel[key] = (mix, Environment.TickCount64);
                if (part == null && mix.PentaboraneKg >= MinGreenKg) _lastReleased = (mix, Environment.TickCount64);
            }
        }
        catch (Exception e) { Log($"fuel measure error: {e.Message}"); }
    }

    // What this explosion released: as remembered, or measured now when the game never announced it
    private static FuelMix? ReleasedFuel(Vehicle? vehicle, Part? part)
    {
        var now = Environment.TickCount64;
        lock (_releasedFuel)
        {
            if (vehicle == null) return now - _lastReleased.At < RecentMilliseconds && _lastReleased.At != 0 ? _lastReleased.Mix : null;
            if (_releasedFuel.TryGetValue(FuelKey(vehicle, part), out var r) && now - r.At < RecentMilliseconds) return r.Mix;
        }
        return MeasureFuel(vehicle, part);
    }

    // Kilograms in a tank entry. The entry itself only describes the substance; how much is left is in the vehicle's
    // state list. NaN when the entry is not part of this vehicle (any more).
    private static double MassOf(Vehicle vehicle, Mole mole)
    {
        try { return vehicle.Parts.Moles.GetState(mole).Mass; }
        catch { return double.NaN; }
    }

    // Every number on a tank entry and its substance, so the right mass field can be picked from a real game
    private static Dictionary<string, object?> DescribeMole(Vehicle vehicle, Mole mole)
    {
        var data = new Dictionary<string, object?>();
        void Add(string prefix, object? target)
        {
            if (target == null) return;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            foreach (var p in target.GetType().GetProperties(flags))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                try
                {
                    var v = p.GetValue(target);
                    if (v is double or float or int or long or string or bool) data[prefix + p.Name] = v;
                }
                catch { }
            }
            foreach (var f in target.GetType().GetFields(flags))
            {
                var v = f.GetValue(target);
                if (v is double or float or int or long or string or bool) data[prefix + f.Name] = v;
            }
        }
        Add("", mole);
        try { Add("SubstancePhase.", KsaReflect.Get(mole, "SubstancePhase")); } catch { }
        data["_type"] = mole.GetType().FullName;
        data["_mass_kg"] = MassOf(vehicle, mole);
        return data;
    }
}
