using System;
using System.Collections.Generic;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Sound;

/// <summary>
/// What the chassis's sound reads in one frame, worked out on the game's thread (ChassisTracker reads her state)
/// and handed to the sound's thread: the processor's parameters, the blows, how far you are inside her shut cab,
/// and where she is.
/// </summary>
public sealed class ChassisFrame
{
    public readonly double[] prm = new double[20];
    public readonly List<Blow> blows = new();
    public double inside, x, y, z;
    /// <summary>The tyres' recorded loops: level and rate for each (ChassisSound.ROLLING order).</summary>
    public readonly double[] loopLevel = new double[8], loopRate = new double[8];
}

/// <summary>
/// The sounds of the rest of the truck: the web game's src/audio/chassisSound.ts and its routing in
/// src/audio/truckAudio.ts, node for node. What the chassis model (ChassisTracker) says happened, made by the
/// GroundProcessor, plus her tyres' recorded loops (CONFIG.audio.chassis.rolling); two signals:
///
///   processor [0] AIR ---x gain--+--> panner (ref 4 m) --> cab walls (two low passes) --> cab gain --> effects bus --> master
///   rolling loops (each its gain) -+
///   processor [1] STRUCTURE --> structure gain --> her panner (ref 5 m) --> engine bus --> master
///
/// Outside you hear mostly the air; in her shut cab the air's part is muffled by the walls and the structure's
/// is what you sit on, so it is louder there.
/// </summary>
public sealed class ChassisSound
{
    /// <summary>The tyres' recorded loops, by what each is for (chassisSound.ts ROLLING).</summary>
    public static readonly string[] ROLLING = { "gravel", "earth", "grass", "road", "mud", "mudspin", "slide", "snow" };

    readonly ChassisConfig K;
    readonly SoundConfig A;
    readonly double sr;
    readonly GroundProcessor proc;
    readonly Param[] prm = new Param[20];
    readonly double[] prmNow = new double[20];
    readonly Param structure, cabGain;
    readonly Biquad wall0, wall1;
    readonly Panner airPanner, bodyPanner;
    readonly Listener ears;
    readonly float[] airBuf = new float[WebAudio.Block], strBuf = new float[WebAudio.Block], buf = new float[WebAudio.Block];

    /// <summary>One recorded loop (toolSamples.ts ToolLoop): played round its one piece, started at a random place.</summary>
    sealed class Loop
    {
        public Recording rec; public double at, len, setGain;
        public BufferSource src;
        public readonly Param gain = new(0);
        public double level;
    }
    readonly Loop[] loops = new Loop[8];
    readonly Random rnd;

    /// <summary>
    /// `size`: how big she is against the Ranger (a heavier truck's notes are lower); `heft`: her mass against the
    /// Ranger's (her creaks' size is its cube root, within `creak.size`). `rolling`: the tyres' recordings by use
    /// (with their piece's place), `pieces`: the creaks' and hits' pieces (null: silent joints).
    /// </summary>
    public ChassisSound(ChassisConfig config, SoundConfig sound, double sampleRate, Listener listener, double size, double heft, uint seed,
        IReadOnlyDictionary<string, (Recording rec, double at, double len)> rolling)
    {
        K = config;
        A = sound;
        sr = sampleRate;
        ears = listener;
        rnd = new Random((int)seed);
        double creakSize = Math.Min(K.creak.size[1], Math.Max(K.creak.size[0], Math.Cbrt(heft)));
        proc = new GroundProcessor(K, sr, size, creakSize, seed);
        for (int k = 0; k < prm.Length; k++) prm[k] = new Param(GroundProcessor.Defaults[k]);
        structure = new Param(K.cab.outside * K.gain);
        cabGain = new Param(1);
        wall0 = new Biquad(Biquad.Kind.Lowpass, 20000, 0.6, sr);
        wall1 = new Biquad(Biquad.Kind.Lowpass, 20000, 0.6, sr);
        airPanner = new Panner(4, A.range);
        bodyPanner = new Panner(5, A.range);
        for (int i = 0; i < ROLLING.Length; i++)
            if (rolling != null && rolling.TryGetValue(ROLLING[i], out var r))
                loops[i] = new Loop { rec = r.rec, at = r.at, len = r.len, setGain = K.rolling.gain.TryGetValue(ROLLING[i], out var g) ? g : 1 };
        // (The recordings are here from the start: the processor's own voices for them are turned down at once.)
        if (loops[0] != null) proc.Scale(K.rolling.computed);
    }

