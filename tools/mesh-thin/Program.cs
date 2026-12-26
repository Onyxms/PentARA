// Takes out triangles a model does not need: mesh-thin in.glb out.glb [millimetres 0.5] [degrees 8] [texture share 0.002]
// Points are only merged into a neighbour when the surface moves less than the given distance, the shading turns less than the given angle
// and the texture shifts less than the given share of its width. Texture seams, hard edges and open borders are only shortened along themselves.
// For the simple models of this mod: one mesh with positions, normals, one texture coordinate and 16-bit indices.
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Globalization;

if (args[0] == "compare") { Compare.Run(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 100000); return; }

var inv = CultureInfo.InvariantCulture;
double maxMove = (args.Length > 2 ? double.Parse(args[2], inv) : 0.5) / 1000, minDot = Math.Cos((args.Length > 3 ? double.Parse(args[3], inv) : 8) * Math.PI / 180);
double maxUv = args.Length > 4 ? double.Parse(args[4], inv) : 0.002;

var file = File.ReadAllBytes(args[0]);
var jsonLength = BitConverter.ToInt32(file, 12);
var json = JsonNode.Parse(Encoding.UTF8.GetString(file, 20, jsonLength))!;
var bin = 28 + jsonLength;
var primitive = json["meshes"]![0]!["primitives"]![0]!;
int Start(int a) { var view = json["bufferViews"]![(int)json["accessors"]![a]!["bufferView"]!]!; return bin + (int)(view["byteOffset"] ?? 0); }
int Count(int a) => (int)json["accessors"]![a]!["count"]!;
float F(int at) => BitConverter.ToSingle(file, at);
int pa = (int)primitive["attributes"]!["POSITION"]!, na = (int)primitive["attributes"]!["NORMAL"]!, ta = (int)primitive["attributes"]!["TEXCOORD_0"]!, ia = (int)primitive["indices"]!;

// the same point twice is one point
var seen = new Dictionary<(Vector3, Vector3, Vector2), int>();
var pos = new List<Vector3>(); var nor = new List<Vector3>(); var tex = new List<Vector2>();
var map = new int[Count(pa)];
for (var i = 0; i < map.Length; i++)
{
    int p = Start(pa) + 12 * i, n = Start(na) + 12 * i, t = Start(ta) + 8 * i;
    var key = (new Vector3(F(p), F(p + 4), F(p + 8)), new Vector3(F(n), F(n + 4), F(n + 8)), new Vector2(F(t), F(t + 4)));
    if (!seen.TryGetValue(key, out map[i])) { seen[key] = map[i] = pos.Count; pos.Add(key.Item1); nor.Add(key.Item2); tex.Add(key.Item3); }
}
var places = new Dictionary<Vector3, int>(); var place = new int[pos.Count]; var where = new List<Vector3>();
for (var i = 0; i < pos.Count; i++) { if (!places.TryGetValue(pos[i], out place[i])) { places[pos[i]] = place[i] = where.Count; where.Add(pos[i]); } }

var tris = new List<int[]>();
for (var i = 0; i < Count(ia); i += 3)
{
    var t = new int[3]; for (var k = 0; k < 3; k++) t[k] = map[BitConverter.ToUInt16(file, Start(ia) + 2 * (i + k))];
    if (place[t[0]] != place[t[1]] && place[t[1]] != place[t[2]] && place[t[2]] != place[t[0]]) tris.Add(t);
}
var before = Count(ia) / 3;
var inside = Hidden.Find(tris.Select(t => t.Select(v => pos[v]).ToArray()).ToArray());
var never = inside.Count(x => x);
tris = tris.Where((_, i) => !inside[i]).ToList();
var alive = Enumerable.Repeat(true, tris.Count).ToArray();
var around = new List<int>[where.Count]; for (var i = 0; i < around.Length; i++) around[i] = new();
for (var i = 0; i < tris.Count; i++) foreach (var v in tris[i]) around[place[v]].Add(i);

