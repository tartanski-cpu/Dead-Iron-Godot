using System;
using System.Collections.Generic;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Sound;

/// <summary>
/// What the rest of the truck sounds like, worked out from her state: the web game's src/audio/chassisModel.ts,
/// line for line (its change set 245; settings `CONFIG.audio.chassis`). It reads her wheels, springs and
/// driveline each frame and says what happened (the blows) and how much of each continuous noise there is now
/// (the feel); GroundProcessor turns those into sound. Nothing here is a script: a blow is a spring going up
/// against its rubber, a wheel landing, a tyre meeting a stone, the driveline's slack taken up, from the model's
/// own numbers.
///
/// Not yet in the port, so read as the web game reads a new truck with none: her decay record (her joints'
/// age is 0: a new truck's), greased spring pins (sim/grease.ts: every pin as dry as her age), bolts out
/// (none loose).
/// </summary>
public enum BlowKind { bump, landing, knock, topout, lash, groan, settle }

public struct Blow
{
    public BlowKind kind;
    /// <summary>How hard, 0..1.5 (1 is a hard one).</summary>
    public double mag;
    /// <summary>Which wheel (the driveline's lash has none: -1).</summary>
    public int wheel;
}

/// <summary>What she is on, as shares that sum to 1 (the model's surface).</summary>
public struct GroundMix { public double grass, gravel, earth, tarmac; }

/// <summary>How things stand with her this frame, as physical amounts (chassisModel.ts `Feel`).</summary>
public sealed class Feel
{
    public readonly List<Blow> blows = new();
    public double speed, on, slide, squelch, rough, rattle, scrape, wind, leafF, leafR, loadF, loadR, twist, wear, dryF, dryR, cargo, loose;
    public GroundMix ground;
}

/// <summary>CONFIG.audio.chassis, as the web game has it (data/sim/config.json `audio.chassis`).</summary>
public sealed class ChassisConfig
{
    public double gain = 1, cool, lug = 0.09;
    public HitDef hit;
    public FromDef topout, rattle;
    public LashDef lash;
    public SlideDef slide, wind;
    public CreakDef creak;
    public SamplesDef samples;
    public RollingDef rolling;
    public Dictionary<string, double> levels;
    public CabDef cab;

    public sealed class HitDef { public double from, full, stop, air, step; public bool bottomOnly; }
    public sealed class FromDef { public double from, speed; }
    public sealed class LashDef { public double from, full; }
    public sealed class SlideDef { public double from, full; }
    public sealed class JointDef { public double hz, slip, play, damp, stribeck, gain; }
    public sealed class FreshDef { public double least = 0.06, full = 0.6; }
    public sealed class CreakDef
    {
        public JointDef leaf, shackle, mount, cab;
        public double[] grip, heal, wear, size;
        public double rough, hull, ease;
        public double? bottom;
        public FreshDef fresh;
    }
    public sealed class SampleHit { public double bang, rattle, load, full; public double[] ring; }
    public sealed class LooseDef { public double kg, rough, speed, gap, gain, bang; public double[] len; }
    public sealed class SamplesDef
    {
        public string @base;
        public Dictionary<string, string> sets;
        public double on, full, release, spread, cargoKg;
        public double[] rest;
        public Dictionary<string, double> gain;
        public SampleHit hit;
        public LooseDef loose;
    }
    public sealed class RollingDef
    {
        public string @base;
        public Dictionary<string, string> sets;
        public Dictionary<string, double> gain, computed;
        public double @ref, curve, soft, tau, spread;
        public double[] rate, spinRate;
    }
    public sealed class CabDef { public double air, cut, structure, outside, door; }

    public static ChassisConfig FromConfigJson(string configJson)
    {
        using var doc = JsonDocument.Parse(configJson);
        return doc.RootElement.GetProperty("audio").GetProperty("chassis").Deserialize<ChassisConfig>(new JsonSerializerOptions { IncludeFields = true });
    }
}

