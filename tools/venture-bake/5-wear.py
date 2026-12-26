# Wear for the Venture: darker blue metal, copper a little darker with age, and the look of real metal on the steel, gold and copper parts.
# In a folder with PentARA_Venture_Game.glb and the Diffuse and PBR textures from 4-body-colour.py (its folder out):
#   blender -b --factory-startup --python 5-wear.py       -> new textures in the folder out
# Run it once, on the textures from 4-body-colour.py. A number after -- makes the wear stronger: 1 is slight, 2 is heavy.
import bpy, os, sys, numpy as np

BLUE = .45                                          # times the old colour
AMOUNT = float(sys.argv[-1]) if "--" in sys.argv else 1.
# metal: (tarnish colour, stain colour, how much of it, roughness when tarnished)
TARNISH = {}

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath="PentARA_Venture_Game.glb")
o = [x for x in bpy.data.objects if x.type == 'MESH'][0]
me, uv = o.data, o.data.uv_layers[0].data
P = np.array([(o.matrix_world @ v.co)[:] for v in me.vertices])

def load(name):
    i = bpy.data.images.load(os.path.abspath(f"PentARA_Subpart_Venture_{name}.png")); a = np.empty(len(i.pixels), np.float32)
    i.pixels.foreach_get(a); return a.reshape(i.size[1], i.size[0], 4)
