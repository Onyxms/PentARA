using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
using RenderCore;

namespace PentARA;

// The craft in the menu, cut open: every part in its own shape and at its own place, seen from the side from which the most of the tanks can be seen, with the tanks in it. So it looks like the craft that
// stands there, also when that is no rocket with its boosters beside it (a shuttle beside its tank, Onyx). The shapes are only made again when the craft has other parts than before.
public partial class Mod
{
    private const int Slices = 40;

    // one part from the side: the outlines of its pieces, in metres, x to the right and y down
    private sealed class PartOutline { public Part Part = null!; public List<float2[]> Faces = []; public double Depth; public bool Tank; public Part? Joint; }

    // one tank, or several parts on top of each other with the same fuel in them
    private sealed class TankRoom
    {
        public readonly List<int> Loads = [];           // which of _fuels
        public double Volume;
        public float Left, Right, Top, Bottom;
        public double Depth;                            // the nearest of its parts
        public Part? Joint;                             // what it falls away with
        public float Middle => (Left + Right) / 2;
        public float Wide => Right - Left;
    }

    private static readonly List<PartOutline> _outlines = [];
    private static readonly List<TankRoom> _rooms = [];
    private static readonly List<Part> _lined = [];     // the parts that the shapes were made of
    private static readonly List<(Part? Joint, double Depth)> _layers = [];     // what falls away together, the farthest first
    private static int _linedFuels;
    private static float2 _craftSize;

    private static bool SameCraft(Vehicle v)
    {
        var parts = v.Parts.Parts;
        if (parts.Length != _lined.Count || _fuels.Count != _linedFuels) return false;
        for (var i = 0; i < parts.Length; i++) if (!ReferenceEquals(parts[i], _lined[i])) return false;
        return true;
    }

