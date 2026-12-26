// Makes the two things that the engines' variants add to them (for the Venture, add the word venture at the end):
//
//   dotnet run -- ring ../../Meshes/PentARA_Verdure_Ring.glb
//   dotnet run -- pipes ../../Meshes/PentARA_Verdure_Pipes.glb
//   dotnet run -- ring ../../Meshes/PentARA_Venture_Ring.glb venture
//   dotnet run -- pipes ../../Meshes/PentARA_Venture_Pipes.glb venture
//
// ring:  a bolted steel ring that fills the round hollow in the game's 1 m engine mounts. It stays still while the engine
//        swings inside it, so nothing touches the engine's own top plate.
// pipes: four pipes from a cup over the engine's top plate to a round plate that goes inside a fuel tank, for an engine
//        without a mount. They stay still while the engine swings in the cup.
//
// Both wear the metal of the game's engine mounts: they use its CoreStructuralA_Material, and their texture coordinates
// point at parts of CoreStructuralA_Subpart_MountingNode1WA and CoreStructuralA_Subpart_BridgingPlate3W1WA in that
// texture. If a game update moves that texture round, they look wrong and the places below have to be looked up again.
using System.Text;
using System.Text.Json.Nodes;

if (args.Length < 2 || args[0] is not ("ring" or "pipes")) { Console.WriteLine("usage: verdure-parts <ring|pipes> <output.glb> [venture]"); return 1; }
var venture = args.Length > 2 && args[2] == "venture";
var Id = "PentARA_Subpart_" + (venture ? "Venture" : "Verdure") + (args[0] == "ring" ? "Ring" : "Pipes");
// Everything below is measured on the Verdure. The Venture's top plate is 1 cm wider and ends at 3.533 instead of 1.768.
float Wider = venture ? 0.010f : 0f, Higher = venture ? 1.765f : 0f;

// metres along the engine (up is towards the rocket) and out from its middle. The engine's top plate is 0.158 wide and
// ends at 1.772; the hollow is 0.25 wide and its floor is at 1.767, so the solid back is out of sight in a mount.
const float Back = 1.779f, Top = 1.773f, Face = 1.734f, Lip = 1.724f, Outer = 0.246f, BoltCircle = 0.216f, FloorEdge = 0.195f;
const int Bolts = 12;
var Inner = 0.170f + Wider;

// ---- places in the mount's texture
// The hub is a strip: along it is round the hub, across it goes from the inside of the rim to the outside wall.
const float StripStart = 0.790f, StripLength = 0.032f;                            // one sixth of the way round, there and back again
const float Flat = 0.9145f, Edge = 0.9175f, Bevel = 0.9205f, Wall = 0.9275f;      // across
const float Floor = -1, Ribs = -2;                                                // not on the strip, but on one of these two
float There(float part) => StripStart + StripLength * (1 - MathF.Abs(part % 2 - 1));
(float U, float V) Disc(float kind, float r, float angle)                         // both are a quarter of a disc, mirrored
{
    float c = MathF.Abs(MathF.Cos(angle)), s = MathF.Abs(MathF.Sin(angle)), far;
    if (kind == Floor) return (0.657f - r * c * 0.112f, 0.953f - r * s * 0.112f);         // the bolted floor of the hollow
    far = 0.1718f * Math.Clamp(0.68f + (r - 0.138f) / 0.243f * 0.665f, 0.66f, 1.345f);    // the ribbed plate of the 3 m mount, made smaller
    return (0.5249f - far * s, 0.9585f - far * c);
}
(float U, float V) Plain(float a, float b) => (0.807f + a * 0.17f, 0.9245f + b * 0.17f);   // the outside wall, for the bolts and ribs

