using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron.Sound;

/// <summary>
/// What the engine's sound reads from the model in one frame (the web game's TruckAudio.update reads the same
/// fields of TruckState): copied out on the game's thread, handed to the sound's thread.
/// </summary>
public struct EngineFrame
{
    public double rpm, fuel, turbo, rough, phase, speed, torque, temp;
    /// <summary>Her wheel (-1 lock .. +1 lock) and the model's time (for how fast the wheel is turning).</summary>
    public double steer, time;
    public long firing;
    public bool running, cranking, hit;
    /// <summary>Where her sound comes from (her place, 1 m up), world metres.</summary>
    public double x, y, z;
    /// <summary>Her gear lever went home this frame: how hard (the web's `gear` event: 0.4 into neutral, else 1); 0 none.</summary>
    public double gearClunk;

    public static EngineFrame Of(TruckState t, double time, double gearClunk = 0)
    {
        var e = t.engine;
        return new EngineFrame
        {
            rpm = e.rpm, fuel = e.fuel, turbo = e.turbo, rough = e.rough, phase = e.phase, firing = e.firing,
            running = e.running, cranking = e.cranking, hit = e.hit, speed = t.speed, torque = e.torque, temp = t.systems.temp,
            x = t.pos[0], y = t.pos[1] + 1, z = t.pos[2], gearClunk = gearClunk, steer = t.steer, time = time,
        };
    }
}

/// <summary>
/// One truck's engine sound: the web game's src/audio/engineVoice.ts (the recorded loops, the load roar, the
/// starter) and the engine's part of src/audio/truckAudio.ts (the computed pipes over them, her gear whine, the
/// idle rattle, the fan) with her panner, carried across node for node on the Web Audio pieces of WebAudio.cs.
/// The same numbers (CONFIG.audio.engine, data/sim/config.json), the same time constants, the same sums.
///
///   loops idle..high, load --gain--> low shelf (bass) --> low pass (tone) --+
///   starter, starterOff, gear clunks -------------------------------------+--> panner (inverse, ref 5 m) --> engine bus --> master
///   pipes --x pipes.gain (0.6)---------------------------------------------+
///   whine, rattle, fan (computed layers) ----------------------------------+
///
/// `Update` once a frame (at the start of the block about to be made: the browser's "now"); `Render` makes one
/// 128-frame block. Neither may be called from two threads at once: the game hands frames over (Godot's
/// EngineAudio node) and its own thread makes the sound.
/// </summary>
public sealed class EngineSound
{
    /// <summary>The loops, with their lengths in s as cut by tools/audio/make_loops.py (engineVoice.ts LOOPS, exactly).</summary>
    public static readonly (string name, double length)[] LOOPS =
    {
        ("idle", 9.9278), ("low", 537284 / 44100.0 - 0.25), ("mid", 450990 / 44100.0 - 0.25), ("high", 4.2085), ("load", 10.9913), ("starter", 0.9012),
    };
    public static readonly string[] SHOTS = { "starterOff", "gear1", "gear2", "gear3", "gear4" };
    /// <summary>Each loop's file holds this much of the loop again before its start and after its end.</summary>
    const double PAD = 0.25;

    /// <summary>"blend" (a diesel: the pipes over the recordings), "pipes" (a petrol engine with her exhaust drawn: the pipes alone, the starter recorded), "loops" (the recordings alone), "none" (no engine).</summary>
    public readonly string Mode;

    readonly SoundConfig C;
    readonly double sr;
    readonly double idleRpm, axle, wheelRadius;
    readonly Random rnd;

    sealed class Voice { public BufferSource src; public Param gain; public bool toOut; }
    readonly Dictionary<string, Voice> voices = new();
    readonly List<(BufferSource src, double gain)> shots = new();
    readonly Dictionary<string, Recording> recs;
    readonly Biquad bass, tone;
    bool wasCranking;

    readonly Pipes pipes;
    readonly double pipesGain;