    private static void Outline(Vehicle v)
    {
        _outlines.Clear(); _rooms.Clear(); _lined.Clear(); _layers.Clear();
        foreach (var p in v.Parts.Parts) _lined.Add(p);
        _linedFuels = _fuels.Count;
        _craftSize = default;
        var seen = _lined.FindAll(p => p.BoundingBoxVehicleAsmb is var (a, b) && a.X <= b.X && b.X - a.X < 1000);
        if (seen.Count == 0) return;
        var full = new HashSet<Part>();
        foreach (var f in _fuels) foreach (var p in InParts(f)) full.Add(p);
        var joints = Joints(v);
        WithoutTower(seen, full, joints);

        // ---- from which side
        double low = double.MaxValue, high = double.MinValue;
        foreach (var p in seen) { var (a, b) = p.BoundingBoxVehicleAsmb; low = Math.Min(low, a.X); high = Math.Max(high, b.X); }
        var tall = Math.Max(high - low, 0.1);
        double best = -1, turn = 0;
        var row = new List<(double A, double B)>();
        for (var i = 0; i < 12; i++)
        {
            var angle = i * Math.PI / 12;
            var score = 0.0;
            for (var pass = 0; pass < 2; pass++)            // the tanks count most, then all there is: wings, panels
                for (var k = 0; k < Slices; k++)
                {
                    var x = low + (k + 0.5) / Slices * tall;
                    row.Clear();
                    foreach (var p in seen)
                    {
                        if (pass == 0 && !full.Contains(p)) continue;
                        var (a, b) = p.BoundingBoxVehicleAsmb;
                        if (a.X > x || b.X < x) continue;
                        var (at, half) = Across(p, angle);
                        row.Add((at - half, at + half));
                    }
                    score += (Covered(row) - (pass == 0 ? HalfHidden(row) : 0)) * (pass == 0 ? 1 : 0.35);
                }
            if (i % 6 == 0) score *= 1.05;                  // straight from the front or from the side when it is all the same
            if (score > best * 1.0001) (best, turn) = (score, angle);
        }
        double cos = Math.Cos(turn), sin = Math.Sin(turn), all = 0, big = 0, near = double.MaxValue, far = double.MinValue;
        foreach (var p in seen)
        {
            var (a, b) = p.BoundingBoxVehicleAsmb;
            var deep = Deep(p); var size = (b.X - a.X) * (b.Y - a.Y) * (b.Z - a.Z);
            all += size; big += size * deep; (near, far) = (Math.Min(near, deep), Math.Max(far, deep));
        }
        // and from which of the two: with the big things behind the small ones
        if (all > 0 && big / all > (near + far) / 2 + 1e-3) (cos, sin) = (-cos, -sin);
        double Deep(Part p) { var (a, b) = p.BoundingBoxVehicleAsmb; return ((a.Z + b.Z) * cos - (a.Y + b.Y) * sin) / 2; }

        // ---- the shapes
        double left = double.MaxValue, right = double.MinValue;
        foreach (var p in seen)
        {
            var shape = new PartOutline { Part = p, Depth = Deep(p), Tank = full.Contains(p), Joint = JointOf(p, joints) };
            foreach (var piece in p.SubParts)
            {
                var place = piece.MatrixAsmb2VehicleAsmb;
                foreach (var view in piece.Modules.Get<MeshViewModule>())
                {
                    if (view.MeshView?.HostPrimitives == null) continue;
                    foreach (var mesh in view.MeshView.HostPrimitives)
                    {
                        if (mesh == null || Around(mesh.GetVertexSpan<float3>(MeshAttribute.Position), place, cos, sin, high) is not { } face) continue;
                        shape.Faces.Add(face);
                        foreach (var q in face) (left, right) = (Math.Min(left, q.X), Math.Max(right, q.X));
                    }
                }
            }
            if (shape.Faces.Count > 0) _outlines.Add(shape);
        }
        if (_outlines.Count == 0) return;
        foreach (var o in _outlines) foreach (var face in o.Faces) for (var i = 0; i < face.Length; i++) face[i].X -= (float)left;
        _outlines.Sort((a, b) => a.Depth.CompareTo(b.Depth));
        _craftSize = new float2((float)(right - left), (float)tall);
        // what falls away together is one layer, as deep as its middle is
        foreach (var o in _outlines)
        {
            if (_layers.Exists(x => ReferenceEquals(x.Joint, o.Joint))) continue;
            double sum = 0, weight = 0;
            foreach (var q in _outlines) if (ReferenceEquals(q.Joint, o.Joint)) { var (a, b) = q.Part.BoundingBoxVehicleAsmb; var size = Math.Max((b.X - a.X) * (b.Y - a.Y) * (b.Z - a.Z), 1e-6); sum += size * q.Depth; weight += size; }
            _layers.Add((o.Joint, sum / weight));
        }
        _layers.Sort((a, b) => a.Depth.CompareTo(b.Depth));

        // ---- the tanks
        foreach (var p in seen)
        {
            if (!full.Contains(p)) continue;
            var its = new List<int>();
            for (var i = 0; i < _fuels.Count; i++) if (InParts(_fuels[i]).Contains(p)) its.Add(i);
            var names = new List<(FuelKind Kind, string Name, double Height, double Volume, List<int> Loads)>();
            foreach (var i in its)
            {
                var f = _fuels[i];
                var volume = f.Volume / InParts(f).Length;
                var n = names.FindIndex(x => x.Kind == f.Kind && x.Name == f.Name);
                if (n < 0) names.Add((f.Kind, f.Name, f.Height, volume, [i])); else { names[n].Loads.Add(i); names[n] = names[n] with { Volume = names[n].Volume + volume }; }
            }
            names.Sort((a, b) => b.Height.CompareTo(a.Height));
            var (a, b) = p.BoundingBoxVehicleAsmb;
            var (at, half) = Across(p, Math.Atan2(sin, cos));
            var wide = 2 * half * 0.86;
            var room = (b.X - a.X) * 0.97;
            // as tall as what fits in asks for: a small ball in a capsule, the whole part in a tank
            var needs = names.ConvertAll(x => x.Kind == FuelKind.Solid || x.Volume <= 0 ? room : Tall(x.Volume, wide));
            var sum = 0.0; foreach (var x in needs) sum += x;
            var fit = sum > room * 0.8 ? room / sum : 1;        // nearly full: all of it
            var top = high - (a.X + b.X) / 2 - sum * fit / 2;
            for (var i = 0; i < names.Count; i++)
            {
                var its_ = needs[i] * fit;
                var w = names[i].Kind == FuelKind.Solid ? wide : Math.Min(wide, Math.Max(its_, Math.Cbrt(6 * names[i].Volume / Math.PI)));
                var r = new TankRoom { Left = (float)(at - w / 2 - left), Right = (float)(at + w / 2 - left), Top = (float)top, Bottom = (float)(top + its_), Depth = Deep(p), Joint = JointOf(p, joints) };
                r.Loads.AddRange(names[i].Loads); r.Volume = names[i].Volume;
                _rooms.Add(r);
                top += its_;
            }
        }
        // tanks beside each other that fill one round hull are one tank, and so are parts on top of each other with the same in them
        for (var i = 0; i < _rooms.Count; i++)
            for (var k = i + 1; k < _rooms.Count; k++)
            {
                TankRoom x = _rooms[i], y = _rooms[k];
                if (!Alike(x, y)) continue;
                float tallest = Math.Max(x.Bottom - x.Top, y.Bottom - y.Top), over = Math.Min(x.Right, y.Right) - Math.Max(x.Left, y.Left);
                if (Math.Abs(x.Top - y.Top) > 0.2f * tallest || Math.Abs(x.Bottom - y.Bottom) > 0.2f * tallest || over < 0.2f * Math.Min(x.Wide, y.Wide)) continue;
                Join(x, y); _rooms.RemoveAt(k); k = i;
            }
        _rooms.Sort((a, b) => a.Top.CompareTo(b.Top));
        for (var i = 0; i < _rooms.Count; i++)
            for (var k = i + 1; k < _rooms.Count; k++)
            {
                TankRoom x = _rooms[i], y = _rooms[k];
                if (!Alike(x, y)) continue;
                var wide = Math.Max(x.Wide, y.Wide);
                if (Math.Abs(x.Middle - y.Middle) > 0.15f * wide || Math.Min(x.Wide, y.Wide) < 0.7f * wide || y.Top - x.Bottom > 0.3f * wide || y.Top - x.Bottom < -0.5f * wide) continue;
                if (_rooms.Exists(z => z != x && z != y && z.Middle > x.Left && z.Middle < x.Right && (z.Top + z.Bottom) / 2 is var m && m > (x.Top + x.Bottom) / 2 && m < (y.Top + y.Bottom) / 2)) continue;     // something else is between them
                Join(x, y); _rooms.RemoveAt(k--);
            }
        OneForEach();
        _rooms.Sort((a, b) => a.Depth.CompareTo(b.Depth));
    }