// ---- shape it
var position = new List<float>(); var normal = new List<float>(); var uv = new List<float>(); var indices = new List<int>();
void Corner(float x, float y, float z, float nx, float ny, float nz, (float U, float V) c)
{
    position.AddRange(new[] { x + Higher, y, z }); normal.AddRange(new[] { nx, ny, nz }); uv.Add(c.U); uv.Add(c.V);
}
// a line of (along, out) points spun round an axis at (cy, cz). Solid is on the right-hand side going up the outside.
// across: where each point of the line is on the strip, or Floor or Ribs; without it everything is plain metal.
void Spin((float X, float R)[] line, int sides, float cy, float cz, float turn, bool flat, float[]? across = null)
{
    for (var s = 0; s + 1 < line.Length; s++)
    {
        var (x0, r0) = line[s]; var (x1, r1) = line[s + 1];
        var len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (r1 - r0) * (r1 - r0));
        float nx = -(r1 - r0) / len, nr = (x1 - x0) / len;
        for (var k = 0; k < sides; k++)
        {
            float a = turn + MathF.Tau * k / sides, b = turn + MathF.Tau * (k + 1) / sides, mid = (a + b) / 2, na = flat ? mid : a, nb = flat ? mid : b;
            (float, float) Uv(int side, int point, float r, float angle) =>
                across == null ? Plain(r * MathF.Cos(angle), r * MathF.Sin(angle))
                : across[point] < 0 ? Disc(across[point], r, angle)
                : (There(side / 12f), across[point]);
            var at = position.Count / 3;
            Corner(x0, cy + r0 * MathF.Cos(a), cz + r0 * MathF.Sin(a), nx, nr * MathF.Cos(na), nr * MathF.Sin(na), Uv(k, s, r0, a));
            Corner(x1, cy + r1 * MathF.Cos(a), cz + r1 * MathF.Sin(a), nx, nr * MathF.Cos(na), nr * MathF.Sin(na), Uv(k, s + 1, r1, a));
            Corner(x0, cy + r0 * MathF.Cos(b), cz + r0 * MathF.Sin(b), nx, nr * MathF.Cos(nb), nr * MathF.Sin(nb), Uv(k + 1, s, r0, b));
            Corner(x1, cy + r1 * MathF.Cos(b), cz + r1 * MathF.Sin(b), nx, nr * MathF.Cos(nb), nr * MathF.Sin(nb), Uv(k + 1, s + 1, r1, b));
            indices.AddRange(new[] { at, at + 2, at + 1, at + 1, at + 2, at + 3 });
        }
    }
}
void Quad(float[][] p)
{
    float[] a = { p[1][0] - p[0][0], p[1][1] - p[0][1], p[1][2] - p[0][2] }, b = { p[2][0] - p[0][0], p[2][1] - p[0][1], p[2][2] - p[0][2] };
    float[] n = { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
    var l = MathF.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]); var at = position.Count / 3;
    foreach (var q in p) Corner(q[0], q[1], q[2], n[0] / l, n[1] / l, n[2] / l, Plain(q[0] - Face, MathF.Sqrt(q[1] * q[1] + q[2] * q[2]) - BoltCircle));
    indices.AddRange(new[] { at, at + 1, at + 2, at, at + 2, at + 3 });
}
// a round bar along a line of (along, out) points in the plane at an angle round the engine, (u, v) beside its middle
void Tube(List<(float X, float R)> line, float radius, float turn, bool ends, float u = 0, float v = 0, int sides = 20)
{
    float ct = MathF.Cos(turn), st = MathF.Sin(turn);
    void Point(float x, float r, float side, float nx, float nr, float ns, (float U, float V) c) => Corner(x, r * ct - side * st, r * st + side * ct, nx, nr * ct - ns * st, nr * st + ns * ct, c);
    (float X, float R) Way(int k) { var p = line[Math.Max(k - 1, 0)]; var q = line[Math.Min(k + 1, line.Count - 1)]; float x = q.X - p.X, r = q.R - p.R, l = MathF.Sqrt(x * x + r * r); return (x / l, r / l); }
    void Circle(int k, float nAlong)      // nAlong: 0 for the outside, or the way an end faces
    {
        var w = Way(k);
        var along = 0f; for (var i = 1; i <= k; i++) along += MathF.Sqrt((line[i].X - line[i - 1].X) * (line[i].X - line[i - 1].X) + (line[i].R - line[i - 1].R) * (line[i].R - line[i - 1].R));
        for (var s = 0; s <= sides; s++)
        {
            float a = MathF.Tau * s / sides, up = MathF.Cos(a), side = MathF.Sin(a), U = u + radius * up, V = v + radius * side;
            if (nAlong == 0) Point(line[k].X - w.R * U, line[k].R + w.X * U, V, -w.R * up, w.X * up, side, (There(along * 4), 0.9245f + 0.003f * up));
            else Point(line[k].X - w.R * U, line[k].R + w.X * U, V, w.X * nAlong, w.R * nAlong, 0, (0.807f + 0.07f * radius * side, 0.9245f + 0.07f * radius * up));
        }
    }
    var at = position.Count / 3;
    for (var k = 0; k < line.Count; k++) Circle(k, 0);
    for (var k = 0; k + 1 < line.Count; k++)
        for (var s = 0; s < sides; s++) { int p = at + k * (sides + 1) + s, q = p + sides + 1; indices.AddRange(new[] { p, q, p + 1, p + 1, q, q + 1 }); }
    if (!ends) return;
    foreach (var k in new[] { 0, line.Count - 1 })
    {
        at = position.Count / 3; Circle(k, k == 0 ? -1 : 1);
        for (var s = 1; s + 1 < sides; s++) indices.AddRange(new[] { at, at + s, at + s + 1 });
    }
}

