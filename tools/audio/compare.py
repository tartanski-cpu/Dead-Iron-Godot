"""Compares the port's engine sound with the web game's reference, take by take.

  python3 tools/audio/compare.py WEB.wav GODOT.wav [--plot out.png]

Loudness every tenth of a second (dB, both ears, as the web's scripts/port/engineAudio.mjs measures it) and the
spectrum in octave bands every second. The two are not the same samples (each loop starts at a random place in
its turn, and the noise is the browser's Math.random), so they are compared by level and by the shape of the
sound, not sample by sample. Needs numpy (matplotlib for --plot).
"""
import sys, wave
import numpy as np

def read(p):
    with wave.open(p) as w:
        n, ch, sr = w.getnframes(), w.getnchannels(), w.getframerate()
        x = np.frombuffer(w.readframes(n), dtype='<i2').astype(np.float64) / 32767
    return x.reshape(-1, ch), sr

def rms_tenths(x, sr):
    W = sr // 10
    k = len(x) // W
    e = (x[:k * W] ** 2).mean(axis=1).reshape(k, W).mean(axis=1)
    return 10 * np.log10(e + 1e-12)

BANDS = [63, 125, 250, 500, 1000, 2000, 4000, 8000]

def bands(x, sr):
    m = x.mean(axis=1)
    W = sr
    out = []
    for i in range(0, len(m) - W + 1, W):
        s = np.abs(np.fft.rfft(m[i:i + W] * np.hanning(W))) ** 2
        f = np.fft.rfftfreq(W, 1 / sr)
        out.append([10 * np.log10(s[(f >= b / 2 ** 0.5) & (f < b * 2 ** 0.5)].sum() + 1e-12) for b in BANDS])
    return np.array(out)

def main():
    a, sra = read(sys.argv[1]); b, srb = read(sys.argv[2])
    ra, rb = rms_tenths(a, sra), rms_tenths(b, srb)
    n = min(len(ra), len(rb))
    d = rb[:n] - ra[:n]
    loud = ra[:n] > -60
    print(f"loudness, every 0.1 s: mean difference {d[loud].mean():+.2f} dB, mean |difference| {np.abs(d[loud]).mean():.2f} dB, "
          f"largest {np.abs(d[loud]).max():.1f} dB at {np.argmax(np.abs(d) * loud) / 10:.1f} s; peaks {np.abs(a).max():.3f} / {np.abs(b).max():.3f}")
    ba, bb = bands(a, sra), bands(b, srb)
    k = min(len(ba), len(bb))
    db = (bb[:k] - ba[:k])
    print("octave bands (Hz):      " + " ".join(f"{x:>6}" for x in BANDS))
    print("mean difference (dB):   " + " ".join(f"{x:+6.1f}" for x in db.mean(axis=0)))
    print("mean |difference| (dB): " + " ".join(f"{x:6.1f}" for x in np.abs(db).mean(axis=0)))
    if '--plot' in sys.argv:
        import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
        out = sys.argv[sys.argv.index('--plot') + 1]
        t = np.arange(n) / 10
        fig, ax = plt.subplots(2, 1, figsize=(10, 6))
        ax[0].plot(t, ra[:n], label='web game'); ax[0].plot(t, rb[:n], label='Godot port', alpha=0.8)
        ax[0].set_ylabel('loudness (dB)'); ax[0].legend(); ax[0].set_xlabel('s')
        ax[1].plot(BANDS, ba.mean(axis=0), 'o-', label='web game'); ax[1].plot(BANDS, bb.mean(axis=0), 'o-', label='Godot port')
        ax[1].set_xscale('log'); ax[1].set_ylabel('level (dB)'); ax[1].set_xlabel('octave band (Hz)'); ax[1].legend()
        fig.suptitle(sys.argv[2].split('/')[-1]); fig.tight_layout(); fig.savefig(out, dpi=80)

main()