    // A launch tower that is a part of the craft while it stands on the pad (Starbase) is no part of the rocket: it would only make the rocket small. That is what has no tanks, engines or crew,
    // reaches down as far as the rest, is at least half as tall, and takes a good part of the width
    private static void WithoutTower(List<Part> seen, HashSet<Part> full, List<Part> joints)
    {
        foreach (var group in seen.GroupBy(p => JointOf(p, joints)).ToList())
        {
            if (group.Any(p => full.Contains(p) || !p.Modules.Get<EngineController>().IsEmpty || !p.Modules.Get<ThrusterController>().IsEmpty || !p.Modules.Get<IVASeat>().IsEmpty || !p.Modules.Get<Control>().IsEmpty)) continue;
            var rest = seen.FindAll(p => !group.Contains(p));
            if (rest.Count == 0) continue;
            var (all, less, own) = (Size(seen), Size(rest), Size(group));
            if (less.Wide > 0.65 * all.Wide || own.High - own.Low < 0.5 * (less.High - less.Low) || own.Low > less.Low + 0.1 * (less.High - less.Low)) continue;
            seen.Clear(); seen.AddRange(rest);
        }

        static (double Low, double High, double Wide) Size(IEnumerable<Part> parts)
        {
            double3 low = new(double.MaxValue), high = new(double.MinValue);
            foreach (var p in parts) { var (a, b) = p.BoundingBoxVehicleAsmb; low = double3.Min(low, a); high = double3.Max(high, b); }
            return (low.X, high.X, Math.Max(high.Y - low.Y, high.Z - low.Z));
        }
    }

