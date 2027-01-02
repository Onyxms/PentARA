using System.Collections.Concurrent;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// Pentaborane that gets out slowly: tanks that leak after a knock, and tanks that are emptied on purpose.
//
// What leaves the tank is poisonous to kittens close by. Where there is no oxygen that is all it is. In air it burns: a leak
// soaks the insulation and sets the rocket on fire after a while, and a dump burns as a flare that is safe only while the
// rocket moves fast enough to leave the flame behind.
public partial class Mod
{
    private static bool SlowLeaksEnabled = true;
    private static double SlowLeakMinutes = 4;            // a full tank is empty after this long
    private static double SlowLeakFireSeconds = 25;       // in air, until a leak catches fire
    private static double SlowLeakRepairSeconds = 8;      // a kitten has to stay beside the tank this long to seal it
    private static double SlowLeakChance = 0.5;           // that a tank which just survived a hard knock leaks
    private static double HardLandingSpeed = 6;           // m/s; faster touchdowns can crack a tank

    private static bool DumpEnabled = true;
    private static double DumpSeconds = 60;               // full to empty
    private static double DumpSafeSpeed = 30;             // m/s; slower than this in air, the flare stays with the rocket
    private static double DumpFireSeconds = 12;           // and sets it on fire after this long

    private static double RepairReach = 4;                 // metres from the tank
    private const double LeakFumesRadius = 15, DumpFumesRadius = 60;
    private const int MaxLeaks = 12;

    private sealed class Outflow
    {
        public Part Part = null!;           // the leaking tank
        public double KgPerSecond;
        public double Started;              // game time
        public double InAir, Repair;        // seconds
        public double FireAfter;
        public bool Told;
        public string? Why;                 // what made the hole, for the incident report, also after loading a save
        public double Angle = _luck.NextDouble() * 2 * Math.PI, Along = 0.5 - _luck.NextDouble();      // where the hole is: round the tank and along it
    }

    private readonly record struct Fumes(double3 PositionEcl, double Radius, double Strength);

    private static readonly List<Outflow> _leaks = new();
    private static readonly List<Outflow> _fires = new();                               // leaks that caught fire: a flame out of the hole until the tanks go
    private static readonly List<Fumes> _fumes = new();                                 // what the poison check looks at, made again every check
    private static readonly List<(Vehicle Vehicle, Part? Part, double Kg, string? Dump)> _toDrain = new();   // taken out at the game's safe moment. Dump: which fuel is emptied on purpose, see ORIMod.Dump.cs
    private static readonly Dictionary<string, (Vehicle Vehicle, double Speed)> _lastSpeed = new();               // vehicle -> speed over the ground at the last check
    private static readonly Dictionary<Vehicle, (double At, double Chance)> _shaken = new();                    // craft -> its last knock, and how likely that made a leak
    private static readonly ConcurrentDictionary<Part, (double Share, double At, double Speed, double Energy, double3? Where)> _knocks = new();              // part -> the hardest it was hit in the knock going on now
    private static readonly List<(Part Tank, double Chance, string Why)> _besideFailed = new();                 // tanks next to the parts that are breaking off right now
    private static readonly Random _luck = new();

    private static void ForgetLeaks()
    {
        lock (_leaks) { _leaks.Clear(); StopSprays(); }
        _dumps.Clear();
        lock (_leaks) _fires.Clear();
        _fumes.Clear();
        _lastSpeed.Clear();
        _shaken.Clear();
        _knocks.Clear();
        _besideFailed.Clear();
        lock (_toDrain) _toDrain.Clear();
    }

    private static double PentaboraneIn(Vehicle v, Part? part)
    {
        var kg = 0.0;
        foreach (var tank in part != null ? part.Modules.Get<Tank>() : v.Parts.Modules.Get<Tank>())
            foreach (var mole in tank.Moles)
                if (IsPentaborane(mole) && MassOf(v, mole) is var m && m > 0) kg += m;
        return kg;
    }

    // ---------------------------------------------------------------- knocks: what makes a tank leak
    //
    // Not every bump: a tank leaks after a knock that nearly broke it. The game adds up how hard every part is hit and knows what it can take.
    //  - hit itself: nothing below half of what it can take, and from there the closer to breaking, the likelier
    //  - the part next to it is hit that hard, such as the engine under it in a hard landing: a little less likely
    //  - the part next to it breaks off: likely for an engine, hardly for a small thing like an antenna. Tanks further away have nothing of it
    //  - a hard landing on legs, which the game does not count as a hit: the lowest tank
    //  - another craft or a piece of debris runs into it: by the energy of the hit (ORIMod.Collisions.cs)
    //  - an explosion that it only just survived (ORIMod.Blast.cs)
    // All of it times the setting "Chance of a leak".

