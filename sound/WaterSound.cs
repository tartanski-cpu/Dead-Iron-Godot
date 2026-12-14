using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DeadIron.Sound;

/// <summary>
/// THE WATER HEARD (owner, 14 Dec 2026: the water "looks okay, but there's no sounds associated with it").
/// New in the port: the web game's wash is a hiss of noise through a band filter (truckAudio.ts `water`,
/// `plunge`), and the owner has turned down sounds made that way ("too synthetic", "white noise"); so here
/// everything is a real recording (the USC library, CC0, as her engine: data/audio/CREDITS.md), played from
/// the model's state, never as a canned clip:
///   - WASH: water slopping round her wheels as she wades. As loud as the web's `swash` (each wet wheel's
///     depth times how fast it goes through, summed; App.markGround), the web's 1.2 and its gentle waver.
///   - BOW: her bow wave's rush, rising over the wash as she goes faster (by her bow wave's height,
///     scripts/WaterSpray.cs, and her speed).
///   - SPLASH: a wheel running into water fast (the web's `plunge`): one of the recorded splashes,
///     as loud as the plunge was hard.
///   - THE WATER NEAR YOU: a river running (by its current) or still water lapping, placed at the nearest
///     water's edge and fading with distance, so a river is heard before it is seen.
/// Each loop is played as short overlapping pieces from random places in its recording (as
/// SteeringSound), so it never repeats or seams. Numbers: data/sound.json `water`.
/// </summary>
public sealed class WaterSound
{
    public sealed class Settings
    {
        public double wash = 1.8, bow = 2.0, splash = 2.0, river = 0.5, lap = 0.35;
        /// <summary>The web's swash for full wash (it plays `min(1, swash * 1.2)`).</summary>
        public double washFull = 0.83;
        /// <summary>Her speed (m/s) from which the bow wave's rush comes in, and at which it is full.</summary>
        public double bowFrom = 1.2, bowFull = 4.5;
        /// <summary>Playback rate of the wash and bow from slow to fast.</summary>
        public double rateSlow = 0.85, rateFast = 1.15;
        /// <summary>Each piece's length (s).</summary>
        public double grain = 0.5;
        /// <summary>The water near you: heard within `near` m of its edge, a river's level by its current (m/s) up to `current`.</summary>
        public double near = 60, current = 1.5;
    }

    public static Settings FromJson(string soundJson)
    {
        using var doc = JsonDocument.Parse(soundJson);
        return doc.RootElement.TryGetProperty("water", out var w)
            ? w.Deserialize<Settings>(new JsonSerializerOptions { IncludeFields = true })
            : new Settings();
    }

    /// <summary>What the game says once a frame (read by the sound's thread at its next block).</summary>
    public sealed class Frame
    {
        /// <summary>Her place (the wash and splashes come from there), the web's swash and plunge, her bow wave's height and speed.</summary>
        public double x, y, z, swash, plunge, bow, speed;
        /// <summary>The nearest water's edge (place), its distance and current; dist &lt; 0: none near.</summary>
        public double wx, wy, wz, wdist = -1, wcurrent;
    }

    /// <summary>A loop played as overlapping pieces (two at once, each starting as the other is half through).</summary>
    sealed class Grains
    {
        readonly Recording rec;
        readonly double[][] pieces;
        readonly double sr;
        readonly Random rnd;
        readonly int len;
        readonly double[] win, at = new double[2];
        readonly int[] age = new int[2];
        int next;
        public readonly Param Gain = new(0), Rate = new(1);

        public Grains(Recording r, double[][] p, double grain, double sampleRate, int seed)
        {
            rec = r; pieces = p; sr = sampleRate; rnd = new Random(seed);
            len = Math.Max(64, (int)(grain * sr));
            win = new double[len];
            for (int i = 0; i < len; i++) win[i] = Math.Sin(Math.PI * i / len);
            age[0] = age[1] = len;
        }

        double Start(double r)
        {
            double need = len * r / sr + 0.01;
            var p = pieces[rnd.Next(pieces.Length)];
            if (p[1] - p[0] <= need) return p[0] * rec.Rate;
            return (p[0] + rnd.NextDouble() * (p[1] - p[0] - need)) * rec.Rate;
        }

        /// <summary>One block into `into` (mono). Nothing done while silent.</summary>
        public void Render(float[] into, int n)
        {
            if (Gain.Value < 1e-4 && Gain.Target < 1e-4) { Gain.NextBlock(); Rate.NextBlock(); age[0] = age[1] = len; next = 0; return; }
            double r = Rate.NextBlock();
            double step = r * rec.Rate / sr;
            var d = rec.Data;
            for (int i = 0; i < n; i++)
            {
                if (next <= 0)
                {
                    int v = age[0] >= age[1] ? 0 : 1;
                    at[v] = Start(r);
                    age[v] = 0;
                    next = len / 2;
                }
                next--;
                double y = 0;
                for (int v = 0; v < 2; v++)
                {
                    if (age[v] >= len) continue;
                    int k = (int)at[v];
                    if (k + 1 < d.Length) y += (d[k] + (at[v] - k) * (d[k + 1] - d[k])) * win[age[v]];
                    at[v] += step;
                    age[v]++;
                }
                into[i] += (float)(y * Gain.Next());
            }
        }
    }

