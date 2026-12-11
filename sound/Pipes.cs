using System;

namespace DeadIron.Sound;

/// <summary>
/// THE DIESEL'S PIPES: the engine's voice computed from its cylinders and its exhaust pipe, sample by sample.
/// The web game's src/audio/pipesProcessor.js (from the owner's digger game, Muckabout), carried across line for
/// line: the same names, the same order of sums, its Float32Arrays kept as float[] (so the same roundings), its
/// noise the same 32-bit xorshift. Read the two side by side.
///
/// What is modelled, and why it sounds as it does:
///   exhaust     each cylinder's blow-down is a pressure pulse sized by the fuel burnt. The pulses run through two
///               pipes (manifold and stack: delay lines, closed at the engine and open at the tip, so each rings at
///               its own notes as an organ pipe does: that is the "organ" under load) and a silencer whose cutoff
///               opens with load: the bark of an engine that is working.
///               Cylinders differ a little and every cycle varies, more so at idle: the lumpy tick-over.
///               With no fuel burning (cranked, or running down) only compression chuffs through the pipes.
///   combustion  diesel knock: the sharp pressure rise rings the block (fixed notes) once per firing.
///   intake      the breathing side: a low resonance and rushing air.
///   turbo       a whistle whose pitch follows boost, and the hiss of charge air (only for a kind that has one).
///   fan         blade-pass tone and roar, with speed squared.
///
/// Everything is driven by four numbers set each frame from the engine model (rpm, load = the governor's fuel,
/// boost, fire = how much of her is firing): this has no model of its own.
/// </summary>
public sealed class Pipes
{
    /// <summary>The options the game gives the processor (processorOptions): her cylinders, top revs, size and exhaust.</summary>
    public sealed class Options
    {
        public int cylinders = 6;
        public double maxRpm = 2200, size = 1;
        public double pipe, manifold, reflect, damp, muffle, bankLag;
        public double? chuff, clatter;
        public double[][] block;
    }

    // The parameters (k-rate; their ranges as parameterDescriptors: the rpm's top is 4000, as in the game).
    public readonly Param Rpm = new(0, 0, 4000), Load = new(0, 0, 1), Boost = new(0, 0, 1), Fire = new(0, 0, 1);

    sealed class Res { public double b0, a1, a2, g, x1, x2, y1, y2; }
    sealed class Pipe { public float[] buf = new float[4096]; public int n, i; public double g, damp, lp; }
    sealed class Muf { public double x1, x2, y1, y2, b0, b1, b2, a1, a2; }

    readonly double sr;
    readonly int cyl;
    readonly double maxRpm;
    readonly int[] order;
    readonly double[] cylGain;
    readonly int[] cylLag;
    readonly Pipe stack, manifold;
    readonly double muffle, chuff, clatter;
    readonly float[] pending = new float[256];
    int pi;
    readonly Res[] block;
    readonly Res intakeRes, intakeAir, fanBand, turboAir;
    readonly Muf muf = new();
    double rpm, load, boost, fire;
    double cycle;
    int next;
    double e1, e2, knock, tick;
    double dc, nLp, nLp2, rough;
    double turboPh, fanPh;
    int seed = 22222;
    int silent;

