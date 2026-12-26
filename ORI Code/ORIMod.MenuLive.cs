using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The live part of the menu: what the craft did in the last two minutes, as strips like those of a chart recorder. They stand where the right-hand side has room left (Onyx), as many as fit, the most important first.
// Written down once a second, also while the menu is closed, or there would be nothing to see when it opens. Not while the game is paused.
public partial class Mod
{
    private const int LiveSeconds = 120;

    private sealed class Track(string name, bool limit = false)
    {
        public string Name = name;
        public readonly bool Limit = limit;                         // a red line at 100%, where something bad happens
        public readonly float[] Past = NewPast();                   // 0 to 1, the newest last. NaN: there was nothing to measure
        public float4 Color;
        public string Short = "";
        public float Now => Past[^1];
        public bool Shown => !float.IsNaN(Now);
        public void Add(double value) { Array.Copy(Past, 1, Past, 0, Past.Length - 1); Past[^1] = (float)Math.Clamp(value, 0, 1); }     // NaN stays NaN
        public void Clear() => Array.Fill(Past, float.NaN);
        private static float[] NewPast() { var p = new float[LiveSeconds + 1]; Array.Fill(p, float.NaN); return p; }
    }

    // in this order
    private static readonly Track HeatTrack = new("Hottest engine", true) { Short = "Heat" }, PoisonTrack = new("Poison", true) { Short = "Poison" }, BoronTrack = new("Pentaborane") { Short = "Fuel" },
        PowerTrack = new("Battery") { Short = "Battery" }, OxidiserTrack = new("Oxidiser") { Short = "Oxidiser" }, ThrusterTrack = new("RCS") { Short = "RCS" };
    private static readonly Track[] Tracks = [HeatTrack, PoisonTrack, BoronTrack, PowerTrack, OxidiserTrack, ThrusterTrack];
    private static long _liveAt;
    private static Vehicle? _liveOf;
    private static bool _liveFailed;

    private static readonly float4 BoronInk = new(120 / 255f, 225 / 255f, 90 / 255f, 1), OxidiserInk = new(150 / 255f, 200 / 255f, 245 / 255f, 1), ThrusterInk = new(236 / 255f, 190 / 255f, 110 / 255f, 1),
        SolidInk = new(226 / 255f, 124 / 255f, 98 / 255f, 1), OtherInk = new(200 / 255f, 180 / 255f, 235 / 255f, 1), PowerInk = new(242 / 255f, 220 / 255f, 110 / 255f, 1);

    private void LiveUpdate()
    {
        var ticks = Environment.TickCount64;
        if (ticks - _liveAt is >= 0 and < 1000) return;
        _liveAt = ticks;
        try
        {
            if (Universe.CurrentSystem == null) { _liveOf = null; foreach (var t in Tracks) t.Clear(); return; }
            if (IsPaused() == true) return;
            var v = Program.ControlledVehicle;
            if (v is KittenEva or { IsDisposed: true }) v = null;
            if (v != null && !ReferenceEquals(v, _liveOf)) { _liveOf = v; foreach (var t in Tracks) if (t != PoisonTrack) t.Clear(); }
            Measure(v);
        }
        catch (Exception e) { if (!_liveFailed) Log($"menu, last two minutes: {e.Message}"); _liveFailed = true; }      // a craft can vanish at any time
    }

    private void Measure(Vehicle? v)
    {
        var worst = "";
        var dose = double.NaN;
        foreach (var (id, its) in _exposure) if (!(its <= dose)) (worst, dose) = (id, its);
        PoisonTrack.Name = worst == "" ? "Poison" : $"Poison: {worst}";
        PoisonTrack.Color = dose >= CriticalDose ? CriticalColor : dose >= WarningDose ? WarningColor : SafeColor;
        // one that has healed stays until its two minutes are over
        PoisonTrack.Add(!double.IsNaN(dose) ? dose : Array.Exists(PoisonTrack.Past, p => p > 0) ? 0 : double.NaN);

        var heat = double.NaN;
        HeatTrack.Color = heat > 0.85 ? CriticalColor : WarningColor;
        HeatTrack.Add(heat);

        (BoronTrack.Color, OxidiserTrack.Color, ThrusterTrack.Color, PowerTrack.Color) = (BoronInk, OxidiserInk, ThrusterInk, PowerInk);
        double Left(FuelKind kind) { double has = 0, room = 0; if (v != null) foreach (var f in _fuels) if (f.Kind == kind) { has += f.Kg; room += f.Full; } return room > 0 ? has / room : double.NaN; }
        ReadFuels(v);
        BoronTrack.Add(Left(FuelKind.Boron));
        OxidiserTrack.Add(Left(FuelKind.Oxidiser));
        ThrusterTrack.Add(Left(FuelKind.Thruster));
        double charge = 0, most = 0;
        if (v != null) foreach (var b in v.Parts.Batteries.ModulesAndStates) { charge += b.State.Charge.Value(); most += b.Module.MaximumCapacity.Value(); }
        PowerTrack.Add(most > 0 ? charge / most : double.NaN);
    }

