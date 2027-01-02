using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The drawings on the right of the menu: what an option does, with the numbers it has now and the same formulas the hazards use.
public partial class Mod
{
    private static uint Ink(float4 color, float strength = 1) => ConsoleStyle.ApplyAlpha(ImGui.ColorConvertFloat4ToU32(new float4(color.X, color.Y, color.Z, strength)));
    private static uint Ink(byte4 color, float strength = 1) => Ink(Solid(color), strength);

    private static void Write(ImDrawListPtr list, float2 at, string text, float4? color = null, float side = 0) =>      // side: 0 from here to the right, 0.5 in the middle, 1 ends here
        list.AddText(at - new float2(ImGui.CalcTextSize(text).X * side, 0), Ink(color ?? ConsoleStyle.TextMuted), text);

    private static void Line(ImDrawListPtr list, float2 a, float2 b, uint color, float thick = 1) => list.AddLine(a, b, color, thick * Math.Max(1, Unit));

    // ---- a curve: what happens over time. how: from 0 to 1 along the bottom to 0 to 1 upwards. second: the same for normal, thinner
    private static void Curve(ImDrawListPtr list, float2 at, float2 size, Func<double, double> how, string top, string low, string first, string last, float4? color = null)
    {
        var s = Unit;
        var letters = ImGui.GetFontSize();
        var from = at + new float2(14 * s, 14 * s + letters);
        var to = at + size - new float2(14 * s, 14 * s + letters);
        for (var i = 1; i < 4; i++) Line(list, new float2(from.X + (to.X - from.X) * i / 4, from.Y), new float2(from.X + (to.X - from.X) * i / 4, to.Y), ConsoleStyle.ApplyAlpha(ConsoleStyle.HairlineU32, 0.45f));
        Line(list, new float2(from.X, to.Y), to, ConsoleStyle.ApplyAlpha(ConsoleStyle.FrameU32));
        Line(list, from, new float2(from.X, to.Y), ConsoleStyle.ApplyAlpha(ConsoleStyle.FrameU32));
        const int steps = 60;
        var line = color ?? ConsoleStyle.TextPrimary;
        float2 Spot(int i) => new(from.X + (to.X - from.X) * i / steps, to.Y - (to.Y - from.Y) * (float)Math.Clamp(how((double)i / steps), 0, 1));
        for (var i = 0; i < steps; i++)
        {
            float2 a = Spot(i), b = Spot(i + 1);
            list.AddRectFilled(new float2(a.X, Math.Min(a.Y, b.Y)), new float2(b.X, to.Y), Ink(line, 0.10f));
            Line(list, a, b, Ink(line), 2);
        }
        Write(list, at + new float2(12 * s, 9 * s), top);
        Write(list, new float2(from.X + 5 * s, to.Y - letters - 4 * s), low);
        Write(list, new float2(from.X, to.Y + 4 * s), first);
        Write(list, new float2(to.X, to.Y + 4 * s), last, side: 1);
    }

    // ---- poison