    /// <summary>The frame's numbers for the sound's thread, from the tracker's feel (chassisSound.ts update and roll).</summary>
    public static void Fill(ChassisFrame fr, Feel f, ChassisConfig K, double inside, double x, double y, double z)
    {
        var p = fr.prm;
        p[(int)GroundProcessor.P.speed] = f.speed;
        p[(int)GroundProcessor.P.gravel] = f.ground.gravel;
        p[(int)GroundProcessor.P.grass] = f.ground.grass;
        p[(int)GroundProcessor.P.earth] = f.ground.earth;
        p[(int)GroundProcessor.P.tarmac] = f.ground.tarmac;
        p[(int)GroundProcessor.P.slide] = f.slide;
        p[(int)GroundProcessor.P.squelch] = f.squelch;
        p[(int)GroundProcessor.P.rough] = f.rattle;
        p[(int)GroundProcessor.P.scrape] = f.scrape;
        p[(int)GroundProcessor.P.wind] = f.wind;
        p[(int)GroundProcessor.P.leafF] = f.leafF;
        p[(int)GroundProcessor.P.leafR] = f.leafR;
        p[(int)GroundProcessor.P.loadF] = f.loadF;
        p[(int)GroundProcessor.P.loadR] = f.loadR;
        p[(int)GroundProcessor.P.twist] = f.twist;
        p[(int)GroundProcessor.P.wear] = f.wear;
        p[(int)GroundProcessor.P.dryF] = f.dryF;
        p[(int)GroundProcessor.P.dryR] = f.dryR;
        p[(int)GroundProcessor.P.cargo] = f.cargo;
        p[(int)GroundProcessor.P.loose] = f.loose;
        for (int k = 0; k < p.Length; k++) if (!double.IsFinite(p[k])) p[k] = 0;
        fr.blows.Clear();
        fr.blows.AddRange(f.blows);
        fr.inside = inside; fr.x = x; fr.y = y; fr.z = z;
        // Her tyres' recordings: each ground's loop at her share of it, louder and quicker with her speed; the mud's
        // while she rolls through soft ground and spins in it; the slide's while her tyres let go on firm ground.
        var R = K.rolling;
        double v = f.speed;
        double go = Math.Min(1, Math.Pow(v / R.@ref, R.curve));
        double rate = Math.Min(R.rate[1], Math.Max(R.rate[0], Math.Sqrt(v / R.@ref)));
        double sq = f.squelch;
        double firm = 1 - R.soft * sq;
        var g = f.ground;
        const bool snow = false;
        double loose = (g.gravel + g.earth + g.grass) * go * firm;
        void set(int i, double level, double r) { fr.loopLevel[i] = level; fr.loopRate[i] = r; }
        set(0, snow ? 0 : g.gravel * go * firm, rate);
        set(1, snow ? 0 : g.earth * go * firm, rate);
        set(2, snow ? 0 : g.grass * go * firm, rate);
        set(7, snow ? loose : 0, rate);
        set(3, g.tarmac * go * firm, rate);
        set(4, sq * go * (1 - f.slide), rate);
        set(5, sq * f.slide, R.spinRate[0] + (R.spinRate[1] - R.spinRate[0]) * f.slide);
        set(6, f.slide * (1 - sq) * f.on, Math.Min(R.rate[1], Math.Max(R.rate[0], rate)));
    }

    /// <summary>Each frame, at the start of the block about to be made: the numbers set as the web game's `setTo`s.</summary>
    public void Update(ChassisFrame fr)
    {
        var C = K.cab;
        double shut = Math.Clamp(fr.inside, 0, 1);
        wall0.Frequency.SetTarget(20000 * Math.Pow(C.cut / 20000, shut), 0.08, sr);
        wall1.Frequency.SetTarget(20000 * Math.Pow(C.cut / 20000, shut), 0.08, sr);
        cabGain.SetTarget(1 + (C.air - 1) * shut, 0.08, sr);
        structure.SetTarget(K.gain * (C.outside + (C.structure - C.outside) * shut), 0.1, sr);
        airPanner.X.SetTarget(fr.x, 0.02, sr); airPanner.Y.SetTarget(fr.y, 0.02, sr); airPanner.Z.SetTarget(fr.z, 0.02, sr);
        bodyPanner.X.SetTarget(fr.x, 0.02, sr); bodyPanner.Y.SetTarget(fr.y, 0.02, sr); bodyPanner.Z.SetTarget(fr.z, 0.02, sr);
        for (int k = 0; k < prm.Length; k++) prm[k].SetTarget(fr.prm[k], 0.03, sr);
        foreach (var b in fr.blows) proc.Blow(b.kind, Math.Min(1.5, b.mag));
        var R = K.rolling;
        for (int i = 0; i < loops.Length; i++)
        {
            var L = loops[i];
            if (L == null) continue;
            double level = fr.loopLevel[i], rate = fr.loopRate[i], tau = R.tau;
            if (level > 0.001 && L.src == null)
            {
                L.src = new BufferSource(L.rec, sr, true, L.at, L.at + L.len, L.at + rnd.NextDouble() * L.len * 0.9, rate);
            }
            if (L.src == null) continue;
            double want = level * L.setGain;
            if (Math.Abs(want - L.level) > 0.002) L.gain.SetTarget(want, tau / 3, sr);
            L.level = want;
            L.src.PlaybackRate.SetTarget(Math.Max(0.05, rate), tau / 3, sr);
            if (level <= 0.001 && L.gain.Value < 0.002) L.src = null;
        }
    }