    // The computed layers.
    readonly Recording noise;
    readonly BufferSource rattleSrc, fanSrc;
    readonly Biquad rattleBand, fanBand, whineBand;
    readonly Param rattleGain = new(0), fanGain = new(0), whineGain = new(0), whineHz = new(440);
    double whinePh;

    public readonly Panner panner;
    public readonly Listener listener;
    /// <summary>Her steering turned (sound/SteeringSound.cs: new in the port), through her panner with the rest; null for none.</summary>
    public SteeringSound steering;

    // Scratch.
    readonly float[] mix = new float[WebAudio.Block], toBass = new float[WebAudio.Block], buf = new float[WebAudio.Block];

    /// <summary>
    /// `recordings`: the loops and shots by name (decoded at the context's rate, as the browser's decodeAudioData
    /// gives them). `kind`: her kind (her pipes' size and exhaust, her voice). `seed`: where each loop starts in its
    /// turn (the browser's Math.random; any number).
    /// </summary>
    public EngineSound(SoundConfig config, VehicleSpec T, string kind, IReadOnlyDictionary<string, Recording> recordings, double sampleRate, Listener ears, int seed = 1)
    {
        C = config;
        sr = sampleRate;
        rnd = new Random(seed);
        listener = ears;
        idleRpm = T.engine.idleRpm;
        axle = T.gearbox.axle;
        wheelRadius = T.wheel.radius;
        recs = new Dictionary<string, Recording>(recordings);
        var A = C.engine;
        var K = A.pipes;
        // Which voice (truckAudio.ts petrolSound and the constructor): no engine, a petrol engine's pipes alone where her
        // exhaust is drawn for them (else the recordings), every diesel the pipes over the recordings.
        bool engineless = T.engine == null || T.engine.cylinders == 0;
        bool petrol = !engineless && Ignition.IsPetrol(T);
        Mode = engineless ? "none" : petrol ? (K.exhaust.ContainsKey(kind) ? "pipes" : "loops") : K.on ? "blend" : "loops";
        panner = new Panner(5, C.range);
        bass = new Biquad(Biquad.Kind.Lowshelf, A.bass.hz, 1, sr, A.bass.db);
        tone = new Biquad(Biquad.Kind.Lowpass, A.tone.light, 0.5, sr);
        if (Mode != "none")
            foreach (var (name, length) in LOOPS)
            {
                var src = new BufferSource(recs[name], sr, true, PAD, PAD + length, PAD + rnd.NextDouble() * length);
                // The starter is its own sound, not the engine's: it skips the engine's tone control.
                voices[name] = new Voice { src = src, gain = new Param(0), toOut = name == "starter" };
            }
        if (Mode == "blend" || Mode == "pipes")
        {
            pipes = new Pipes(PipesFor(T, kind), sr);
            pipesGain = K.gain;
        }
        // The noise the smaller noises are made from: two seconds of it, looped.
        var n = new float[(int)(sr * 2)];
        for (int i = 0; i < n.Length; i++) n[i] = (float)(rnd.NextDouble() * 2 - 1);
        noise = new Recording(n, sr);
        // (loopStart random, loopEnd 0: to the buffer's end.)
        rattleSrc = new BufferSource(noise, sr, true, rnd.NextDouble(), 2, rnd.NextDouble() * 1.5);
        fanSrc = new BufferSource(noise, sr, true, rnd.NextDouble(), 2, rnd.NextDouble() * 1.5);
        rattleBand = new Biquad(Biquad.Kind.Highpass, 2600, 0.7, sr);
        fanBand = new Biquad(Biquad.Kind.Bandpass, 400, 0.8, sr);
        whineBand = new Biquad(Biquad.Kind.Lowpass, 1400, 0.7, sr);
    }

