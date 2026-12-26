using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

// mesh-thin compare old.glb new.glb [rays] : looks at both models along random lines from outside and reports where they differ
internal static class Compare
{
    private static (Vector3[] p, Vector3[] n, Vector2[] t, int[] i) Read(string path)
    {
        var f = File.ReadAllBytes(path); var jl = BitConverter.ToInt32(f, 12); var j = JsonNode.Parse(Encoding.UTF8.GetString(f, 20, jl))!; var bin = 28 + jl;
        var pr = j["meshes"]![0]!["primitives"]![0]!;
        (int at, int count) A(int a) { var x = j["accessors"]![a]!; return (bin + (int)(j["bufferViews"]![(int)x["bufferView"]!]!["byteOffset"] ?? 0), (int)x["count"]!); }
        Vector3[] V(int a) { var (at, c) = A(a); return Enumerable.Range(0, c).Select(k => new Vector3(BitConverter.ToSingle(f, at + 12 * k), BitConverter.ToSingle(f, at + 12 * k + 4), BitConverter.ToSingle(f, at + 12 * k + 8))).ToArray(); }
        var (ta, tc) = A((int)pr["attributes"]!["TEXCOORD_0"]!); var (ia, ic) = A((int)pr["indices"]!);
        return (V((int)pr["attributes"]!["POSITION"]!), V((int)pr["attributes"]!["NORMAL"]!),
            Enumerable.Range(0, tc).Select(k => new Vector2(BitConverter.ToSingle(f, ta + 8 * k), BitConverter.ToSingle(f, ta + 8 * k + 4))).ToArray(),
            Enumerable.Range(0, ic).Select(k => (int)BitConverter.ToUInt16(f, ia + 2 * k)).ToArray());
    }

    // nearest hit: how far, smooth normal, texture place. Only faces turned towards the eye, as the game draws them
    private static (float far, Vector3 n, Vector2 t) Hit((Vector3[] p, Vector3[] n, Vector2[] t, int[] i) m, Vector3 from, Vector3 way, bool bothSides)
    {
        var best = (far: float.PositiveInfinity, n: Vector3.Zero, t: Vector2.Zero);
        for (var k = 0; k < m.i.Length; k += 3)
        {
            int a = m.i[k], b = m.i[k + 1], c = m.i[k + 2]; Vector3 e1 = m.p[b] - m.p[a], e2 = m.p[c] - m.p[a], q = Vector3.Cross(way, e2); var det = Vector3.Dot(e1, q);
            if (bothSides ? MathF.Abs(det) < 1e-14f : det < 1e-14f) continue;
            var s = from - m.p[a]; var u = Vector3.Dot(s, q) / det; if (u < 0 || u > 1) continue;
            var r = Vector3.Cross(s, e1); var v = Vector3.Dot(way, r) / det; if (v < 0 || u + v > 1) continue;
            var far = Vector3.Dot(e2, r) / det; if (far < 0 || far >= best.far) continue;
            best = (far, Vector3.Normalize(m.n[a] * (1 - u - v) + m.n[b] * u + m.n[c] * v), m.t[a] * (1 - u - v) + m.t[b] * u + m.t[c] * v);
        }
        return best;
    }

    public static void Run(string one, string two, int rays)
    {
        var a = Read(one); var b = Read(two);
        Vector3 low = a.p.Aggregate(Vector3.Min), high = a.p.Aggregate(Vector3.Max), mid = (low + high) / 2; var size = (high - low).Length() / 2;
        foreach (var both in new[] { true, false })
        {
            int hits = 0, edge = 0, moved = 0, turned = 0, shifted = 0;
            Parallel.For(0, rays, i =>
            {
                var rnd = new Random(i);
                Vector3 On() { double z = 2 * rnd.NextDouble() - 1, w = rnd.NextDouble() * 2 * Math.PI, r = Math.Sqrt(1 - z * z); return new((float)(r * Math.Cos(w)), (float)(r * Math.Sin(w)), (float)z); }
                var from = mid + On() * size * 1.5f; var to = low + (high - low) * new Vector3(rnd.NextSingle(), rnd.NextSingle(), rnd.NextSingle()); var way = Vector3.Normalize(to - from);
                var x = Hit(a, from, way, both); var y = Hit(b, from, way, both);
                if (float.IsInfinity(x.far) && float.IsInfinity(y.far)) return;
                Interlocked.Increment(ref hits);
                if (float.IsInfinity(x.far) != float.IsInfinity(y.far)) { Interlocked.Increment(ref edge); return; }
                if (MathF.Abs(x.far - y.far) > 0.002f) { Interlocked.Increment(ref moved); return; }
                if (Vector3.Dot(x.n, y.n) < 0.97f) Interlocked.Increment(ref turned);
                if ((x.t - y.t).Length() > 0.005f) Interlocked.Increment(ref shifted);
            });
            Console.WriteLine($"{(both ? "both sides" : "front sides")}: {hits} hits, outline {100.0 * edge / hits:F3}%, more than 2 mm off {100.0 * moved / hits:F3}%, shading over 14 degrees off {100.0 * turned / hits:F3}%, texture over 0.5% off {100.0 * shifted / hits:F3}%");
        }
    }
}
