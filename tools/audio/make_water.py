#!/usr/bin/env python3
"""The water's recordings (data/audio/water/), cut from the USC sound effects library (CC0, archive.org
usc-sound-effect-archive; credits in data/audio/CREDITS.md). Each loop is a steady stretch (the tapes' slate
tone at the start left out) levelled to -20 dB RMS; the splashes are single splashes found by their onsets,
one after another, each peak-levelled, their places written to water.json. Played by sound/WaterSound.cs.

  python3 tools/audio/make_water.py <folder of the downloaded mp3s>   (needs ffmpeg and numpy)
Downloads: https://archive.org/download/GOLD_TAPE_53_54_Water/ G54-05-Varied Slosh.mp3 (wash),
G54-02-Bow Wave.mp3 (bow), G53-20-River Running.mp3 (river), G54-31-Water Lapping.mp3 (lap),
G54-01-Water Splash and Splosh.mp3 (splash).
"""
import json, subprocess, sys
import numpy as np

SR = 48000
SRC = sys.argv[1]
OUT = 'data/audio/water'
LOOPS = {  # name: (file, from s, length s)
    'wash': ('G54-05-Varied Slosh.mp3', 3.0, 15.0),
    'bow': ('G54-02-Bow Wave.mp3', 3.0, 15.0),
    'river': ('G53-20-River Running.mp3', 3.0, 12.0),
    'lap': ('G54-31-Water Lapping.mp3', 4.0, 12.0),
}
SPLASH = 'G54-01-Water Splash and Splosh.mp3'


def load(name):
    raw = subprocess.run(['ffmpeg', '-loglevel', 'error', '-i', f'{SRC}/{name}', '-ac', '1', '-ar', str(SR), '-f', 'f32le', '-'],
                         check=True, capture_output=True).stdout
    return np.frombuffer(raw, np.float32).astype(np.float64)


def save(name, x):
    np.clip(np.round(x * 32767), -32768, 32767).astype('<i2').tofile(f'{OUT}/{name}.pcm16')


table = {}
for name, (f, a, n) in LOOPS.items():
    x = load(f)[int(a * SR):int((a + n) * SR)]
    x *= 10 ** (-20 / 20) / np.sqrt((x ** 2).mean())
    save(name, np.clip(x, -1, 1))
    table[name] = {'pieces': [[0.0, round(len(x) / SR, 3)]], 'from': f}

x = load(SPLASH)
e = np.sqrt((x[:len(x) // 480 * 480].reshape(-1, 480) ** 2).mean(1) + 1e-12)
db = 20 * np.log10(e)
on = []
for i in range(300, len(db)):  # (the first 3 s: the tape's slate)
    if db[i] > -24 and db[i] - db[i - 5] > 12 and (not on or i - on[-1] > 80):
        on.append(i)
out, pieces, t = [], [], 0.0
for k, i in enumerate(on):
    a = i * 480 - int(0.03 * SR)
    b = min(a + int(0.9 * SR), on[k + 1] * 480 - int(0.05 * SR) if k + 1 < len(on) else len(x))
    p = x[a:b].copy()
    p *= 10 ** (-3 / 20) / np.abs(p).max()
    fade = int(0.15 * SR)
    p[-fade:] *= np.linspace(1, 0, fade)
    out.append(p)
    pieces.append([round(t, 3), round(t + len(p) / SR, 3)])
    t += len(p) / SR
save('splash', np.concatenate(out))
table['splash'] = {'pieces': pieces, 'from': SPLASH}
json.dump(table, open(f'{OUT}/water.json', 'w'), indent=1)
print({k: len(v['pieces']) for k, v in table.items()})