    /// <summary>The pipes' options for her kind (truckAudio.ts: cylinders, maxRpm, size, and exhaustVoice).</summary>
    Pipes.Options PipesFor(VehicleSpec T, string kind)
    {
        var K = C.engine.pipes;
        var refX = K.exhaust[K.@ref];
        var x = K.exhaust.TryGetValue(kind, out var own) ? own : refX;
        double stack = K.pipe * (K.size.TryGetValue(K.@ref, out var rs) ? rs : 1);
        // A pipe's own length against the Ranger's: the stack by the whole run, the manifold by the run down to the silencer.
        double pipe = stack * (x.run / refX.run);
        double manifold = stack * 0.31 * (x.down / refX.down);
        // A narrower pipe loses more at its walls: its reflections weaker and duller.
        double narrow = x.bore / refX.bore;
        double reflect = 0.62 * Math.Pow(narrow, 0.3);
        double damp = Math.Min(0.75, 0.42 + 0.3 * (1 - narrow));
        // The silencer's cut-off against the Ranger's: a smaller box passes more; a tailpipe under her body passes less.
        static double vol(double r, double l) => Math.PI * r * r * l;
        bool tail = x.outlet == "tail";
        double muffle = Math.Pow(vol(refX.silencer[0], refX.silencer[1]) / vol(x.silencer[0], x.silencer[1]), 0.2) * (tail ? 0.8 : 1);
        return new Pipes.Options
        {
            cylinders = T.engine.cylinders, maxRpm = T.engine.maxRpm, size = K.size.TryGetValue(kind, out var sz) ? sz : 1,
            pipe = pipe, manifold = manifold, reflect = reflect, damp = damp, muffle = muffle, chuff = tail ? 0.6 : 1, bankLag = x.banks / 343, clatter = x.clatter,
        };
    }

    /// <summary>`setGain` / `setTo`: a target from now, by its time constant.</summary>
    void To(Param p, double v, double tau) => p.SetTarget(v, tau, sr);

    /// <summary>Each frame, from her state (truckAudio.ts update and engineVoice.ts update).</summary>
    public void Update(in EngineFrame e)
    {
        var A = C.engine;
        var K = A.pipes;
        double rpm = Math.Abs(e.rpm);
        To(panner.X, e.x, 0.02); To(panner.Y, e.y, 0.02); To(panner.Z, e.z, 0.02);
        if (Mode != "none")
        {
            // With the pipes working, the recordings lie under them (none of them in "pipes", but the starter).
            bool piped = pipes != null;
            double under = piped ? (Mode == "pipes" ? 0 : K.loops) : 1;
            double roar = piped ? (Mode == "pipes" ? 0 : K.roar) : 1;
            VoiceUpdate(e, under, roar, piped);
        }
        if (pipes != null)
        {
            To(pipes.Rpm, double.IsFinite(rpm) ? rpm : 0, 0.03);
            To(pipes.Load, e.running ? e.fuel : 0, 0.05);
            // Her turbocharger's whistle and rush, from the model's turbine (sim/turbo.ts): none for an engine without one.
            To(pipes.Boost, e.turbo * e.turbo * K.turbo, 0.05);
            // A cylinder that misses gives (nearly) no blow: the stumble and the hunting are heard.
            To(pipes.Fire, e.running ? (e.hit ? 1 : K.miss) : 0, 0.012);
        }
        var L = C.layers;
        // Gear whine: its pitch is the propeller shaft's speed (road speed through the axle's gears).
        double shaft = Math.Abs(e.speed) / wheelRadius / (2 * Math.PI) * axle;
        To(whineHz, Math.Max(30, shaft * L.whine.teeth), 0.05);
        To(whineGain, L.whine.gain * Math.Min(1, Math.Abs(e.speed) / 2) * (0.25 + 0.75 * Math.Min(1, Math.Abs(e.torque) / 400)), 0.1);
        // The fan roar, from `fan.from` deg C up.
        double hot = Math.Clamp((e.temp - L.fan.from) / (L.fan.full - L.fan.from), 0, 1);
        To(fanBand.Frequency, 250 + rpm * 0.35, 0.1);
        To(fanGain, e.running ? L.fan.gain * hot * Math.Min(1, rpm / 1600 + 0.3) : 0, 0.2);
        // Rattle: only at a slow idle, in time with her firing, worse when she misses.
        double beat = Math.Abs(Math.Sin((e.firing + e.phase) * Math.PI));
        To(rattleGain, e.running && rpm < 900 ? L.rattle * (0.3 + 0.7 * e.rough + 0.4 * e.fuel) * beat * (1 - rpm / 900) : 0, 0.012);
        if (e.gearClunk > 0 && Mode != "none") Gear(e.gearClunk);
        steering?.Update(e.steer, e.speed, e.time);
    }