    // ---------------------------------------------------------------- the fuel on board

    private enum FuelKind { Boron, Oxidiser, Thruster, Solid, Other }

    private readonly record struct Load(FuelKind Kind, string Name, double Kg, double Full, Part Part, double Height);

    private static readonly List<Load> _fuels = [];

    private static void ReadFuels(Vehicle? v)
    {
        _fuels.Clear();
        if (v == null) return;
        foreach (var tank in v.Parts.Modules.Get<Tank>())
        {
            if (tank.IsMagneticTrap) continue;
            foreach (var mole in tank.Moles)
            {
                if (mole.IsSolid || mole.SubstancePhase?.Id is not { } id || mole.GetStoredMass(mole.ContainerVolume) is not (var full and > 0)) continue;
                var bare = id.Split('(')[0];
                var role = tank.RoleAffinity & (ConsumerRole.Engine | ConsumerRole.Thruster);
                if (role == ConsumerRole.None && !IsPentaborane(mole)) continue;      // water, and what the crew breathes
                var kind = IsPentaborane(mole) ? FuelKind.Boron : role == ConsumerRole.Thruster ? FuelKind.Thruster : bare is "O2" or "N2O4" or "H2O2" or "HTP" or "F2" ? FuelKind.Oxidiser : FuelKind.Other;
                _fuels.Add(new Load(kind, kind == FuelKind.Thruster ? "RCS" : FuelLetters(bare), Math.Max(MassOf(v, mole), 0), Math.Max(full, MassOf(v, mole)), tank.Parent.FullPart, tank.Parent.PositionVehicleAsmb.X));
            }
        }
        // Solid boosters: the fuel is cast into the motor itself. Not the escape tower, that is no fuel to fly with (Onyx)
        var states = v.Parts.Moles.States;
        List<SolidMotor>? seen = null;
        var crew = double.NegativeInfinity;      // how high the highest part is that steers the craft
        foreach (var c in v.Parts.Modules.Get<Control>()) crew = Math.Max(crew, c.Parent.FullPart.PositionVehicleAsmb.X);
        if (double.IsNegativeInfinity(crew)) crew = double.PositiveInfinity;
        foreach (var e in v.Parts.Modules.Get<EngineController>())
            foreach (var rocket in e.Rockets)
                foreach (var nozzle in rocket.AllNozzles)
                {
                    if (nozzle.Core is not SolidMotor { InitialBurnableGrainMass: > 0 } motor || (seen ??= []).Contains(motor)) continue;
                    seen.Add(motor);
                    // the game's own towers have LES in their name. In other mods: a solid motor that blows from above the capsule
                    if (e.Parent.FullPart.Template?.Id?.Contains("_LES", StringComparison.Ordinal) == true || nozzle.Parent.PositionVehicleAsmb.X > crew) continue;
                    // the small motors that push a spent booster aside: they blow across the rocket and carry it nowhere
                    if (Math.Abs(double3.Unpack(nozzle.ExhaustDirectionAsmb).NormalizeOrZero().Transform(nozzle.Parent.Asmb2VehicleAsmb).X) < 0.7) continue;
                    var called = motor.Reaction?.ReactantPhases?.FirstOrDefault()?.Id?.Split('(')[0] ?? "";
                    _fuels.Add(new Load(FuelKind.Solid, called is "" or { Length: > 5 } ? "SOLID" : called, motor.FilledFraction(states) * motor.InitialBurnableGrainMass, motor.InitialBurnableGrainMass, e.Parent.FullPart, e.Parent.FullPart.PositionVehicleAsmb.X));
                }
    }

    // ---- which of it falls away together: everything on the same side of the joints that can let go

