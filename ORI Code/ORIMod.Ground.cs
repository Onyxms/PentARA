using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// Contaminated ground (ORIMod.Contamination.cs) that players can see, and the trail a low pentaborane exhaust leaves on it.
public partial class Mod
{
    private static bool ContaminationTrails = false;
    private static double TrailHeight = 120;               // metres; exhaust from higher up spreads out before it lands
    private static bool ShowContaminatedGround = true;

    private const double TrailPeak = 0.35;                 // ground zero of an explosion is 1
    private const double NearReach = 55, NearGap = 4;      // metres: a fine pattern round the camera
    private const double NearStrength = 0.4;                // of one blot near the camera: each place is under several of them, so no single one shows
    private const int BlotsPerSite = 90;                   // and a coarse one over the whole site
    private const double BlotMaxDistance = 6000;
    private static readonly Dictionary<string, Site> _trails = new();   // vehicle -> the piece of trail it is making

    // A firing engine close to the ground poisons what is under it. A straight run is one long site, not hundreds of round ones.
    private void LeaveTrails(double now)
    {
        if (!ContaminationEnabled || !ContaminationTrails) return;
        foreach (var v in _vehicles)
        {
            if (v.IsDisposed || !_pentaVehicles.Contains(v.Id) || v.Parent is not Celestial parent) continue;
            var height = v.GetRadarAltitude();
            if (!(height < TrailHeight)) { _trails.Remove(v.Id); continue; }
            _trailNozzles.Clear();
            PentaboraneNozzles(v, true, _trailNozzles);
            if (_trailNozzles.Count == 0) { _trails.Remove(v.Id); continue; }

            var place = v.GetPositionCci().Transform(parent.GetCci2Ccf());
            place = OnGround(parent, place);
            var radius = 12 + 28 * (1 - Math.Max(height, 0) / TrailHeight);
            lock (_sites)
            {
                if (_trails.TryGetValue(v.Id, out var piece) && _sites.Contains(piece) && ReferenceEquals(piece.Parent, parent))
                {
                    if ((piece.EndCcf - place).Length() < piece.Radius * 0.25) { piece.Born = now; continue; }
                    if (StraightOn(piece, place)) { piece.EndCcf = place; piece.Born = now; piece.Blots = null; continue; }
                    place = OnGround(parent, place);
                    _trails[v.Id] = AddTrail(parent, piece.EndCcf, place, radius, now);
                }
                else _trails[v.Id] = AddTrail(parent, place, place, radius, now);
            }
        }
    }

    private readonly List<ToxicNozzle> _trailNozzles = new();

    private static Site AddTrail(Celestial parent, double3 from, double3 to, double radius, double now)
    {
        if (_sites.Count >= MaxSites)
        {
            var oldest = _sites.FindIndex(s => s.Peak < 1);   // trails make way before explosions do
            _sites.RemoveAt(Math.Max(oldest, 0));
        }
        var site = new Site { Parent = parent, PosCcf = from, EndCcf = to, Radius = radius, Born = now, Peak = TrailPeak };
        _sites.Add(site);
        return site;
    }

    // Would the trail still cover where it has been with its end moved here?
    private static bool StraightOn(Site piece, double3 to)
    {
        var whole = to - piece.PosCcf;
        var length = whole.Length();
        if (length < 1) return true;
        return length < 2000 && FromSegment(piece.EndCcf, piece.PosCcf, to) < piece.Radius * 0.3;
    }

    internal static double FromSegment(double3 p, double3 a, double3 b)
    {
        var ab = b - a;
        var length2 = double3.Dot(ab, ab);
        var t = length2 < 1e-6 ? 0 : Math.Clamp(double3.Dot(p - a, ab) / length2, 0, 1);
        return (p - (a + ab * t)).Length();
    }

    private static double3 OnGround(Celestial parent, double3 ccf)
    {
        var length = ccf.Length();
        if (length < 1) return ccf;
        var up = ccf / length;
        // the exact height: the quick one leaves out the smaller hills and hollows, and the stain sank under the ground seen from low down
        // (worked out once for each blot, so the cost does not matter)
        try { return up * (parent.MeanRadius + parent.GetTerrainHeightFromDirCcf(up, true)); }
        catch { return ccf; }
    }

    // ---------------------------------------------------------------- something to see

    // A stain on the ground: the corners of a rough blot, fixed to the ground. The places are worked out once, on the real terrain.
    private readonly record struct Blot(double3 Middle, double3[] Rim, double Share, double3 Up);      // Up: away from the slope it lies on

    private const int BlotCorners = 16;
    private const double BlotGrow = 1.6;   // larger than the gaps between them, so that their soft edges overlap
    private static readonly float2[] _outer = new float2[BlotCorners], _between = new float2[BlotCorners], _inner = new float2[BlotCorners];