    void VoiceUpdate(in EngineFrame e, double share, double roar, bool piped)
    {
        var A = C.engine;
        // Above the fastest recording's speed a loop would be played half again as fast, and its short turn heard
        // going round. With the computed pipes under her, the recordings step back there and the pipes carry her voice.
        if (piped)
        {
            double top = A.loops[^1].rpm;
            var F = A.highFade;
            double hi = Math.Clamp((Math.Abs(e.rpm) / top - F.from) / (F.to - F.from), 0, 1);
            share *= 1 - hi * (1 - F.keep);
            roar *= 1 - hi * (1 - F.keep);
        }
        double rpm = Math.Abs(e.rpm);
        // A cylinder that misses is a beat missing from her voice.
        double beat = e.running && !e.hit ? 1 - A.missDip : 1;
        double alive = (e.running ? A.light + (1 - A.light) * e.fuel : A.motored * Math.Min(1, rpm / idleRpm)) * beat;
        var w = LoopWeights(rpm, A.loops);
        for (int i = 0; i < A.loops.Length; i++)
        {
            var L = A.loops[i];
            var v = voices[L.name];
            To(v.gain, A.volume * share * L.gain * alive * w[i], beat < 1 ? 0.012 : 0.04);
            To(v.src.PlaybackRate, Math.Clamp(rpm / L.rpm, A.rate.min, A.rate.max), 0.03);
        }
        // Working hard: the roar that comes with fuel. Mostly noise, so its pitch follows the revs only part of the way.
        var load = voices["load"];
        To(load.gain, e.running ? A.volume * roar * A.load.gain * Math.Pow(e.fuel, A.load.curve) : 0, 0.08);
        To(load.src.PlaybackRate, Math.Clamp(Math.Pow(Math.Max(rpm, 1) / A.load.rpm, A.load.follow), 0.6, 1.6), 0.05);
        To(tone.Frequency, A.tone.light + (A.tone.full - A.tone.light) * (e.running ? e.fuel : 0), 0.08);
        // The starter turns as fast as the model turns her.
        var st = voices["starter"];
        To(st.gain, e.cranking ? A.volume * A.starter.gain : 0, e.cranking ? 0.015 : 0.04);
        To(st.src.PlaybackRate, Math.Clamp(rpm / A.starter.rpm, A.starter.minRate, A.starter.maxRate), 0.05);
        if (wasCranking && !e.cranking) Shot("starterOff", A.starter.gain * 0.7, 1);
        wasCranking = e.cranking;
    }

    /// <summary>The gear lever going home: one of a few recorded clunks.</summary>
    void Gear(double mag)
    {
        int n = 1 + (int)Math.Floor(rnd.NextDouble() * 4);
        Shot("gear" + n, C.engine.gearClunk * mag, 0.9 + rnd.NextDouble() * 0.2);
    }

    void Shot(string name, double gain, double rate) => shots.Add((new BufferSource(recs[name], sr, false, 0, 0, 0, rate), gain));