    // One big tank for each fuel of a stage, in the order in which they stand and as tall as their share of the room
    private static void OneForEach()
    {
        var old = _rooms.FindAll(x => _fuels[x.Loads[0]].Kind is not (FuelKind.Solid or FuelKind.Thruster));
        while (old.Count > 0)
        {
            var all = new List<TankRoom> { old[0] }; old.RemoveAt(0);
            for (var again = true; again;)
            {
                again = false;
                foreach (var o in old)
                    if (all.Exists(x => ReferenceEquals(x.Joint, o.Joint) && Math.Min(x.Right, o.Right) - Math.Max(x.Left, o.Left) > 0.5f * Math.Min(x.Wide, o.Wide) && Math.Max(x.Top, o.Top) - Math.Min(x.Bottom, o.Bottom) < 0.8f * Math.Max(x.Wide, o.Wide)))
                    { all.Add(o); old.Remove(o); again = true; break; }
            }
            float left = all.Min(x => x.Left), right = all.Max(x => x.Right), top = all.Min(x => x.Top), bottom = all.Max(x => x.Bottom);
            var fuels = new List<TankRoom>();
            foreach (var x in all.OrderBy(x => x.Top)) { _rooms.Remove(x); if (fuels.Find(f => Alike(f, x)) is { } f2) Join(f2, x); else fuels.Add(x); }
            double sum = fuels.Sum(x => x.Volume), at = top;
            var least = fuels.Count > 0 ? 0.16 : 0; var rest = 1 - fuels.Count(x => x.Volume < least * sum) * least; var big = fuels.Where(x => x.Volume >= least * sum).Sum(x => x.Volume);
            foreach (var x in fuels)
            {
                var share = sum <= 0 ? 1.0 / fuels.Count : x.Volume < least * sum ? least : rest * x.Volume / big;
                (x.Left, x.Right, x.Top) = (left, right, (float)at); at += share * (bottom - top); x.Bottom = (float)at; _rooms.Add(x);
            }
        }
    }

    private static bool Alike(TankRoom x, TankRoom y) { Load f = _fuels[x.Loads[0]], g = _fuels[y.Loads[0]]; return f.Kind == g.Kind && f.Name == g.Name && ReferenceEquals(x.Joint, y.Joint); }
    private static void Join(TankRoom x, TankRoom y)
    {
        (x.Left, x.Right, x.Top, x.Bottom, x.Depth) = (Math.Min(x.Left, y.Left), Math.Max(x.Right, y.Right), Math.Min(x.Top, y.Top), Math.Max(x.Bottom, y.Bottom), Math.Max(x.Depth, y.Depth));
        foreach (var l in y.Loads) if (!x.Loads.Contains(l)) x.Loads.Add(l);
        x.Volume += y.Volume;
    }

    private static Part[] InParts(Load f) => f.Parts ?? [f.Part];

    // height of a tank of so many cubic metres that is so wide, with round ends
    private static double Tall(double volume, double wide)
    {
        var ball = Math.PI / 6 * wide * wide * wide;
        return volume <= ball ? Math.Cbrt(6 * volume / Math.PI) : wide + (volume - ball) / (Math.PI / 4 * wide * wide);
    }

