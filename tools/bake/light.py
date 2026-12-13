#!/usr/bin/env python3
"""Pass 2 (docs/MAPS.md): a place's baked light, worked out once from its heights.

Writes data/places/<id>/light.u8.gzdata: one byte per point of the place's height grid (same size,
same order), 255 = open to the whole sky, less in hollows, gullies and under steep slopes. Two parts:
  - sky: the share of the sky seen from the point, from the horizon in 16 ways out to `reach` m
    (cosine-weighted: 1 - sin of the horizon's height, averaged);
  - crease: a fold in the ground a few cells across (the point below the mean of its ring) darkens a
    little more, so small gullies read.
Usage: tools/bake/light.py [id ...]   (default: every place in data/places)
"""
import gzip, json, math, os, sys
import numpy as np

ROOT = os.path.join(os.path.dirname(__file__), '..', '..', 'data', 'places')
REACH = 400.0      # m: how far a hill may shade the sky
WAYS = 16
CREASE = 0.35      # how much a fold darkens (per metre below its ring's mean, capped)


def heights(d, m):
    raw = gzip.decompress(open(os.path.join(d, 'heights.d16.gzdata'), 'rb').read())
    dd = np.frombuffer(raw, dtype='<i2').astype(np.int64)
    nx, nz = m['nx'], m['nz']
    dd = dd.reshape(nz, nx)
    # Centimetre steps along each row; each row's first from the row before's first; the first from base.
    first = np.cumsum(dd[:, 0]) + m['base']
    rows = first[:, None] + np.cumsum(np.concatenate([np.zeros((nz, 1), np.int64), dd[:, 1:]], axis=1), axis=1)
    return rows.astype(np.float32) / 100.0


def shifted(h, dc, dr):
    """h moved so out[r, c] = h[r + dr, c + dc], clamped at the edges."""
    nz, nx = h.shape
    rr = np.clip(np.arange(nz) + dr, 0, nz - 1)
    cc = np.clip(np.arange(nx) + dc, 0, nx - 1)
    return h[rr][:, cc]


def bake(pid):
    d = os.path.join(ROOT, pid)
    m = json.load(open(os.path.join(d, 'place.json')))
    h = heights(d, m)
    cell = float(m['cell'])
    steps = []
    s = 1.0
    while s * cell <= REACH:
        steps.append(s)
        s = s * 1.35 if s >= 3 else s + 1
    sky = np.zeros_like(h)
    for k in range(WAYS):
        a = 2 * math.pi * k / WAYS
        best = np.zeros_like(h)
        for st in steps:
            dc, dr = int(round(math.cos(a) * st)), int(round(math.sin(a) * st))
            if dc == 0 and dr == 0:
                continue
            dist = math.hypot(dc, dr) * cell
            np.maximum(best, (shifted(h, dc, dr) - h) / dist, out=best)
        sky += 1.0 - np.sin(np.arctan(best))
    sky /= WAYS
    ring = np.zeros_like(h)
    r = max(1, int(round(8.0 / cell)))
    n = 0
    for k in range(8):
        a = 2 * math.pi * k / 8
        ring += shifted(h, int(round(math.cos(a) * r)), int(round(math.sin(a) * r)))
        n += 1
    fold = np.clip(ring / n - h, 0, 2.0)
    light = np.clip(sky * (1.0 - CREASE * fold / 2.0), 0, 1)
    out = (light * 255 + 0.5).astype(np.uint8)
    with open(os.path.join(d, 'light.u8.gzdata'), 'wb') as f:
        f.write(gzip.compress(out.tobytes(), 9))
    print(f'{pid}: {h.shape[1]}x{h.shape[0]} at {cell} m, light mean {light.mean():.2f} min {light.min():.2f}')


if __name__ == '__main__':
    ids = sys.argv[1:] or sorted(x for x in os.listdir(ROOT) if os.path.isfile(os.path.join(ROOT, x, 'place.json')))
    for pid in ids:
        bake(pid)