    public Pipes(Options o, double sampleRate)
    {
        sr = sampleRate;
        cyl = o.cylinders > 0 ? o.cylinders : 6;
        maxRpm = o.maxRpm > 0 ? o.maxRpm : 2200;
        double size = o.size > 0 ? o.size : 1;            // bigger engine: everything tuned lower
        // firing order, as fractions of the 720 degree cycle (even firing)
        order = cyl == 8 ? new[] { 0, 4, 3, 2, 5, 6, 1, 7 } : cyl == 6 ? new[] { 0, 4, 1, 5, 2, 3 } : cyl == 4 ? new[] { 0, 2, 3, 1 } : Range(cyl);
        // each cylinder: its own strength (injector and compression spread) and its own path length to the collector
        cylGain = new double[cyl]; cylLag = new int[cyl];
        // (A vee's twin downpipes, `bankLag` s apart: her second bank's pulses reach the joint late, and the two beat: the burble.)
        double bankLag = o.bankLag;
        for (int i = 0; i < cyl; i++)
        {
            cylGain[i] = 0.82 + 0.36 * (((i * 7919 + 13) % 17) / 16.0);
            cylLag[i] = (int)Math.Min(250, ((i * 5 + 2) % cyl) / (double)cyl * 0.0016 * sr + (i >= cyl / 2.0 ? bankLag * sr : 0));
        }
        // pipes: round-trip delay in samples = 2 L / c
        Pipe pipe(double len, double g, double damp) => new Pipe { n = (int)Math.Max(8, Math.Min(4000, JsRound(2 * len * size / 343 * sr))), i = 0, g = g, damp = damp, lp = 0 };
        // Her own exhaust (exhaustVoice): the pipes' lengths in m as they ring (`manifold`: 0.31 of the stack, the
        // digger's, if not given), how strongly and how dully they reflect, her silencer's cut-off against the digger's
        // (`muffle`), the stack's chuff (`chuff`), how hard combustion rings her block (`clatter`).
        double reflect = o.reflect != 0 ? o.reflect : 0.62, damp = o.damp != 0 ? o.damp : 0.42;
        double pipeLen = o.pipe != 0 ? o.pipe : 1.7;
        bool hasManifold = o.manifold != 0;
        stack = pipe(pipeLen / (hasManifold ? size : 1), reflect, damp);
        manifold = pipe((hasManifold ? o.manifold : pipeLen * 0.31) / (hasManifold ? size : 1), 0.5 * reflect / 0.62, 0.3 + (damp - 0.42));
        muffle = o.muffle != 0 ? o.muffle : 1; chuff = o.chuff ?? 1; clatter = o.clatter ?? 1;
        // block and structure modes rung by each combustion: [Hz, Q, gain]
        var modes = o.block ?? new[] { new[] { 430.0, 7, 1.0 }, new[] { 790.0, 8, 0.8 }, new[] { 1340.0, 9, 0.7 }, new[] { 2150.0, 8, 0.5 }, new[] { 3300.0, 6, 0.3 } };
        block = new Res[modes.Length];
        for (int k = 0; k < modes.Length; k++) block[k] = Bp(modes[k][0] / size, modes[k][1], modes[k][2]);
        intakeRes = Bp(175 / size, 2.2, 1); intakeAir = Bp(900, 0.7, 1);
        fanBand = Bp(520, 0.6, 1);
        turboAir = Bp(5200, 1.2, 1);
    }

    static int[] Range(int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = i; return a; }
    /// <summary>JavaScript's Math.round (halves up).</summary>
    static double JsRound(double v) => Math.Floor(v + 0.5);

    /// <summary>Band-pass resonator (constant peak gain).</summary>
    Res Bp(double f, double q, double g)
    {
        double w = 2 * Math.PI * Math.Min(f, sr * 0.45) / sr, a = Math.Sin(w) / (2 * q), a0 = 1 + a;
        return new Res { b0 = a / a0, a1 = -2 * Math.Cos(w) / a0, a2 = (1 - a) / a0, g = g };
    }
    static double Run(Res r, double x) { double y = r.b0 * (x - r.x2) - r.a1 * r.y1 - r.a2 * r.y2; r.x2 = r.x1; r.x1 = x; r.y2 = r.y1; r.y1 = y; return y; }
    double Noise() { int s = seed; s ^= s << 13; s ^= (int)((uint)s >> 17); s ^= s << 5; seed = s; return (uint)s / 2147483648.0 - 1; }
    /// <summary>Pipe closed at the engine and open at the far end: the reflection comes back inverted and duller.</summary>
    static double PipeRun(Pipe p, double x)
    {
        double back = p.buf[p.i]; p.lp += (back - p.lp) * (1 - p.damp);
        double y = x - p.g * p.lp; p.buf[p.i] = (float)y; if (++p.i >= p.n) p.i = 0; return y;
    }