/// <summary>One truck's memory between frames (chassisModel.ts `ChassisTracker`).</summary>
public sealed class ChassisTracker
{
    readonly ChassisConfig K;
    double[] length = Array.Empty<double>(), air = Array.Empty<double>(), share = Array.Empty<double>();
    bool[] contact = Array.Empty<bool>();
    double lastTorque;
    readonly Dictionary<BlowKind, double> lastAt = new();
    double clock, rough, leafF, leafR, twist, lastTwist, loadF = 1, loadR = 1;
    bool ready;
    readonly double[] lastPos = new double[3];
    GroundMix ground = new() { grass = 1 };
    readonly Feel feel = new();

    public ChassisTracker(ChassisConfig config) { K = config; }

    /// <summary>Forgets everything (she was moved: nothing of the last frame says anything about this one).</summary>
    public void Reset() => ready = false;

    static double clamp(double v, double lo, double hi) => Math.Min(hi, Math.Max(lo, v));

    /// <summary>The ground a truck rolls on, as weights summing to 1 (0 grass, 1 gravel, 2 tarmac, 3 a track's bare earth).</summary>
    public static GroundMix SurfaceWeights(int surface) => new() { grass = surface == 0 ? 1 : 0, gravel = surface == 1 ? 1 : 0, tarmac = surface == 2 ? 1 : 0, earth = surface == 3 ? 1 : 0 };