D, Q = load("Diffuse"), load("PBR"); S = D.shape[0]
big = np.repeat(np.repeat(Q, S // Q.shape[0], 0), S // Q.shape[0], 1)

# where on the engine every point of the texture is, so stains run on over the seams
pos = np.full((S, S, 3), np.nan, np.float32)
for p in me.polygons:
    L = list(p.loop_indices); U = [np.array(uv[l].uv[:]) * S - .5 for l in L]; V = [P[me.loops[l].vertex_index] for l in L]
    for k in range(1, len(L) - 1):
        a, b, c = U[0], U[k], U[k + 1]
        x0, y0 = np.maximum(np.floor(np.minimum(np.minimum(a, b), c)).astype(int) - 1, 0)
        x1, y1 = np.minimum(np.ceil(np.maximum(np.maximum(a, b), c)).astype(int) + 1, S - 1)
        d = (b[0]-a[0])*(c[1]-a[1]) - (b[1]-a[1])*(c[0]-a[0])
        if x1 < x0 or y1 < y0 or abs(d) < 1e-9: continue
        X, Y = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        s = ((X-a[0])*(c[1]-a[1]) - (Y-a[1])*(c[0]-a[0])) / d; t = ((b[0]-a[0])*(Y-a[1]) - (b[1]-a[1])*(X-a[0])) / d
        e = .6 / max(abs(d)**.5, 1); m = (s >= -e) & (t >= -e) & (s + t <= 1 + e)
        w = pos[y0:y1+1, x0:x1+1]; w[m] = (V[0] + s[..., None]*(V[k]-V[0]) + t[..., None]*(V[k+1]-V[0]))[m]
for _ in range(S // 200):                            # a little past the edges
    hole = np.isnan(pos[..., 0])
    for ax, s in ((0, 1), (0, -1), (1, 1), (1, -1)):
        r = np.roll(pos, s, ax); f = hole & ~np.isnan(r[..., 0]); pos[f] = r[f]; hole &= ~f
used = ~np.isnan(pos[..., 0]); X = pos[used].astype(np.float64)

rng = np.random.default_rng(5); T = rng.random((64, 64, 64))
def noise(x):
    i = np.floor(x).astype(int); f = x - i; f = f*f*(3 - 2*f); r = 0
    for a in (0, 1):
        for b in (0, 1):
            for c in (0, 1):
                r = r + T[(i[:, 0]+a) % 64, (i[:, 1]+b) % 64, (i[:, 2]+c) % 64] * (f[:, 0] if a else 1-f[:, 0]) * (f[:, 1] if b else 1-f[:, 1]) * (f[:, 2] if c else 1-f[:, 2])
    return r
def cloudy(x, f): return (noise(x*f) + .5*noise(x*f*2.1 + 7) + .25*noise(x*f*4.3 + 19) + .125*noise(x*f*9 + 31)) / 1.875
step = lambda a, b, v: (lambda t: t*t*(3 - 2*t))(np.clip((v - a) / (b - a), 0, 1))

linear = lambda v: np.where(v <= .04045, v/12.92, ((v+.055)/1.055)**2.4)
back = lambda v: np.where(v <= .0031308, v*12.92, 1.055*np.maximum(v, 1e-9)**(1/2.4) - .055)
c = linear(D[used, :3].astype(np.float64)); ao, rough, metal = (big[used, k].astype(np.float64) for k in (0, 1, 2))
R, G, B = D[used, 0], D[used, 1], D[used, 2]; hi = np.maximum(np.maximum(R, G), B); lo = np.minimum(np.minimum(R, G), B)
sat = (hi - lo) / np.maximum(hi, .01); hue = np.where(hi == R, (G - B) / np.maximum(hi - lo, .01), 9) * 60
shell = X[:, 0] < 1.75                                # the bell
body = (metal > .85) & (metal < .95) & (B > R * 1.05) & (np.abs(rough - .42) < .02)
on = (metal > .5) & ~shell & ~body
kind = {"blue": on & (B > R * 1.2) & (sat > .2)}
kind["gold"] = on & (sat > .28) & (hue > 33) & (hue < 70); kind["copper"] = on & (sat > .28) & (hue <= 33) & (hue >= 0)
kind["silver"] = on & ~kind["blue"] & ~kind["gold"] & ~kind["copper"]
for k, m in kind.items(): print("PART", k, int(m.sum()), c[m].mean(0).round(3) if m.any() else "")

wide, fine, specks = cloudy(X, 9), cloudy(X + 5, 34), noise(X*150 + 3)
dirt = step(.45, 1, 1 - ao)                           # more in the corners
c[kind["blue"]] *= BLUE
m = kind["blue"]; g = np.clip(AMOUNT * (.35*step(.5, .68, fine) + .4*dirt), 0, .7)[m, None]; c[m] = c[m]*(1-g) + np.array((.03, .026, .024))*g; rough[m] = np.clip(rough[m] + .12*g[:, 0] + .05, 0, 1)
for k, (tar, stain, much, ro) in TARNISH.items():
    m = kind[k]; a = AMOUNT * much
    t = np.clip(a * (.22 + .62*step(.42, .62, .55*wide + .45*fine) + .35*dirt), 0, .95)[m]
    s = np.clip(a * (.62*step(.55, .66, fine) * step(.42, .58, wide) + .30*step(.80, .93, specks)), 0, .9)[m]
    v = c[m].mean(1, keepdims=True) / c[m].mean()     # keeps the light and dark of the old colour
    n = c[m]*(1 - t[:, None]) + np.array(tar)*np.clip(v, .5, 1.5)*t[:, None]; c[m] = n*(1 - s[:, None]) + np.array(stain)*s[:, None]
    rough[m] = rough[m] + (ro - rough[m])*np.maximum(t, s); metal[m] = metal[m]*(1 - .35*t - .45*s)
# no tarnish: gold is plated and stays bright; every metal gets the look of a real finish: a fine brushed grain, uneven shine and small light and dark changes
# copper: darkens evenly with age, a little browner and less shiny, without spots
m = kind["copper"]; c[m] = c[m]*.8 + np.array((.045, .02, .01))*.2; rough[m] = np.clip(rough[m] + .08, 0, 1)
for k in ("silver", "gold", "copper"):
    m = kind[k]; grain = noise(X*np.array((260., 260., 40.)) + 11)[m]; patch = cloudy(X + 23, 14)[m]
    c[m] *= (1 + .10*(patch - .5) + .05*(grain - .5))[:, None]
    rough[m] = np.clip(rough[m] + .10*(grain - .5) + .08*(patch - .5) + .03, .2, .7); metal[m] = np.clip(metal[m], .9, 1)
D[used, :3] = back(c); full = big.copy(); full[used, 1] = rough; full[used, 2] = metal
n = S // Q.shape[0]; Q[..., 1:3] = full[..., 1:3].reshape(Q.shape[0], n, Q.shape[1], n, 2).mean((1, 3))

os.makedirs("out", exist_ok=True)
for name, a in (("Diffuse", D), ("PBR", Q)):
    i = bpy.data.images.new(name, a.shape[1], a.shape[0], alpha=True); i.alpha_mode = 'CHANNEL_PACKED'
    i.pixels.foreach_set(np.clip(a, 0, 1).astype(np.float32).ravel()); i.filepath_raw = os.path.abspath(f"out/PentARA_Subpart_Venture_{name}.png"); i.file_format = 'PNG'; i.save()
print("WEAR DONE")