    private sealed class FuelStage
    {
        public readonly List<Load> Fuels = [];      // one of each kind, from top to bottom
        public double Height, Low, High;            // along the rocket, metres
        public bool Side;                           // stands beside another one: a booster
        public int Many = 1;                        // so many that are alike, drawn as one
    }

    private static List<FuelStage> StagesOf(Vehicle v)
    {
        var joints = new List<Part>();
        foreach (var d in v.Parts.Modules.Get<Decoupler>())
        {
            if (!d.IsEnabled || d.Connector.Connection is not { } joint) continue;
            Part a = joint.Connectors[0].ConnectionPart.FullPart, b = joint.Connectors[1].ConnectionPart.FullPart;
            if (ReferenceEquals(a.TreeParent, b)) joints.Add(a); else if (ReferenceEquals(b.TreeParent, a)) joints.Add(b);
        }
        Part? Joint(Part p) { for (Part? x = p; x != null; x = x.TreeParent) if (joints.Contains(x)) return x; return null; }
        var found = new List<(Part? Joint, FuelStage Stage, double Y, double Z, int Parts)>();
        foreach (var f in _fuels)
        {
            var joint = Joint(f.Part);
            var i = found.FindIndex(g => ReferenceEquals(g.Joint, joint));
            if (i < 0) { i = found.Count; found.Add((joint, new FuelStage { Low = double.PositiveInfinity, High = double.NegativeInfinity }, 0, 0, 0)); }
            var g = found[i];
            var at = f.Part.PositionVehicleAsmb;
            var same = g.Stage.Fuels.FindIndex(o => o.Kind == f.Kind && o.Name == f.Name);
            if (same < 0) g.Stage.Fuels.Add(f); else g.Stage.Fuels[same] = g.Stage.Fuels[same] with { Kg = g.Stage.Fuels[same].Kg + f.Kg, Full = g.Stage.Fuels[same].Full + f.Full };
            (g.Stage.Low, g.Stage.High) = (Math.Min(g.Stage.Low, f.Height), Math.Max(g.Stage.High, f.Height));
            found[i] = (joint, g.Stage, g.Y + at.Y, g.Z + at.Z, g.Parts + 1);
        }
        var stages = new List<FuelStage>();
        foreach (var (_, stage, y, z, parts) in found)
        {
            stage.Height = (stage.Low + stage.High) / 2;
            // well beside the middle of the rocket
            stage.Side = found.Count > 1 && Math.Sqrt(y * y + z * z) / parts > 0.8;
            stage.Fuels.Sort((a, b) => b.Height.CompareTo(a.Height));
            var twin = !stage.Side ? null : stages.Find(o => o.Side && Math.Abs(o.Height - stage.Height) < 1 && o.Fuels.Count == stage.Fuels.Count && o.Fuels.TrueForAll(a => stage.Fuels.Exists(b => b.Kind == a.Kind && b.Name == a.Name)));
            if (twin == null) { stages.Add(stage); continue; }
            twin.Many++;
            for (var i = 0; i < twin.Fuels.Count; i++) { var a = twin.Fuels[i]; var b = stage.Fuels.Find(o => o.Kind == a.Kind && o.Name == a.Name); twin.Fuels[i] = a with { Kg = a.Kg + b.Kg, Full = a.Full + b.Full }; }
        }
        stages.Sort((a, b) => b.Height.CompareTo(a.Height));
        return stages;
    }

    private static string FuelLetters(string id) => id switch { "O2" => "LOX", "N2O4" => "NTO", "H2O2" => "HTP", "F2" => "LF2", "H2" => "LH2", _ => id.Length > 6 ? id[..6] : id };

    // ---------------------------------------------------------------- the strips

