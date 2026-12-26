# Makes the body and neck of the Venture gunmetal and the bell a quieter colour, in the textures.
# In a folder with PentARA_Venture_Game.glb and the Diffuse and PBR textures from step 3:
#   blender -b --factory-startup --python 4-body-colour.py       -> new textures in the folder out
# Run it once, on the textures from step 3: a second run makes the body darker again.
import bpy, os, numpy as np

COLOUR, METAL, ROUGH = (.27, .32, .41), .9, .42   # times the old colour; metal and roughness replace the old ones
BELL_END = 1.70                                   # metres above the end of the bell where the body starts
BELL_GREY, BELL_COLOUR = .75, (.36, .40, .46)           # how much of the brown to take out, then times this colour
BELL_METAL, BELL_ROUGH = None, None                # None keeps what the bell has
import json, sys
if "--" in sys.argv: BELL_GREY, BELL_COLOUR, BELL_METAL, BELL_ROUGH = json.loads(sys.argv[-1])

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath="PentARA_Venture_Game.glb")
o = [x for x in bpy.data.objects if x.type == 'MESH'][0]
me, uv = o.data, o.data.uv_layers[0].data
P = [o.matrix_world @ v.co for v in me.vertices]   # x runs from the end of the bell to the tank

# loose pieces: corners in the same place belong together
par = list(range(len(P)))
def root(x):
    while par[x] != x: par[x] = par[par[x]]; x = par[x]
    return x
seen = {}
for v in me.vertices: par[v.index] = seen.setdefault(tuple(round(c, 4) for c in v.co), v.index)
for e in me.edges: par[root(e.vertices[0])] = root(e.vertices[1])
pieces = {}
for p in me.polygons: pieces.setdefault(root(p.vertices[0]), []).append(p)
shell = max(pieces.values(), key=lambda q: sum(p.area for p in q))          # body and bell in one
def neck(q):
    v = [P[i] for p in q for i in p.vertices]
    return min(a.x for a in v) > 3.0 and max((a.y**2 + a.z**2)**.5 for a in v) < .23
body = {p.index for q in pieces.values() if q is shell or neck(q) for p in q if min(P[v].x for v in p.vertices) > BELL_END}
bell = {p.index for p in shell} - body
print("faces of the body:", len(body), "bell:", len(bell))

def raster(faces, S):
    M = np.zeros((S, S), bool)
    for p in me.polygons:
        if p.index not in faces: continue
        U = [np.array(uv[l].uv[:]) * S - .5 for l in p.loop_indices]
        for k in range(1, len(U) - 1):
            a, b, c = U[0], U[k], U[k + 1]
            x0, y0 = np.maximum(np.floor(np.minimum(np.minimum(a, b), c)).astype(int), 0)
            x1, y1 = np.minimum(np.ceil(np.maximum(np.maximum(a, b), c)).astype(int), S - 1)
            d = (b[0]-a[0])*(c[1]-a[1]) - (b[1]-a[1])*(c[0]-a[0])
            if x1 < x0 or y1 < y0 or abs(d) < 1e-9: continue
            X, Y = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
            s = ((X-a[0])*(c[1]-a[1]) - (Y-a[1])*(c[0]-a[0])) / d
            t = ((b[0]-a[0])*(Y-a[1]) - (b[1]-a[1])*(X-a[0])) / d
            e = .6 / max(abs(d)**.5, 1)
            M[y0:y1+1, x0:x1+1] |= (s >= -e) & (t >= -e) & (s + t <= 1 + e)
    return M
def mask(faces, S):   # a little wider than the faces, so no old colour shows at the edges
    M = raster(faces, S); other = raster({p.index for p in me.polygons} - faces, S) & ~M
    for _ in range(S // 170):
        Q = M.copy()
        for ax, s in ((0, 1), (0, -1), (1, 1), (1, -1)): Q |= np.roll(M, s, ax)
        M = Q & ~other | M
    return M

linear = lambda v: np.where(v <= .04045, v/12.92, ((v+.055)/1.055)**2.4)
back = lambda v: np.where(v <= .0031308, v*12.92, 1.055*np.maximum(v, 1e-9)**(1/2.4) - .055)
os.makedirs("out", exist_ok=True)
for name in ("Diffuse", "PBR"):
    f = f"PentARA_Subpart_Venture_{name}.png"
    i = bpy.data.images.load(os.path.abspath(f)); a = np.empty(len(i.pixels), np.float32); i.pixels.foreach_get(a); a = a.reshape(i.size[1], i.size[0], 4)
    m, b = mask(body, i.size[0]), mask(bell, i.size[0])
    if name == "Diffuse":
        a[m, :3] = back(linear(a[m, :3]) * np.array(COLOUR))
        c = linear(a[b, :3]); grey = (c @ np.array((.2126, .7152, .0722)))[:, None]
        a[b, :3] = back((c + (grey - c) * BELL_GREY) * np.array(BELL_COLOUR))
    else:
        a[m, 2] = METAL; a[m, 1] = ROUGH
        if BELL_METAL is not None: a[b, 2] = BELL_METAL
        if BELL_ROUGH is not None: a[b, 1] = BELL_ROUGH
    n = bpy.data.images.new(name, i.size[0], i.size[1], alpha=True); n.alpha_mode = 'CHANNEL_PACKED'
    n.pixels.foreach_set(a.astype(np.float32).ravel()); n.filepath_raw = os.path.abspath("out/" + f); n.file_format = 'PNG'; n.save()