    private const double KnockFrom = 0.5;            // of what a part can take
    private const double KnockSeconds = 0.6;         // without a new hit, and the knock is over
    private const double SameKnockSeconds = 10;      // for the whole craft: many hits in a row, or on many tanks at once, are one knock, as bad as the worst of them
    private const double HeavyPart = 500;            // kg: a part this heavy tears at the tank when it breaks off

    private static double KnockChance(double share) => share < KnockFrom ? 0 : 0.3 + 0.7 * Math.Min((share - KnockFrom) / (1 - KnockFrom), 1);

    // A tank took a knock that did not break it. chance: 0 to 1, times the setting.
    private static void MayLeak(Vehicle v, Part part, double chance, string why, double3? where = null)
    {
        if (!SlowLeaksEnabled || chance <= 0) return;
        var now = Universe.GetElapsedSeconds();
        if (_shaken.TryGetValue(v, out var last) && now - last.At is >= 0 and < SameKnockSeconds)
        {
            if (chance <= last.Chance) return;
            var more = (chance - last.Chance) / (1 - last.Chance * SlowLeakChance);      // the part of the chance that has not been drawn yet
            _shaken[v] = (last.At, chance);
            chance = more;
        }
        else
        {
            if (_shaken.Count > 200) _shaken.Clear();
            _shaken[v] = (now, chance);
        }
        if (_luck.NextDouble() < chance * SlowLeakChance) StartLeak(v, part, 0, why, where);
        else if (BridgeEnabled && PentaboraneIn(v, part) >= MinGreenKg) Log($"no leak in {part.Id} at {v.Id}: {why}, chance {chance * SlowLeakChance:P0}");
    }

    // Runs in the game's physics, just after it looked for parts that break
    private static void KnockPostfix(VehicleUpdateState vehicleState)
    {
        if (!SlowLeaksEnabled || vehicleState.IsKitten) return;
        try
        {
            var handles = vehicleState.BepuHandles;
            var parts = handles.ContactParts;
            var hits = handles.ContactAccumulators;
            for (var i = 0; i < parts.Length; i++)
            {
                var pressure = PartStructuralLimits.AccumulatedPressure(hits[i]);
                if (!(pressure > PartStructuralLimits.MinPressure * KnockFrom)) continue;       // no part is weaker than that
                var share = pressure / parts[i].CrashTolerancePascals;
                if (!(share >= KnockFrom)) continue;
                NoteKnock(parts[i], share, 0, 0, null);
            }
        }
        catch (Exception e) { if (_knockErrors++ == 0) Log($"knock patch error: {e}"); }
    }
    private static int _knockErrors;

    // speed, energy and the place (in the craft's own directions): only for a hit by another craft
    private static void NoteKnock(Part part, double share, double speed, double energy, double3? where)
    {
        var now = Universe.GetElapsedSeconds();
        _knocks.AddOrUpdate(part, (share, now, speed, energy, where), (_, old) => old.Share >= share ? old with { At = now } : (share, now, speed, energy, where));
    }

    // Knocks that are over: did a tank crack?
    private static void SettleKnocks()
    {
        if (_knocks.IsEmpty) return;
        var now = Universe.GetElapsedSeconds();
        foreach (var (part, knock) in _knocks.ToArray().OrderByDescending(k => k.Value.Share * (k.Key.Modules.Get<Tank>().Length > 0 ? 2 : 1)))     // the tank that was hit first, then what is beside a hit part
        {
            if (now - knock.At is >= 0 and < KnockSeconds) continue;
            _knocks.TryRemove(part, out _);
            if (part.Tree?.OwningVehicle is not { IsDisposed: false } v || !v.Parts.Contains(part)) continue;      // it broke off after all
            var chance = KnockChance(knock.Share);
            var hit = knock.Energy > 0 ? $"hit by another craft at {knock.Speed:F1} m/s, {knock.Energy / 1000:F0} kJ" : $"hit at {knock.Share * 100:F0}% of what it can take";
            if (part.Modules.Get<Tank>().Length > 0) MayLeak(v, part, chance, hit, knock.Where);
            else foreach (var tank in TanksBeside(part)) MayLeak(v, tank, chance * 0.7 * WeightOf(part), $"{part.Template.Id} beside it {hit}");
        }
    }

