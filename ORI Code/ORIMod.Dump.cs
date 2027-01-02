using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// Emptying tanks on purpose: every fuel that an engine or a thruster burns, not only pentaborane (Onyx). Each fuel has its own button in the
// window with the tanks, and the fuel of the small thrusters (RCS) is one of them, whatever it is made of.
// The boron fuels are poisonous and burn as a flare where there is oxygen, so they are dangerous to dump low and slow. The others only blow out.
// Not in the list: solid boosters, the air and water of the crew, and a tank that the player has closed.
public partial class Mod
{
    // One line in the window
    private sealed record Supply(string Key, string Name, bool Boron, DumpLook Look, double Kg, bool Shared);

    private sealed class Dump
    {
        public Vehicle Vehicle = null!;
        public string Key = "", Name = "";
        public bool Boron;
        public DumpLook Look = Clear;
        public double KgPerSecond, TooSlow;
        public double Angle = _luck.NextDouble() * 2 * Math.PI;
        public bool Burns;                  // a flare, because there is oxygen outside
    }

    private const string RcsKey = "RCS";
    private const double LeftoverKg = 0.05;      // less than this is an empty tank

    private static readonly List<Dump> _dumps = new();

    // Which line of the window this belongs to. Null: it cannot be dumped
    private static string? DumpKeyOf(Tank tank, Mole mole)
    {
        if (!tank.PropellantUseEnabled || tank.IsMagneticTrap || mole.IsSolid || mole.SubstancePhase?.Id is not { } id) return null;
        if (IsBoronFuel(id)) return id;
        var role = tank.RoleAffinity & (ConsumerRole.Engine | ConsumerRole.Thruster);
        return role == ConsumerRole.None ? null : role == ConsumerRole.Thruster ? RcsKey : id;
    }

    // The boron fuels first, the fuel of the thrusters last
    private static List<Supply> SuppliesOf(Vehicle v)
    {
        var found = new Dictionary<string, (double Kg, SortedSet<string> Names, bool Boron, DumpLook Look, double Weight, bool Shared)>();
        foreach (var tank in v.Parts.Modules.Get<Tank>())
            foreach (var mole in tank.Moles)
            {
                if (DumpKeyOf(tank, mole) is not { } key || !(MassOf(v, mole) is var kg && kg > 0)) continue;
                var was = found.TryGetValue(key, out var x) ? x : (Kg: 0, Names: [], Boron: false, Look: Clear, Weight: 0, Shared: false);
                was.Names.Add(mole.SubstancePhase.Name);
                var look = DumpLookOf(mole.SubstancePhase.Id);
                var weight = Weight(look, kg);
                found[key] = (was.Kg + kg, was.Names, IsPentaborane(mole), Blend(was.Look, was.Weight, look, weight), was.Weight + weight, was.Shared || tank.RoleAffinity.HasFlag(ConsumerRole.Engine | ConsumerRole.Thruster));
            }
        return found.Where(f => f.Value.Kg >= (f.Value.Boron ? MinGreenKg : LeftoverKg) || DumpOf(v, f.Key) != null)
            .Select(f => new Supply(f.Key, f.Key == RcsKey ? $"RCS: {string.Join(" + ", f.Value.Names)}" : f.Value.Names.First(), f.Value.Boron, f.Value.Look, f.Value.Kg, f.Value.Shared))
            .OrderBy(s => s.Boron ? 0 : s.Key == RcsKey ? 2 : 1).ThenByDescending(s => s.Kg).ToList();
    }

    private static double KgOf(Vehicle v, string key)
    {
        var kg = 0.0;
        foreach (var tank in v.Parts.Modules.Get<Tank>())
            foreach (var mole in tank.Moles)
                if (DumpKeyOf(tank, mole) == key && MassOf(v, mole) is var m && m > 0) kg += m;
        return kg;
    }

    private static Dump? DumpOf(Vehicle v, string? key = null) => _dumps.Find(d => ReferenceEquals(d.Vehicle, v) && (key == null || d.Key == key));

    private static bool DumpsBoron(Vehicle v) => _dumps.Exists(d => d.Boron && ReferenceEquals(d.Vehicle, v));