    // where a part is and how far it reaches to both sides, seen from that angle. A round one is no wider from its corner than from its side
    private static (double At, double Half) Across(Part p, double angle)
    {
        var (a, b) = p.BoundingBoxVehicleAsmb;
        double c = Math.Cos(angle), s = Math.Sin(angle), y = (b.Y - a.Y) / 2, z = (b.Z - a.Z) / 2;
        var round = Math.Abs(y - z) < 0.12 * Math.Max(y, z);
        return ((a.Y + b.Y) / 2 * c + (a.Z + b.Z) / 2 * s, round ? Math.Max(y, z) : Math.Abs(y * c) + Math.Abs(z * s));
    }

    // how much of a line is covered by pieces that can lie over each other
    private static double Covered(List<(double A, double B)> l)
    {
        l.Sort((a, b) => a.A.CompareTo(b.A));
        double sum = 0, to = double.MinValue;
        foreach (var (a, b) in l) { if (b <= to) continue; sum += b - Math.Max(a, to); to = b; }
        return sum;
    }

    // Two that lie half over each other are hard to read: one right behind the other, or both free, is better
    private static double HalfHidden(List<(double A, double B)> l)
    {
        var sum = 0.0;
        for (var i = 0; i < l.Count; i++) for (var k = i + 1; k < l.Count; k++)
        {
            var over = Math.Min(l[i].B, l[k].B) - Math.Max(l[i].A, l[k].A);
            if (over > 0) sum += Math.Min(over, Math.Min(l[i].B - l[i].A, l[k].B - l[k].A) - over);
        }
        return sum;
    }