    private static double WeightOf(Part part) => Math.Clamp(part.ComputeSubtreeInertMass() / HeavyPart, 0.05, 1);

    // The tanks a part is attached to, also with one part in between, such as the pipes or a plate under an engine
    private static List<Part> TanksBeside(Part part)
    {
        var tanks = new List<Part>();
        var seen = new List<Part> { part };
        for (int step = 0, from = 0; step < 2; step++)
        {
            var end = seen.Count;
            for (; from < end; from++)
                foreach (var c in seen[from].Connections)
                {
                    var next = c.OtherPart(seen[from]).FullPart;
                    if (seen.Contains(next)) continue;
                    if (next.Modules.Get<Tank>().Length > 0) { if (!tanks.Contains(next)) tanks.Add(next); }
                    else seen.Add(next);
                }
        }
        return tanks;
    }

    // Before the game breaks parts off (FailurePrefix), while they are still attached
    private static void NoteBesideFailed(List<Part> failed)
    {
        _besideFailed.Clear();
        if (!SlowLeaksEnabled) return;
        foreach (var part in failed)
            foreach (var tank in TanksBeside(part))
                if (!failed.Contains(tank)) _besideFailed.Add((tank, WeightOf(part), $"{part.Template.Id} broke off beside it"));
    }

    // And after it (FailurePostfix)
    private static void ShakeBesideFailed()
    {
        foreach (var (tank, chance, why) in _besideFailed)
            if (tank.Tree?.OwningVehicle is { IsDisposed: false } v) MayLeak(v, tank, chance, why);
        _besideFailed.Clear();
    }

    private static bool StartLeak(Vehicle v, Part part, double kgPerSecond, string why, double3? where = null)
    {
        var kg = PentaboraneIn(v, part);
        if (kg < MinGreenKg) return false;
        lock (_leaks)
        {
            if (_leaks.Count >= MaxLeaks || _leaks.Exists(l => ReferenceEquals(l.Part, part))) return false;
            var leak = new Outflow
            {
                Part = part, Started = Universe.GetElapsedSeconds(), Why = why,
                KgPerSecond = kgPerSecond > 0 ? kgPerSecond : Math.Max(kg / Math.Max(SlowLeakMinutes * 60, 1), 0.05),
                FireAfter = SlowLeakFireSeconds * (0.7 + 0.6 * _luck.NextDouble()),
            };
            if (where is { } hole)      // where it was hit
            {
                var (a, b) = part.BoundingBoxVehicleAsmb;
                var middle = (a + b) * 0.5;
                leak.Angle = Math.Atan2(hole.Z - middle.Z, hole.Y - middle.Y);
                leak.Along = Math.Clamp((hole.X - middle.X) / Math.Max(Math.Abs(b.X - a.X) * 0.5, 0.1), -0.8, 0.8);
            }
            _leaks.Add(leak);
        }
        Log($"slow leak at {v.Id} in {part.Id} ({why}, {kg:F0} kg in the tank)");
        TellLeak(v, kg, why);
        return true;
    }

    // So that a leak and a broken tank are never mistaken for each other. One rocket can lose many tanks at once: said once.
    private static void TellBroken(Vehicle v)
    {
        if (!SlowLeaksEnabled || !ExposureWarnings) return;
        var now = Universe.GetElapsedSeconds();
        if (now - _toldBroken is >= 0 and < 5) return;
        _toldBroken = now;
        TimedAlert.CreateWarning($"{v.Id}: a pentaborane tank BROKE OPEN", 6);
    }
    private static double _toldBroken = double.NegativeInfinity;

    // The button in the menu, and the test bridge: one of the pentaborane tanks of the craft being flown that do not leak yet
    private static bool LeakNow()
    {
        if (Program.ControlledVehicle is not { IsDisposed: false } v || v is KittenEva) return false;
        var parts = v.Parts.Parts.ToArray();
        foreach (var part in parts.OrderBy(_ => _luck.Next()))
            if (part.Modules.Get<Tank>().Length > 0 && StartLeak(v, part, 0, "button in the menu")) return true;
        return false;
    }


    private static double GroundSpeed(Vehicle v) => v.GetSurfaceSpeed();