    private static bool SetDump(Vehicle v, Supply supply, bool on)
    {
        if (DumpOf(v, supply.Key) is { } running)
        {
            if (!on) { _dumps.Remove(running); Log($"dump of {running.Name} stopped at {v.Id}"); }
            return true;
        }
        if (!on) return true;
        var kg = KgOf(v, supply.Key);
        if (kg < (supply.Boron ? MinGreenKg : LeftoverKg)) return false;
        _dumps.Add(new Dump { Vehicle = v, Key = supply.Key, Name = supply.Name, Boron = supply.Boron, Look = supply.Look, KgPerSecond = Math.Max(kg / Math.Max(DumpSeconds, 1), 0.1) });
        Log($"dumping {supply.Name} from {v.Id} ({kg:F0} kg)");
        return true;
    }

    // One check: what blows out, whom it poisons, and whether the flare reaches the tanks
    private void UpdateDumps(double step)
    {
        for (var i = _dumps.Count - 1; i >= 0; i--)
        {
            var dump = _dumps[i];
            var v = dump.Vehicle;
            if (v.IsDisposed || KgOf(v, dump.Key) < (dump.Boron ? MinGreenKg : LeftoverKg))
            {
                Log($"dump of {dump.Name} finished at {v.Id}");
                _dumps.RemoveAt(i);
                continue;
            }
            lock (_toDrain) _toDrain.Add((v, null, dump.KgPerSecond * step, dump.Key));
            if (!dump.Boron) continue;
            var burns = IgnitionEnabled && CanIgnite(v);
            _fumes.Add(new Fumes(v.GetPositionEcl(), DumpFumesRadius, burns ? 0.3 : 0.8));   // most of a flare's fuel burns up
            dump.Burns = burns;
            if (!burns || GroundSpeed(v) >= DumpSafeSpeed) { dump.TooSlow = 0; continue; }
            if ((dump.TooSlow += step) < DumpFireSeconds) continue;
            SetOnFire(v, "the flare reached the tanks");
            _dumps.RemoveAt(i);
        }
    }

    // At the game's safe moment (DrainOutflows)
    private static void DrainDump(Vehicle v, string key, double kg)
    {
        var total = KgOf(v, key);
        if (total <= 0) return;
        var share = Math.Min(kg / total, 1);   // every tank goes down together
        foreach (var tank in v.Parts.Modules.Get<Tank>())
            foreach (var mole in tank.Moles)
            {
                if (DumpKeyOf(tank, mole) != key) continue;
                var state = v.Parts.Moles.GetModuleAndAllMutableStatesForInitialization(mole);
                mole.ConsumeStored(ref state.State, (float)(Math.Max(MassOf(v, mole), 0) * share));
            }
    }

    // ---------------------------------------------------------------- the buttons

    private readonly List<Supply> _supplies = new();
    private static bool _tankShow;               // the menu asks for it: into the game's window, open and in front, wherever it was
    private static bool _tankClosed;             // the player closed the window. It comes back with a leak, with another craft, and from the menu

    private void DrawDumpRows(Vehicle v)
    {
        if (_supplies.Count == 0) return;
        ConsoleWidgets.RegionHeader("DUMP FUEL");
        var em = ImGui.GetFontSize();
        float wide = 0;
        foreach (var s in _supplies) wide = Math.Max(wide, ImGui.CalcTextSize(s.Name).X);
        foreach (var s in _supplies)
        {
            var on = DumpOf(v, s.Key) != null;
            ImGui.AlignTextToFramePadding();
            PlainText(s.Name, on ? WarningColor : null);
            ImGui.SameLine(wide + 1.5f * em);
            PlainText(s.Kg < 100 ? $"{s.Kg:F1} kg" : $"{s.Kg:N0} kg", on ? WarningColor : null);
            ImGui.SameLine(wide + 7.5f * em);
            if (ConsoleWidgets.Button(on ? "STOP" : "DUMP", $"dump {s.Key}", new float2(4.5f * em, ConsoleStyle.FrameHeightPx))) SetDump(v, s, !on);
            ImGui.SetItemTooltip(s.Boron
                ? $"Empties these tanks in about {DumpSeconds:F0} seconds, in every stage.\nWithout oxygen outside this only poisons kittens close by.\nIn air it burns: keep above {DumpSafeSpeed:F0} m/s, or the flame reaches the tanks."
                : s.Key == RcsKey ? $"Empties the tanks of the small thrusters in about {DumpSeconds:F0} seconds. After that they cannot turn the craft any more.\nA lighter capsule falls slower under its parachutes."
                : $"Empties these tanks in about {DumpSeconds:F0} seconds, in every stage. It does not burn or poison anyone.\nClose a tank in its own window first to keep what is in it." + (s.Shared ? "\nThe small thrusters use some of these tanks too." : ""));
        }
    }
}