    // The outline of one piece from that side. The points of a mesh are first sorted into thin slices, of which only the outermost two matter
    private static float2[]? Around(Span<float3> points, in double4x4 place, double cos, double sin, double high)
    {
        if (points.Length < 3) return null;
        var o = double3.Zero.Transform(place);
        double3 x = double3.UnitX.Transform(place) - o, y = double3.UnitY.Transform(place) - o, z = double3.UnitZ.Transform(place) - o;
        float ax = (float)(x.Y * cos + x.Z * sin), ay = (float)(y.Y * cos + y.Z * sin), az = (float)(z.Y * cos + z.Z * sin), a0 = (float)(o.Y * cos + o.Z * sin);
        float dx = (float)-x.X, dy = (float)-y.X, dz = (float)-z.X, d0 = (float)(high - o.X);
        float top = float.MaxValue, bottom = float.MinValue;
        foreach (var q in points) { var d = dx * q.X + dy * q.Y + dz * q.Z + d0; if (d < top) top = d; if (d > bottom) bottom = d; }
        if (!(bottom - top < 1000)) return null;
        Span<float2> min = stackalloc float2[Slices + 1], max = stackalloc float2[Slices + 1];
        min.Fill(new float2(float.MaxValue, 0)); max.Fill(new float2(float.MinValue, 0));
        var per = Slices / Math.Max(bottom - top, 1e-3f);
        foreach (var q in points)
        {
            var d = dx * q.X + dy * q.Y + dz * q.Z + d0; var a = ax * q.X + ay * q.Y + az * q.Z + a0;
            // the first and the last slice only hold the very ends, so that a flat end stays flat
            var i = d - top < 1e-3f ? 0 : bottom - d < 1e-3f ? Slices : Math.Clamp((int)((d - top) * per), 1, Slices - 1);
            if (a < min[i].X) min[i] = new float2(a, d);
            if (a > max[i].X) max[i] = new float2(a, d);
        }
        // the hull around them: down on the right side, up on the left one
        var l = new List<float2>();        static float Side(float2 a, float2 b, float2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        for (var i = 0; i <= Slices; i++) if (max[i].X > float.MinValue) { if (i == 0 || l.Count == 0) l.Add(min[i].X < max[i].X ? min[i] : max[i]); Turn(max[i]); }
        void Turn(float2 p) { while (l.Count >= 2 && Side(l[^2], l[^1], p) <= 1e-6f) l.RemoveAt(l.Count - 1); if (l[^1].X != p.X || l[^1].Y != p.Y) l.Add(p); }
        for (var i = Slices; i >= 0; i--) if (min[i].X < float.MaxValue) Turn(min[i]);
        if (l.Count > 1 && Math.Abs(l[0].X - l[^1].X) + Math.Abs(l[0].Y - l[^1].Y) < 1e-4f) l.RemoveAt(l.Count - 1);
        return l.Count < 3 ? null : [.. l];
    }

    private static float2[] _drawn = new float2[64];

    private static void DrawCutCraft(ImDrawListPtr list, float2 at, float2 size, float s)
    {
        if (_craftSize.X <= 0) return;
        size -= new float2(6, 6) * s; at += new float2(3, 3) * s;
        var k = Math.Min(size.X / _craftSize.X, size.Y / _craftSize.Y);
        // a very slim rocket is drawn a little wider, or its tanks would be threads
        var wide = k * Math.Clamp(44 * s / (_craftSize.X * k), 1, 1.6f);
        var from = at + (size - new float2(_craftSize.X * wide, _craftSize.Y * k)) / 2;
        var part = Ink(ConsoleStyle.Frame);
        var hull = Ink(ConsoleStyle.Panel * 0.45f + ConsoleStyle.Frame * 0.55f);
        var edge = Ink(ConsoleStyle.Panel);
        foreach (var (joint, _) in _layers)
        {
            foreach (var o in _outlines)
            {
                if (!ReferenceEquals(o.Joint, joint)) continue;
                // a thin dark rim keeps it apart from what is behind it
                foreach (var face in o.Faces) Face(face, edge, 1.1f * s);
                foreach (var face in o.Faces) Face(face, o.Tank ? hull : part, 0);
            }
        }
        // Onyx, 2026-12-30 (look C of six): like glass, the shape of what stands in front stays, and so does the fuel behind it
        var glass = Ink(ConsoleStyle.Frame, 0.3f);
        foreach (var (joint, _) in _layers)
        {
            if (!ReferenceEquals(joint, _layers[0].Joint)) foreach (var o in _outlines) if (ReferenceEquals(o.Joint, joint)) foreach (var face in o.Faces) Face(face, glass, 0);
            foreach (var r in _rooms) if (ReferenceEquals(r.Joint, joint)) Tank(r);
        }

        void Face(float2[] face, ImColor8 ink, float more)
        {
            if (_drawn.Length != face.Length) _drawn = new float2[face.Length];
            float2 middle = default;
            for (var i = 0; i < face.Length; i++) { _drawn[i] = from + new float2(face[i].X * wide, face[i].Y * k); middle += _drawn[i] / face.Length; }
            if (more > 0) for (var i = 0; i < _drawn.Length; i++) { var d = _drawn[i] - middle; var l = MathF.Sqrt(d.X * d.X + d.Y * d.Y); if (l > 0.01f) _drawn[i] += d * (more / l); }
            list.AddConvexPolyFilled(_drawn, ink);
        }
        void Tank(TankRoom r)
        {
            double kg = 0, most = 0;
            foreach (var i in r.Loads) { if (i >= _fuels.Count) return; var f = _fuels[i]; kg += f.Kg; most += f.Full; }
            var load = _fuels[r.Loads[0]] with { Kg = kg, Full = most };
            var place = from + new float2(r.Left * wide, r.Top * k + 0.6f * s);
            var big = new float2(r.Wide * wide, (r.Bottom - r.Top) * k - 1.2f * s);
            // never smaller than can be seen
            var least = 5 * s;
            if (big.X < least) { place.X -= (least - big.X) / 2; big.X = least; }
            if (big.Y < least) { place.Y -= (least - big.Y) / 2; big.Y = least; }
            if (load.Kind == FuelKind.Solid) DrawSolid(list, place, big, load, 1); else DrawTank(list, place, big, load, 1);
        }
    }
}