    // How far the poison reaches, seen from the side: the engine points down. Round, or along the plume
    private static void PictureZone(ImDrawListPtr list, float2 at, float2 size)
    {
        var s = Unit;
        var far = 0.0;
        const int steps = 180;
        Span<double> reach = stackalloc double[steps + 1];
        for (var i = 0; i <= steps; i++) far = Math.Max(far, reach[i] = Radius * ReachFactor(Math.Cos(i * Math.Tau / steps)));
        double down = Radius * ReachFactor(1), up = Radius * ReachFactor(-1), aside = 0;
        for (var i = 0; i <= steps; i++) aside = Math.Max(aside, reach[i] * Math.Abs(Math.Sin(i * Math.Tau / steps)));
        var room = size - new float2(24 * s, 40 * s);
        const float small = 0.55f;                                  // the rocket, compared with the one in the guide
        var above = (RocketTall * small + 4) * s;                    // it has to fit in above the engine
        var scale = (float)Math.Min(Math.Min(room.Y / Math.Max(down + up, 1), (size.Y - 26 * s - above) / Math.Max(down, 1)), room.X / Math.Max(2 * aside, 1));
        var engine = at + new float2(size.X * 0.5f, Math.Max(14 * s + (float)up * scale, above));
        var zone = NozzleFiring;
        float2 Edge(double metres, int i) { var a = i * Math.Tau / steps; return engine + new float2((float)Math.Sin(a), (float)Math.Cos(a)) * (float)metres * scale; }
        var shape = new float2[steps];
        for (var i = 0; i < steps; i++) shape[steps - 1 - i] = Edge(reach[i], i);      // ImGui fills clockwise shapes
        list.AddConcavePolyFilled(shape, Ink(zone, 0.13f));
        for (var i = 0; i < steps; i++) Line(list, Edge(reach[i], i), Edge(reach[i + 1], i + 1), Ink(zone), 2);
        for (var i = 0; i < steps; i++) shape[steps - 1 - i] = Edge(InstantRadius * reach[i] / Radius, i);
        list.AddConcavePolyFilled(shape, Ink(zone, 0.8f));
        Rocket(list, engine, small * s, flame: false);
        var tag = Math.Abs(down - up) < 1 ? $"{down:F0} m all round" : $"{down:F0} m down the exhaust, {up:F0} m behind";
        Write(list, at + new float2(size.X * 0.5f, size.Y - ImGui.GetFontSize() - 7 * s), tag, side: 0.5f);
        // the nearest kitten outside, if it still fits in the picture: how it feels there, and always completely inside its own zone
        if (Program.ControlledVehicle is not { IsDisposed: false } ship || Program.IsEditorOpen) return;
        if (!KittenBeside(ship, out var near, out var ahead)) return;
        var edge = Radius * ReachFactor(ahead);
        var mood = near <= InstantRadius * ReachFactor(ahead) ? Mood.Dead : near <= edge ? Mood.Sick : Mood.Well;
        var there = new float2((float)Math.Sqrt(Math.Max(0, 1 - ahead * ahead)), (float)ahead) * (float)(near * scale);
        var room2 = new float2(size.X * 0.5f, 0);
        if (there.X > room2.X - 12 * s || there.Y > at.Y + size.Y - engine.Y - 30 * s || there.Y < at.Y - engine.Y + 16 * s) return;
        var tag2 = $"{near:F0} m";
        var wide = ImGui.CalcTextSize(tag2).X;
        for (var r = 9 * s; ; r -= s)
        {
            if (!Stands(there, r, mood, scale, s, new float2(room2.X, at.Y - engine.Y), at.Y + size.Y - engine.Y - 24 * s, out var spot)) { if (r > 6 * s) continue; return; }
            if (mood == Mood.Dead && !InZone(spot, scale, InstantRadius))
            {
                // the deadly zone is smaller than the kitten: a dot where it really is, and a line to it
                list.AddLine(engine + there, engine + spot, Ink(ConsoleStyle.TextPrimary, 0.6f), s);
                list.AddCircleFilled(engine + there, 2 * s, Ink(ConsoleStyle.TextPrimary));
            }
            Kitten(list, engine + spot, r, mood);
            // the distance beside it, where no line runs through it
            var x = spot.X + KittenWide * r + 4 * s;
            var high = ImGui.GetFontSize() * 0.5f;
            bool Free(float left)
            {
                foreach (var radius in new[] { Radius, InstantRadius })
                {
                    var inside = 0;
                    for (var i = 0; i <= 6; i++) foreach (var y in new[] { -high, 0, high }) if (InZone(new float2(left - 3 * s + (wide + 6 * s) * i / 6, spot.Y + y), scale, radius)) inside++;
                    if (inside is not (0 or 21)) return false;
                }
                return true;
            }
            while (x + wide < room2.X - 4 * s && !Free(x)) x += 2 * s;
            Write(list, engine + new float2(Math.Min(x, room2.X - wide - 4 * s), spot.Y - high), tag2, ConsoleStyle.TextPrimary);
            return;
        }
    }