    /// <summary>One render quantum (`process`): writes `n` samples (128) into `out_`. False once nothing is heard (stopped).</summary>
    public bool Process(float[] out_, int N)
    {
        double rpmT = Rpm.NextBlock(), loadT = Load.NextBlock(), boostT = Boost.NextBlock(), fireT = Fire.NextBlock();
        if (rpmT < 20 && rpm < 20)
        { // stopped: silence, and no work
            if (silent < 4) { silent++; e1 = e2 = knock = 0; }
            Array.Clear(out_, 0, N);
            return false;
        }
        silent = 0;
        // block-rate smoothing of the slow controls
        double kb = 1 - Math.Exp(-N / (0.025 * sr));
        load += (loadT - load) * kb; boost += (boostT - boost) * kb; fire += (fireT - fire) * kb;
        double load_ = load, boost_ = boost, fire_ = fire;
        double x = Math.Min(1.3, rpm / maxRpm);            // speed as a fraction of rated
        // silencer: opens up with load (more gas, hotter, faster) and a little with speed
        {
            double fc = Math.Min(5200, (210 + 2900 * Math.Pow(load_, 1.4) + 420 * x) * muffle), w = 2 * Math.PI * fc / sr, q = 0.8, al = Math.Sin(w) / (2 * q), c = Math.Cos(w), a0 = 1 + al;
            var m = muf;
            m.b0 = (1 - c) / 2 / a0; m.b1 = (1 - c) / a0; m.b2 = m.b0; m.a1 = -2 * c / a0; m.a2 = (1 - al) / a0;
        }
        // blow-down lasts a fixed share of the cycle, so the pulse shortens as the engine speeds up
        double period = 120 / Math.Max(rpm, 60) / cyl;     // seconds between firings
        double d1 = Math.Exp(-1 / (Math.Max(0.0018, period * 0.42) * sr)), k2 = 1 - Math.Exp(-1 / (Math.Max(0.0004, period * 0.03) * sr));
        double dKnock = Math.Exp(-1 / (0.0013 * sr)), dTick = Math.Exp(-1 / (0.0003 * sr));
        double kr = 1 - Math.Exp(-1 / (0.02 * sr));
        // gains for this block. Tick-over is mostly exhaust; the clatter comes in with load
        double gEx = (0.42 + 0.9 * load_) * (0.55 + 0.75 * x), gKnock = (0.5 + 2.2 * load_) * (1.5 - 0.5 * x), jitter = 0.07 + 0.2 * (1 - x) * (1 - load_); // idle is lumpier
        double gFan = x * x, gTurbo = Math.Pow(boost_, 1.5), turboHz = 1500 + 6800 * Math.Pow(boost_, 0.8) + 600 * x;
        const double P2 = 2 * Math.PI;
        var pend = pending;

        for (int i = 0; i < N; i++)
        {
            rpm += (rpmT - rpm) * kr;
            double n = Noise();
            nLp += (n - nLp) * 0.12; nLp2 += (n - nLp2) * 0.02;
            // crank: every cylinder fires once per two revolutions
            cycle += rpm / 120 / sr;
            if (cycle >= 1) cycle -= 1;
            double due = next / (double)cyl;
            if (cycle >= due && (next > 0 || cycle < 0.5))
            {
                int c = order[next]; next = (next + 1) % cyl;
                rough += (Noise() - rough) * 0.5;       // cycle-to-cycle variation drifts, it does not flicker
                double a = cylGain[c] * (1 + jitter * (rough * 1.6 + 0.4 * Noise()));
                double comb = a * fire_, comp = 0.16 * (1 - fire_) + 0.05; // burning, or just compression chuffing through
                pend[(pi + cylLag[c]) & 255] += (float)(comb * gEx + comp);
                knock += comb * gKnock * clatter; tick += comb * 0.5 * clatter;
            }
            // exhaust: pulse → runners → manifold and stack → silencer
            e1 = e1 * d1 + pend[pi]; pend[pi] = 0; pi = (pi + 1) & 255;
            e2 += (e1 - e2) * k2;
            double gas = e2 * (1 + 0.55 * nLp * (0.4 + load_));   // turbulent, the more so the harder it blows
            double man = PipeRun(manifold, gas), stk = PipeRun(stack, gas + 0.35 * man);
            double pre = stk * 0.7 + man * 0.45;
            var m = muf;
            double ex = m.b0 * pre + m.b1 * m.x1 + m.b2 * m.x2 - m.a1 * m.y1 - m.a2 * m.y2; m.x2 = m.x1; m.x1 = pre; m.y2 = m.y1; m.y1 = ex;
            ex += e2 * n * 0.05 * load_ * chuff;                 // stack chuff
            // combustion knock rings the block; the injectors tick on top
            double hit = knock * (0.55 + 0.45 * n) + tick * n * 0.3;
            knock *= dKnock; tick *= dTick;
            double blk = 0; for (int k = 0; k < block.Length; k++) blk += Run(block[k], hit) * block[k].g;
            // intake
            double intake = Run(intakeRes, -e2) * 0.5 + Run(intakeAir, n) * (0.02 + 0.1 * boost_) * x;
            // turbo: whistle wandering a little, and the hiss of charge air
            turboPh += (turboHz * (1 + 0.012 * nLp2 * 8)) / sr; if (turboPh >= 1) turboPh -= 1;
            double turbo = (Math.Sin(P2 * turboPh) * 0.035 + Run(turboAir, n) * 0.11) * gTurbo;
            // fan: blade pass tone, roar chopped by the blades
            fanPh += rpm / 60 * 1.15 * 7 / sr; if (fanPh >= 1) fanPh -= 1;
            double fs = Math.Sin(P2 * fanPh), fan = (fs * 0.02 + Run(fanBand, n) * 0.2 * (1 + 0.45 * fs)) * gFan;
            double y = ex + blk * 0.55 + intake * 0.6 + turbo + fan;
            // remove the standing pressure the one-way pulses leave
            dc += (y - dc) * 0.0028; y -= dc;
            out_[i] = (float)(Math.Tanh(y * 1.25) * 0.72);
        }
        return true;
    }
}