if (args[0] == "ring")
{
    // the ring: a raised lip round the engine, a flat flange for the bolts, rounded edges, and a solid back behind the
    // engine so that the two look like one piece when they are off a mount
    Spin(new[] { (Top, 0f), (Top, Inner), (Lip + 0.003f, Inner), (Lip, Inner + 0.003f), (Lip, Inner + 0.013f), (Lip + 0.003f, Inner + 0.016f), (Face, Inner + 0.018f),
                 (Face, Outer - 0.005f), (Face + 0.005f, Outer), (Back - 0.003f, Outer), (Back, Outer - 0.003f) }, 72, 0, 0, 0, false,
         new[] { Flat, Flat, Edge, 0.9180f, Bevel, 0.9208f, Edge, 0.9142f, 0.9210f, Wall, 0.9205f });
    Spin(new[] { (Back, Outer - 0.003f), (Back, FloorEdge) }, 72, 0, 0, 0, false, new[] { Edge, Flat });
    Spin(new[] { (Back, FloorEdge), (Back, 0f) }, 72, 0, 0, 0, false, new[] { Floor, Floor });   // the back, like the floor of the mount

    for (var i = 0; i < Bolts; i++)
    {
        var a = MathF.Tau * (i + 0.5f) / Bolts; float y = BoltCircle * MathF.Cos(a), z = BoltCircle * MathF.Sin(a);
        Spin(new[] { (Face - 0.002f, 0f), (Face - 0.002f, 0.0125f), (Face, 0.0125f) }, 16, y, z, 0, false);                                       // washer
        Spin(new[] { (Face - 0.010f, 0f), (Face - 0.010f, 0.0078f), (Face - 0.0088f, 0.0092f), (Face - 0.002f, 0.0092f) }, 6, y, z, a, true);      // hexagon head
    }
    // a rib between every two bolts, sloping from the lip down to the flange
    for (var i = 0; i < Bolts; i++)
    {
        float a = MathF.Tau * i / Bolts, c = MathF.Cos(a), s = MathF.Sin(a), w = 0.004f, r0 = Inner + 0.012f, r1 = Outer - 0.010f;
        float[] At(float x, float r, float side) => new[] { x, r * c - side * w * s, r * s + side * w * c };
        Quad(new[] { At(Lip, r0, -1), At(Lip, r0, 1), At(Face, r1, 1), At(Face, r1, -1) });
        Quad(new[] { At(Lip, r0, 1), At(Face, r0, 1), At(Top, r1, 1), At(Face, r1, 1) });
        Quad(new[] { At(Lip, r0, -1), At(Face, r1, -1), At(Top, r1, -1), At(Face, r0, -1) });
    }
}
else
{
    // Along the engine, its own top plate ends at 1.768 and the plate for the tank starts at Plate. The Engine and Pipes
    // SubParts are moved down in the part so that this plate is just inside the skin of a 2 m or 3 m tank, and just covers the end
    // of a 1 m tank (the half-height one sticks out 0.019 where the pipes are).
    const float Start = 1.775f, Bend = 1.897f, Plate = 1.980f, Thick = 0.022f, Wide = 0.385f, Far = 0.300f, Pipe = 0.027f, Round = 0.08f;
    var Near = 0.178f + Wider;
    // the cup: the edge of the plate goes up and down by 0.014 when the engine swings, so there is 0.016 of room above it
    Spin(new[] { (1.784f, 0f), (1.784f, 0.166f + Wider), (1.726f, 0.166f + Wider), (1.722f, 0.170f + Wider), (1.722f, 0.176f + Wider), (1.726f, 0.180f + Wider), (1.786f, 0.180f + Wider), (1.790f, 0.176f + Wider) }, 72, 0, 0, 0, false,
         new[] { Flat, Flat, Flat, Edge, Edge, 0.9210f, Wall, Edge });
    Spin(new[] { (1.790f, 0.176f + Wider), (1.790f, 0f) }, 72, 0, 0, 0, false, new[] { Floor, Floor });

    // the plate, with a bolt every 30 degrees
    Spin(new[] { (Plate, 0f), (Plate, 0.138f) }, 72, 0, 0, 0, false, new[] { Floor, Floor });
    Spin(new[] { (Plate, 0.138f), (Plate, Wide - 0.004f) }, 72, 0, 0, 0, false, new[] { Ribs, Ribs });
    Spin(new[] { (Plate, Wide - 0.004f), (Plate + 0.004f, Wide), (Plate + Thick - 0.004f, Wide), (Plate + Thick, Wide - 0.004f) }, 72, 0, 0, 0, false, new[] { Edge, 0.9210f, Wall, 0.9205f });
    Spin(new[] { (Plate + Thick, Wide - 0.004f), (Plate + Thick, 0.138f) }, 72, 0, 0, 0, false, new[] { Ribs, Ribs });
    Spin(new[] { (Plate + Thick, 0.138f), (Plate + Thick, 0f) }, 72, 0, 0, 0, false, new[] { Floor, Floor });
    for (var i = 0; i < Bolts; i++)
    {
        var a = MathF.Tau * (i + 0.5f) / Bolts; float y = (Wide - 0.024f) * MathF.Cos(a), z = (Wide - 0.024f) * MathF.Sin(a);
        Spin(new[] { (Plate - 0.002f, 0f), (Plate - 0.002f, 0.0125f), (Plate, 0.0125f) }, 16, y, z, 0, false);
        Spin(new[] { (Plate - 0.010f, 0f), (Plate - 0.010f, 0.0078f), (Plate - 0.0088f, 0.0092f), (Plate - 0.002f, 0.0092f) }, 6, y, z, a, true);
    }
    for (var i = 0; i < 4; i++)
    {
        var turn = MathF.Tau * (i + 0.5f) / 4;      // between the pump and the pipes of the engine itself
        // the middle line: out at a slant, then round a bend and straight up
        var line = new List<(float X, float R)> { (Start, Near) };
        float dx = (Bend - Start), dr = (Far - Near), l = MathF.Sqrt(dx * dx + dr * dr); dx /= l; dr /= l;
        (float X, float R) from = (Bend - dx * Round, Far - dr * Round), to = (Bend + Round, Far);
        for (var k = 0; k <= 10; k++) { var t = k / 10f; float p = (1 - t) * (1 - t), q = 2 * t * (1 - t), s = t * t; line.Add((p * from.X + q * Bend + s * to.X, p * from.R + q * Far + s * to.R)); }
        line.Add((Plate + 0.005f, Far));
        Tube(line, Pipe, turn, false);
        Tube(new() { (Plate - 0.012f, Far), (Plate + 0.005f, Far) }, Pipe + 0.012f, turn, true);      // its foot on the plate
        // a bolted joint on the slant, and a sleeve where the pipe leaves the cup
        (float X, float R) At(float along) => (Start + dx * along, Near + dr * along);
        Tube(new() { At(0.002f), At(0.026f) }, Pipe + 0.009f, turn, true);
        Tube(new() { At(0.046f), At(0.0565f) }, Pipe + 0.017f, turn, true);
        Tube(new() { At(0.0585f), At(0.069f) }, Pipe + 0.017f, turn, true);
        for (var b = 0; b < 6; b++)
        {
            float a = MathF.Tau * b / 6, u = (Pipe + 0.0095f) * MathF.Cos(a), v = (Pipe + 0.0095f) * MathF.Sin(a);
            Tube(new() { At(0.040f), At(0.075f) }, 0.0048f, turn, true, u, v, 6);
        }
    }
}

