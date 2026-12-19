// Turns an engine model as exported from Blender (many materials, textures inside the .glb) into what KSA loads:
// one mesh with one material, and separate texture files.
//
//   dotnet run -- <model.glb> <part id> <output mesh.glb> <texture folder> [texture size, default 2048] [times as big, default 1]
//
// The Verdure is 1.6 times as big in the game as in Blender:
//   dotnet run -- ../../Meshes/PentARA_Verdure.glb PentARA_Subpart_Verdure ../../Meshes/PentARA_Verdure_Game.glb ../../Textures 2048 1.6
//
// Every UV island keeps its own pixels at full sharpness where they fit, but the empty space between them goes, so a
// 4096 bake that is mostly empty fits in 2048. The Blender file does not need to change; run this again after editing it.
// Needs: UVs inside 0 to 1 (no tiling).
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

if (args.Length < 4) { Console.WriteLine("usage: engine-bake <model.glb> <part id> <output mesh.glb> <texture folder> [size] [times as big]"); return 1; }
var (source, id, meshOut, textureOut) = (args[0], args[1], args[2], args[3]);
var size = args.Length > 4 ? int.Parse(args[4]) : 2048;
var times = args.Length > 5 ? float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : 1f;
const int Pad = 4;               // pixels round every island, so neighbours do not bleed into each other from a distance
const double PlainScale = 0.12;  // islands of one flat colour need hardly any pixels

// ---- read the model
var file = File.ReadAllBytes(source);
var jsonLength = BitConverter.ToInt32(file, 12);
var json = JsonNode.Parse(Encoding.UTF8.GetString(file, 20, jsonLength))!;
var bin = 20 + jsonLength + 8;
var views = json["bufferViews"]!.AsArray();
var accessors = json["accessors"]!.AsArray();
int Offset(int a) => bin + ((int?)views[(int)accessors[a]!["bufferView"]!]!["byteOffset"] ?? 0) + ((int?)accessors[a]!["byteOffset"] ?? 0);
float F(int at) => BitConverter.ToSingle(file, at);

var images = new Dictionary<int, (int W, int H, int[] Argb)>();
(int W, int H, int[] Argb) ImageOf(int texture)
{
    var index = (int)json["textures"]![texture]!["source"]!;
    if (images.TryGetValue(index, out var had)) return had;
    var view = views[(int)json["images"]![index]!["bufferView"]!]!;
    using var ms = new MemoryStream(file, bin + ((int?)view["byteOffset"] ?? 0), (int)view["byteLength"]!);
    using var bitmap = new Bitmap(ms);
    var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    var pixels = new int[bitmap.Width * bitmap.Height];
    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
    bitmap.UnlockBits(data);
    return images[index] = (bitmap.Width, bitmap.Height, pixels);
}

var position = new List<float>(); var normal = new List<float>(); var uv = new List<float>();
var indices = new List<int>();
var islands = new List<Island>();
foreach (var p in json["meshes"]![0]!["primitives"]!.AsArray())
{
    var first = position.Count / 3;
    int pa = (int)p!["attributes"]!["POSITION"]!, na = (int)p["attributes"]!["NORMAL"]!, ua = (int)p["attributes"]!["TEXCOORD_0"]!, ia = (int)p["indices"]!;
    var count = (int)accessors[pa]!["count"]!;
    for (var i = 0; i < count * 3; i++) { position.Add(F(Offset(pa) + i * 4) * times); normal.Add(F(Offset(na) + i * 4)); }
    for (var i = 0; i < count * 2; i++) uv.Add(F(Offset(ua) + i * 4));
    var wide = (int)accessors[ia]!["componentType"]! == 5125;
    var triangles = new int[(int)accessors[ia]!["count"]!];
    for (var i = 0; i < triangles.Length; i++)
        triangles[i] = first + (wide ? BitConverter.ToInt32(file, Offset(ia) + i * 4) : BitConverter.ToUInt16(file, Offset(ia) + i * 2));
    indices.AddRange(triangles);

    var material = json["materials"]![(int)p["material"]!]!;
    var pbr = material["pbrMetallicRoughness"];
    var factor = pbr?["baseColorFactor"]?.AsArray().Select(x => (double)x!).ToArray() ?? new[] { 1.0, 1, 1, 1 };
    var texture = (int?)pbr?["baseColorTexture"]?["index"];
    var rough = (double?)pbr?["roughnessFactor"] ?? 1;
    var metal = (double?)pbr?["metallicFactor"] ?? 1;

    // islands: triangles joined by a shared place in the UV map
    var parent = new Dictionary<(int, int), (int, int)>();
    (int, int) Key(int v) => ((int)Math.Round(uv[v * 2] * 65536), (int)Math.Round(uv[v * 2 + 1] * 65536));
    (int, int) Root((int, int) k) { while (parent[k] != k) k = parent[k] = parent[parent[k]]; return k; }
    foreach (var v in triangles) parent.TryAdd(Key(v), Key(v));
    for (var t = 0; t < triangles.Length; t += 3) { parent[Root(Key(triangles[t]))] = Root(Key(triangles[t + 1])); parent[Root(Key(triangles[t + 1]))] = Root(Key(triangles[t + 2])); }
    foreach (var g in Enumerable.Range(0, triangles.Length / 3).GroupBy(t => Root(Key(triangles[t * 3]))))
    {
        var island = new Island { Triangles = g.SelectMany(t => new[] { triangles[t * 3], triangles[t * 3 + 1], triangles[t * 3 + 2] }).ToArray(), Texture = texture, Factor = factor, Rough = rough, Metal = metal };
        island.U0 = island.Triangles.Min(v => uv[v * 2]); island.U1 = island.Triangles.Max(v => uv[v * 2]);
        island.V0 = island.Triangles.Min(v => uv[v * 2 + 1]); island.V1 = island.Triangles.Max(v => uv[v * 2 + 1]);
        if (island.U0 < -0.001 || island.V0 < -0.001 || island.U1 > 1.001 || island.V1 > 1.001) { Console.WriteLine($"material {material["name"]} tiles outside 0 to 1: bake it first"); return 1; }
        islands.Add(island);
    }
}