// how far the surface moved so far: the sum of squared distances to all planes a point stood for
var q = new double[where.Count][]; for (var i = 0; i < q.Length; i++) q[i] = new double[10];
void Plane(double[] m, Vector3 n, Vector3 at)
{
    double a = n.X, b = n.Y, c = n.Z, d = -((double)n.X * at.X + (double)n.Y * at.Y + (double)n.Z * at.Z);
    m[0] += a * a; m[1] += a * b; m[2] += a * c; m[3] += a * d; m[4] += b * b; m[5] += b * c; m[6] += b * d; m[7] += c * c; m[8] += c * d; m[9] += d * d;
}
double Error(double[] m, double[] n, Vector3 v)
{
    double S(int i) => m[i] + n[i]; double x = v.X, y = v.Y, z = v.Z;
    return Math.Max(0, S(0) * x * x + 2 * S(1) * x * y + 2 * S(2) * x * z + 2 * S(3) * x + S(4) * y * y + 2 * S(5) * y * z + 2 * S(6) * y + S(7) * z * z + 2 * S(8) * z + S(9));
}
Vector3 P(int v) => where[place[v]];
Vector3 Face(Vector3 a, Vector3 b, Vector3 c) => Vector3.Cross((b - a) * 1000, (c - a) * 1000);
var border = new bool[where.Count];
for (var p = 0; p < where.Count; p++)
    foreach (var i in around[p])
    {
        var t = tris[i]; var n = Vector3.Normalize(Face(P(t[0]), P(t[1]), P(t[2]))); if (float.IsNaN(n.X)) continue;
        Plane(q[p], n, where[p]);
        foreach (var v in t)
        {
            var o = place[v]; if (o == p) continue;
            if (around[p].Count(x => tris[x].Any(w => place[w] == o)) != 1) continue;
            border[p] = true;
            Plane(q[p], Vector3.Normalize(Vector3.Cross(where[o] - where[p], n)), where[p]);
        }
    }
var uvOff = new double[pos.Count];
var turned = new double[pos.Count];   // degrees already spent
var maxTurn = Math.Acos(minDot);

// Can everything at place v move into place u? Fills what each of v's points becomes
bool Try(int v, int u, Dictionary<int, int> to, out double cost)
{
    cost = Error(q[v], q[u], where[u]);
    if (cost > maxMove * maxMove) return false;
    to.Clear();
    var shared = 0;
    foreach (var i in around[v])
    {
        var t = tris[i]; var own = t.First(x => place[x] == v); var other = Array.FindIndex(t, x => place[x] == u);
        if (other < 0) continue;
        shared++;
        if (to.TryGetValue(own, out var already) && already != t[other]) return false;
        to[own] = t[other];
    }
    if (shared == 0 || shared > 2 || (border[v] && shared != 1)) return false;
    // no pinching: the only common neighbours are the far corners of the shared triangles
    HashSet<int> Next(int p) => around[p].SelectMany(i => tris[i]).Select(x => place[x]).Where(x => x != v && x != u).ToHashSet();
    var common = Next(v); common.IntersectWith(Next(u)); if (common.Count != shared) return false;
    foreach (var i in around[v]) if (!to.ContainsKey(tris[i].First(x => place[x] == v))) return false;   // would cut across a seam

    var best = new Dictionary<int, (float far, double uv, double turn)>();
    foreach (var i in around[v])
    {
        var t = tris[i]; if (t.Any(x => place[x] == u)) continue;
        var k = Array.FindIndex(t, x => place[x] == v); var own = t[k]; int a = to[own], b = t[(k + 1) % 3], c = t[(k + 2) % 3];
        Vector3 A = where[u], B = P(b), C = P(c), old = Face(where[v], B, C), now = Face(A, B, C);
        if (now.Length() < 1e-4f || Vector3.Dot(Vector3.Normalize(old), Vector3.Normalize(now)) < Math.Min(minDot, 0.98)) return false;
        // no slivers worse than what was there
        float Shape(Vector3 x, Vector3 y, Vector3 z) => Face(x, y, z).Length() / 1e6f / MathF.Max((x - y).LengthSquared(), MathF.Max((y - z).LengthSquared(), (z - x).LengthSquared()));
        var shape = Shape(A, B, C); if (shape < 0.02f && shape < Shape(where[v], B, C)) return false;
        // where v was: what do the texture and the shading say there now?
        var n = Vector3.Normalize(now); var at = where[v] - n * Vector3.Dot(where[v] - A, n);
        float area = Vector3.Dot(Face(A, B, C), n), wa = Vector3.Dot(Face(at, B, C), n) / area, wb = Vector3.Dot(Face(A, at, C), n) / area, wc = 1 - wa - wb;
        var outside = MathF.Max(0, -MathF.Min(wa, MathF.Min(wb, wc)));
        wa = Math.Clamp(wa, 0, 1); wb = Math.Clamp(wb, 0, 1); wc = Math.Clamp(wc, 0, 1); var sum = wa + wb + wc; wa /= sum; wb /= sum; wc /= sum;
        var uv = (double)((tex[a] * wa + tex[b] * wb + tex[c] * wc) - tex[own]).Length();
        var turn = Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(nor[a] * wa + nor[b] * wb + nor[c] * wc), nor[own]), -1, 1));
        if (!best.TryGetValue(own, out var was) || outside < was.far) best[own] = (outside, uv, turn);
    }
    foreach (var (own, b) in best)
        if (b.uv + Math.Max(uvOff[own], uvOff[to[own]]) > maxUv || b.turn + Math.Max(turned[own], turned[to[own]]) > maxTurn) return false;
    foreach (var (own, b) in best) { _uv[own] = b.uv; _turn[own] = b.turn; }
    return true;
}

