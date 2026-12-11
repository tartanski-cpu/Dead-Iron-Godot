using System;
using System.Collections.Generic;

namespace DeadIron.Sound;

/// <summary>
/// THE GROUND UNDER HER AND THE REST OF THE TRUCK, computed sample by sample from what physically makes each noise:
/// the web game's src/audio/groundProcessor.js (its AudioWorkletProcessor 'truck-ground'), line for line. Its
/// header says what is modelled and why (stones as dry crunches, the tread's lugs on the carcass, rumble,
/// sliding, the mud's suck, blows into the notes that ring, the joints' stick-slip friction playing recorded
/// creaks, the recorded hits, rattles, her belly scraping, the wind). The same numbers, the same xorshift noise,
/// the same order of draws. Numbers are doubles as JavaScript's; the two outputs are written as floats as the
/// worklet's are.
///
/// Two outputs: [0] what goes through the AIR (muffled in a shut cab) and [1] what comes through her STRUCTURE.
/// `Process` makes one block from the parameters as they stand at its start (k-rate), as the worklet does.
/// </summary>
public sealed class GroundProcessor
{
    /// <summary>The parameters, by index (the worklet's parameterDescriptors, in order), with their defaults.</summary>
    public enum P { speed, gravel, grass, earth, tarmac, slide, squelch, rough, scrape, wind, leafF, leafR, twist, wear, dryF, dryR, loadF, loadR, cargo, loose }
    public static readonly double[] Defaults = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.5, 1, 1, 1, 1, 0, 0 };
    static readonly (double lo, double hi)[] Ranges =
    {
        (0, 60), (0, 1), (0, 1), (0, 1), (0, 1), (0, 1), (0, 1), (0, 1), (0, 1), (0, 1), (-3, 3), (-3, 3), (-3, 3), (0, 1), (0, 1), (0, 1), (0, 3), (0, 3), (0, 1), (0, 1),
    };
    const int NP = 20;

    /// <summary>One set of recorded pieces: the recording at this rate (2 samples' pad), each piece's first sample, length, strength.</summary>
    public sealed class PieceSet { public float[] data; public int[] at, n; public float[] e; }
    /// <summary>The recorded pieces by what each set is for (shared by every truck, as the worklet's scope is).</summary>
    public static Dictionary<string, PieceSet> SAMPLES;

    readonly double sr;
    uint seed;
    // How loud each thing is (CONFIG.audio.chassis.levels), and as first given.
    double gStones, gTread, gRumble, gSlide, gSquelch, gBlows, gCreak, gFrame, gRattle, gScrape, gWind;
    readonly Dictionary<string, double> g0 = new();
    readonly double lug, size;

    sealed class Grain { public double lo, ratio, d, e, y1, y2, c, r2, b; }
    sealed class Dry { public double e, d, lp, lk = 0.5, hs, hk; }
    sealed class Band { public double y1, y2, c, r2, b; }
    sealed class Mode { public double c, r2, k, y1, y2, take = 1; }
    sealed class Burst { public Dry v; public int n; public double next, gap, grow, amp, fall, tau0, tau1, bright0, bright1; }
    sealed class Suck { public double e, a, rise, d = 1, fc, fd = 1, lo, b; }
    sealed class Pulse { public int n, N; public double amp, body, steel, tin; }
    sealed class Later { public int at; public double mag; }
    sealed class Creak { public int left; public double gap, drift, next, amp; }
    sealed class Joint
    {
        public P param; public P? load; public bool frame; public double gain, w0, w2, damp, zeta2, xs, vs, play, z;
        public double k1, k2, p1, p2, x, y, heal = 1, healTo = 1, pos, v, vT, r = 0.9, rT = 0.9, hold, holdT, w2T, rough, live, amp;
        public bool stuck = true;
        public int slips;
        public string set; public double count, rate, level, rest; public Voice voice;
    }
    sealed class Voice { public bool on; public float[] d; public double pos, end, step = 1, gain, g, wait, fade, fadeK, air = 1, str = 0.5; public Joint joint; }

    readonly Grain ping;
    readonly Dry gravelV, gritV, knockV, earthV, grassV, raspV;
    readonly List<Burst> bursts = new();
    readonly Suck suck = new();
    double churn;
    readonly Mode[] carcass;
    double lugA, lugB = 0.37;
    readonly Band sizzle = new(), howl = new(), scrub = new();
    double howlHz = 820, howlTo = 820;
    int howlN;
    double r1, r2, w1, w2;
    readonly Mode[] body, steel, tin, spring;
    readonly List<Pulse> pulses = new();
    readonly List<Later> later = new();
    double live;
    readonly List<Creak> creaks = new();
    readonly ChassisConfig.CreakDef C;
    readonly double creakSize;
    readonly Joint[] joints;
    readonly ChassisConfig.SamplesDef PS;
    readonly ChassisConfig.LooseDef L;
    double looseWait;
    readonly double relK;
    readonly Voice[] voices = new Voice[12];
    readonly Dictionary<string, int> lastPiece = new();
    double cLive, vAir, vStr;
    readonly double[] s = new double[NP];
    public bool Ended;

    public GroundProcessor(ChassisConfig K, double sampleRate, double size, double creakSizeIn, uint seedIn)
    {
        sr = sampleRate;
        seed = seedIn != 0 ? seedIn : 22222;
        double lv(string name, double d) => K.levels != null && K.levels.TryGetValue(name, out var v) ? v : d;
        gStones = lv("stones", 1); gTread = lv("tread", 1); gRumble = lv("rumble", 1); gSlide = lv("slide", 1); gSquelch = lv("squelch", 1); gBlows = lv("blows", 1);
        gCreak = lv("creak", 1); gFrame = lv("frame", 1); gRattle = lv("rattle", 1); gScrape = lv("scrape", 1); gWind = lv("wind", 1);
        foreach (var (k, v) in new[] { ("stones", gStones), ("tread", gTread), ("rumble", gRumble), ("slide", gSlide), ("squelch", gSquelch), ("blows", gBlows), ("creak", gCreak), ("frame", gFrame), ("rattle", gRattle), ("scrape", gScrape), ("wind", gWind) }) g0[k] = v;
        lug = K.lug > 0 ? K.lug : 0.09;
        this.size = size > 0 ? size : 1;
        Grain grain(double lo, double hi, double ring) => new() { lo = lo, ratio = hi / lo, d = Math.Exp(-1 / (ring * sr)) };
        ping = grain(1500, 4200, 0.02);
        Tune(ping);
        Dry dry(double hp) => new() { hk = 1 - Math.Exp(-2 * Math.PI * hp / sr) };
        gravelV = dry(320); gritV = dry(1400); knockV = dry(90); earthV = dry(110); grassV = dry(1200); raspV = dry(400);
        carcass = new[] { MakeMode(92 / this.size, 0.05, 1), MakeMode(205 / this.size, 0.035, 0.6) };
        SetBand(sizzle, 1150, 900);
        SetBand(scrub, 1700, 1500);
        body = Modes(new[,] { { 31, 0.34, 1 }, { 47, 0.3, 0.9 }, { 71, 0.27, 0.75 }, { 104, 0.22, 0.6 }, { 152, 0.17, 0.45 }, { 228, 0.13, 0.32 }, { 352, 0.1, 0.2 }, { 540, 0.07, 0.12 } }, this.size);
        steel = Modes(new[,] { { 430, 0.13, 1 }, { 690, 0.11, 0.9 }, { 1090, 0.09, 0.8 }, { 1620, 0.075, 0.6 }, { 2380, 0.055, 0.45 }, { 3450, 0.04, 0.3 } }, Math.Sqrt(this.size));
        tin = Modes(new[,] { { 190, 0.14, 1 }, { 305, 0.12, 0.8 }, { 470, 0.09, 0.7 }, { 820, 0.07, 0.5 }, { 1310, 0.05, 0.35 } }, 1);
        spring = new[] { MakeMode(410, 0.03, 1), MakeMode(930, 0.022, 0.7), MakeMode(1480, 0.018, 0.5) };
        C = K.creak;
        creakSize = creakSizeIn > 0 ? creakSizeIn : 1;
        // (Their makings are dealt from a stream of their own, so the rest of her sounds as it did before they came.)
        uint kept = seed;
        seed = (kept ^ 0x9e3779b9u) != 0 ? kept ^ 0x9e3779b9u : 1;
        joints = new[]
        {
            MakeJoint(C.leaf, creakSize, P.leafF, P.loadF, false), MakeJoint(C.shackle, creakSize, P.leafF, P.loadF, false),
            MakeJoint(C.leaf, creakSize, P.leafR, P.loadR, false), MakeJoint(C.shackle, creakSize, P.leafR, P.loadR, false),
            MakeJoint(C.mount, creakSize, P.twist, null, true), MakeJoint(C.cab, creakSize, P.twist, null, true),
        };
        seed = kept;
        PS = K.samples;
        L = PS.loose;
        var sets = new[] { "leaf", "shackle", "leaf", "shackle", "frame", "frame" };
        for (int i = 0; i < joints.Length; i++) joints[i].set = sets[i];
        relK = 1 - Math.Exp(-1 / (PS.release * sr));
        for (int i = 0; i < voices.Length; i++) voices[i] = new Voice();
        Array.Copy(new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.5, 1, 1, 1, 1, 0, 0 }, s, NP);
    }

    Mode[] Modes(double[,] list, double div)
    {
        var o = new Mode[list.GetLength(0)];
        for (int i = 0; i < o.Length; i++) o[i] = MakeMode(list[i, 0] / div, list[i, 1], list[i, 2]);
        return o;
    }

    /// <summary>The recordings of the tyres have loaded: the computed voices they stand in for go down to `scale` of their own.</summary>
    public void Scale(Dictionary<string, double> scale)
    {
        foreach (var (k, v) in scale)
        {
            if (!g0.TryGetValue(k, out var b)) continue;
            double x = b * v;
            switch (k)
            {
                case "stones": gStones = x; break; case "tread": gTread = x; break; case "rumble": gRumble = x; break; case "slide": gSlide = x; break;
                case "squelch": gSquelch = x; break; case "blows": gBlows = x; break; case "creak": gCreak = x; break; case "frame": gFrame = x; break;
                case "rattle": gRattle = x; break; case "scrape": gScrape = x; break; case "wind": gWind = x; break;
            }
        }
    }

    Joint MakeJoint(ChassisConfig.JointDef c, double cs, P param, P? load, bool frame)
    {
        double w0 = 2 * Math.PI * (c.hz / Math.Pow(cs, 0.75)) * (0.85 + 0.3 * Rnd()) / sr;
        var j = new Joint { param = param, load = load, frame = frame, gain = c.gain, w0 = w0, w2 = w0 * w0, damp = 2 * c.damp * w0, zeta2 = 2 * c.damp };
        j.xs = c.slip * 0.001 * cs * (0.8 + 0.4 * Rnd());
        j.vs = c.stribeck / sr;
        j.play = c.play * 0.001 * cs * (0.7 + 0.6 * Rnd());
        j.k1 = 35 + 50 * Rnd(); j.k2 = 90 + 80 * Rnd(); j.p1 = 6.28 * Rnd(); j.p2 = 6.28 * Rnd();
        j.w2T = w0 * w0;
        return j;
    }

    /// <summary>A random number 0..1 (xorshift: the audio thread's own, so two trucks do not crunch in step).</summary>
    double Rnd() { uint x = seed; x ^= x << 13; x ^= x >> 17; x ^= x << 5; seed = x; return x / 4294967296.0; }

    Mode MakeMode(double hz, double t60, double share)
    {
        double w = 2 * Math.PI * Math.Min(hz, sr * 0.45) / sr, r = Math.Exp(-6.91 / (t60 * sr));
        return new Mode { c = 2 * r * Math.Cos(w), r2 = r * r, k = Math.Sin(w) * share };
    }
    void SetBand(Band f, double hz, double wide) { double r = Math.Exp(-Math.PI * wide / sr); f.c = 2 * r * Math.Cos(2 * Math.PI * hz / sr); f.r2 = r * r; f.b = (1 - r) * 1.5; }
    void SetBand(Grain f, double hz, double wide) { double r = Math.Exp(-Math.PI * wide / sr); f.c = 2 * r * Math.Cos(2 * Math.PI * hz / sr); f.r2 = r * r; f.b = (1 - r) * 1.5; }
    void Tune(Grain v) { double hz = v.lo * Math.Pow(v.ratio, Rnd()); SetBand(v, hz, hz * 0.3); v.b = 1 - Math.Sqrt(v.r2); }

    /// <summary>A blow: a push of `mag` (0..1.5) lasting the contact time of what was struck, into what it rings.</summary>
    public void Blow(BlowKind kind, double mag)
    {
        double G = gBlows;
        void push(double ms, double amp, double bd, double st, double tn)
        {
            int N = Math.Max(8, (int)Math.Floor(ms * (0.7 + 0.7 * Rnd()) * 0.001 * sr + 0.5));
            if (pulses.Count < 8) pulses.Add(new Pulse { N = N, amp = amp * G * 0.013 / N, body = bd, steel = st, tin = tn });
            for (int j = 0; j < body.Length; j++) body[j].take = (0.35 + 1.1 * Rnd()) * (j > 0 && Rnd() < 0.4 ? -1 : 1);
            foreach (var m in steel) m.take = 0.3 + 1.4 * Rnd();
            foreach (var m in tin) m.take = 0.3 + 1.4 * Rnd();
            live = sr * 1.2;
        }
        void settle(int count, double mag2) { for (int i = 0; i < count && later.Count < 12; i++) later.Add(new Later { at = (int)Math.Floor((0.03 + 0.2 * Rnd() * Rnd()) * sr + 0.5), mag = mag2 * (0.3 + 0.7 * Rnd()) }); }
        int round(double x) => (int)Math.Floor(x + 0.5);
        switch (kind)
        {
            case BlowKind.bump: push(14, 60 * mag, 1, 0.05, 0.25); push(3, 9 * mag, 0.2, 0.5, 0.3); settle(round(2 * mag), 0.25 * mag); Hit(mag); break;
            case BlowKind.landing: push(22, 75 * mag, 1, 0.04, 0.3); push(4, 12 * mag, 0.2, 0.7, 0.5); settle(1 + round(3 * mag), 0.4 * mag); Hit(mag); break;
            case BlowKind.knock: push(5, 13 * mag, 0.6, 0.35, 0.2); push(1.2, 9 * mag, 0, 0.6, 0.15); break;
            case BlowKind.topout: push(1.5, 12 * mag, 0.1, 1, 0.2); push(8, 9 * mag, 0.5, 0, 0.1); break;
            case BlowKind.lash: push(6, 12 * mag, 0.7, 0.25, 0.05); push(1, 5 * mag, 0, 0.8, 0); break;
            case BlowKind.settle: push(1.5 + 2 * Rnd(), 6 * mag, 0.05, Rnd(), Rnd()); break;
            case BlowKind.groan:
                if (creaks.Count < 2)
                {
                    double rate = 55 + 90 * Rnd();
                    creaks.Add(new Creak { left = round((0.16 + 0.3 * mag) * sr), gap = sr / rate, drift = 1 + (Rnd() - 0.5) * 0.00006, amp = 0.035 * (0.4 + mag) * gCreak });
                    foreach (var m in spring) { double hz = 300 + 1300 * Rnd(); double w = 2 * Math.PI * hz / sr, r = Math.Exp(-6.91 / ((0.012 + 0.03 * Rnd()) * sr)); m.c = 2 * r * Math.Cos(w); m.r2 = r * r; m.k = Math.Sin(w); }
                    live = Math.Max(live, sr * 0.8);
                }
                break;
        }
    }

    /// <summary>A hard blow's recorded layers: the bang, her rattle, a loose part's slam, her load. Over the computed thud.</summary>
    void Hit(double mag)
    {
        var H = PS.hit;
        var G = PS.gain;
        double k(double from) => Math.Min(1, Math.Max(0, (mag - from) / (H.full - from)));
        if (mag >= H.bang) { double u = k(H.bang); Sound("bang", u, G["bang"] * gBlows * (0.25 + 0.75 * Math.Pow(u, 0.7)), 0.006 * sr, 0, 1, 0.6, null); }
        if (mag >= H.rattle) { double u = k(H.rattle); Sound("rattle", u, G["rattle"] * gBlows * (0.3 + 0.7 * u) * (0.5 + 0.5 * s[(int)P.wear]), 0.035 * sr, (H.ring[0] + (H.ring[1] - H.ring[0]) * u) * sr, 1, 0.5, null); }
        if (mag >= H.bang && s[(int)P.loose] > 0.01) { double u = k(H.bang); Sound("bang", u, L.bang * gBlows * Math.Sqrt(s[(int)P.loose]) * (0.3 + 0.7 * u), (0.01 + 0.03 * Rnd()) * sr, 0, 1, 0.5, null); }
        if (mag >= H.load && s[(int)P.cargo] > 0.5) { double u = k(H.load); Sound("load", u, G["load"] * gBlows * (0.3 + 0.7 * u), 0.05 * sr, (0.3 + 0.3 * u) * sr, 1, 0.4, null); }
    }

    /// <summary>Starts a piece of `set` near strength `e` (see the web's `sound`). Null if the set is not here or every voice is busy.</summary>
    Voice Sound(string set, double e, double gain, double wait, double len, double air, double str, Joint joint)
    {
        if (SAMPLES == null || !SAMPLES.TryGetValue(set, out var S) || S.n.Length == 0) return null;
        Voice v = null;
        foreach (var x in voices) if (!x.on) { v = x; break; }
        if (v == null) return null;
        int n = S.n.Length;
        int last = lastPiece.TryGetValue(set, out var lp) ? lp : -1;
        int best = 0;
        double score = 9;
        for (int i = 0; i < n; i++)
        {
            if (i == last && n > 1) continue;
            double sc = Math.Abs(S.e[i] - e) + 0.3 * Rnd();
            if (sc < score) { score = sc; best = i; }
        }
        lastPiece[set] = best;
        v.on = true; v.d = S.data; v.pos = S.at[best]; v.end = S.at[best] + S.n[best];
        v.step = (1 / creakSize) * (1 + PS.spread * (Rnd() * 2 - 1));
        v.gain = gain; v.g = joint != null ? 0 : gain; v.wait = (int)wait; v.air = air; v.str = str; v.joint = joint;
        v.fade = len > 0 ? len : 0; v.fadeK = 1;
        return v;
    }

    /// <summary>A part on her not bolted down: pieces of her rattle's recording (the port has no bolts out yet: silent).</summary>
    void LooseBlock(int N)
    {
        if (looseWait > 0) looseWait -= N;
        if (s[(int)P.loose] < 0.01 || looseWait > 0) return;
        double v = s[(int)P.speed], rough = s[(int)P.rough], loose = s[(int)P.loose], shake = Math.Min(1, rough * 3);
        double rate = loose * (L.rough * rough + L.speed * Math.Min(1, v / 10)) * (v > 0.3 || rough > 0.02 ? 1 : 0);
        if (rate <= 0 || Rnd() >= rate * N / sr) return;
        double u = Math.Min(1, 0.25 + 0.75 * shake) * (0.5 + 0.5 * Rnd());
        double len = (L.len[0] + (L.len[1] - L.len[0]) * Rnd() * shake) * sr;
        if (Sound("rattle", u, L.gain * gRattle * (0.35 + 0.65 * u) * (0.5 + 0.5 * Math.Sqrt(loose)), Rnd() * N, len, 1, 0.6, null) != null) looseWait = L.gap * sr * (0.6 + 0.8 * Rnd());
    }

    void VoiceSample()
    {
        double a = 0, b = 0;
        foreach (var v in voices)
        {
            if (!v.on) continue;
            if (v.wait > 0) { v.wait--; continue; }
            if (v.joint != null) v.g += (v.gain * v.joint.level - v.g) * relK;
            if (v.fade > 0) { v.fade--; if (v.fade < 0.2 * sr) v.fadeK *= 0.9995; }
            int i = (int)v.pos;
            double f = v.pos - i;
            var d = v.d;
            double x = (d[i] + (d[i + 1] - d[i]) * f) * v.g * v.fadeK;
            a += x * v.air; b += x * v.str;
            v.pos += v.step;
            if (v.pos >= v.end - 1 || (v.joint != null && v.g < 1e-4 && v.joint.level <= 0) || (v.fade == 0 && v.fadeK < 1))
            {
                v.on = false;
                if (v.joint != null && v.joint.voice == v) v.joint.voice = null;
                v.joint = null;
            }
        }
        vAir = a; vStr = b;
    }

    /// <summary>One block: `prm` the parameters at its start (by `P`), into `air` and `str` (overwritten).</summary>
    public void Process(double[] prm, float[] air, float[] str, int N)
    {
        if (Ended) { Array.Clear(air, 0, N); Array.Clear(str, 0, N); return; }
        // The frame's numbers, eased (a frame is long beside a sample).
        for (int k = 0; k < NP; k++) { double p = Math.Clamp(prm[k], Ranges[k].lo, Ranges[k].hi); s[k] += (p - s[k]) * 0.25; }
        double v = s[(int)P.speed];
        double sGravel = s[(int)P.gravel], sGrass = s[(int)P.grass], sEarth = s[(int)P.earth], sTarmac = s[(int)P.tarmac];
        double sl = s[(int)P.slide], sSquelch = s[(int)P.squelch], sRough = s[(int)P.rough], sScrape = s[(int)P.scrape], sWind = s[(int)P.wind];
        bool quiet = v < 0.08 && sl < 0.01 && sScrape < 0.005 && sWind < 0.003;
        bool creaking = CreakBlock();
        LooseBlock(N);
        bool voicing = false;
        foreach (var x in voices) if (x.on) { voicing = true; break; }
        if (quiet && !creaking && !voicing && live <= 0 && later.Count == 0 && creaks.Count == 0)
        {
            Array.Clear(air, 0, N); Array.Clear(str, 0, N);
            return;
        }
        double go = Math.Max(v, sl * 6);
        double loud = Math.Pow(Math.Min(1, go / 12), 0.35);
        double perS = 1 / sr;
        double gv = sGravel * gStones, er = sEarth * gStones, gs = sGrass * gStones;
        double pCrunch = gv > 0.001 ? Math.Min(240, 3 + 13 * go + 90 * sl) * perS : 0, aCrunch = 0.3 * gv * loud * (1 + 0.9 * sl * gSlide);
        double pGrit = gv > 0.001 ? Math.Min(1400, 70 * go + 250 * sl) * perS : 0, aGrit = 0.05 * gv * loud;
        double pKnock = gv > 0.001 ? Math.Min(40, 1 + 1.6 * go + 14 * sl) * perS : 0, aKnock = 0.08 * gv * loud * (1 + sl * gSlide);
        double pPing = gv * sl > 0.02 ? 26 * sl * perS : 0, aPing = 0.1 * gv * gSlide;
        double pClod = er > 0.001 || gs * sl > 0.01 ? Math.Min(120, 1.5 + 6 * go * er + 50 * sl) * perS : 0, aClod = 0.2 * (er + gs * sl) * loud * (1 + sl * gSlide) * (1 - 0.8 * sSquelch);
        double pBlade = gs > 0.001 ? Math.Min(1500, 140 * go) * perS : 0, aBlade = 0.03 * gs * loud;
        double pRasp = sScrape > 0.005 ? (40 + 400 * sScrape) * perS : 0, aRasp = sScrape * 0.05 * gScrape;
        double pSuck = sSquelch > 0.01 ? Math.Min(9, 0.6 + 1.6 * go) * sSquelch * perS : 0, aSuck = 0.05 * sSquelch * gSquelch;
        double pSpat = sSquelch * sl > 0.01 ? 30 * sSquelch * sl * perS : 0;
        double churnStep = sSquelch * sl > 0.01 ? (sl * 6) / lug / sr : 0, aChurn = 0.035 * sSquelch * sl * gSquelch;
        double lugStep = v / lug / sr;
        double hard = (sTarmac + 0.3 * sGravel + 0.25 * sEarth + 0.1 * sGrass) * gTread;
        double lugAmp = hard * Math.Min(1, v / 9) * 0.03;
        double sizzleA = sTarmac * gTread * Math.Pow(Math.Min(1, v / 18), 1.5) * 0.07;
        double rough = (sGravel + 0.85 * sEarth + 0.55 * sGrass + 0.2 * sTarmac) * gRumble;
        double rumAmp = rough * Math.Pow(Math.Min(1.5, go / 9), 0.8) * 0.45 + sScrape * gScrape * 0.25;
        double rumK = 1 - Math.Exp(-2 * Math.PI * (22 + 5 * go) / sr);
        double howlA = sTarmac * sl * gSlide * 0.3;
        if (howlA > 0.002)
        {
            if (--howlN <= 0) { howlN = 6 + (int)(Rnd() * 18); howlTo = 640 + 520 * Rnd() + 260 * sl; }
            howlHz += (howlTo - howlHz) * 0.12;
            SetBand(howl, howlHz, 55);
        }
        double pRat = sRough > 0.02 ? 46 * sRough * perS : 0, aRat = 0.024 * (0.3 + sRough) * gRattle;
        double windAmp = sWind * gWind * 0.25;
        double wK = 1 - Math.Exp(-2 * Math.PI * (260 + 700 * sWind) / sr);
        bool ringing = live > 0 || later.Count > 0 || creaks.Count > 0 || pRat > 0 || pPing > 0 || pRasp > 0 || pSpat > 0;
        if (ringing && (pRat > 0 || pPing > 0 || pRasp > 0 || pSpat > 0)) live = Math.Max(live, sr * 0.3);

        for (int i = 0; i < N; i++)
        {
            double a = 0, st = 0;
            double n0 = Rnd() * 2 - 1;
            if (pCrunch > 0 && Rnd() < pCrunch) Crunch(gravelV, aCrunch, 3, 26, 0.004, 0.035, 0.12, 0.7, 2600, 11000);
            if (pClod > 0 && Rnd() < pClod) Crunch(earthV, aClod, 1, 7, 0.006, 0.05, 0.5, 2.2, 700, 2600);
            if (pGrit > 0 && Rnd() < pGrit) Click(gritV, aGrit * Rnd(), 0.06 + 0.15 * Rnd(), 5000 + 7000 * Rnd());
            if (pKnock > 0 && Rnd() < pKnock) { double u = Rnd(); Click(knockV, aKnock * (0.2 + u * u * 1.6), 1.2 + 2.5 * Rnd(), 600 + 900 * Rnd()); }
            if (pBlade > 0 && Rnd() < pBlade) Click(grassV, aBlade * Rnd(), 0.1 + 0.3 * Rnd(), 3500 + 5000 * Rnd());
            if (pRasp > 0 && Rnd() < pRasp) { Click(raspV, aRasp * (0.3 + Rnd()), 0.2 + 0.8 * Rnd(), 1800 + 5000 * Rnd()); if (Rnd() < 0.06) Kick(tin, 0.004 * sScrape * gScrape); }
            if (pSpat > 0 && Rnd() < pSpat) { Click(earthV, 0.05 * sSquelch * (0.3 + Rnd()), 1 + 2 * Rnd(), 500 + 900 * Rnd()); if (Rnd() < 0.2) Kick(Rnd() < 0.6 ? tin : steel, 0.004 * gSquelch); }
            if (churnStep > 0) { churn += churnStep; if (churn >= 1) { churn -= 1; if (Rnd() < 0.7) Click(earthV, aChurn * (0.3 + Rnd()), 1.5 + 2 * Rnd(), 300 + 600 * Rnd()); } }
            if (bursts.Count > 0) RunBursts();
            double dryA = DrySample(gravelV, n0) + DrySample(gritV, Rnd() * 2 - 1) + DrySample(grassV, Rnd() * 2 - 1) + DrySample(raspV, Rnd() * 2 - 1);
            double lowA = DrySample(knockV, Rnd() * 2 - 1) + DrySample(earthV, Rnd() * 2 - 1);
            a += dryA + lowA; st += 0.5 * lowA;
            if (pPing > 0 || ping.e > 1e-5) { a += GrainSample(ping, pPing, aPing); if (pPing > 0 && Rnd() < pPing * 0.5) Kick(Rnd() < 0.5 ? tin : steel, 0.012 * gSlide); }
            if (pSuck > 0 && Rnd() < pSuck)
            {
                var su0 = suck;
                double dur = 0.06 + 0.1 * Rnd();
                su0.a = aSuck * (0.4 + 0.6 * Rnd()); su0.e = 0; su0.rise = 1 / (0.012 * sr); su0.d = Math.Exp(-1 / (dur * 0.45 * sr));
                su0.fc = 550 + 450 * Rnd(); su0.fd = Math.Pow(190 / su0.fc, 1 / (dur * sr));
                Click(earthV, su0.a * 0.5, 2 + 2 * Rnd(), 450 + 300 * Rnd());
            }
            if (suck.a > 1e-5)
            {
                var su = suck;
                if (su.rise > 0) { su.e += su.rise * su.a; if (su.e >= su.a) { su.e = su.a; su.rise = 0; } } else { su.e *= su.d; if (su.e < 1e-5) su.a = 0; }
                su.fc *= su.fd;
                double f = 2 * Math.Sin(Math.PI * Math.Max(60, su.fc) / sr);
                su.lo += f * su.b; su.b += f * ((Rnd() * 2 - 1) * su.e - su.lo - 1.6 * su.b);
                a += su.lo * 1.4; st += su.lo * 0.6;
            }
            double tap = 0;
            lugA += lugStep; lugB += lugStep * 1.017;
            if (lugA >= 1) { lugA -= 1; tap += lugAmp * (0.7 + 0.6 * Rnd()); }
            if (lugB >= 1) { lugB -= 1; tap += lugAmp * (0.7 + 0.6 * Rnd()); }
            if (lugAmp > 0 || carcass[0].y1 != 0)
            {
                double t = 0;
                for (int j = 0; j < 2; j++) { var m = carcass[j]; double y = m.c * m.y1 - m.r2 * m.y2 + tap * m.k; m.y2 = m.y1; m.y1 = Math.Abs(y) < 1e-9 ? 0 : y; t += y; }
                a += 0.5 * t; st += t;
            }
            if (sizzleA > 0.0005) { var f = sizzle; double y = f.c * f.y1 - f.r2 * f.y2 + f.b * n0 * sizzleA * (0.55 + 0.45 * Math.Sin(2 * Math.PI * lugA)); f.y2 = f.y1; f.y1 = y; a += y; }
            if (rumAmp > 0.0005 || Math.Abs(r2) > 1e-6)
            {
                r1 += (n0 * rumAmp - r1) * rumK; r2 += (r1 - r2) * rumK;
                st += r2 * 2.4; a += r2 * 0.8;
            }
            if (howlA > 0.002)
            {
                double x = (Rnd() * 2 - 1) * howlA;
                var f = howl; double y = f.c * f.y1 - f.r2 * f.y2 + f.b * x * 0.7; f.y2 = f.y1; f.y1 = y; a += y;
                f = scrub; y = f.c * f.y1 - f.r2 * f.y2 + f.b * x * 0.22; f.y2 = f.y1; f.y1 = y; a += y;
            }
            if (windAmp > 0.0005 || Math.Abs(w2) > 1e-6) { w1 += (n0 * windAmp - w1) * wK; w2 += (w1 - w2) * wK; a += w2 * 1.6; }
            if (ringing)
            {
                if (pRat > 0 && Rnd() < pRat) { double u = Rnd(); Kick(Rnd() < 0.55 ? tin : steel, aRat * u * u * 3); }
                for (int j = later.Count - 1; j >= 0; j--) if (--later[j].at <= 0) { double m = later[j].mag; later.RemoveAt(j); Blow(BlowKind.settle, m); }
                for (int j = creaks.Count - 1; j >= 0; j--)
                {
                    var c = creaks[j];
                    if (--c.next <= 0) { c.next = c.gap * (0.6 + 0.8 * Rnd()); var m = spring[(int)(Rnd() * 3)]; m.y1 += c.amp * (0.3 + Rnd()) * m.k; }
                    c.gap *= c.drift;
                    if (--c.left <= 0) creaks.RemoveAt(j);
                }
                double xb = 0, xs = 0, xt = 0;
                for (int j = pulses.Count - 1; j >= 0; j--)
                {
                    var p = pulses[j];
                    double x = p.amp * (0.5 - 0.5 * Math.Cos(2 * Math.PI * p.n / p.N));
                    xb += x * p.body; xs += x * p.steel; xt += x * p.tin;
                    if (++p.n >= p.N) pulses.RemoveAt(j);
                }
                double yb = 0, ys = 0, yt = 0, yc = 0;
                foreach (var m in body) { double y = m.c * m.y1 - m.r2 * m.y2 + xb * m.k * m.take; m.y2 = m.y1; m.y1 = y; yb += y; }
                foreach (var m in steel) { double y = m.c * m.y1 - m.r2 * m.y2 + xs * m.k * m.take; m.y2 = m.y1; m.y1 = y; ys += y; }
                foreach (var m in tin) { double y = m.c * m.y1 - m.r2 * m.y2 + xt * m.k * m.take; m.y2 = m.y1; m.y1 = y; yt += y; }
                for (int j = 0; j < 3; j++) { var m = spring[j]; double y = m.c * m.y1 - m.r2 * m.y2; m.y2 = m.y1; m.y1 = y; yc += y; }
                a += 0.4 * yb + 0.8 * ys + 0.6 * yt + yc;
                st += yb + 0.35 * ys + 0.5 * yt + 0.5 * yc;
                live--;
            }
            if (creaking) CreakSample();
            if (voicing) { VoiceSample(); a += vAir; st += vStr; }
            air[i] = (float)a;
            str[i] = (float)st;
        }
        if (live <= 0 && !ringing) live = 0;
        if (live <= 0) foreach (var set in new[] { body, steel, tin, spring }) foreach (var m in set) if (Math.Abs(m.y1) < 1e-7) m.y1 = m.y2 = 0;
    }

    bool CreakBlock()
    {
        var F = C.fresh ?? new ChassisConfig.FreshDef();
        double block = 128 / sr;
        double ease = 1 - Math.Exp(-block / 0.04), on = PS.on / creakSize, full = PS.full / creakSize;
        foreach (var j in joints)
        {
            double wear = j.frame ? s[(int)P.wear] : s[(int)P.wear] * (j.param == P.leafF ? s[(int)P.dryF] : s[(int)P.dryR]);
            double fresh = F.least + (1 - F.least) * Math.Min(1, wear / F.full);
            j.rate += (j.count / block - j.rate) * ease;
            j.count = 0;
            j.level = j.rate < on ? 0 : Math.Min(1, (j.rate - on) / (full - on)) * fresh;
            if (j.rest > 0) j.rest -= 128;
            if (j.level > 0 && j.rest <= 0 && (j.voice == null || NearEnd(j.voice)))
            {
                double air = j.frame ? 0.4 : 1, str = j.frame ? 1.2 : 0.5;
                double press = j.load.HasValue ? Math.Sqrt(Math.Min(2, Math.Max(0.05, s[(int)j.load.Value]))) : 1;
                var v = Sound(j.set, j.level, (PS.gain.TryGetValue(j.set, out var gg) ? gg : 0) * j.amp * press, 0, 0, air, str, j);
                if (v != null)
                {
                    j.voice = v;
                    double gap = (j.frame ? PS.rest[1] : PS.rest[0]) * (0.5 + Rnd()) * (1.3 - 0.6 * j.level);
                    j.rest = (v.end - v.pos) / v.step + gap * sr;
                }
            }
            double u = s[(int)j.param];
            j.pos += u * block;
            double dz = 0;
            if (j.pos - j.z > j.play) { dz = j.pos - j.play - j.z; j.z += dz; } else if (j.z - j.pos > j.play) { dz = j.pos + j.play - j.z; j.z += dz; }
            j.vT = Math.Abs(dz) < 0.004 * block ? 0 : dz / 128;
            double aa = 0.5 + 0.5 * Math.Sin(j.z * j.k1 + j.p1) * Math.Sin(j.z * j.k2 + j.p2);
            double dry = C.grip[0] + (C.grip[1] - C.grip[0]) * wear;
            double bite = Math.Min(1, Math.Max(0, (aa - 0.82 + 0.25 * wear) / 0.12));
            j.rT = 1 - (1 - dry) * bite;
            double load = j.load.HasValue ? Math.Max(0.05, s[(int)j.load.Value]) : 1;
            j.holdT = j.xs * load * (0.75 + 0.5 * aa);
            double stiff = (0.82 + 0.18 * Math.Min(2, load)) * (0.94 + 0.12 * aa), w = j.w0 * stiff;
            j.w2T = w * w;
            j.healTo = 1 + C.heal[0] + (C.heal[1] - C.heal[0]) * wear;
            j.rough = C.rough * wear * bite;
            j.amp = j.gain * (j.frame ? gFrame : gCreak);
            if (j.vT != 0 || !j.stuck) { j.live = sr * 0.5; cLive = sr * 0.6; }
        }
        return cLive > 0;
    }

    bool NearEnd(Voice v) => !v.on || v.end - v.pos < 0.06 * sr * v.step;

    void CreakSample()
    {
        foreach (var j in joints)
        {
            if (j.live <= 0) continue;
            j.live--;
            double v = j.v += (j.vT - j.v) * 0.01;
            j.hold += (j.holdT - j.hold) * 0.01; j.r += (j.rT - j.r) * 0.01; j.w2 += (j.w2T - j.w2) * 0.01; j.damp = j.zeta2 * Math.Sqrt(j.w2);
            if (j.stuck)
            {
                j.y = v; j.x += v;
                j.heal += (j.healTo - j.heal) * 0.00002;
                double f = j.w2 * j.x + j.damp * v;
                if (f > j.w2 * j.hold * j.heal || -f > j.w2 * j.hold * j.heal)
                {
                    j.stuck = false;
                    j.count += j.heal * (j.load.HasValue ? Math.Min(2, Math.Max(0.05, s[(int)j.load.Value])) : 1);
                    j.heal = 1; j.slips++;
                }
            }
            else
            {
                double rel = v - j.y, q = rel / j.vs;
                double mu = j.r + (1 - j.r) / (1 + q * q);
                if (j.rough > 0) mu *= 1 + j.rough * (Rnd() * 2 - 1);
                double a = (rel > 0 ? mu : -mu) * j.w2 * j.hold - j.w2 * j.x - j.damp * j.y;
                j.y += a; j.x += j.y;
                if ((v - j.y) * rel <= 0)
                {
                    double f = j.w2 * j.x + j.damp * v;
                    if (j.r < 0.97 && f < 0.97 * j.w2 * j.hold && -f < 0.97 * j.w2 * j.hold) { j.stuck = true; j.y = v; }
                }
            }
        }
        cLive--;
    }

    void Crunch(Dry v, double amp, double n0, double n1, double gap0, double gap1, double tau0, double tau1, double bright0, double bright1)
    {
        if (bursts.Count >= 40) return;
        double u = Rnd();
        int n = (int)Math.Floor(n0 + (n1 - n0) * u * u + 0.5);
        double span = (gap0 + (gap1 - gap0) * Rnd()) * sr;
        double grow = 1.12 + 0.12 * Rnd();
        double first = n > 1 ? span * (grow - 1) / (Math.Pow(grow, n - 1) - 1) : 0;
        double big = Rnd();
        bursts.Add(new Burst { v = v, n = n, next = 0, gap = Math.Max(2, first), grow = grow, amp = amp * (0.3 + 1.1 * big * big), fall = 0.82 + 0.12 * Rnd(), tau0 = tau0, tau1 = tau1, bright0 = bright0, bright1 = bright1 * (1 - 0.4 * big) });
    }

    void RunBursts()
    {
        for (int j = bursts.Count - 1; j >= 0; j--)
        {
            var b = bursts[j];
            if (--b.next > 0) continue;
            Click(b.v, b.amp * (0.35 + 0.65 * Rnd()), b.tau0 + (b.tau1 - b.tau0) * Rnd(), b.bright0 * Math.Pow(b.bright1 / b.bright0, Rnd()));
            b.amp *= b.fall; b.next = b.gap * (0.5 + Rnd()); b.gap *= b.grow;
            if (--b.n <= 0) bursts.RemoveAt(j);
        }
    }

    void Click(Dry v, double amp, double ms, double hz)
    {
        v.e += amp; v.d = Math.Exp(-1 / (ms * 0.001 * sr));
        v.lk = 1 - Math.Exp(-2 * Math.PI * Math.Min(hz, sr * 0.45) / sr);
    }

    static double DrySample(Dry v, double n)
    {
        if (v.e < 1e-6 && Math.Abs(v.lp) < 1e-7) { v.e = 0; return 0; }
        v.lp += (n * v.e - v.lp) * v.lk; v.e *= v.d;
        v.hs += (v.lp - v.hs) * v.hk;
        return v.lp - v.hs;
    }

    double GrainSample(Grain v, double p, double amp)
    {
        if (p > 0 && Rnd() < p) { Tune(v); double u = Rnd(); v.e += amp * u * u * u * 4; }
        double y = v.c * v.y1 - v.r2 * v.y2 + v.b * (Rnd() * 2 - 1) * v.e;
        v.e *= v.d; v.y2 = v.y1; v.y1 = y;
        return y;
    }

    void Kick(Mode[] set, double amp) { var m = set[(int)(Rnd() * set.Length)]; m.y1 += amp * m.k * (Rnd() < 0.5 ? -1 : 1); }
}