    private void DrawContaminatedGround(ImDrawListPtr list, Camera camera, float2 corner, double now)
    {
        if (!ContaminationEnabled || !ShowContaminatedGround) return;
        var forward = camera.GetForwardEcl();
        lock (_sites)
            foreach (var s in _sites)
            {
                var strength = s.Strength(now);
                if (strength <= 0.02) continue;
                var toCci = s.Parent.GetCcf2Cci();
                var toCce = s.Parent.GetCci2Cce();
                var centre = s.Parent.GetPositionEcl();
                double3 Ego(double3 ccf) => camera.EclToEgo(centre + ccf.Transform(toCci).Transform(toCce));

                var middle = Ego((s.PosCcf + s.EndCcf) * 0.5);
                if (middle.Length() > BlotMaxDistance + s.Radius + s.Length) continue;
                var light = SunlightAt(s, centre, ccf => ccf.Transform(toCci).Transform(toCce));
                s.Blots ??= Spread(s);
                foreach (var b in s.Blots) Stain(b, strength, 1, 1);
                foreach (var b in NearBlots(s, Ego)) Stain(b, strength, 1 - Ego(b.Middle).Length() / (NearReach * 1.4), NearStrength);

                void Stain(Blot b, double strong, double fade, double layer)
                {
                    var alpha = 34 * Math.Sqrt(strong * b.Share) * Math.Clamp(fade * 2, 0, 1) * layer;
                    if (alpha < 1) return;
                    var m = Ego(b.Middle);
                    if (double3.Dot(m, forward) < 0.5 || m.Length() > BlotMaxDistance) return;
                    // Painted over the picture, the stain cannot hide behind grass and trees. Seen edge on from low down it became a
                    // bright line floating in the grass, so it fades out as the camera comes down to the ground: gone below about
                    // 3 degrees above it, whole from about 12. Measured from the slope it lies on, so a slope that faces away is not drawn either
                    var up = Ego(b.Middle + b.Up) - m;
                    var above = double3.Dot(-m, up) / Math.Max(m.Length() * up.Length(), 1e-9);
                    alpha *= Math.Clamp((above - 0.05) / 0.15, 0, 1);
                    if (alpha < 1) return;
                    for (var i = 0; i < BlotCorners; i++)
                    {
                        var p = Ego(b.Rim[i]);
                        var half = m + (p - m) * 0.45;
                        if (double3.Dot(p, forward) < 0.3 || double3.Dot(half, forward) < 0.3) return;   // reaches behind the camera
                        _outer[i] = corner + camera.EgoToScreen(p, true);
                        _inner[i] = corner + camera.EgoToScreen(half, true);
                        _between[i] = corner + camera.EgoToScreen(m + (p - m) * 0.75, true);
                        if (float.IsNaN(_outer[i].X + _outer[i].Y + _inner[i].X + _inner[i].Y)) return;
                    }
                    Soft(list, corner + camera.EgoToScreen(m, true), alpha, light);
                }
            }
    }

    // 1 in daylight, 0 at night, in between around sunrise and sunset
    private static double SunlightAt(Site s, double3 planetEcl, Func<double3, double3> turn)
    {
        if (Universe.WorldSun is not { } sun) return 1;
        var up = turn(s.PosCcf);
        var to = sun.GetPositionEcl() - planetEcl - up;
        var high = double3.Dot(up, to) / Math.Max(up.Length() * to.Length(), 1);      // the sine of how high the sun stands
        return Math.Clamp((high + 0.1) / 0.2, 0, 1);
    }

    // Strongest in the middle and gone at the rim, so that blots that overlap melt into one stain instead of showing their edges
    private static void Soft(ImDrawListPtr list, float2 middle, double alpha, double light)
    {
        var white = ImGui.GetFontTexUvWhitePixel();
        var bright = 0.4 + 0.6 * light;      // it is painted over the picture, and would glow in the dark
        ImColor8 Shade(double share) =>   // twice as strong in the middle as the old flat blots, as it fades to nothing
            new((byte)(185 * bright), (byte)(215 * bright), (byte)(45 * bright), (byte)Math.Clamp(2 * alpha * share, 0, 255));
        list.PrimReserve(BlotCorners * 15, 1 + BlotCorners * 3);
        var first = list._VtxCurrentIdx;
        void Triangle(int x, int y, int z) { list.PrimWriteIdx((ushort)(first + x)); list.PrimWriteIdx((ushort)(first + y)); list.PrimWriteIdx((ushort)(first + z)); }
        // the middle, then three rings: half way, three quarters, the rim
        for (var i = 0; i < BlotCorners; i++)
        {
            var next = (i + 1) % BlotCorners;
            int a = 1 + i, b = 1 + next;                                   // inner ring
            int c = 1 + BlotCorners + i, d = 1 + BlotCorners + next;        // between
            int e = 1 + 2 * BlotCorners + i, f = 1 + 2 * BlotCorners + next;   // rim
            Triangle(0, a, b); Triangle(a, c, d); Triangle(a, d, b); Triangle(c, e, f); Triangle(c, f, d);
        }
        list.PrimWriteVtx(middle, white, Shade(1));
        for (var i = 0; i < BlotCorners; i++) list.PrimWriteVtx(_inner[i], white, Shade(0.75));
        for (var i = 0; i < BlotCorners; i++) list.PrimWriteVtx(_between[i], white, Shade(0.3));
        for (var i = 0; i < BlotCorners; i++) list.PrimWriteVtx(_outer[i], white, Shade(0));
    }