    // In what is left of the right-hand side: up to all of them when there is room, one line of numbers when there is little, nothing at all before something would be cut off
    private void DrawTracks(float s)
    {
        if (_menuWords.Length > 0 || Universe.CurrentSystem == null) return;
        var many = 0;
        foreach (var t in Tracks) if (t.Shown) many++;
        if (many == 0) return;
        const float gap = 6, least = 60, tallest = 104;
        var head = 6 * s + ConsoleStyle.FrameHeightPx;
        var foot = 17 * s;
        var room = ImGui.GetContentRegionAvail().Y - head - 4 * s;
        if (room < 30 * s) return;
        ImGui.Dummy(new float2(0, 6 * s));
        ConsoleWidgets.RegionHeader("Last 2 minutes");
        var width = ConsoleStyle.ContentAvailWidth();
        var at = ImGui.GetCursorScreenPos();
        var list = ImGui.GetWindowDrawList();
        ConsoleStyle.PushSignatureFont();
        try
        {
            if (room < (least + 18) * s)
            {
                list.AddRectFilled(at, at + new float2(width, 28 * s), ConsoleStyle.ApplyAlpha(ConsoleStyle.RowHoverWashU32));
                var x = 10 * s;
                foreach (var t in Tracks)
                {
                    if (!t.Shown) continue;
                    var words = $"{t.Short} {t.Now:P0}";
                    var wide = ImGui.CalcTextSize(words).X;
                    if (x + wide > width - 8 * s) break;
                    Write(list, at + new float2(x, (28 * s - ImGui.GetFontSize()) / 2), words, t.Color);
                    x += wide + 18 * s;
                }
                ImGui.Dummy(new float2(width, 28 * s));
                return;
            }
            var fit = Math.Min(many, (int)((room - foot + gap * s) / ((least + gap) * s)));
            var tall = Math.Min(tallest * s, (room - foot - (fit - 1) * gap * s) / fit);
            var y = 0f;
            foreach (var t in Tracks)
            {
                if (!t.Shown || fit-- <= 0) continue;
                DrawTrack(list, at + new float2(0, y), new float2(width, tall), t, s);
                y += tall + gap * s;
            }
            y -= gap * s;
            Write(list, at + new float2(0, y + 3 * s), "2 min ago");
            Write(list, at + new float2(width, y + 3 * s), "now", side: 1);
            ImGui.Dummy(new float2(width, y + foot));
        }
        finally { ConsoleStyle.PopFont(); }
    }

    private static void DrawTrack(ImDrawListPtr list, float2 at, float2 size, Track t, float s)
    {
        ConsoleWidgets.InputWell(at, size);
        for (var i = 1; i < 12; i++) Line(list, at + new float2(size.X * i / 12, 1), at + new float2(size.X * i / 12, size.Y - 1), ConsoleStyle.ApplyAlpha(ConsoleStyle.HairlineU32, 0.35f));
        var letters = ImGui.GetFontSize();
        var top = letters + 9 * s;
        if (t.Limit) for (var x = 2 * s; x < size.X - 6 * s; x += 9 * s) Line(list, at + new float2(x, top), at + new float2(x + 5 * s, top), Ink(ConsoleStyle.Danger, 0.8f));
        var from = at + new float2(4 * s, top);
        var to = at + size - new float2(8 * s, 6 * s);
        float2 Spot(int i) => new(from.X + (to.X - from.X) * i / (t.Past.Length - 1), to.Y - (to.Y - from.Y) * t.Past[i]);
        for (var i = 1; i < t.Past.Length; i++) if (!float.IsNaN(t.Past[i - 1]) && !float.IsNaN(t.Past[i])) Line(list, Spot(i - 1), Spot(i), Ink(t.Color), 2);
        list.AddCircleFilled(Spot(t.Past.Length - 1), 3 * s, Ink(t.Color));
        Write(list, at + new float2(8 * s, 4 * s), t.Name, ConsoleStyle.TextLabel);
        Write(list, at + new float2(size.X - 8 * s, 4 * s), $"{t.Now:P0}", t.Color, 1);
    }

    // ---------------------------------------------------------------- the rocket, cut open

    private static List<FuelStage> _stages = [];
    private static readonly List<Load> _aboard = [];            // all of one kind together
    private static long _stagesAt;

    // the second and third oxidiser (or fuel) on board get a shade of their own, so that LOX and NTO can be told apart
    private static float4 FuelInk(Load f)
    {
        var ink = FuelInk(f.Kind); var before = 0;
        foreach (var a in _aboard) { if (a.Kind != f.Kind) continue; if (a.Name == f.Name) break; before++; }
        return before switch { 0 => ink, 1 => new float4(ink.X * 0.55f, ink.Y * 0.62f, ink.Z * 0.78f, ink.W), _ => new float4(ink.X * 0.5f + 0.5f, ink.Y * 0.5f + 0.5f, ink.Z * 0.5f + 0.5f, ink.W) };
    }
    private static float4 FuelInk(FuelKind kind) => kind switch { FuelKind.Boron => BoronInk, FuelKind.Oxidiser => OxidiserInk, FuelKind.Thruster => ThrusterInk, FuelKind.Solid => SolidInk, _ => OtherInk };
    private static double Share(Load f) => f.Full > 0 ? Math.Clamp(f.Kg / f.Full, 0, 1) : 0;
    private static string Weight(double kg) => kg >= 1000 ? $"{kg / 1000:0.#} t" : $"{kg:0} kg";

