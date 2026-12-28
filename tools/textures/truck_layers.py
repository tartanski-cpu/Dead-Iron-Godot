"""The trucks' metal, paint and rust as pictures (docs/TRUCK_LOOK.md): ten square tiles, stacked one over another in
two strips that Godot imports as texture arrays (data/textures/truck_colour.webp, truck_relief.webp).

  python3 tools/textures/truck_layers.py <folder of the CC0 packs, one folder each>

colour: red green blue, and in alpha a ragged fractal height (where paint lets go, how high scale stands).
relief: the facing's x and y, how rough, how high.
The packs: ambientCG Rust002 Rust005 Rust007 Rust009 Metal038 Metal046B DiamondPlate006C Fabric026 Leather030 PaintedMetal009; Poly Haven
weathered_brown_planks (as ph_weathered_brown_planks). What the trucks need and no scan shows (a grinder's swirls,
flaking scale, a respray's skin) is worked out here."""
import glob, sys, numpy as np
from PIL import Image

SRC, N = sys.argv[1], 512
rnd = np.random.default_rng(7)

def pic(pack, *names, mode="RGB"):
    f = [f for n in names for f in glob.glob(f"{SRC}/{pack}/{n}")][0]
    return np.asarray(Image.open(f).convert(mode).resize((N, N), Image.LANCZOS), np.float32) / 255

def blur(a, s):
    """Round and round (the tiles join)."""
    f = np.fft.fftfreq(N)
    g = np.exp(-2 * (np.pi * s) ** 2 * (f[:, None] ** 2 + f[None] ** 2))
    return np.real(np.fft.ifft2(np.fft.fft2(a) * g)).astype(np.float32)

def even(a, s=0):
    """0 to 1 with every height equally common."""
    r = np.argsort(np.argsort(a.ravel())).reshape(a.shape) / a.size
    return r.astype(np.float32)

def fractal(lo=2, hi=128, slope=1.0, seed=1, stretch=1.0):
    r = np.random.default_rng(seed)
    f = np.fft.fftfreq(N) * N
    k = np.sqrt((f[:, None] * stretch) ** 2 + f[None] ** 2)
    amp = np.where((k >= lo) & (k <= hi), 1 / np.maximum(k, 1) ** (slope + 1), 0)
    a = np.real(np.fft.ifft2(np.fft.fft2(r.normal(size=(N, N))) * amp))
    return ((a - a.mean()) / a.std()).astype(np.float32)

def facing(h, strength):
    """Height (px) to the facing's x and y (y up the picture)."""
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) / 2 * strength
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) / 2 * strength
    l = np.sqrt(gx ** 2 + gy ** 2 + 1)
    return -gx / l, gy / l

def scratches(n, length, width, seed, curve=None):
    """Fine lines laid over one another; `curve` a disc's radius (px): a grinder's arcs."""
    r = np.random.default_rng(seed)
    a = np.zeros((N, N), np.float32)
    for _ in range(n):
        L = length * r.uniform(0.4, 1.4)
        t = np.arange(0, L, 0.5)
        x, y, d = r.uniform(0, N), r.uniform(0, N), r.uniform(0, 2 * np.pi)
        if curve:
            R = curve * r.uniform(0.6, 1.15)
            xs, ys = x + R * np.cos(d + t / R), y + R * np.sin(d + t / R)
        else:
            xs, ys = x + np.cos(d) * t, y + np.sin(d) * t
        s = r.uniform(0.3, 1) * np.sin(np.pi * t / L) ** 0.5
        i, j = np.floor(ys).astype(int) % N, np.floor(xs).astype(int) % N
        np.maximum.at(a, (i, j), s)
    return blur(a, width)

def grey(rgb, mean=0.5, much=1.0):
    g = rgb @ np.array([0.3, 0.55, 0.15], np.float32)
    g = (g / g.mean() - 1) * much
    return np.clip(np.repeat((mean * (1 + g))[..., None], 3, 2), 0, 1)

layers = []
def layer(name, rgb, alpha, h, strength, rough):
    nx, ny = facing(h, strength)
    layers.append((name, np.dstack([rgb, alpha]), np.dstack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, np.broadcast_to(rough, (N, N)), even(h)])))

rough_edge = even(fractal(3, 200, 0.75, 11) + 0.5 * fractal(20, 250, 0.3, 12))

# 0 PAINT: hardly a picture, only what light finds in it: its skin like orange peel, stone chips' dimples, hair scratches.
peel = fractal(40, 110, 0.0, 21)
hair = scratches(260, 70, 0.4, 22)
tone = 1 + 0.045 * fractal(2, 30, 0.6, 23) 
layer("paint", np.clip(np.repeat((0.5 * tone + 0.05 * hair)[..., None], 3, 2), 0, 1), rough_edge, 0.16 * blur(peel, 1.2) - 0.3 * hair, 0.55, np.clip(0.42 + 0.06 * fractal(3, 60, 0.6, 24) + 0.12 * hair, 0, 1))

# 1 SURFACE RUST: thin, orange, powdery.
c = pic("Rust009", "*Color.jpg") * 0.55 + pic("Rust007", "*Color.jpg") * 0.45
grain = fractal(30, 256, 0.0, 31)
c = np.clip(c * (1 + 0.10 * grain[..., None]), 0, 1)
h = 0.5 * fractal(12, 200, 0.4, 32) + 0.3 * grain
layer("rust", c, even(h + 0.6 * fractal(4, 60, 0.6, 33)), h, 0.5, np.clip(0.86 + 0.06 * grain, 0, 1))