    private void SetOnFire(Vehicle v, string why, string? hole = null)
    {
        lock (_burning)
        {
            if (!IgnitionEnabled || _burning.ContainsKey(v.Id)) return;
            _burning[v.Id] = Universe.GetElapsedSeconds();
        }
        Log($"pentaborane ignites at {v.Id} ({why}); the fire will spread in {CookOffSeconds:F0} s");
        TellFire(v, why, hole);
        TimedAlert.CreateWarning($"{v.Id}: FIRE in the pentaborane tanks", 6);
    }

    // One check. Runs before the doses, so the fumes are where the vehicles are now.
    private void UpdateOutflows(double step, long now)
    {
        _fumes.Clear();
        if (SlowLeaksEnabled) { SettleKnocks(); WatchLandings(); }
        else lock (_leaks) _leaks.Clear();
        if (!DumpEnabled) _dumps.Clear();

        lock (_leaks)
            for (var i = _leaks.Count - 1; i >= 0; i--)
            {
                var leak = _leaks[i];
                if (leak.Part.Tree?.OwningVehicle is not { IsDisposed: false } v || !v.Parts.Contains(leak.Part) || PentaboraneIn(v, leak.Part) < MinGreenKg)
                {
                    _leaks.RemoveAt(i);
                    continue;
                }
                if (!leak.Told)
                {
                    leak.Told = true;
                    if (ExposureWarnings) TimedAlert.CreateWarning(IgnitionEnabled && CanIgnite(v) ? $"{v.Id}: pentaborane LEAK, it will catch fire soon" : $"{v.Id}: pentaborane leak", 6);
                }
                lock (_toDrain) _toDrain.Add((v, leak.Part, leak.KgPerSecond * step, null));
                var at = PartCentre(v, leak.Part, out _);
                _fumes.Add(new Fumes(at, LeakFumesRadius, 0.2));       // a kitten can walk 15 m and seal it, and just lives

                if (IgnitionEnabled && CanIgnite(v) && (leak.InAir += step) >= leak.FireAfter)
                {
                    SetOnFire(v, "slow leak", leak.Why);
                    _fires.Add(leak);
                    _leaks.RemoveAt(i);
                    continue;
                }
                if (MendedBy(v, leak, step) is { } kitten)
                {
                    Log($"{kitten} sealed the leak in {leak.Part.Id} on {v.Id}");
                    TellSealed(v, kitten);
                    if (ExposureWarnings) TimedAlert.CreateWarning($"{kitten} sealed the leak on {v.Id}. With tape.", 6);
                    _leaks.RemoveAt(i);
                }
            }

        UpdateDumps(step);
        lock (_leaks) UpdateSprays();
    }

    // The name of the kitten that finished sealing this leak, if one did
    private string? MendedBy(Vehicle v, Outflow leak, double step)
    {
        foreach (var kitten in _kittens)
        {
            if (_pending.Contains(kitten.Id) || DistanceToPart(v, leak.Part, kitten.GetPositionEcl()) > RepairReach) continue;
            return (leak.Repair += step) >= SlowLeakRepairSeconds ? kitten.Id : null;
        }
        leak.Repair = 0;
        return null;
    }

    // A vehicle that was coming down fast and now stands still has landed hard
    private void WatchLandings()
    {
        foreach (var v in _vehicles)
        {
            if (v.IsDisposed || !_pentaVehicles.Contains(v.Id)) continue;
            var speed = GroundSpeed(v);
            // the same craft, not just one with its name: a new launch or a revert puts a craft of the same name on the pad
            var had = _lastSpeed.TryGetValue(v.Id, out var last) && ReferenceEquals(last.Vehicle, v);
            var before = last.Speed;
            _lastSpeed[v.Id] = (v, speed);
            if (!had || before < HardLandingSpeed || speed > before * 0.4) continue;
            if (!OnTheGround(v)) continue;
            RememberLanding(v, before);
            if (LowestTank(v) is { } tank) MayLeak(v, tank, Math.Clamp((before - HardLandingSpeed) / 10 + 0.3, 0, 1), $"landed at {before:F0} m/s");
        }
    }

    // How strongly leaks and dumps reach a kitten, 0 to 1
    private static double FumesRate(double3 kittenEcl)
    {
        var worst = 0.0;
        foreach (var f in _fumes)
        {
            var d = (kittenEcl - f.PositionEcl).Length();
            if (d < f.Radius) worst = Math.Max(worst, f.Strength * (1 - d / f.Radius));
        }
        return worst;
    }