    /// <summary>How loud each loop is at `rpm`: the two recorded either side of it, crossfaded at equal power on a scale of ratios.</summary>
    readonly double[] _w = new double[8];
    double[] LoopWeights(double rpm, SoundConfig.LoopDef[] loops)
    {
        var w = _w;
        Array.Clear(w);
        if (rpm <= loops[0].rpm) w[0] = 1;
        else if (rpm >= loops[^1].rpm) w[loops.Length - 1] = 1;
        else
        {
            int i = 0;
            while (rpm > loops[i + 1].rpm) i++;
            double u = Math.Log(rpm / loops[i].rpm) / Math.Log(loops[i + 1].rpm / loops[i].rpm);
            w[i] = Math.Cos(u * Math.PI / 2);
            w[i + 1] = Math.Sin(u * Math.PI / 2);
        }
        return w;
    }

    /// <summary>A source through its own gain, added into `into` (skipped, only moved on, while it is silent: the web's `gate`).</summary>
    void Add(BufferSource src, Param gain, float[] into, int n)
    {
        if (gain.Value < 1e-4 && gain.Target < 1e-4) { src.Skip(n); gain.NextBlock(); return; }
        src.Render(buf, n);
        for (int i = 0; i < n; i++) into[i] += (float)(buf[i] * gain.Next());
    }

    /// <summary>
    /// One block of 128 frames, stereo, added into `left` / `right` from `at` (the listener's place as last set).
    /// </summary>
    public void Render(float[] left, float[] right, int at)
    {
        const int n = WebAudio.Block;
        Array.Clear(mix);
        Array.Clear(toBass);
        foreach (var (name, v) in voices) Add(v.src, v.gain, v.toOut ? mix : toBass, n);
        if (voices.Count > 0)
        {
            bass.Process(toBass, n);
            tone.Process(toBass, n);
            for (int i = 0; i < n; i++) mix[i] += toBass[i];
        }
        for (int s = shots.Count - 1; s >= 0; s--)
        {
            var (src, g) = shots[s];
            src.Render(buf, n);
            for (int i = 0; i < n; i++) mix[i] += (float)(buf[i] * g);
            if (src.Ended) shots.RemoveAt(s);
        }
        if (pipes != null && pipes.Process(buf, n))
            for (int i = 0; i < n; i++) mix[i] += (float)(buf[i] * pipesGain);
        // The rattle: noise through a high pass.
        if (rattleGain.Value > 1e-4 || rattleGain.Target > 1e-4)
        {
            rattleSrc.Render(buf, n);
            rattleBand.Process(buf, n);
            for (int i = 0; i < n; i++) mix[i] += (float)(buf[i] * rattleGain.Next());
        }
        else { rattleSrc.Skip(n); rattleGain.NextBlock(); }
        if (fanGain.Value > 1e-4 || fanGain.Target > 1e-4)
        {
            fanSrc.Render(buf, n);
            fanBand.Process(buf, n);
            for (int i = 0; i < n; i++) mix[i] += (float)(buf[i] * fanGain.Next());
        }
        else { fanSrc.Skip(n); fanGain.NextBlock(); fanBand.Frequency.NextBlock(); }
        // The whine: a triangle (k-rate frequency) through a low pass.
        if (whineGain.Value > 1e-4 || whineGain.Target > 1e-4)
        {
            double dph = whineHz.NextBlock() / sr;
            for (int i = 0; i < n; i++)
            {
                whinePh += dph; if (whinePh >= 1) whinePh -= 1;
                buf[i] = (float)(whinePh < 0.25 ? 4 * whinePh : whinePh < 0.75 ? 2 - 4 * whinePh : 4 * whinePh - 4);
            }
            whineBand.Process(buf, n);
            for (int i = 0; i < n; i++) mix[i] += (float)(buf[i] * whineGain.Next());
        }
        else { whineHz.NextBlock(); whineGain.NextBlock(); }
        steering?.Render(mix, n);
        // Her panner, the engine bus and the master level.
        var (gl, gr) = panner.Gains(listener);
        double bus = C.engineBus * C.master;
        float L = (float)(gl * bus), R = (float)(gr * bus);
        for (int i = 0; i < n; i++)
        {
            left[at + i] += mix[i] * L;
            right[at + i] += mix[i] * R;
        }
    }
}
