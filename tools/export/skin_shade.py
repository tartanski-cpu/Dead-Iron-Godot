"""How much sky each spot in and round a truck sees (docs/TRUCK_LOOK.md): one small 3D picture a kind, read by
shaders/truck_rich.gdshaderinc to darken her underside, arches, engine bay and cab. One look-up a pixel, no draw call.

  python3 tools/export/skin_shade.py [kind...]      (needs numpy; writes data/skins/<kind>.shade.gzdata)

The file: gzip of int32 nx, ny, nz; float32 x, y, z of the first point's middle and the spacing (m); then a byte a
point (255 open sky), x fastest."""
import gzip, json, struct, sys, numpy as np

STEP, FINE = 0.08, 0.04
kinds = sys.argv[1:] or ["ranger", "scout", "laird", "drover", "brock"]

for kind in kinds:
    b = gzip.open(f"data/skins/{kind}.gzdata").read()
    n = struct.unpack("<i", b[:4])[0]
    h = json.loads(b[4:4 + n])
    v, o = h["vertices"], 4 + n
    pos = np.frombuffer(b, "f4", 3 * v, o).reshape(-1, 3)
    idx = np.frombuffer(b, "i4", h["indices"], o + 12 * v + 4 * v + 4 * v + 16 * v)
    tri = np.concatenate([idx[g["start"]:g["start"] + g["count"]] for g in h["groups"] if g["mode"] != "loose" and not g.get("glass")]).reshape(-1, 3)
    P = pos[tri]
    # Her metal as small full or empty boxes.
    lo, hi = P.reshape(-1, 3).min(0) - 0.4, P.reshape(-1, 3).max(0) + 0.4
    size = np.ceil((hi - lo) / FINE).astype(int)
    full = np.zeros(size, bool)
    edge = np.linalg.norm(P - np.roll(P, 1, 1), axis=2).max(1)
    m = np.maximum(1, np.ceil(edge / (FINE * 0.7))).astype(int)
    for k in np.unique(m):
        T = P[m == k]
        i, j = np.mgrid[0:k + 1, 0:k + 1]
        w = np.stack([i, j], -1).reshape(-1, 2)
        w = w[w.sum(1) <= k] / k
        w = np.concatenate([1 - w.sum(1, keepdims=True), w], 1)
        for part in np.array_split(T, max(1, len(T) * len(w) // 2_000_000)):
            q = np.einsum("wc,tcx->twx", w, part).reshape(-1, 3)
            full[tuple(((q - lo) / FINE).astype(int).T)] = True
    # From each point, rays over the upper half and a little below: the share that gets out.
    dims = np.ceil((hi - lo) / STEP).astype(int)
    grid = np.stack(np.meshgrid(*[np.arange(d) for d in dims], indexing="ij"), -1).reshape(-1, 3) * STEP + lo + STEP / 2
    R = 72
    k = np.arange(R) + 0.5
    y = 1 - k / R * 1.25                    # from straight up to a little under level
    a = np.pi * (1 + 5 ** 0.5) * k
    r = np.sqrt(np.maximum(0, 1 - y * y))
    dirs = np.stack([np.cos(a) * r, y, np.sin(a) * r], 1)
    weight = np.clip(y * 0.7 + 0.45, 0.1, 1)
    seen = np.zeros(len(grid), np.float32)
    for d, wt in zip(dirs, weight):
        open_ = np.ones(len(grid), bool)
        live = np.arange(len(grid))
        for s in np.arange(0.07, 2.2, FINE * 0.9):
            c = ((grid[live] + d * s - lo) / FINE).astype(int)
            inside = ((c >= 0) & (c < size)).all(1)
            live, c = live[inside], c[inside]
            if len(live) == 0: break
            hit = full[c[:, 0], c[:, 1], c[:, 2]]
            open_[live[hit]] = False
            live = live[~hit]
        seen += wt * open_
    seen /= weight.sum()
    out = np.clip(seen * 255, 0, 255).astype(np.uint8).reshape(dims).transpose(2, 1, 0)
    first = lo + STEP / 2
    with gzip.open(f"data/skins/{kind}.shade.gzdata", "wb", 9) as f:
        f.write(struct.pack("<3i4f", *map(int, dims), *map(float, first), STEP) + out.tobytes())
    print(kind, dims, "mean", seen.mean().round(2), "bytes", out.size)