    readonly Settings S;
    readonly double sr;
    readonly Listener ears;
    readonly Grains wash, bow, river, lap;
    readonly Recording splashRec;
    readonly double[][] splashes;
    readonly Random rnd = new(7);
    // The splash playing (one at a time is enough: a second wheel's plunge starts a new one).
    double splashAt = -1, splashEnd, splashGain;
    readonly Panner herPan = new(4, 200), waterPan = new(4, 200);
    readonly float[] her = new float[WebAudio.Block], near = new float[WebAudio.Block];
    double lastPlunge;

    /// <summary>`recs`: wash, bow, river, lap, splash (data/audio/water/*.pcm16); `pieces`: data/audio/water/water.json.</summary>
    public WaterSound(Settings s, Func<string, Recording> load, string piecesJson, double sampleRate, Listener listener)
    {
        S = s;
        sr = sampleRate;
        ears = listener;
        using var doc = JsonDocument.Parse(piecesJson);
        double[][] P(string id)
        {
            var list = new List<double[]>();
            foreach (var p in doc.RootElement.GetProperty(id).GetProperty("pieces").EnumerateArray()) list.Add(new[] { p[0].GetDouble(), p[1].GetDouble() });
            return list.ToArray();
        }
        wash = new Grains(load("wash"), P("wash"), S.grain, sr, 11);
        bow = new Grains(load("bow"), P("bow"), S.grain, sr, 12);
        river = new Grains(load("river"), P("river"), S.grain, sr, 13);
        lap = new Grains(load("lap"), P("lap"), S.grain, sr, 14);
        splashRec = load("splash");
        splashes = P("splash");
    }

    /// <summary>The newest frame from the game (called on the sound's thread, at the start of a block).</summary>
    public void Update(Frame f)
    {
        herPan.X.SetTarget(f.x, 0.02, sr); herPan.Y.SetTarget(f.y, 0.02, sr); herPan.Z.SetTarget(f.z, 0.02, sr);
        double w = Math.Min(1, f.swash / S.washFull);
        double v = Math.Abs(f.speed);
        double going = Math.Clamp((v - S.bowFrom) / (S.bowFull - S.bowFrom), 0, 1);
        // (The bow's rush needs a bow wave: as tall as hers against a knee-high one.)
        double rush = going * Math.Clamp(f.bow / 0.3, 0, 1) * Math.Max(w, 0.3 * Math.Clamp(f.bow / 0.3, 0, 1));
        wash.Gain.SetTarget(S.wash * w * (1 - 0.5 * going), w > 0 ? 0.06 : 0.25, sr);
        bow.Gain.SetTarget(S.bow * rush, rush > 0 ? 0.08 : 0.3, sr);
        double rate = S.rateSlow + (S.rateFast - S.rateSlow) * Math.Clamp(v / S.bowFull, 0, 1);
        wash.Rate.SetTarget(rate, 0.2, sr);
        bow.Rate.SetTarget(rate, 0.2, sr);
        if (f.plunge > 0 && f.plunge != lastPlunge)
        {
            var p = splashes[rnd.Next(splashes.Length)];
            splashAt = p[0] * splashRec.Rate;
            splashEnd = p[1] * splashRec.Rate;
            splashGain = S.splash * Math.Min(1, f.plunge);
        }
        lastPlunge = f.plunge;
        if (f.wdist >= 0 && f.wdist < S.near)
        {
            waterPan.X.SetTarget(f.wx, 0.3, sr); waterPan.Y.SetTarget(f.wy, 0.3, sr); waterPan.Z.SetTarget(f.wz, 0.3, sr);
            double flow = Math.Clamp(f.wcurrent / S.current, 0, 1);
            // (Fades out over its last third of `near`, on top of the panner's own fall with distance.)
            double edge = Math.Clamp((S.near - f.wdist) / (S.near / 3), 0, 1);
            river.Gain.SetTarget(S.river * flow * edge, 0.5, sr);
            lap.Gain.SetTarget(S.lap * (1 - flow) * edge, 0.5, sr);
        }
        else
        {
            river.Gain.SetTarget(0, 0.5, sr);
            lap.Gain.SetTarget(0, 0.5, sr);
        }
    }

    /// <summary>One block added into the stereo pair.</summary>
    public void Render(float[] L, float[] R)
    {
        int n = WebAudio.Block;
        Array.Clear(her); Array.Clear(near);
        wash.Render(her, n);
        bow.Render(her, n);
        if (splashAt >= 0)
        {
            var d = splashRec.Data;
            for (int i = 0; i < n && splashAt < splashEnd; i++)
            {
                int k = (int)splashAt;
                if (k + 1 < d.Length) her[i] += (float)(d[k] * splashGain);
                splashAt += splashRec.Rate / sr;
            }
            if (splashAt >= splashEnd) splashAt = -1;
        }
        river.Render(near, n);
        lap.Render(near, n);
        var (hl, hr) = herPan.Gains(ears);
        var (wl, wr) = waterPan.Gains(ears);
        for (int i = 0; i < n; i++)
        {
            L[i] += (float)(her[i] * hl + near[i] * wl);
            R[i] += (float)(her[i] * hr + near[i] * wr);
        }
    }
}