// ---- every triangle has to face the way its corners point
for (var t = 0; t < indices.Count; t += 3)
{
    int a = indices[t], b = indices[t + 1], c = indices[t + 2];
    float D(int v, int w, int k) => position[v * 3 + k] - position[w * 3 + k];
    var facing = (D(b, a, 1) * D(c, a, 2) - D(b, a, 2) * D(c, a, 1)) * normal[a * 3] + (D(b, a, 2) * D(c, a, 0) - D(b, a, 0) * D(c, a, 2)) * normal[a * 3 + 1]
               + (D(b, a, 0) * D(c, a, 1) - D(b, a, 1) * D(c, a, 0)) * normal[a * 3 + 2];
    if (facing < 0) (indices[t + 1], indices[t + 2]) = (c, b);
}

// ---- write it
var buffer = new MemoryStream(); var writer = new BinaryWriter(buffer); var corners = position.Count / 3;
foreach (var f in position.Concat(normal).Concat(uv)) writer.Write(f);
foreach (var i in indices) writer.Write((ushort)i);
while (buffer.Length % 4 != 0) writer.Write((byte)0);
JsonObject View(int at, int size, int target) => new() { ["buffer"] = 0, ["byteOffset"] = at, ["byteLength"] = size, ["target"] = target };
JsonObject Accessor(int view, int type, int n, string kind) => new() { ["bufferView"] = view, ["componentType"] = type, ["count"] = n, ["type"] = kind };
JsonArray Limits(Func<IEnumerable<float>, float> pick) => new(Enumerable.Range(0, 3).Select(k => (JsonNode)pick(Enumerable.Range(0, corners).Select(v => position[v * 3 + k]))!).ToArray());
var places = Accessor(0, 5126, corners, "VEC3"); places["min"] = Limits(v => v.Min()); places["max"] = Limits(v => v.Max());
var result = new JsonObject
{
    ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "PentARA verdure-parts" }, ["scene"] = 0,
    ["scenes"] = new JsonArray(new JsonObject { ["name"] = "Scene", ["nodes"] = new JsonArray(0) }),
    ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0, ["name"] = Id }),
    ["meshes"] = new JsonArray(new JsonObject { ["name"] = Id, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = 0, ["NORMAL"] = 1, ["TEXCOORD_0"] = 2 }, ["indices"] = 3 }) }),
    ["accessors"] = new JsonArray(places, Accessor(1, 5126, corners, "VEC3"), Accessor(2, 5126, corners, "VEC2"), Accessor(3, 5123, indices.Count, "SCALAR")),
    ["bufferViews"] = new JsonArray(View(0, corners * 12, 34962), View(corners * 12, corners * 12, 34962), View(corners * 24, corners * 8, 34962), View(corners * 32, indices.Count * 2, 34963)),
    ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = buffer.Length }),
};
var head = Encoding.UTF8.GetBytes(result.ToJsonString());
head = head.Concat(Enumerable.Repeat((byte)' ', (4 - head.Length % 4) % 4)).ToArray();
using (var o = new BinaryWriter(File.Create(args[1])))
{
    o.Write(0x46546C67); o.Write(2); o.Write((int)(28 + head.Length + buffer.Length));
    o.Write(head.Length); o.Write(0x4E4F534A); o.Write(head);
    o.Write((int)buffer.Length); o.Write(0x004E4942); o.Write(buffer.ToArray());
}
Console.WriteLine($"{Path.GetFileName(args[1])}: {corners} corners, {indices.Count / 3} triangles, {new FileInfo(args[1]).Length / 1024} KB");
return 0;