    /// <summary>One frame, `dt` s after the last. `surface`: what she is on. The Feel returned is kept and reused.</summary>
    public Feel Update(TruckState t, double dt, int surface)
    {
        var T = Data.SpecOf(t);
        var S = T.suspension;
        int n = t.wheels.Count;
        var blows = feel.blows;
        blows.Clear();
        double moved = Math.Sqrt(Sq(t.pos[0] - lastPos[0]) + Sq(t.pos[1] - lastPos[1]) + Sq(t.pos[2] - lastPos[2]));
        lastPos[0] = t.pos[0]; lastPos[1] = t.pos[1]; lastPos[2] = t.pos[2];
        // (Moved a long way in a step, or a long frame: a teleport, a pause. No blows from that.)
        if (dt <= 0 || dt > 0.25 || moved > 3 || length.Length != n) ready = false;
        bool first = !ready;
        if (first)
        {
            length = new double[n]; contact = new bool[n]; air = new double[n]; share = new double[n];
            for (int i = 0; i < n; i++) { length[i] = t.wheels[i].length; contact[i] = t.wheels[i].contact; share[i] = t.wheels[i].load; }
            lastTorque = t.engine.torque;
            lastTwist = Articulation(t);
            leafF = leafR = twist = 0;
            loadF = loadR = 1;
            ready = true;
        }
        double step = Math.Max(dt, 1e-3);
        clock += dt > 0 && dt < 0.25 ? dt : 0;
        bool may(BlowKind kind)
        {
            if (first || clock - (lastAt.TryGetValue(kind, out var a) ? a : -9) < K.cool) return false;
            lastAt[kind] = clock;
            return true;
        }
        double work = 0;
        // (How far off its stop a spring may be and still creak, m: `creak.bottom`, null for anywhere.)
        double bottom = K.creak.bottom ?? double.PositiveInfinity;
        bool deep = false;
        double lF = 0, lR = 0, onF = 0, onR = 0, standF = 0, standR = 0;
        for (int i = 0; i < n; i++)
        {
            var w = t.wheels[i];
            double len = w.length;
            double was = length[i];
            // How fast the spring is going up against its stop (m/s): positive compressing.
            double comp = (was - len) / step;
            work += Math.Abs(comp);
            // In the air: the spring hanging (no contact). The time is kept to know a landing from a touch.
            if (!w.contact) air[i] += dt;
            double aired = air[i];
            double sh = share[i];
            bool onStop = len <= S.minLength + K.hit.stop;
            double loud(double v) => clamp(v / K.hit.full, 0.08, 1.5);
            if (!first)
            {
                bool only = K.hit.bottomOnly;
                if (w.contact && !contact[i] && aired >= K.hit.air)
                {
                    // A wheel coming back down: the harder for the time it fell (v = g t, a good part of it taken by the spring).
                    double v = Math.Max(comp, 9.81 * Math.Min(aired, 0.8) * 0.5);
                    if (v > K.hit.from && (onStop || !only) && may(BlowKind.landing)) blows.Add(new Blow { kind = BlowKind.landing, mag = loud(v) * (onStop ? 1.25 : 1), wheel = i });
                }
                else if (w.contact && comp > K.hit.from && onStop)
                {
                    if (may(BlowKind.bump)) blows.Add(new Blow { kind = BlowKind.bump, mag = loud(comp), wheel = i });
                }
                else if (!only && w.contact && comp > K.hit.from && sh > 500 && w.load - sh > K.hit.step * sh)
                {
                    // A tyre meeting a stone: its load leaps while the spring moves fast, short of the stop.
                    if (may(BlowKind.knock)) blows.Add(new Blow { kind = BlowKind.knock, mag = loud(comp), wheel = i });
                }
                else if (!only && -comp > K.topout.from && len >= S.maxLength - 0.015)
                {
                    if (may(BlowKind.topout)) blows.Add(new Blow { kind = BlowKind.topout, mag = loud(-comp), wheel = i });
                }
                // (The leaves: the spring on each end working fastest, with its sense; only one closed to within `creak.bottom` of its stop.)
                if (len <= S.minLength + bottom) deep = true;
                if ((w.contact || contact[i]) && len <= S.minLength + bottom)
                {
                    if (i < 2) { if (Math.Abs(comp) > Math.Abs(lF)) lF = comp; }
                    else if (Math.Abs(comp) > Math.Abs(lR)) lR = comp;
                }
            }
            if (i < 2) { onF += w.contact ? w.load : 0; standF += sh; }
            else { onR += w.contact ? w.load : 0; standR += sh; }
            if (w.contact) air[i] = 0;
            length[i] = len;
            contact[i] = w.contact;
            share[i] = sh + (w.load - sh) * Math.Min(1, dt / 1.2);
        }
        // The leaves and the frame working: eased, and nothing from a tank's torsion bars.
        double tw = Articulation(t);
        double twistRate = first || !deep ? 0 : (tw - lastTwist) / step;
        lastTwist = tw;
        var C = K.creak;
        double leaves = T.track != null ? 0 : 1;
        double easeC = Math.Min(1, dt / C.ease);
        leafF += (clamp(lF, -3, 3) * leaves - leafF) * easeC;
        leafR += (clamp(lR, -3, 3) * leaves - leafR) * easeC;
        loadF += (clamp(standF > 100 ? onF / standF : 1, 0, 3) - loadF) * easeC;
        loadR += (clamp(standR > 100 ? onR / standR : 1, 0, 3) - loadR) * easeC;
        twist += (clamp(twistRate, -3, 3) * (T.track != null ? C.hull : 1) - twist) * easeC;
        // The driveline's slack: the torque through the clutch jumping (taking up and letting go) is a clunk.
        double jump = Math.Abs(t.engine.torque - lastTorque);
        lastTorque = t.engine.torque;
        if (!first && t.engine.locked && jump > K.lash.from && may(BlowKind.lash)) blows.Add(new Blow { kind = BlowKind.lash, mag = clamp((jump - K.lash.from) / (K.lash.full - K.lash.from), 0.1, 1.2), wheel = -1 });

        // How rough: the springs' average speed, slowly following (a rough patch rattles on after the blow).
        double avg = n > 0 ? work / n : 0;
        rough += (clamp(avg / 0.6, 0, 1) - rough) * Math.Min(1, dt / (avg / 0.6 > rough ? 0.08 : 0.4));
        double vv = Math.Abs(t.speed);
        double moving = clamp((vv - K.rattle.speed) / 2, 0, 1);
        double rattle = rough > K.rattle.from ? clamp((rough - K.rattle.from) / (1 - K.rattle.from), 0, 1) * moving : 0;

        // The tyres: by what she is on (eased over from one ground to the next), and how many are down.
        var goal = SurfaceWeights(surface);
        double ease = Math.Min(1, dt / 0.35);
        ground.grass += (goal.grass - ground.grass) * ease;
        ground.gravel += (goal.gravel - ground.gravel) * ease;
        ground.earth += (goal.earth - ground.earth) * ease;
        ground.tarmac += (goal.tarmac - ground.tarmac) * ease;
        int down = 0;
        double soft = 0;
        foreach (var w in t.wheels) { if (!w.contact) continue; down++; soft += w.soft; }
        double on = n > 0 ? (double)down / n : 0;
        // Sliding: the tread going faster or slower than the ground (wheelspin, a locked wheel) and her travel across her heading (a drift).
        double spin = 0;
        foreach (var w in t.wheels) if (w.contact) spin = Math.Max(spin, Math.Abs(w.slip));
        double qx = t.quat[0], qy = t.quat[1], qz = t.quat[2], qw = t.quat[3];
        double side = t.vel[0] * (1 - 2 * (qy * qy + qz * qz)) + t.vel[1] * 2 * (qx * qy + qw * qz) + t.vel[2] * 2 * (qx * qz - qw * qy);
        double lateral = vv > 1.5 || Math.Abs(side) > 1.2 ? Math.Abs(side) : 0;
        double slide = on * Math.Max(clamp((spin - K.slide.from) / K.slide.full, 0, 1), clamp((lateral - K.slide.from) / K.slide.full, 0, 1));
        // (Soft ground is heard only as the tread works in it: rolling, or spinning on the spot.)
        double working = clamp((Math.Max(vv, spin) - 0.2) / 1.3, 0, 1);
        double squelch = down > 0 ? clamp((soft / down - 0.4) / 0.5, 0, 1) * working : 0;

        // Her body dragging: the points that have gripped the ground, as she moves along it.
        int touching = 0;
        if (t.scrape != null) foreach (var s in t.scrape) if (s != null) touching++;
        double scrape = clamp(touching / 3.0, 0, 1) * clamp(vv / 2.5, 0, 1);

        double wear = C.wear[0] + (C.wear[1] - C.wear[0]) * clamp(JointAge(t), 0, 1);
        var f = feel;
        f.speed = vv < 0.25 ? 0 : vv;
        f.on = on;
        f.ground = new GroundMix { grass = ground.grass * on, gravel = ground.gravel * on, earth = ground.earth * on, tarmac = ground.tarmac * on };
        f.slide = slide;
        f.squelch = squelch;
        f.rough = rough;
        f.rattle = rattle;
        f.scrape = scrape;
        f.wind = Math.Pow(clamp((vv - K.wind.from) / (K.wind.full - K.wind.from), 0, 1), 2);
        f.leafF = leafF; f.leafR = leafR; f.loadF = loadF; f.loadR = loadR; f.twist = twist;
        f.wear = wear;
        // (sim/grease.ts springWear(t, 1, end): no grease in the port yet, so every pin is dry.)
        f.dryF = 1; f.dryR = 1;
        f.cargo = (t.cargo ?? 0) >= K.samples.cargoKg ? 1 : 0;
        f.loose = 0;
        return f;
    }

    static double Sq(double x) => x * x;

    /// <summary>How old her joints are (her decay record's age): the port has no decay record yet, so a new truck's.</summary>
    public static double JointAge(TruckState t) => 0;

    /// <summary>How twisted her frame is (m): the front axle's tilt (left spring less right) less the rear's (the bogie's mean).</summary>
    public static double Articulation(TruckState t)
    {
        var w = t.wheels;
        if (w.Count < 4) return 0;
        double rear = 0;
        int axles = 0;
        for (int i = 2; i + 1 < w.Count; i += 2) { rear += w[i].length - w[i + 1].length; axles++; }
        return w[0].length - w[1].length - rear / axles;
    }
}