var queue = new PriorityQueue<(int v, int u, int stamp), double>();
var stamps = new int[where.Count];
var buffer = new Dictionary<int, int>();
void Queue(int v)
{
    foreach (var u in around[v].SelectMany(i => tris[i]).Select(x => place[x]).Where(x => x != v).Distinct().ToList())
    {
        _uv.Clear(); _turn.Clear();
        if (Try(v, u, buffer, out var cost)) queue.Enqueue((v, u, stamps[v] + stamps[u]), cost + 1e-12 * (where[v] - where[u]).LengthSquared());
    }
}
for (var p = 0; p < where.Count; p++) Queue(p);
while (queue.TryDequeue(out var next, out _))
{
    var (v, u, stamp) = next;
    if (stamp != stamps[v] + stamps[u] || around[v].Count == 0) continue;
    _uv.Clear(); _turn.Clear();
    if (!Try(v, u, buffer, out _)) continue;
    foreach (var (own, into) in buffer)
    {
        uvOff[into] = Math.Max(uvOff[into], uvOff[own] + _uv.GetValueOrDefault(own));
        turned[into] = Math.Max(turned[into], turned[own] + _turn.GetValueOrDefault(own));
    }
    var touched = new HashSet<int> { u };
    foreach (var i in around[v].ToList())
    {
        var t = tris[i];
        foreach (var x in t) if (place[x] != v) touched.Add(place[x]);
        if (t.Any(x => place[x] == u)) { alive[i] = false; foreach (var x in t) if (place[x] != v) around[place[x]].Remove(i); }
        else { for (var k = 0; k < 3; k++) if (place[t[k]] == v) t[k] = buffer[t[k]]; around[u].Add(i); }
    }
    around[v].Clear();
    for (var i = 0; i < 10; i++) q[u][i] += q[v][i];
    foreach (var p in touched) stamps[p]++;
    foreach (var p in touched) Queue(p);
}

var number = new Dictionary<int, int>(); var order = new List<int>(); var index = new List<ushort>();
for (var i = 0; i < tris.Count; i++) if (alive[i]) foreach (var v in tris[i]) { if (!number.TryGetValue(v, out var k)) { number[v] = k = order.Count; order.Add(v); } index.Add((ushort)k); }
using var body = new MemoryStream(); using var w = new BinaryWriter(body);
var offsets = new List<(int at, int length)>();
void Part(Action write) { var at = (int)body.Position; write(); offsets.Add((at, (int)body.Position - at)); }
Part(() => { foreach (var v in order) { w.Write(pos[v].X); w.Write(pos[v].Y); w.Write(pos[v].Z); } });
Part(() => { foreach (var v in order) { w.Write(nor[v].X); w.Write(nor[v].Y); w.Write(nor[v].Z); } });
Part(() => { foreach (var v in order) { w.Write(tex[v].X); w.Write(tex[v].Y); } });
Part(() => { foreach (var i in index) w.Write(i); });
while (body.Position % 4 != 0) w.Write((byte)0);
var ids = new[] { pa, na, ta, ia };
for (var i = 0; i < 4; i++)
{
    var a = json["accessors"]![ids[i]]!; a["count"] = i == 3 ? index.Count : order.Count;
    var view = json["bufferViews"]![(int)a["bufferView"]!]!; view["byteOffset"] = offsets[i].at; view["byteLength"] = offsets[i].length;
}
Vector3 low = order.Select(v => pos[v]).Aggregate(Vector3.Min), high = order.Select(v => pos[v]).Aggregate(Vector3.Max);
json["accessors"]![pa]!["min"] = new JsonArray(low.X, low.Y, low.Z); json["accessors"]![pa]!["max"] = new JsonArray(high.X, high.Y, high.Z);
json["buffers"]![0]!["byteLength"] = (int)body.Length;
var text = json.ToJsonString(); while (Encoding.UTF8.GetByteCount(text) % 4 != 0) text += " ";
var head = Encoding.UTF8.GetBytes(text);
using var output = new BinaryWriter(File.Create(args[1]));
output.Write(0x46546C67); output.Write(2); output.Write(28 + head.Length + (int)body.Length); output.Write(head.Length); output.Write(0x4E4F534A); output.Write(head); output.Write((int)body.Length); output.Write(0x004E4942); output.Write(body.ToArray());
Console.WriteLine($"{Path.GetFileName(args[0])}: {before} -> {index.Count / 3} triangles ({never} never seen), {map.Length} -> {order.Count} points, {file.Length / 1024} -> {(28 + head.Length + body.Length) / 1024} KB");

partial class Program
{
    private static readonly Dictionary<int, double> _uv = new(), _turn = new();   // what the last tried merge would cost each point
}