    // Under the pages: every tank of the craft where it really is, with what is left in it. Smaller when there is less room, then only bars, then nothing (Onyx)
    private void DrawFuel(float2 at, float2 size, float s)
    {
        if (Universe.CurrentSystem == null || _liveOf is not { IsDisposed: false } v || _fuels.Count == 0) return;
        if (Environment.TickCount64 - _stagesAt is < 0 or > 1000)
        {
            _stagesAt = Environment.TickCount64;
            _stages = StagesOf(v);
            _aboard.Clear();
            foreach (var f in _fuels)
            {
                var i = _aboard.FindIndex(a => a.Kind == f.Kind && a.Name == f.Name);
                if (i < 0) _aboard.Add(f); else _aboard[i] = _aboard[i] with { Kg = _aboard[i].Kg + f.Kg, Full = _aboard[i].Full + f.Full };
            }
            _aboard.Sort((a, b) => a.Kind.CompareTo(b.Kind));
        }
        if (_stages.Count == 0) return;
        var row = 18 * s;
        var head = ConsoleStyle.FrameHeightPx + 4 * s;
        if (size.Y < head + 26 * s) return;
        var list = ImGui.GetWindowDrawList();
        ConsoleStyle.PushLabelFont();
        Write(list, at, "FUEL");
        var word = ImGui.CalcTextSize("FUEL").X + 8 * s;
        Line(list, at + new float2(word, ImGui.GetFontSize() / 2), at + new float2(size.X, ImGui.GetFontSize() / 2), ConsoleStyle.ApplyAlpha(ConsoleStyle.HairlineU32));
        ConsoleStyle.PopFont();
        at += new float2(0, head);
        size -= new float2(0, head);
        ConsoleStyle.PushSignatureFont();
        try
        {
            var letters = ImGui.GetFontSize();
            // two beside each other, or one below the other when a name is long or a tank is at 100%
            var widest = 0f;
            foreach (var f in _aboard) widest = Math.Max(widest, ImGui.CalcTextSize($"{f.Name} {Share(f):P0}").X);
            var columns = _aboard.Count > 1 && widest + 14 * s <= size.X / 2 - 3 * s ? 2 : 1;
            var words = (_aboard.Count + columns - 1) / columns * row;
            var rocket = Math.Min(size.Y - words - 12 * s, 330 * s);
            if (rocket < 120 * s)
            {
                // no room for a rocket: a bar for each, or for as many as fit
                for (var i = 0; i < _aboard.Count && (i + 1) * 30 * s <= size.Y; i++)
                {
                    var from = at + new float2(0, i * 30 * s);
                    Write(list, from, _aboard[i].Name, ConsoleStyle.TextLabel);
                    Write(list, from + new float2(size.X, 0), $"{Share(_aboard[i]):P0}", FuelInk(_aboard[i]), 1);
                    ConsoleWidgets.InputWell(from + new float2(0, letters + 3 * s), new float2(size.X, 9 * s));
                    list.AddRectFilled(from + new float2(1.5f * s, letters + 4.5f * s), from + new float2(1.5f * s + (size.X - 3 * s) * (float)Share(_aboard[i]), letters + 10.5f * s), Ink(FuelInk(_aboard[i]), 0.85f));
                }
                return;
            }
            DrawCutRocket(list, at, new float2(size.X, rocket), s);
            at += new float2(0, rocket + 12 * s);
            for (var i = 0; i < _aboard.Count; i++)
            {
                var from = at + new float2(i % columns * (size.X / 2 + 3 * s), i / columns * row);
                var wide = columns == 2 ? size.X / 2 - 3 * s : size.X;
                list.AddRectFilled(from + new float2(0, (letters - 8 * s) / 2), from + new float2(8 * s, (letters + 8 * s) / 2), Ink(FuelInk(_aboard[i])));
                Write(list, from + new float2(12 * s, 0), _aboard[i].Name, ConsoleStyle.TextLabel);
                Write(list, from + new float2(wide, 0), $"{Share(_aboard[i]):P0}", ConsoleStyle.TextPrimary, 1);
            }
        }
        finally { ConsoleStyle.PopFont(); }
    }