    // At the game's safe moment (with BlastPostfix): the tanks can be changed here
    private static void DrainOutflows()
    {
        lock (_toDrain)
        {
            foreach (var (v, part, kg, dump) in _toDrain)
            {
                if (v.IsDisposed || (part != null && !v.Parts.Contains(part))) continue;
                _lighter.Add(v);
                if (dump != null) { DrainDump(v, dump, kg); continue; }
                var total = PentaboraneIn(v, part);
                if (total <= 0) continue;
                var share = Math.Min(kg / total, 1);   // every tank goes down together
                foreach (var tank in part != null ? part.Modules.Get<Tank>() : v.Parts.Modules.Get<Tank>())
                    foreach (var mole in tank.Moles)
                    {
                        if (!IsPentaborane(mole)) continue;
                        var state = v.Parts.Moles.GetModuleAndAllMutableStatesForInitialization(mole);
                        mole.ConsumeStored(ref state.State, (float)(MassOf(v, mole) * share));
                    }
            }
            _toDrain.Clear();
        }
        WeighAgain();
    }

    // The game weighs a craft again when its own engines take fuel. Without this, a coasting craft keeps the weight of what it lost
    private static readonly HashSet<Vehicle> _lighter = new();
    private static long _weighedAt;

    private static void WeighAgain()
    {
        if (_lighter.Count == 0 || Environment.TickCount64 - _weighedAt < 250) return;
        _weighedAt = Environment.TickCount64;
        foreach (var v in _lighter) if (!v.IsDisposed) v.RecomputeMassAfterSupplyChange();
        _lighter.Clear();
    }

    // ---------------------------------------------------------------- tank window

    private readonly List<(string Text, float4 Color)> _tankLines = new();
    private long _tankTick = -1;
    private bool _tankWindow;       // there is something to show for the craft being flown
    private bool _tankLeaking, _tankWasLeaking;
    private Vehicle? _tankFor;

    private void DrawTankPanel()
    {
        if (Program.ControlledVehicle is not { IsDisposed: false } v) return;
        var kitten = v as KittenEva;
        if (_tankTick != _tick || !ReferenceEquals(_tankFor, v))
        {
            if (!ReferenceEquals(_tankFor, v)) _tankClosed = false;
            _tankFor = v;
            if (kitten != null) FillSealPanel(kitten);
            else FillTankPanel(v);
        }
        if (_tankLeaking) _tankClosed = false;
        if (!_tankWindow || _tankClosed) { _tankWasLeaking = false; return; }
        // folded up at first, as it is only a button until something leaks: then it opens by itself
        if (_tankShow || _tankLeaking && !_tankWasLeaking) _tankFrame.Folded = false;
        _tankWasLeaking = _tankLeaking;
        var screen = ImGui.GetMainViewport();
        var open = true;
        if (_tankFrame.Begin(ref open, screen.Pos + new float2(screen.Size.X - Math.Max(330, ImGui.GetFontSize() * 24), screen.Size.Y * 0.4f), _tankShow))
        {
            foreach (var (text, color) in _tankLines) PlainText(text, color);
            if (DumpEnabled && kitten == null) DrawDumpRows(v);
            SmallWindow.End();
        }
        (_tankClosed, _tankShow) = (!open, false);
    }

    // While a kitten is being flown: the leak it is close to, and what it has to do
    private void FillSealPanel(KittenEva kitten)
    {
        _tankTick = _tick;
        _tankLines.Clear();
        _tankWindow = false;
        if (_pending.Contains(kitten.Id)) return;
        lock (_leaks)
        {
            Outflow? near = null;
            var metres = SealPanelMetres;
            foreach (var leak in _leaks)
                if (leak.Part.Tree?.OwningVehicle is { IsDisposed: false } v && DistanceToPart(v, leak.Part, kitten.GetPositionEcl()) is var d && d < metres) (near, metres) = (leak, d);
            if (near?.Part.Tree?.OwningVehicle is not { } craft) return;
            _tankWindow = _tankLeaking = true;
            _tankLines.Add(($"{craft.Id} leaks", WarningColor));
            _tankLines.Add(IgnitionEnabled && CanIgnite(craft) ? ($"On fire in {Math.Max(near.FireAfter - near.InAir, 0):F0} s", CriticalColor)
                                                             : ($"Tank empty in {PentaboraneIn(craft, near.Part) / near.KgPerSecond / 60:F1} min", WarningColor));
            _tankLines.Add(near.Repair > 0 && metres <= RepairReach ? ($"Being sealed: {Math.Min(near.Repair / SlowLeakRepairSeconds, 1) * 100:F0}%, stay here", SafeColor)
                                                                   : ($"{metres:F0} m to the tank, seal it from {RepairReach:F0} m", SafeColor));
        }
    }
    private const double SealPanelMetres = 60;

