using System.Numerics;

// Finds triangles that cannot be seen from anywhere outside: rays in all directions, from several points on both sides, all hit the model itself
internal static class Hidden
{
    private record struct Tri(Vector3 A, Vector3 B, Vector3 C);
    private struct Node { public Vector3 Low, High; public int Left, Right, From, To; }

    public static bool[] Find(Vector3[][] input)
    {
        var tris = input.Select(t => new Tri(t[0], t[1], t[2])).ToArray();
        var ids = Enumerable.Range(0, tris.Length).ToArray();
        var nodes = new List<Node>();
        Vector3 Mid(int i) => (tris[i].A + tris[i].B + tris[i].C) / 3;
        int Build(int from, int to)
        {
            Vector3 low = new(1e9f), high = new(-1e9f);
            for (var i = from; i < to; i++) { var t = tris[ids[i]]; low = Vector3.Min(low, Vector3.Min(t.A, Vector3.Min(t.B, t.C))); high = Vector3.Max(high, Vector3.Max(t.A, Vector3.Max(t.B, t.C))); }
            var at = nodes.Count; nodes.Add(new Node { Low = low - new Vector3(1e-5f), High = high + new Vector3(1e-5f), Left = -1, From = from, To = to });
            if (to - from <= 4) return at;
            var size = high - low; var axis = size.X > size.Y && size.X > size.Z ? 0 : size.Y > size.Z ? 1 : 2;
            Array.Sort(ids, from, to - from, Comparer<int>.Create((a, b) => Mid(a)[axis].CompareTo(Mid(b)[axis])));
            var mid = (from + to) / 2; var left = Build(from, mid); var right = Build(mid, to);
            var n = nodes[at]; n.Left = left; n.Right = right; nodes[at] = n;
            return at;
        }
        Build(0, tris.Length);
        var all = nodes.ToArray();

        var ways = new Vector3[6000];
        for (var i = 0; i < ways.Length; i++) { var z = 1 - 2 * (i + 0.5) / ways.Length; var r = Math.Sqrt(1 - z * z); var a = i * Math.PI * (3 - Math.Sqrt(5)); ways[i] = new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), (float)z); }
        var spots = new (float, float)[] { (1 / 3f, 1 / 3f), (.05f, .05f), (.9f, .05f), (.05f, .9f), (.47f, .47f), (.47f, .06f), (.06f, .47f), (.2f, .2f), (.6f, .2f), (.2f, .6f), (.15f, .7f), (.7f, .15f), (.4f, .4f) };

        bool Blocked(Vector3 from, Vector3 way)
        {
            var one = Vector3.One / way; Span<int> stack = stackalloc int[64]; var top = 0; stack[top++] = 0;
            while (top > 0)
            {
                ref var n = ref all[stack[--top]];
                var a = (n.Low - from) * one; var b = (n.High - from) * one; Vector3 near = Vector3.Min(a, b), far = Vector3.Max(a, b);
                if (MathF.Max(near.X, MathF.Max(near.Y, MathF.Max(near.Z, 0))) > MathF.Min(far.X, MathF.Min(far.Y, far.Z))) continue;
                if (n.Left >= 0) { stack[top++] = n.Left; stack[top++] = n.Right; continue; }
                for (var i = n.From; i < n.To; i++)
                {
                    var t = tris[ids[i]]; Vector3 e1 = t.B - t.A, e2 = t.C - t.A, p = Vector3.Cross(way, e2); var det = Vector3.Dot(e1, p);
                    if (MathF.Abs(det) < 1e-14f) continue;
                    var s = from - t.A; var u = Vector3.Dot(s, p) / det; if (u < 0 || u > 1) continue;
                    var q = Vector3.Cross(s, e1); var v = Vector3.Dot(way, q) / det; if (v < 0 || u + v > 1) continue;
                    if (Vector3.Dot(e2, q) / det > 1e-6f) return true;
                }
            }
            return false;
        }

        var hidden = new bool[tris.Length];
        Parallel.For(0, tris.Length, i =>
        {
            var t = tris[i]; var n = Vector3.Normalize(Vector3.Cross((t.B - t.A) * 1000, (t.C - t.A) * 1000)); if (float.IsNaN(n.X)) return;
            foreach (var (a, b) in spots)
                foreach (var side in new[] { 1, -1 })
                {
                    var from = t.A + (t.B - t.A) * a + (t.C - t.A) * b + n * (side * 5e-5f);
                    foreach (var way in ways) if (Vector3.Dot(way, n) * side > 0.01f && !Blocked(from, way)) return;
                }
            hidden[i] = true;
        });
        return hidden;
    }
}