    // Flat shapes with small gaps, no lines, and the round tanks of a real rocket in a darker hull (Onyx's pick)
    private static void DrawCutRocket(ImDrawListPtr list, float2 at, float2 size, float s)
    {
        const float nose = 37, engine = 14, gap = 12;       // gap: between two stages, with the ring that holds them together
        var most = 1.0;
        foreach (var stage in _stages) foreach (var f in stage.Fuels) most = Math.Max(most, f.Full);
        float Big(Load f) => (float)Math.Cbrt(f.Full / most);
        float Tall(Load f) => f.Kind == FuelKind.Thruster ? 17 : 14 + 52 * Big(f);
        float Wide(FuelStage stage) { var w = 0f; foreach (var f in stage.Fuels) w = Math.Max(w, f.Kind == FuelKind.Thruster ? 30 : 22 + 14 * Big(f)); return w; }
        float High(FuelStage stage) { var h = 0f; foreach (var f in stage.Fuels) h += Tall(f) + 2; return h; }
        bool Pushes(FuelStage stage) => stage.Fuels.Exists(f => f.Kind != FuelKind.Thruster);
        var core = _stages.FindAll(x => !x.Side);
        var sides = _stages.FindAll(x => x.Side);
        if (core.Count == 0) (core, sides) = (sides, []);       // only boosters are left, or it is no rocket at all
        var total = nose;
        foreach (var stage in core) total += High(stage) + (Pushes(stage) ? engine : 0) + gap;
        var k = Math.Min(size.Y / (total - gap + 2), 1.3f * s);
        var solid = Ink(ConsoleStyle.Frame);
        var hull = Ink(ConsoleStyle.Frame, 0.55f);
        var middle = at.X + size.X / 2;
        var y = at.Y + (size.Y - (total - gap + 2) * k) / 2;
        void Box(float x, float down, float wide, float tall, ImColor8 ink) => list.AddRectFilled(new float2(x - wide / 2 * k, y + down * k), new float2(x + wide / 2 * k, y + (down + tall) * k), ink);
        void Cone(float x, float down, float top, float foot, float tall) => list.AddQuadFilled(new float2(x - top / 2 * k, y + down * k), new float2(x + top / 2 * k, y + down * k),
            new float2(x + foot / 2 * k, y + (down + tall) * k), new float2(x - foot / 2 * k, y + (down + tall) * k), solid);
        // the capsule, or whatever sits on top
        Box(middle, 0, 1.6f, 10, solid);
        Cone(middle, 10, 12, 30, 25);
        y += nose * k;
        var bottom = y;
        var beside = 0f;
        for (var i = 0; i < core.Count; i++)
        {
            var wide = Wide(core[i]);
            if (i > 0) Box(middle, -7, wide + 4, 5, solid);
            var tanks = 0f;
            foreach (var f in core[i].Fuels) if (f.Kind != FuelKind.Thruster) tanks += Tall(f) + 2;
            var drawn = false;
            foreach (var f in core[i].Fuels)
            {
                if (f.Kind == FuelKind.Thruster)
                {
                    Box(middle, 0, 30, 17, solid);
                    DrawTank(list, new float2(middle - 6.5f * k, y + 2 * k), new float2(13, 13) * k, f, 1);
                }
                else
                {
                    if (!drawn) { Box(middle, 0, wide + 4, tanks, hull); drawn = true; }
                    DrawTank(list, new float2(middle - wide / 2 * k, y + 1 * k), new float2(wide, Tall(f)) * k, f, 1);
                }
                y += (Tall(f) + 2) * k;
            }
            (bottom, beside) = (y, wide / 2 + 2);
            if (Pushes(core[i])) { if (i == core.Count - 1) Cone(middle, 2, 16, 32, 14); else Cone(middle, 2, 8, 18, 8); y += engine * k; }
            y += gap * k;
        }
        var last = High(core[^1]);
        for (var i = 0; i < sides.Count && i < 2; i++)
        {
            var wide = Math.Max(16, Wide(sides[i]) * 0.55f);
            var tall = Math.Clamp(High(sides[i]), Math.Min(60, last), last + 14);
            for (var side = -1f; side <= 1; side += 2)
            {
                var x = middle + side * (beside + 3 + wide / 2) * k;
                y = bottom - tall * k;
                Ogive(list, new float2(x - wide / 2 * k, y - 22 * k), new float2(wide, 20) * k, solid);
                Box(x, 0, wide, tall, hull);
                var parts = 0f;
                foreach (var f in sides[i].Fuels) parts += Tall(f) + 2;
                foreach (var f in sides[i].Fuels)
                {
                    var its = (Tall(f) + 2) / parts * tall;
                    if (f.Kind == FuelKind.Solid) DrawSolid(list, new float2(x - wide / 2 * k, y), new float2(wide, its) * k, f, sides[i].Many);
                    else DrawTank(list, new float2(x - (wide / 2 - 1) * k, y + 1 * k), new float2(wide - 2, its - 2) * k, f, sides[i].Many);
                    y += its * k;
                }
                Cone(x, 2, wide / 2, wide, 11);
            }
            beside += 3 + wide;
        }
    }