    private void FillTankPanel(Vehicle v)
    {
        _tankTick = _tick;
        _tankLines.Clear();
        var kg = PentaboraneIn(v, null);
        _supplies.Clear();
        if (DumpEnabled) _supplies.AddRange(SuppliesOf(v));
        var leaking = false;
        lock (_leaks) foreach (var leak in _leaks) leaking |= ReferenceEquals(leak.Part.Tree?.OwningVehicle, v);
        _tankLeaking = leaking;
        _tankWindow = leaking || _supplies.Count > 0;      // without the dump button there is only something to say about a leak
        if (!_tankWindow) return;
        if (!DumpEnabled) _tankLines.Add(($"{kg:N0} kg of pentaborane", SafeColor));
        var burns = IgnitionEnabled && CanIgnite(v);
        if (_dumps.Find(d => d.Boron && ReferenceEquals(d.Vehicle, v)) is { } dump)
            _tankLines.Add(!burns ? ("Dumping, keep kittens away", WarningColor)
                : dump.TooSlow > 0 ? ($"TOO SLOW: on fire in {Math.Max(DumpFireSeconds - dump.TooSlow, 0):F0} s", CriticalColor) : ("Dumping, the flare is clear", WarningColor));
        else if (DumpEnabled && kg >= MinGreenKg) _tankLines.Add(burns ? ("Pentaborane burns in this air", WarningColor) : ("Pentaborane does not burn here", SafeColor));
        lock (_leaks)
            foreach (var leak in _leaks)
            {
                if (!ReferenceEquals(leak.Part.Tree?.OwningVehicle, v)) continue;
                _tankLines.Add(burns ? ($"LEAK: on fire in {Math.Max(leak.FireAfter - leak.InAir, 0):F0} s", CriticalColor)
                                     : ($"Leak: tank empty in {PentaboraneIn(v, leak.Part) / leak.KgPerSecond / 60:F1} min", WarningColor));
                if (leak.Repair > 0) _tankLines.Add(($"Being sealed: {Math.Min(leak.Repair / SlowLeakRepairSeconds, 1) * 100:F0}%", SafeColor));
            }
    }
}

// Leaks are kept with the save (in PentARA.json, see ORIMod.Contamination.cs): a tank that was leaking still leaks after loading
public partial class Mod
{
    private static List<SavedLeak>? SavedLeaks()
    {
        var list = new List<SavedLeak>();
        lock (_leaks)
            foreach (var l in _leaks)
                if (l.Part.Tree?.OwningVehicle is { IsDisposed: false } v)
                    list.Add(new SavedLeak(v.Id, l.Part.Id, l.KgPerSecond, l.Started, l.InAir, l.FireAfter, Array.IndexOf(v.Parts.Parts.ToArray(), l.Part), l.Angle, l.Along, l.Why));
        return list.Count > 0 ? list : null;
    }

    private static int RestoreLeaks(List<SavedLeak>? saved)
    {
        if (saved is not { Count: > 0 } || !SlowLeaksEnabled || Universe.CurrentSystem is not { } system) return 0;
        var vehicles = new Dictionary<string, Vehicle>();
        foreach (var a in system.All.UnsafeAsList()) if (a is Vehicle v && !v.IsDisposed) vehicles[v.Id] = v;
        var n = 0;
        lock (_leaks)
            foreach (var s in saved)
            {
                if (s?.Vehicle == null || !vehicles.TryGetValue(s.Vehicle, out var v) || _leaks.Count >= MaxLeaks) continue;
                var parts = v.Parts.Parts;
                Part? part = s.Index >= 0 && s.Index < parts.Length && parts[s.Index].Id == s.Part ? parts[s.Index] : null;
                if (part == null) foreach (var p in parts) if (p.Id == s.Part) { part = p; break; }
                if (part == null || _leaks.Exists(l => ReferenceEquals(l.Part, part))) continue;
                var leak = new Outflow { Part = part, KgPerSecond = Math.Max(s.KgPerSecond, 0.05), Started = s.Started, InAir = s.InAir, FireAfter = s.FireAfter, Why = s.Why };
                if (s.Angle is { } angle) (leak.Angle, leak.Along) = (angle, s.Along);      // the hole stays where it was
                _leaks.Add(leak);
                n++;
            }
        return n;
    }
}