    private static Blot MakeBlot(Site s, double3 at, double radius, uint seed, bool flat)
    {
        at = OnGround(s.Parent, at);
        var up = at / Math.Max(at.Length(), 1);
        var east = Perpendicular(up);
        var north = double3.Cross(up, east);
        var rim = new double3[BlotCorners];
        for (var i = 0; i < BlotCorners; i++)
        {
            seed = unchecked(seed * 1664525 + 1013904223);
            var r = radius * (0.9 + 0.2 * (seed >> 16) / 65535);   // uneven, but close enough to round to stay convex
            var (sin, cos) = Math.SinCos(Math.Tau * i / BlotCorners);
            rim[i] = at + east * (cos * r) + north * (sin * r);
            if (!flat) rim[i] = OnGround(s.Parent, rim[i]);
        }
        var slope = double3.Zero;
        for (var i = 0; i < BlotCorners; i++) slope += double3.Cross(rim[i] - at, rim[(i + 1) % BlotCorners] - at);
        slope = slope.Length() > 1e-6 ? slope / slope.Length() : up;
        if (double3.Dot(slope, up) < 0) slope = -slope;
        return new Blot(at, rim, Math.Max(0, 1 - FromSegment(at, s.PosCcf, s.EndCcf) / s.Radius), slope);
    }

    // Evenly over the whole site: a sunflower pattern for a round one, stretched along a trail
    private static Blot[] Spread(Site s)
    {
        var blots = new Blot[BlotsPerSite];
        var up = s.PosCcf / Math.Max(s.PosCcf.Length(), 1);
        var along = s.Length > 1 ? (s.EndCcf - s.PosCcf) / s.Length : Perpendicular(up);
        var across = double3.Cross(up, along);
        across /= Math.Max(across.Length(), 1e-9);
        var size = Math.Sqrt((Math.PI * s.Radius + 2 * s.Length) * s.Radius / Math.PI / blots.Length) * 1.5;
        for (var i = 0; i < blots.Length; i++)
        {
            var r = s.Radius * Math.Sqrt((i + 0.5) / blots.Length);
            var (sin, cos) = Math.SinCos(i * 2.399963);
            var on = s.PosCcf + along * (s.Length * ((i * 0.618034) % 1));
            blots[i] = MakeBlot(s, on + along * (cos * r) + across * (sin * r), Math.Min(size * BlotGrow, s.Radius * 0.6), (uint)i + 1, false);
        }
        return blots;
    }

    private readonly Dictionary<(Site, int, int), Blot> _near = new();
    private readonly List<Blot> _nearNow = new();

    // Close by, the big blots are too smooth to notice, so there is a fine pattern fixed to the ground as well
    private List<Blot> NearBlots(Site s, Func<double3, double3> ego)
    {
        _nearNow.Clear();
        var up = s.PosCcf / Math.Max(s.PosCcf.Length(), 1);
        var east = Perpendicular(up);
        var north = double3.Cross(up, east);
        var origin = ego(s.PosCcf);   // the camera is the origin of this frame
        double Along(double3 axis) => -double3.Dot(origin, ego(s.PosCcf + axis) - origin);
        double x = Along(east), y = Along(north);
        if (Math.Abs(Along(up)) > 150 || Math.Sqrt(x * x + y * y) > s.Radius + s.Length + NearReach) return _nearNow;
        if (_near.Count > 6000) _near.Clear();
        int cx = (int)Math.Round(x / NearGap), cy = (int)Math.Round(y / NearGap), n = (int)(NearReach / NearGap);
        for (var i = cx - n; i <= cx + n; i++)
            for (var j = cy - n; j <= cy + n; j++)
            {
                if ((i - cx) * (i - cx) + (j - cy) * (j - cy) > n * n) continue;
                if (!_near.TryGetValue((s, i, j), out var blot))
                {
                    // a little off the grid and of any size, always the same for one place, or it looks like graph paper
                    var h = unchecked((uint)(i * 73856093 ^ j * 19349663));
                    double dx = (h % 100) / 100.0 - 0.5, dy = (h / 100 % 100) / 100.0 - 0.5, size = 5 + (h / 10000 % 100) / 50.0;
                    _near[(s, i, j)] = blot = MakeBlot(s, s.PosCcf + east * ((i + dx) * NearGap) + north * ((j + dy) * NearGap), size, h, true);
                }
                if (blot.Share > 0) _nearNow.Add(blot);
            }
        return _nearNow;
    }
}