    private static readonly float2[] _dome = new float2[36], _tip = new float2[15];

    // The outline of a tank: domed at both ends, a ball when it is short. Clockwise
    private static float2[] Dome(float2 at, float2 size)
    {
        var deep = Math.Min(size.X * 0.62f, size.Y / 2);
        var half = _dome.Length / 2;
        // a long tank is a little fuller than an ellipse, a ball is a ball
        var full = 1 - 0.15 * Math.Clamp(Math.Abs(size.X - size.Y) / size.X * 4, 0, 1);
        for (var i = 0; i < half; i++)
        {
            var turn = Math.PI * i / (half - 1);
            var x = (float)(-Math.Sign(Math.Cos(turn)) * Math.Pow(Math.Abs(Math.Cos(turn)), full)) * size.X / 2;
            var up = (float)Math.Pow(Math.Max(Math.Sin(turn), 0), full) * deep;
            _dome[i] = new float2(at.X + size.X / 2 + x, at.Y + deep - up);
            _dome[half + i] = new float2(at.X + size.X / 2 - x, at.Y + size.Y - deep + up);
        }
        return _dome;
    }

    // The pointed nose of a booster
    private static void Ogive(ImDrawListPtr list, float2 at, float2 size, ImColor8 ink)
    {
        var half = _tip.Length / 2;
        for (var i = 0; i < _tip.Length; i++)
        {
            var out_ = (i - half) / (float)half;                    // -1 left foot, 0 tip, 1 right foot
            _tip[i] = new float2(at.X + size.X / 2 * (1 + out_), at.Y + size.Y * MathF.Pow(Math.Abs(out_), 1.6f));
        }
        list.AddConcavePolyFilled(_tip, ink);
    }

    private static void DrawTank(ImDrawListPtr list, float2 at, float2 size, Load f, int many)
    {
        var share = Share(f);
        list.AddConcavePolyFilled(Dome(at, size), Ink(ConsoleStyle.Panel));
        if (share > 0.001)
        {
            // cut only at the top, and only when some of it is gone: the edge of a cut lies on whole pixels, which takes pieces out of a small ball
            var top = share > 0.995 ? at.Y - 4 : at.Y + size.Y * (float)(1 - share);
            list.PushClipRect(new float2(at.X - 4, top), at + size + new float2(4, 4), true);
            list.AddConcavePolyFilled(Dome(at, size), Ink(FuelInk(f)));
            list.PopClipRect();
        }
        FuelTip(at, size, f, many);
    }

    // Solid fuel burns from the hole in the middle outwards: what is left is a wall on both sides
    private static void DrawSolid(ImDrawListPtr list, float2 at, float2 size, Load f, int many)
    {
        var wall = size.X / 2 * (float)(1 - Math.Sqrt(1 - 0.96 * Math.Clamp(Share(f), 0, 1)));
        var ink = Ink(FuelInk(f));
        if (wall > 0.3f)
        {
            list.AddRectFilled(at, at + new float2(wall, size.Y), ink);
            list.AddRectFilled(at + new float2(size.X - wall, 0), at + size, ink);
        }
        FuelTip(at, size, f, many);
    }

    private static void FuelTip(float2 at, float2 size, Load f, int many)
    {
        if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, at + size))
            ConsoleWidgets.WrappedTooltip($"{(many > 1 ? $"{many} boosters, " : "")}{f.Name}: {Weight(f.Kg)} of {Weight(f.Full)} left, {Share(f):P0}");
    }
}