// ---- pack the islands in shelves, as sharp as they will fit
var sourceSize = 4096.0;
foreach (var i in islands) if (i.Texture is { } t) sourceSize = ImageOf(t).W;
double scale = 1;
for (; ; scale *= 0.97)
{
    foreach (var i in islands)
    {
        var s = sourceSize * (i.Texture == null ? PlainScale : scale);
        i.W = Math.Max((int)Math.Ceiling((i.U1 - i.U0) * s), 2); i.H = Math.Max((int)Math.Ceiling((i.V1 - i.V0) * s), 2);
    }
    int x = 0, y = 0, shelf = 0; var fits = true;
    foreach (var i in islands.OrderByDescending(i => i.H).ThenByDescending(i => i.W))
    {
        if (x + i.W + 2 * Pad > size) { x = 0; y += shelf; shelf = 0; }
        if (i.W + 2 * Pad > size || y + i.H + 2 * Pad > size) { fits = false; break; }
        i.X = x + Pad; i.Y = y + Pad; x += i.W + 2 * Pad; shelf = Math.Max(shelf, i.H + 2 * Pad);
    }
    if (fits) break;
}

// ---- paint them
var color = new int[size * size]; var surface = new int[size * size]; var painted = new bool[size * size];
int Byte(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
double ToSrgb(double c) => c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
var newUv = uv.ToArray(); var moved = new Dictionary<int, Island>();
foreach (var i in islands)
{
    var orm = unchecked((int)0xFF000000) | 255 << 16 | Byte(i.Rough) << 8 | Byte(i.Metal);   // red: ambient occlusion (none baked), green: roughness, blue: metal
    var plain = unchecked((int)0xFF000000) | Byte(ToSrgb(i.Factor[0])) << 16 | Byte(ToSrgb(i.Factor[1])) << 8 | Byte(ToSrgb(i.Factor[2]));
    for (var y = -Pad; y < i.H + Pad; y++)
        for (var x = -Pad; x < i.W + Pad; x++)
        {
            var at = (i.Y + y) * size + i.X + x;
            surface[at] = orm;
            if (i.Texture is not { } t) { color[at] = plain; painted[at] = true; continue; }
            var img = ImageOf(t);
            // straight copy at full sharpness, otherwise the nearest of the source pixels (already smooth: these are bakes)
            var sx = (int)((i.U0 + (x + 0.5) / i.W * (i.U1 - i.U0)) * img.W); var sy = (int)((i.V0 + (y + 0.5) / i.H * (i.V1 - i.V0)) * img.H);
            if (sx < 0 || sy < 0 || sx >= img.W || sy >= img.H) continue;
            var c = img.Argb[sy * img.W + sx];
            if ((c >>> 24) < 250) continue;   // outside the bake
            color[at] = c; painted[at] = true;
        }
    foreach (var v in i.Triangles.Distinct())
    {
        if (!moved.TryAdd(v, i)) { Console.WriteLine("a corner belongs to two islands"); return 1; }
        newUv[v * 2] = (float)((i.X + (uv[v * 2] - i.U0) / Math.Max(i.U1 - i.U0, 1e-9) * i.W) / size);
        newUv[v * 2 + 1] = (float)((i.Y + (uv[v * 2 + 1] - i.V0) / Math.Max(i.V1 - i.V0, 1e-9) * i.H) / size);
    }
}
var share = 100.0 * painted.Count(p => p) / painted.Length;

// spread the edges outwards, so smaller mip levels do not pick up black
var queue = new Queue<int>(Enumerable.Range(0, painted.Length).Where(i => painted[i]));
while (queue.TryDequeue(out var at))
{
    int x = at % size, y = at / size;
    foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
    {
        if (nx < 0 || ny < 0 || nx >= size || ny >= size || painted[ny * size + nx]) continue;
        var next = ny * size + nx;
        painted[next] = true; color[next] = color[at]; if (surface[next] == 0) surface[next] = surface[at]; queue.Enqueue(next);
    }
}

void Save(string name, int width, Func<int, int, int> pixel)
{
    var row = new int[width * width];
    for (var y = 0; y < width; y++) for (var x = 0; x < width; x++) row[y * width + x] = pixel(x, y);
    using var bitmap = new Bitmap(width, width, PixelFormat.Format32bppArgb);
    var data = bitmap.LockBits(new Rectangle(0, 0, width, width), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
    Marshal.Copy(row, 0, data.Scan0, row.Length);
    bitmap.UnlockBits(data);
    Directory.CreateDirectory(textureOut);
    var path = Path.Combine(textureOut, name);
    bitmap.Save(path, ImageFormat.Png);
    Console.WriteLine($"{name}: {width} x {width}, {new FileInfo(path).Length / 1024} KB");
}
Save($"{id}_Diffuse.png", size, (x, y) => color[y * size + x]);
Save($"{id}_PBR.png", size / 2, (x, y) => surface[y * 2 * size + x * 2]);   // one value per island, so half the size loses nothing
Save($"{id}_Normal.png", 16, (_, _) => unchecked((int)0xFF8080FF));            // flat: the model has no normal map

// ---- write the mesh: one node, one mesh, one set of triangles
var buffer = new MemoryStream(); var w = new BinaryWriter(buffer);
var corners = position.Count / 3;
foreach (var f in position) w.Write(f);
foreach (var f in normal) w.Write(f);
foreach (var f in newUv) w.Write(f);
var small = corners < 65536;
foreach (var i in indices) { if (small) w.Write((ushort)i); else w.Write(i); }
while (buffer.Length % 4 != 0) w.Write((byte)0);
JsonObject View(long at, long length, int target) => new() { ["buffer"] = 0, ["byteOffset"] = at, ["byteLength"] = length, ["target"] = target };
JsonObject Accessor(int view, int type, int count, string kind) => new() { ["bufferView"] = view, ["componentType"] = type, ["count"] = count, ["type"] = kind };
var places = Accessor(0, 5126, corners, "VEC3");
places["min"] = new JsonArray(Enumerable.Range(0, 3).Select(k => (JsonNode)Enumerable.Range(0, corners).Min(v => position[v * 3 + k])!).ToArray());
places["max"] = new JsonArray(Enumerable.Range(0, 3).Select(k => (JsonNode)Enumerable.Range(0, corners).Max(v => position[v * 3 + k])!).ToArray());
var result = new JsonObject
{
    ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "PentARA engine-bake" },
    ["scene"] = 0,
    ["scenes"] = new JsonArray(new JsonObject { ["name"] = "Scene", ["nodes"] = new JsonArray(0) }),
    ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0, ["name"] = id }),
    ["meshes"] = new JsonArray(new JsonObject { ["name"] = id, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = 0, ["NORMAL"] = 1, ["TEXCOORD_0"] = 2 }, ["indices"] = 3 }) }),
    ["accessors"] = new JsonArray(places, Accessor(1, 5126, corners, "VEC3"), Accessor(2, 5126, corners, "VEC2"), Accessor(3, small ? 5123 : 5125, indices.Count, "SCALAR")),
    ["bufferViews"] = new JsonArray(View(0, corners * 12L, 34962), View(corners * 12L, corners * 12L, 34962), View(corners * 24L, corners * 8L, 34962), View(corners * 32L, indices.Count * (small ? 2L : 4L), 34963)),
    ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = buffer.Length }),
};
var head = Encoding.UTF8.GetBytes(result.ToJsonString());
head = head.Concat(Enumerable.Repeat((byte)' ', (4 - head.Length % 4) % 4)).ToArray();
using (var o = new BinaryWriter(File.Create(meshOut)))
{
    o.Write(0x46546C67); o.Write(2); o.Write((int)(12 + 8 + head.Length + 8 + buffer.Length));
    o.Write(head.Length); o.Write(0x4E4F534A); o.Write(head);
    o.Write((int)buffer.Length); o.Write(0x004E4942); o.Write(buffer.ToArray());
}
Console.WriteLine($"{Path.GetFileName(meshOut)}: {corners} corners, {indices.Count / 3} triangles, {new FileInfo(meshOut).Length / 1024} KB");
Console.WriteLine($"{islands.Count} islands at {scale:P0} of the original sharpness, texture {share:F0}% used");
return 0;

sealed class Island
{
    public required int[] Triangles; public int? Texture; public required double[] Factor; public double Rough, Metal;
    public double U0, U1, V0, V1; public int X, Y, W, H;
}