    private static bool InZone(float2 spot, double scale, double radius = 0)
    {
        double far = Math.Sqrt(spot.X * spot.X + spot.Y * spot.Y);
        return far <= (radius > 0 ? radius : Radius) * ReachFactor(far > 0 ? spot.Y / far : 1) * scale;
    }

    // The place nearest to where the kitten really is, where all of its head is inside its zone (or outside, when it is well) and beside the rocket
    private static bool Stands(float2 there, float r, Mood mood, double scale, float s, float2 top, float low, out float2 spot)
    {
        spot = there;
        var gap = 2.5f * s;
        bool Fits(float2 p, double radius, bool inside)
        {
            float half = KittenWide * r + gap, up = KittenTall * r + gap, down = 0.95f * r + gap;
            if (p.X - half < 6 * s && p.Y - up < 2 * s || p.X - half < 0 || p.X + half > top.X || p.Y - up < top.Y || p.Y + down > low) return false;
            foreach (var q in new[] { new float2(-half, 0), new float2(half, 0), new float2(-half, -up), new float2(half, -up), new float2(0, down), new float2(0, -up * 0.6f), new float2(-half * 0.75f, down * 0.75f), new float2(half * 0.75f, down * 0.75f), new float2(-half, -up * 0.5f), new float2(half, -up * 0.5f) })
                if (InZone(p + q, scale, radius) != inside) return false;
            return true;
        }
        // the deadly zone is often smaller than the kitten: then it stands right beside it, not on its line
        for (var turn = mood == Mood.Dead ? 0 : 1; turn < 2; turn++)
            for (var ring = 0; ring < 45; ring++)
                for (var k = 0; k < (ring == 0 ? 1 : 24); k++)
                {
                    var p = there + new float2((float)Math.Cos(k * Math.PI / 12), (float)Math.Sin(k * Math.PI / 12)) * (ring * 2 * s);
                    if (turn == 0 ? Fits(p, InstantRadius, true) : Fits(p, Radius, mood != Mood.Well) && (mood != Mood.Dead || Fits(p, InstantRadius, false))) { spot = p; return true; }
                }
        return false;
    }

    // The nearest kitten outside, seen from the engines. ahead: 1 right in the exhaust, 0 beside it, -1 behind
    private static bool KittenBeside(Vehicle ship, out double near, out double ahead)
    {
        near = double.MaxValue;
        ahead = 0;
        if (Universe.CurrentSystem is not { } system) return false;
        var tail = ship.GetPositionEcl() + (ship.MassToGeometryAsmb - new double3(ship.BoundingBoxHalfExtentsAsmb.X, 0, 0)).Transform(ship.Asmb2Cce);
        var down = new double3(-1, 0, 0).Transform(ship.Asmb2Cce);
        foreach (var a in system.All.UnsafeAsList())
        {
            if (a is not KittenEva { IsDisposed: false } k || ReferenceEquals(k, ship)) continue;
            var way = k.GetPositionEcl() - tail;
            var far = way.Length();
            if (far >= near) continue;
            near = far;
            ahead = far > 0.01 ? Math.Clamp(double3.Dot(way, down) / far, -1, 1) : 1;
        }
        return near < 1e6;
    }

    // a small rocket that stands on this point
    // The rocket in the drawings: the Vector ID as slim as it really is, on one Verdure (look 2, picked by Onyx).
    // at: the middle of the danger zones. The nozzle ends 6 below it, the flame 49 below it, and the tip of the escape tower is 97 above it
    private const float RocketTall = 97;