    /// <summary>One block of 128 frames, stereo, added into `left` / `right`.</summary>
    public void Render(float[] left, float[] right, int at)
    {
        const int n = WebAudio.Block;
        for (int k = 0; k < prm.Length; k++) prmNow[k] = prm[k].NextBlock();
        proc.Process(prmNow, airBuf, strBuf, n);
        // The air: the processor's and the loops', through her gain.
        for (int i = 0; i < n; i++) airBuf[i] = (float)(airBuf[i] * K.gain);
        foreach (var L in loops)
        {
            if (L == null) continue;
            if (L.src == null) { L.gain.NextBlock(); continue; }
            L.src.Render(buf, n);
            for (int i = 0; i < n; i++) airBuf[i] += (float)(buf[i] * L.gain.Next() * K.gain);
        }
        wall0.Process(airBuf, n);
        wall1.Process(airBuf, n);
        var (al, ar) = airPanner.Gains(ears);
        var (bl, br) = bodyPanner.Gains(ears);
        double effects = 1 * A.master, engine = A.engineBus * A.master;
        for (int i = 0; i < n; i++)
        {
            double a = airBuf[i] * cabGain.Next() * effects;
            double s = strBuf[i] * structure.Next() * engine;
            left[at + i] += (float)(a * al + s * bl);
            right[at + i] += (float)(a * ar + s * br);
        }
    }

    /// <summary>The recorded pieces (creaks.json and the chassis's recordings at this rate), for GroundProcessor.SAMPLES.</summary>
    public static Dictionary<string, GroundProcessor.PieceSet> Pieces(ChassisConfig K, string tableJson, Func<string, Recording> load, double rate)
    {
        var o = new Dictionary<string, GroundProcessor.PieceSet>();
        using var doc = JsonDocument.Parse(tableJson);
        foreach (var (use, id) in K.samples.sets)
        {
            if (id == null || !doc.RootElement.TryGetProperty(id, out var entry)) continue;
            var rec = load(id);
            var ps = entry.GetProperty("pieces");
            int m = ps.GetArrayLength();
            // (At the sound's own rate, as the browser decodes a recording at its context's: the Quest runs at
            // 44.1 kHz, and pieces read sample by sample at 48 kHz there were lower and longer.)
            float[] src = rec.Rate == rate ? rec.Data : Resample(rec.Data, rec.Rate, rate);
            var data = new float[src.Length + 2];
            Array.Copy(src, data, src.Length);
            var set = new GroundProcessor.PieceSet { data = data, at = new int[m], n = new int[m], e = new float[m] };
            int i = 0;
            foreach (var q in ps.EnumerateArray())
            {
                set.at[i] = Math.Max(0, (int)Math.Floor(q.GetProperty("at").GetDouble() * rate + 0.5));
                set.n[i] = Math.Min(src.Length - set.at[i], (int)Math.Floor(q.GetProperty("len").GetDouble() * rate + 0.5));
                set.e[i] = (float)q.GetProperty("e").GetDouble();
                i++;
            }
            o[use] = set;
        }
        return o;
    }

    /// <summary>A recording at another rate (linear between its samples).</summary>
    static float[] Resample(float[] d, double from, double to)
    {
        int n = (int)Math.Floor(d.Length * to / from);
        var o = new float[n];
        double step = from / to;
        for (int i = 0; i < n; i++)
        {
            double p = i * step;
            int k = (int)p;
            float u = (float)(p - k);
            o[i] = k + 1 < d.Length ? d[k] + (d[k + 1] - d[k]) * u : d[Math.Min(k, d.Length - 1)];
        }
        return o;
    }
}