# 2 SCALE: old rust in plates that lift and flake off, dark on top, bright where one has just gone.
base = fractal(2, 26, 0.75, 41) + 0.16 * fractal(20, 200, 0.4, 42)
steps = base * 1.5
plate = np.floor(steps) + np.clip((steps - np.floor(steps)) * 6, 0, 1) ** 2
plate = blur(plate, 0.8)
lip = np.clip((blur(plate, 3) - plate) * 2.0, 0, 1)
pocks = np.clip(fractal(24, 130, 0.3, 43) - 0.9, 0, 1.5)
c = pic("Rust005", "*Color.jpg") * 0.7 + pic("Rust002", "*Color.jpg") * 0.3
c = c / c.mean((0, 1)) * np.array([0.40, 0.235, 0.155])
c = c * (0.88 + 0.2 * even(plate)[..., None]) * (1 - 0.45 * lip[..., None]) * (1 - 0.25 * np.clip(pocks, 0, 1)[..., None])
fresh = (np.clip(lip * 1.6, 0, 1) * np.clip(fractal(2, 14, 0.8, 44) - 0.5, 0, 1))[..., None]
c = np.clip(c * (1 - fresh) + np.array([0.62, 0.32, 0.14]) * fresh, 0, 1)
layer("scale", np.clip(c * (1 + 0.07 * grain[..., None]), 0, 1), even(plate + 0.2 * base), plate * 2.6 - 1.2 * pocks + 0.35 * grain, 0.5, np.clip(0.84 + 0.1 * lip, 0, 1))

# 3 GROUND STEEL: a disc's arcs over one another, some bluer, some still grey in the pits.
arcs = scratches(3600, 130, 0.35, 51, curve=62) + 0.35 * scratches(500, 160, 0.6, 54, curve=60)
arcs = arcs / arcs.max()
big = fractal(2, 16, 0.8, 52)
pit = np.clip(fractal(30, 160, 0.2, 53) - 2.1, 0, 1)
v = np.clip(0.60 + 0.05 * big + 0.2 * (arcs - arcs.mean()) - 0.35 * pit, 0, 1)
layer("steel", np.clip(v[..., None] * np.array([0.985, 0.99, 1.0]), 0, 1), rough_edge, arcs * 0.75 - 1.6 * pit, 0.5, np.clip(0.36 + 0.22 * (arcs.mean() - arcs) + 0.04 * big + 0.4 * pit, 0.08, 1))

# 4 PLANKS, 5 CLOTH, 6 CHEQUER PLATE, 7 RUBBER AND HIDE: greys that take a piece's own colour.
c = pic("ph_weathered_brown_planks", "Diffuse.jpg"); d = pic("ph_weathered_brown_planks", "Displacement.jpg", mode="L")
layer("planks", grey(c, 0.5, 1.1), rough_edge, d * 24, 0.5, 0.85)
c = pic("Fabric026", "*Color.jpg"); d = pic("Fabric026", "*Displacement.jpg", mode="L")
layer("cloth", grey(c, 0.5, 1.0), rough_edge, d * 3.5, 0.5, 0.95)
d = pic("DiamondPlate006C", "*Displacement.jpg", mode="L")
layer("chequer", grey(pic("Metal038", "*Color.jpg"), 0.5, 0.8) * (0.86 + 0.3 * blur(d, 1)[..., None]), rough_edge, blur(d, 1.2) * 7, 0.6, np.clip(0.62 - 0.22 * d, 0, 1))
d = pic("Leather030", "*Displacement.jpg", mode="L")
layer("rubber", np.clip(grey(pic("Leather030", "*Color.jpg"), 0.5, 0.6) * (1 + 0.02 * fractal(3, 60, 0.6, 71)[..., None]), 0, 1), rough_edge, d * 2, 0.5, np.clip(0.88 + 0.03 * fractal(3, 60, 0.6, 72), 0, 1))

# 8 CASTINGS: the skin a sand mould leaves.
sand = fractal(35, 150, 0.0, 81)
layer("cast", np.clip(np.repeat((0.5 * (1 + 0.10 * fractal(3, 60, 0.7, 82) + 0.05 * sand))[..., None], 3, 2), 0, 1), rough_edge, 0.22 * blur(sand, 1), 0.7, np.clip(0.66 + 0.06 * sand, 0, 1))

# 9 A TIN'S COAT: primer or filler as sprayed or spread, before it is painted: dry, faintly speckled.
speck = fractal(70, 256, 0.0, 91)
layer("coat", np.clip(np.repeat((0.5 * (1 + 0.035 * fractal(2, 24, 0.7, 92) + 0.03 * speck))[..., None], 3, 2), 0, 1), rough_edge, 0.12 * speck + 0.5 * fractal(6, 40, 0.6, 93), 0.35, np.clip(0.9 + 0.03 * speck, 0, 1))

col = np.concatenate([l[1] for l in layers]); rel = np.concatenate([l[2] for l in layers])
Image.fromarray((np.clip(col, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save("data/textures/truck_colour.webp", quality=88, exact=True, alpha_quality=95)
Image.fromarray((np.clip(rel, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save("data/textures/truck_relief.webp", quality=92, exact=True, alpha_quality=95)
for n, c, r in layers: print(n, "colour", c[..., :3].mean((0, 1)).round(3), "facing", (r[..., :2] - 0.5).std((0, 1)).round(3), "rough", r[..., 2].mean().round(2))