    private static void Rocket(ImDrawListPtr list, float2 at, float s, bool flame = true)
    {
        const float b = 5.2f, w = 4.6f, top = -14, mouth = 6, a = -7.2f, throat = -4.8f, t = 0.36f * w;     // half as wide as the tank and as the nozzle, and the heights of the engine
        uint Rgb(int rgb, float strength = 1) => Ink(new byte4((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255), strength);
        float2 P(float x, float y) => at + new float2(x * s, y * s);
        void Box(float x, float y, float wide, float tall, int color) => list.AddRectFilled(P(x, y), P(x + wide, y + tall), Rgb(color));
        void Shape(uint color, params float2[] dots)
        {
            // the game wants them clockwise
            float turn = 0;
            for (var i = 0; i < dots.Length; i++) { var (p, q) = (dots[i], dots[(i + 1) % dots.Length]); turn += p.X * q.Y - q.X * p.Y; }
            if (turn < 0) Array.Reverse(dots);
            list.AddConcavePolyFilled(dots, color);
        }
        void Wire(int color, float thick, params float2[] dots) { for (var i = 1; i < dots.Length; i++) list.AddLine(dots[i - 1], dots[i], Rgb(color), Math.Max(thick * s, 0.7f)); }
        // a bow from one point to another, pulled towards the one in between
        float2[] Bow(float x0, float y0, float x1, float y1, float x2, float y2)
        {
            var dots = new float2[9];
            for (var i = 0; i < dots.Length; i++) { var k = i / 8f; var l = 1 - k; dots[i] = P(l * l * x0 + 2 * l * k * x1 + k * k * x2, l * l * y0 + 2 * l * k * y1 + k * k * y2); }
            return dots;
        }

        if (flame)
        {
            Shape(Rgb(0x4fd13c, 0.55f), [.. Bow(-w, mouth, -1.25f * w, 22, 0, 49), .. Bow(0, 49, 1.25f * w, 22, w, mouth)[1..]]);
            Shape(Rgb(0x78e65a), [.. Bow(-0.78f * w, mouth, -0.8f * w, 20, 0, 39), .. Bow(0, 39, 0.8f * w, 20, 0.78f * w, mouth)[1..]]);
            Shape(Rgb(0xeaffdf), [.. Bow(-0.45f * w, mouth, -0.4f * w, 15, 0, 24), .. Bow(0, 24, 0.4f * w, 15, 0.45f * w, mouth)[1..]]);
        }
        // fins, escape tower, capsule
        Shape(Rgb(0x5b6168), P(-b, -34), P(-2 * b, -14.4f), P(-b, -15));
        Shape(Rgb(0x43484e), P(b, -34), P(2 * b, -14.4f), P(b, -15));
        Wire(0xe0503f, 1, P(0, -RocketTall), P(0, -78));
        Wire(0xe0503f, 0.62f, P(-0.22f * b, -90), P(0, -RocketTall), P(0.22f * b, -90));
        Wire(0xe0503f, 0.62f, P(-0.34f * b, -79), P(0, -92), P(0.34f * b, -79));
        Wire(0xe0503f, 0.62f, P(-0.28f * b, -84), P(0.28f * b, -84));
        Shape(Rgb(0x3a3e44), P(-0.32f * b, -79), P(0.32f * b, -79), P(0.5f * b, -75), P(0.86f * b, -69), P(-0.86f * b, -69), P(-0.5f * b, -75));
        Box(-0.4f * b, -77, 0.22f * b, 1.6f, 0x6f8ea3);
        // the checker band and the two tanks
        Shape(Rgb(0xeceff1), P(-0.86f * b, -69), P(0.86f * b, -69), P(b, -57), P(-b, -57));
        for (var i = 0; i < 6; i++) Box((i / 3f - 1) * 0.93f * b, i % 2 == 0 ? -66.5f : -64.3f, 0.31f * b, 2.2f, 0x24272b);
        void Tank(float from, float to) { Box(-b, from, 2 * b, to - from, 0xeceff1); Box(0.28f * b, from, 0.72f * b, to - from, 0x555b62); Box(0.86f * b, from, 0.14f * b, to - from, 0x83898f); }
        Box(-b, -57, 2 * b, 2, 0x24272b);
        Tank(-55, -34);
        Box(-1.03f * b, -34, 2.06f * b, 1.8f, 0x24272b);
        Tank(-32.2f, -14);
        Box(-b, -15.4f, 2 * b, 1.4f, 0x24272b);
        // the Verdure: pump, pipe, copper throat and long nozzle
        Box(-0.42f * w, top, 0.84f * w, a - top, 0x6b7178);
        Box(-0.62f * w, top + 1.4f, 0.34f * w, 5.1f, 0x8d949b);
        Wire(0x8a7a6c, 1, [.. Bow(0.45f * w, top + 1, 1.05f * w, top + 2, 0.8f * w, a), .. Bow(0.8f * w, a, 0.66f * w, throat - 0.3f, t, throat - 0.6f)[1..]]);
        Box(-t, a, 2 * t, throat - a, 0xa4532a);
        Box(-t, a + 0.85f, 2 * t, 0.7f, 0xef8a4c);
        Shape(Rgb(0x7d848b), [.. Bow(-t, throat, -0.92f * w, -0.3f, -w, mouth), .. Bow(w, mouth, 0.92f * w, -0.3f, t, throat)]);
        Shape(Rgb(0xb3bac1), [.. Bow(-0.4f * t, throat, -0.5f * w, -0.3f, -0.56f * w, mouth), .. Bow(-0.05f * w, mouth, -0.05f * w, -0.5f, 0.25f * t, throat)]);
        Wire(0x4c5258, 1, P(-w, mouth), P(w, mouth));
    }

    // The face of a kitten: well, poisoned, or dead with crossed eyes
    private enum Mood { Well, Sick, Dead }
    private const float KittenWide = 1.1f, KittenTall = 1.6f;       // from the middle to the side and to the tips of the ears, in head sizes. Down to the chin it is one head size

    private static void Kitten(ImDrawListPtr list, float2 at, float r, Mood mood)
    {
        uint fur = Ink(ConsoleStyle.TextPrimary), ink = Ink(ConsoleStyle.Inset);
        float2 P(double x, double y) => at + new float2((float)x * r, (float)y * r);
        // from and to in quarters of a circle: 0 to 4 is all of it, 0 to 2 the lower half
        void Oval(double x, double y, double wide, double tall, uint color, double to = 4)
        {
            var dots = new float2[25];
            for (var i = 0; i < dots.Length; i++)
            {
                var a = i * to * Math.PI / 2 / (to < 4 ? dots.Length - 1 : dots.Length);
                dots[i] = P(x + Math.Cos(a) * wide, y + Math.Sin(a) * tall);
            }
            list.AddConvexPolyFilled(dots, color);
        }
        void Stroke(double x1, double y1, double x2, double y2, double thick)
        {
            list.AddLine(P(x1, y1), P(x2, y2), ink, (float)Math.Max(1, thick * r));
            foreach (var (x, y) in new[] { (x1, y1), (x2, y2) }) list.AddCircleFilled(P(x, y), (float)Math.Max(0.5, thick * r / 2), ink, 8);
        }
        void Wave(double from, double to, double y, double high, double halves)
        {
            const int steps = 16;
            for (var i = 0; i < steps; i++)
            {
                double a = (double)i / steps, b = (double)(i + 1) / steps;
                double Height(double t) => mood == Mood.Well ? Math.Abs(Math.Sin(t * halves * Math.PI)) : -Math.Sin(t * halves * Math.PI);
                Stroke(from + (to - from) * a, y + high * Height(a), from + (to - from) * b, y + high * Height(b), 0.09);
            }
        }
        list.AddTriangleFilled(P(-0.18, -0.8), P(-1.04, -0.2), P(-0.96, -KittenTall), fur);
        list.AddTriangleFilled(P(0.18, -0.8), P(0.96, -KittenTall), P(1.04, -0.2), fur);
        Oval(0, 0, KittenWide, 0.95, fur);
        foreach (var side in new[] { -1, 1 })
        {
            var x = 0.46 * side;
            switch (mood)
            {
                case Mood.Well:
                    Oval(x, -0.06, 0.25, 0.29, ink);
                    Oval(x - 0.08, -0.16, 0.08, 0.08, fur);
                    break;
                case Mood.Sick:
                    Oval(x, -0.06, 0.27, 0.29, ink, 2);
                    Stroke(x - 0.3, side < 0 ? -0.02 : -0.12, x + 0.3, side < 0 ? -0.12 : -0.02, 0.1);
                    break;
                default:
                    Stroke(x - 0.2, -0.26, x + 0.2, 0.14, 0.15);
                    Stroke(x + 0.2, -0.26, x - 0.2, 0.14, 0.15);
                    break;
            }
        }
        if (mood == Mood.Dead) Stroke(-0.22, 0.5, 0.22, 0.5, 0.1);
        else if (mood == Mood.Sick) Wave(-0.28, 0.28, 0.48, 0.09, 3);
        else Wave(-0.27, 0.27, 0.4, 0.12, 2);
    }

    // How fast a kitten gets better from each level
    private static void PictureRecovery(ImDrawListPtr list, float2 at, float2 size)
    {
        var slow = ExposureLevelsMatter;
        double[] seconds = new double[101];      // since a full dose, one step per hundredth of it
        for (var i = 99; i >= 0; i--) seconds[i] = seconds[i + 1] + 0.01 / Math.Max(RecoverRate * RecoveryAt((i + 0.5) / 100), 1e-6);
        var all = seconds[0];
        Curve(list, at, size, x =>
        {
            for (var i = 100; i > 0; i--) if (seconds[i - 1] >= x * all) return i / 100.0;
            return 0;
        }, "poison in a kitten", "none", "critical", all < 120 ? $"well after {all:F0} s" : $"well after {all / 60:F0} min", slow ? ConsoleStyle.Pending : null);
    }

    private static void PictureForget(ImDrawListPtr list, float2 at, float2 size)
    {
        var days = LifetimeFadeDays;
        Curve(list, at, size, x => days <= 0 ? 1 : 1 - x, $"+{LifetimeEffect * 100:F0}% poison after one lethal dose", days <= 0 ? "" : "as before", "today", days <= 0 ? "for ever" : $"{days:F0} days");
    }

    // How poisonous the ground is, at its worst point
    private static void PictureGround(ImDrawListPtr list, float2 at, float2 size) =>
        Curve(list, at, size, x => 1 - x, "poison in the ground", "clean", "explosion", ContaminationHours >= 48 ? $"{ContaminationHours / 24:0.#} days" : $"{ContaminationHours:F0} hours", Solid(SiteZone));


    // ---- explosions and leaks

    // How far three explosions reach on the ground: the distance at which the weakest part still breaks
    private static void PictureBlast(ImDrawListPtr list, float2 at, float2 size)
    {
        var s = Unit;
        (string What, double Kg)[] tanks = [("1 t", 1000), ("10 t", 10000), ("100 t", 100000)];
        var most = BlastReach(100000 * BlastYield, 101325);
        if (!BlastEnabled || most <= 0) { Write(list, at + size * 0.5f, "explosions break nothing", side: 0.5f); return; }
        var ground = at + new float2(size.X * 0.5f, size.Y - 34 * s);
        var scale = Math.Min((size.X * 0.5f - 14 * s) / (float)most, (size.Y - 34 * s - 36 * s) / (float)most);
        Line(list, new float2(at.X, ground.Y), new float2(at.X + size.X, ground.Y), ConsoleStyle.ApplyAlpha(ConsoleStyle.FrameU32));
        Write(list, at + new float2(12 * s, 10 * s), "how far a tank breaks parts");
        list.PushClipRect(at, new float2(at.X + size.X, ground.Y), true);
        for (var i = tanks.Length - 1; i >= 0; i--)
        {
            var r = (float)BlastReach(tanks[i].Kg * BlastYield, 101325) * scale;
            list.AddCircleFilled(ground, r, Ink(ConsoleStyle.Danger, 0.12f), 64);
            list.AddCircle(ground, r, Ink(ConsoleStyle.Danger, 0.9f), 64, 1.5f * s);
        }
        list.PopClipRect();
        for (var i = 0; i < tanks.Length; i++)
        {
            var metres = BlastReach(tanks[i].Kg * BlastYield, 101325);
            Write(list, new float2(at.X + size.X * (i + 0.5f) / 3, ground.Y + 6 * s), $"{tanks[i].What}: {metres:F0} m", side: 0.5f);
        }
    }

    // Twenty tanks that were all hit hard enough: so many of them leak
    private static void PictureLeaks(ImDrawListPtr list, float2 at, float2 size)
    {
        var s = Unit;
        var leaking = (int)Math.Round(SlowLeakChance * 20);
        var step = new float2((size.X - 40 * s) / 10, 66 * s);
        for (var i = 0; i < 20; i++)
        {
            var corner = at + new float2(20 * s + i % 10 * step.X, 24 * s + i / 10 * step.Y);
            var end = corner + new float2(step.X - 9 * s, 46 * s);
            var leaks = (i * 7 + 3) % 20 < leaking;      // spread out, always the same ones
            list.AddRectFilled(corner, end, leaks ? Ink(ConsoleStyle.Pending, 0.25f) : Ink(ConsoleStyle.PanelRaised));
            list.AddRect(corner, end, leaks ? Ink(ConsoleStyle.Pending) : ConsoleStyle.ApplyAlpha(ConsoleStyle.FrameU32));
            if (!leaks) continue;
            Line(list, new float2(end.X, end.Y - 16 * s), new float2(end.X + 5 * s, end.Y - 4 * s), Ink(CloudZone), 2);
        }
        Write(list, at + new float2(size.X * 0.5f, size.Y - ImGui.GetFontSize() - 10 * s), $"{leaking} of 20 hard hits leak", side: 0.5f);
    }


    // ---- messages and colours

    // A message as the game shows it
    private static Action<ImDrawListPtr, float2, float2> Sample(string text) => (list, at, size) =>
    {
        var s = Unit;
        var wide = ImGui.CalcTextSize(text);
        var middle = at + size * 0.5f;
        var half = new float2(wide.X * 0.5f + 12 * s, wide.Y * 0.5f + 8 * s);
        list.AddRectFilled(middle - half, middle + half, Ink(ConsoleStyle.PanelRaised));
        list.AddRect(middle - half, middle + half, Ink(ConsoleStyle.Pending));
        Write(list, middle - new float2(0, wide.Y * 0.5f), text, ConsoleStyle.Pending, 0.5f);
        Write(list, at + new float2(12 * s, 9 * s), "at the top of the screen");
    };

    // What each colour means, in that colour, and as thick as in the game
    private static void PictureColours(ImDrawListPtr list, float2 at, float2 size)
    {
        var s = Unit;
        (string What, byte4 Color)[] zones = ContaminationEnabled
            ? [("engine firing", NozzleFiring), ("engine off", NozzleIdle), ("poison cloud", CloudZone), ("poisoned ground", SiteZone)]
            : [("engine firing", NozzleFiring), ("engine off", NozzleIdle), ("poison cloud", CloudZone)];
        var step = (size.Y - 24 * s) / zones.Length;
        for (var i = 0; i < zones.Length; i++)
        {
            var middle = at + new float2(52 * s, 12 * s + (i + 0.5f) * step);
            var points = new float2[25];
            var r = Math.Min(step * 0.42f, 17 * s);
            for (var p = 0; p < points.Length; p++) points[p] = middle + new float2((float)Math.Cos(p * Math.Tau / 24), (float)Math.Sin(p * Math.Tau / 24)) * r;
            DrawOutline(list, points, zones[i].Color);
            Write(list, middle + new float2(38 * s, -ImGui.GetFontSize() * 0.5f), zones[i].What, ConsoleStyle.TextLabel);
        }
    }
}
