using System;
using System.Text.Json;

namespace DeadIron.Sound;

/// <summary>
/// HER STEERING HEARD (owner, 11 Dec 2026: "a sound for when you're turning the steering wheel ... quite often it
/// happens when you're stopped, doing a three-point turn"). New in the port: the web game has only a computed
/// squeal from dry kingpins (App.hingeSqueal), not this.
///
/// An old truck's steering has no power assistance: turned standing still, the front tyres are scrubbed round on
/// the ground and the box and linkage groan under it. The sound is a real recording of that (a tractor's wheels
/// turned on concrete, CC0: data/audio/CREDITS.md), played while the wheel turns, never as a canned clip: short
/// overlapping pieces of the recording's turning stretches, chosen at random (so it never repeats or seams), as
/// loud as the wheel is turning fast, loudest standing still (the web's rule for the kingpins: a third as loud
/// rolling, when the tyres roll round instead of scrubbing), a little higher as it turns faster.
/// The numbers are data/sound.json's `steering`.
/// </summary>
public sealed class SteeringSound
{
    public sealed class Settings
    {
        /// <summary>Level at full speed of turning, standing still.</summary>
        public double gain = 2.0;
        /// <summary>How fast the wheel turns (her `steer`, -1 lock to +1 lock, per second) for full level.</summary>
        public double full = 1.2;
        /// <summary>Below this rate of turning, nothing is heard (a hand resting on the wheel).</summary>
        public double from = 0.05;
        /// <summary>Above `rolling` m/s her tyres roll round instead of scrubbing: this share of the level.</summary>
        public double rolling = 2, moving = 0.35;
        /// <summary>Playback rate from slow turning to fast.</summary>
        public double rateSlow = 0.9, rateFast = 1.1;
        /// <summary>Each piece's length (s); a new one starts every half piece.</summary>
        public double grain = 0.24;
        /// <summary>The recording's stretches where the wheels are turning (s).</summary>
        public double[][] pieces = { new[] { 0.15, 1.7 }, new[] { 1.94, 2.41 }, new[] { 3.07, 4.2 }, new[] { 4.3, 4.75 } };
    }

    /// <summary>data/sound.json's `steering`.</summary>
    public static Settings FromJson(string soundJson)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(soundJson);
        return doc.RootElement.GetProperty("steering").Deserialize<Settings>(new System.Text.Json.JsonSerializerOptions { IncludeFields = true });
    }

    readonly Settings S;
    readonly Recording rec;
    readonly double sr;
    readonly Random rnd;
    readonly Param gain = new(0), rate = new(1);
    double lastSteer = double.NaN, lastTime = double.NaN, turning;
    // Two pieces sounding at once (each starts as the other is half through): place in the recording, age in samples.
    readonly double[] at = new double[2];
    readonly int[] age = new int[2];
    int len, next;
    double[] win;

    public SteeringSound(Settings s, Recording recording, double sampleRate, int seed = 2)
    {
        S = s;
        rec = recording;
        sr = sampleRate;
        rnd = new Random(seed);
        len = Math.Max(64, (int)(S.grain * sr));
        win = new double[len];
        for (int i = 0; i < len; i++) win[i] = Math.Sin(Math.PI * i / len) * Math.Sin(Math.PI * i / len);
        age[0] = age[1] = len;
    }

    /// <summary>Each frame: her wheel (`steer`), her speed, and the model's time (turning is read only as the model moves on).</summary>
    public void Update(double steer, double speed, double time)
    {
        if (time != lastTime)
        {
            double span = double.IsNaN(lastTime) ? 0 : time - lastTime;
            turning = span > 0 && span < 0.5 ? Math.Abs(steer - lastSteer) / span : 0;
            lastSteer = steer;
            lastTime = time;
        }
        double level = Math.Clamp((turning - S.from) / (S.full - S.from), 0, 1);
        if (Math.Abs(speed) > S.rolling) level *= S.moving;
        gain.SetTarget(S.gain * level, level > 0 ? 0.04 : 0.08, sr);
        rate.SetTarget(S.rateSlow + (S.rateFast - S.rateSlow) * Math.Clamp(turning / S.full, 0, 1), 0.1, sr);
    }

    /// <summary>A new piece from somewhere in the turning stretches, fitting whole.</summary>
    double Start(double r)
    {
        double need = len * r / sr + 0.01;
        for (int k = 0; k < 8; k++)
        {
            var p = S.pieces[rnd.Next(S.pieces.Length)];
            if (p[1] - p[0] > need) return (p[0] + rnd.NextDouble() * (p[1] - p[0] - need)) * rec.Rate;
        }
        return S.pieces[0][0] * rec.Rate;
    }

    /// <summary>One block added into `into` (mono, before her panner). Nothing is done while it is silent.</summary>
    public void Render(float[] into, int n)
    {
        if (gain.Value < 1e-4 && gain.Target < 1e-4) { gain.NextBlock(); rate.NextBlock(); age[0] = age[1] = len; next = 0; return; }
        double r = rate.NextBlock();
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
                double f = at[v] - k;
                if (k + 1 < d.Length) y += (d[k] + f * (d[k + 1] - d[k])) * win[age[v]];
                at[v] += step;
                age[v]++;
            }
            into[i] += (float)(y * gain.Next());
        }
    }
}
