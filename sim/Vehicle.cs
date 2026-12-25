using System;
using System.Collections.Generic;
using static DeadIron.Sim.M;

namespace DeadIron.Sim;

/// <summary>
/// The truck as a vehicle (the web game's sim/vehicle.ts): one rigid chassis on ray-cast wheels,
/// with the engine and driveline turning them and the ground (hard, soft or bog) pushing back. No
/// physics engine: everything she does is worked out here, in small fixed steps.
///
/// Each step:
///   1. Suspension. From each wheel's mounting a ray goes down (her own down) to the ground; the
///      spring and damper there give the wheel's load. A wheel sunk into mud meets the ground lower.
///   2. Driveline. Engine, clutch, gearbox, transfer box, differentials, brakes and the tyres' grip
///      solved together (Driveline), giving each wheel's spin and each tyre's drive or braking force.
///   3. Tyres sideways, and the mud's drag, from how each contact patch is moving.
///   4. All those forces, the winch cable's and gravity move the chassis (Euler's equations).
///   5. Wheels in soft ground settle, spinning ones dig in, rolling ones climb out; the ground keeps the mark.
///
/// Ported line for line. Not in this stage (the world has none of them yet): planks and ramps, loose (sawn) logs,
/// bridges, a lorry's deck, drawbars, ropes, hand winches, the barn crane, jacks, the spade
/// anchor, the soft-bodied shell, another truck's hook on her.
/// </summary>
public static class Vehicle
{
    const double G = Kit.G;

    public static double HandPullOf(TruckState t) => t.handbrake ? (t.handPull ?? 1) : 0;
    public static double HandBite(double pull, double[] bite) => clamp((pull - bite[0]) / (bite[1] - bite[0]), 0, 1);

    /// <summary>
    /// A truck standing at (x, z) on the ground, facing `yaw` (rad about +y; 0 faces -z). `roll` (rad, + onto her
    /// right side): found on her side. `decay`: a wreck, her water, oil, tyres and brakes as her age has left them.
    /// </summary>
    public static TruckState NewTruck(Ground ground, string id, double x, double z, double yaw, string condition = "healthy", string kind = "ranger", double roll = 0, Decay decay = null)
    {
        var pack = Data.Pack(kind);
        var T = pack.spec;
        var K = Kit.Of(T);
        var systems = Systems.New(T, condition);
        if (decay != null && condition != "healthy") Decay.Apply(T, systems, decay);
        bool jumped = condition == "jumped";
        var engine = Engine.New(condition == "healthy" || jumped ? 1 : 0);
        if (jumped) { engine.running = true; engine.rpm = T.engine.idleRpm; }
        var q = new Q().setFromAxisAngle(new V3(0, 1, 0), yaw);
        if (roll != 0) q.multiply(new Q().setFromAxisAngle(new V3(0, 0, 1), -roll));
        var t = new TruckState
        {
            spec = kind,
            id = id,
            pos = new[] { x, ground.SurveyHeight(x, z) + K.COM.y + Math.Abs(Math.Sin(roll)) * 0.25, z },
            quat = new[] { q.x, q.y, q.z, q.w },
            master = jumped,
            stop = condition != "healthy" && !jumped,
            gone = Loose.GoneAtStart(kind, decay),
            engine = engine,
            systems = systems,
            winch = new WinchState { cable = T.winch.minCable },
            jib = T.crane != null ? new JibState { slew = T.crane.stowDeg * Math.PI / 180, luff = T.crane.startDeg * Math.PI / 180 } : null,
        };
        // (A door or a bonnet panel that is not there is open.)
        foreach (var g in t.gone)
            switch (Loose.PlaceOf(kind, g))
            {
                case { drawn: "door" } p: t.doors[p.side ?? 0] = true; break;
                case { drawn: "bonnet" } p: t.bonnet[p.side ?? 0] = true; break;
                case { drawn: "lid" }: t.bonnet[0] = t.bonnet[1] = true; break;
            }
        Refit(t);
        for (int i = 0; i < K.MOUNTS.Count; i++)
        {
            var m = K.MOUNTS[i];
            double length = T.track != null ? m.p.y + K.COM.y - T.wheel.radius : Kit.RestLength(T, m.front);
            var w = new WheelState { length = length, load = K.QUARTER };
            // (A wreck's tyres may be down and her rear brakes rusted on; a road wheel under a track has neither.)
            if (decay != null && condition != "healthy" && T.track == null)
            {
                w.pressure = i < decay.tyres.Length ? decay.tyres[i] : 1;
                w.seized = i >= 2 && decay.brakes[i % 2] ? 1 : 0;
            }
            t.wheels.Add(w);
        }
        t.decay = decay;
        Faults.AtStart(t, condition);
        if (!t.engine.running) t.systems.volts = Systems.RestVolts(T, t.systems);
        return t;
    }

    /// <summary>What the step works out for a wheel on the ground.</summary>
    sealed class Contact
    {
        public bool on;
        public V3 point = new(), n = new(), f = new(), s = new();
        public double vx, vy, load, mu, slipPeak, anglePeak, slide = 1, side = 1, rut, plough, pit, soft;
        /// <summary>On a boulder or slab of a rock garden (sim/Boulders.cs): `edge` is the stone's push there.</summary>
        public bool rock;
        /// <summary>On a fallen log's bark (sim/Logs.cs): `edge` is the log's push there too.</summary>
        public bool log;
        /// <summary>On a laid plank (sim/Planks.cs).</summary>
        public PlankLine plank;
        public V3 edge = new();
        public Tread tread = Parts.OwnTread;
        public Coupling tyre;
    }
    static readonly Contact[] contacts = MakeContacts();
    static Contact[] MakeContacts() { var c = new Contact[16]; for (int i = 0; i < 16; i++) c[i] = new Contact(); return c; }

    // Scratch values (the step makes no garbage of its own).
    static readonly V3 pos = new(), vel = new(), angVel = new(), right = new(), up = new(), fwd = new(), force = new(), torque = new(),
        hp = new(), arm = new(), vPoint = new(), tmp = new(), tmp2 = new(), winchForce = new(), hookForce = new(), towP = new(), towV = new();
    static readonly Q quat = new(), qInv = new(), dq = new();
    static readonly double[] nrm = { 0, 1, 0 };
    static readonly List<Obstacle> NEAR = new();
    static readonly string[] WHEEL_SLOT = MakeSlots();
    static string[] MakeSlots() { var s = new string[16]; for (int i = 0; i < 16; i++) s[i] = "wheel" + i; return s; }
    /// <summary>How much of a track's share of ground a bare road wheel bears on.</summary>
    const double BARE_WHEEL = 0.25;

    /// <summary>A truck given what her kind's refit has and she has not (a new one, or one from an older save): a rotator's lines and second pair of legs.</summary>
    public static void Refit(TruckState t)
    {
        var T = Data.SpecOf(t);
        int n = T.lines?.Length ?? 0;
        if (n > 0)
        {
            t.lines ??= new List<WinchState>();
            while (t.lines.Count < n) t.lines.Add(new WinchState { cable = T.lines[t.lines.Count].minCable });
        }
        if (t.jib == null) return;
        int legs = T.crane.legs?.frontZ != null ? 4 : 2;
        if (t.jib.legs.Length != legs) Array.Resize(ref t.jib.legs, legs);
        if (t.jib.legLoad.Length != legs) Array.Resize(ref t.jib.legLoad, legs);
    }

    static void Push(V3 f, V3 at)
    {
        force.add(f);
        torque.add(arm.subVectors(at, pos).cross(f));
    }

    /// <summary>The velocity of a point fixed to the chassis (world).</summary>
    static readonly V3 spadeV = new(), spadeBack = new();
    // (The overhead crane's wire on a slung truck: sim/Gantry.cs.)
    static readonly V3 slungV = new(), slungD = new();
    static readonly double[] spadeAt = new double[3];
    static V3 PointVelocity(V3 at, V3 o) => o.subVectors(at, pos).cross(angVel).negate().add(vel);

    /// <summary>The road wheels' angles for a steering position (-1..1): the inner wheel turns more (Ackermann).</summary>
    static (double, double) SteerAngles(VehicleSpec T, double WHEELBASE, double steer)
    {
        double max = T.steering.maxDeg * Math.PI / 180;
        double inner = Math.Abs(steer) * max;
        if (inner < 1e-4) return (0, 0);
        double half = T.axles.front.halfTrack;
        double radius = WHEELBASE / Math.Tan(inner);
        double outer = Math.Atan(WHEELBASE / (radius + 2 * half));
        return steer > 0 ? (outer, inner) : (-inner, -outer);
    }

    /// <summary>A hard hit crushing the tyre onto its rim may pinch a hole in it (change set 378): decided by a hash of the place, no random stream.</summary>
    static void Pinch(Ground ground, TruckState t, int i, string slot, WheelState w, Contact c, double closing, Puncture P)
    {
        // (A boulder's granite cuts as the stoniest ground does.)
        double g = c.rock ? 1 : c.plank != null || c.log ? P.stony[0] : P.stony[ground.Surface(c.point.x, c.point.z)] * (1 - w.soft);
        double at = P.hit * (c.tread.cut ?? 1) * (P.soft + (1 - P.soft) * w.pressure);
        double over = (closing * g - at) / P.span;
        if (over <= 0) return;
        double h = Math.Sin(c.point.x * 12.9898 + c.point.z * 78.233 + i * 37.719) * 43758.5453;
        if (over < 1 && h - Math.Floor(h) > over) return;
        double hole = lerp(P.hole[0], P.hole[1], clamp(over, 0, 1));
        if (hole > Parts.FaultIn(t, slot, "punctured")) Parts.SetFault(t, slot, "punctured", hole);
    }

    /// <summary>A tyre run on its rim tears its walls: its hole grows, and at 1 it is off the rim.</summary>
    static void Chew(TruckState t, int i, double grow)
    {
        string slot = WHEEL_SLOT[i];
        if (t.fit == null || !t.fit.TryGetValue(slot, out var f) || !f.faults.ContainsKey("punctured")) { Parts.SetFault(t, slot, "punctured", grow); return; }
        f.faults["punctured"] = Math.Min(1, f.faults["punctured"] + grow);
        if (f.faults["punctured"] >= 1 && !(Parts.FaultIn(t, slot, "noTyre") > 0.5)) Parts.SetFault(t, slot, "noTyre", 1);
    }

    /// <summary>How far over its place at rest a jack's head is when it just meets an axle's underside, as she stands now (the jacks' rule in `Step`).</summary>
    public static double JackLift(TruckState t, int wheel, Ground ground)
    {
        var T = Data.SpecOf(t);
        var m = Kit.Of(T).MOUNTS[wheel].p;
        double low = m.y - T.suspension.maxLength - T.running.jack.foot;
        var at = DesignToWorld(t, new[] { m.x + T.com[0], low + T.com[1], m.z + T.com[2] });
        return at[1] - ground.Height(at[0], at[2]) - low - T.com[1];
    }

    /// <summary>A tracked kind's tracks thrown by scrubbing while slack, and walked back on (run 4, H2).</summary>
    static void StepTracks(TruckState t, TrackSpec TR, double[] sprocket, double R, double dt, Action<string> emit)
    {
        var S = t.slack;
        if (S == null) return;
        for (int s = 0; s < 2; s++)
        {
            string slot = s == 1 ? "trackR" : "trackL";
            if (!S.on[s]) { S.scrub[s] = 0; continue; }
            double thrown = Parts.FaultIn(t, slot, "thrown"), v = Math.Abs(sprocket[s]) * R;
            if (thrown > 0)
            {
                if (Parts.FaultIn(t, slot, "broken") > 0) continue;
                if (v > 0.02 && v < TR.walkSpeed && Math.Abs(t.steerActual) < TR.walkSteer)
                {
                    double left = Math.Max(0, thrown - v * dt / TR.walkOn);
                    Parts.SetFault(t, slot, "thrown", left);
                    if (left == 0) emit("clunk");
                }
                continue;
            }
            // On, but slack: how hard is it scrubbing? (Her ends' sideways speed, as she turns.)
            double scrub = Math.Abs(t.angVel[1]) * Math.Abs(TR.stations[0]);
            S.scrub[s] = scrub > TR.throwScrub && v > 0.05 ? S.scrub[s] + dt : Math.Max(0, S.scrub[s] - dt);
            if (S.scrub[s] > TR.throwTime)
            {
                Parts.SetFault(t, slot, "thrown", 1);
                S.scrub[s] = 0;
                emit("clunk");
            }
        }
    }

    /// <summary>
    /// One small step of the truck (`dt` s: a quarter of the simulation's tick). `emit` reports the
    /// engine starting, stalling and stopping, the winch slipping. `others`: the other trucks as posts.
    /// </summary>
    /// <summary>How far heaped mud lifts a wheel at (x, z) (0 with the web game's dig map).</summary>
    static double Lift(IDig dig, double x, double z) => dig != null ? dig.LiftAt(x, z) : 0;

    static readonly List<PlankLine> NO_PLANKS = new();
    /// <summary>The plank a wheel's point is on (set by `Under`), and how far the ground is below its underside there.</summary>
    static PlankLine onPlank;
    static double onGap;
    /// <summary>The height of what is under a wheel at (x, z): the ground less the wheel's own sinkage, or a plank's top if one lies there higher (the web game's underWheel). Sets `onPlank`.</summary>
    static double Under(Ground ground, IDig dig, double x, double z, double sink, List<PlankLine> planks)
    {
        double g = ground.Height(x, z) + Lift(dig, x, z) - sink;
        onPlank = null;
        foreach (var p in planks)
        {
            if (Planks.Top(p, x, z, ground, dig, out double top, out double gap) && top > g)
            {
                g = top;
                onPlank = p;
                onGap = gap;
            }
        }
        return g;
    }

    /// <summary>The ground's up tilted by the slope of any heap on it (a berm's side pushes a tyre off it). Nothing changes where there is none.</summary>
    static void HeapNormal(IDig dig, double x, double z, double[] n)
    {
        if (dig == null) return;
        const double e = 0.1;
        double gx = (dig.LiftAt(x + e, z) - dig.LiftAt(x - e, z)) / (2 * e);
        double gz = (dig.LiftAt(x, z + e) - dig.LiftAt(x, z - e)) / (2 * e);
        if (gx == 0 && gz == 0) return;
        double ax = n[0] / n[1] - gx, az = n[2] / n[1] - gz;
        double l = M.len3(ax, 1, az);
        n[0] = ax / l; n[1] = 1 / l; n[2] = az / l;
    }

    public static void Step(TruckState t, double dt, Ground ground, Action<string> emit, List<Obstacle> others = null, IDig dig = null, List<PlankLine> planks = null, IReadOnlyDictionary<string, TruckState> trucks = null)
    {
        planks ??= NO_PLANKS;
        var T = Data.SpecOf(t);
        var kit = Kit.Of(T);
        double R = kit.R, WHEELBASE = kit.WHEELBASE, QUARTER = kit.QUARTER, BEARING = kit.BEARING, HULL_LIFT = kit.HULL_LIFT, HULL_SLAB = kit.HULL_SLAB;
        var COM = kit.COM;
        var MOUNTS = kit.MOUNTS;
        var BODY_POINTS = kit.BODY_POINTS;
        var BUMPER_POINTS = kit.BUMPER_POINTS;
        var DG = Data.Config.dig;
        var S = T.suspension;
        var TY = T.tyre;
        double PATCH = T.wheel.patch ?? 1;
        var PU = T.running.puncture;
        var M_ = Data.Config.truck.mud;
        var SURFACES = Data.Config.truck.surfaces;
        pos.set(t.pos[0], t.pos[1], t.pos[2]);
        vel.set(t.vel[0], t.vel[1], t.vel[2]);
        angVel.set(t.angVel[0], t.angVel[1], t.angVel[2]);
        quat.set(t.quat[0], t.quat[1], t.quat[2], t.quat[3]);
        right.set(1, 0, 0).applyQuaternion(quat);
        up.set(0, 1, 0).applyQuaternion(quat);
        fwd.set(0, 0, -1).applyQuaternion(quat);
        double own = T.mass - Parts.GoneMass(t);
        force.set(0, -own * G, 0);
        torque.set(0, 0, 0);
        double cargo = t.cargo ?? 0;
        // Another truck's winch cable on her: its pull, where it is hooked.
        if (t.pulled != null) Push(tmp.set(t.pulled.f[0], t.pulled.f[1], t.pulled.f[2]), hp.set(t.pulled.at[0], t.pulled.at[1], t.pulled.at[2]));
        // A rotator's lines on her, each its own pull.
        if (t.pulls != null) foreach (var p in t.pulls.Values) Push(tmp.set(p.f[0], p.f[1], p.f[2]), hp.set(p.at[0], p.at[1], p.at[2]));
        // A kinetic rope on her (sim/Rope.cs).
        if (t.snatch != null) Push(tmp.set(t.snatch.f[0], t.snatch.f[1], t.snatch.f[2]), hp.set(t.snatch.at[0], t.snatch.at[1], t.snatch.at[2]));
        // Lifting bags under her (sim/LiftBag.cs).
        if (t.haul != null) foreach (var h in t.haul) Push(tmp.set(h.f[0], h.f[1], h.f[2]), hp.set(h.at[0], h.at[1], h.at[2]));
        // THE BARN'S OVERHEAD CRANE'S HOOK on her (sim/Gantry.cs, the web game's change set 361): the wire
        // from its drum to where it takes her, a stiff spring that only pulls (it stretches `gantry.stretch`
        // m at its rated load), damped by a share of critical for her mass (so a Scout and a Colossus hang
        // alike). Worked out in each of her small steps, as stiff as it is. Hanging, the slings' rub and
        // the hook's swivel steady her swing (against the trolley's own motion) and her turning (`gantry.swing`).
        if (t.slung != null)
        {
            var SL = t.slung;
            var GY = Data.Config.gantry;
            hp.set(SL.at[0], SL.at[1], SL.at[2]).sub(COM).applyQuaternion(quat).add(pos);
            PointVelocity(hp, slungV).sub(tmp2.set(SL.topVel[0], SL.topVel[1], SL.topVel[2]));
            slungD.set(SL.top[0] - hp.x, SL.top[1] - hp.y, SL.top[2] - hp.z);
            double d = slungD.length();
            if (d > SL.cable && d > 1e-6)
            {
                slungD.multiplyScalar(1 / d);
                double k = GY.rated * G / GY.stretch;
                double c = GY.damping * 2 * Math.Sqrt(k * Math.Max(50, own));
                // (How fast the gap from the drum grows: her point going away from it.)
                double opening = -slungV.dot(slungD);
                double f = Math.Max(0, k * (d - SL.cable) + c * opening);
                if (f > 0)
                {
                    Push(tmp.copy(slungD).multiplyScalar(f), hp);
                    SL.tension = Math.Max(SL.tension, f);
                    // (Her swing, across the wire, and her turning about the upright.)
                    slungV.addScaledVector(slungD, -slungV.dot(slungD));
                    Push(tmp.copy(slungV).multiplyScalar(-GY.swing * own), hp);
                    angVel.y *= Math.Exp(-GY.swing * dt);
                }
            }
        }
        // HER SPADE ANCHOR (sim/Spade.cs): wound down by its button, its blade bites the ground at her
        // tail. Pulled back (her own winch hauling a casualty in pulls her tail-first), it is a stiff
        // spring and damper from where it bit, up to what the ground holds; past that it ploughs back,
        // setting deeper. Driven forward, it rides out of its bite and drags.
        if (T.spade != null)
        {
            var SP = T.spade;
            var sp = Spade.Of(t);
            Spade.Wind(SP, sp, dt);
            sp.load = 0;
            if (sp.down >= 0.98)
            {
                Spade.Tip(SP, sp.down, spadeAt);
                hp.set(spadeAt[0], spadeAt[1], spadeAt[2]).sub(COM).applyQuaternion(quat).add(pos);
                // (Her tail's way, level.)
                spadeBack.set(-fwd.x, 0, -fwd.z);
                double bl = spadeBack.length();
                if (hp.y > ground.Height(hp.x, hp.z) + 0.15 || bl < 0.3) sp.at = null;
                else
                {
                    spadeBack.multiplyScalar(1 / bl);
                    sp.at ??= new[] { hp.x, hp.z };
                    PointVelocity(hp, spadeV);
                    double e = (hp.x - sp.at[0]) * spadeBack.x + (hp.z - sp.at[1]) * spadeBack.z;
                    double vb = spadeV.x * spadeBack.x + spadeV.z * spadeBack.z;
                    if (e >= 0)
                    {
                        double hold = Spade.Hold(SP, sp, ground, hp.x, hp.z);
                        double f = SP.stiffness * e + SP.damping * vb;
                        if (SP.stiffness * e > hold)
                        {
                            // Over what the ground holds: it ploughs back to where it holds just that, setting deeper.
                            double moved = e - hold / SP.stiffness;
                            sp.at[0] += spadeBack.x * moved;
                            sp.at[1] += spadeBack.z * moved;
                            sp.sink = Math.Min(1, sp.sink + moved / SP.setLength);
                            f = hold;
                        }
                        f = clamp(f, 0, hold);
                        if (f > 0) Push(tmp.copy(spadeBack).multiplyScalar(-f), hp);
                        sp.load = f;
                    }
                    else
                    {
                        // Going forward: out of its bite, dragged along.
                        sp.at[0] += spadeBack.x * e;
                        sp.at[1] += spadeBack.z * e;
                        sp.sink = 0;
                        double drag = SP.plough * clamp(-vb / 0.2, 0, 1);
                        if (drag > 0) Push(tmp.copy(spadeBack).multiplyScalar(drag), hp);
                    }
                }
            }
        }
        double laden = own + cargo;

        // The road wheels follow the steering wheel at their own pace.
        double steerStep = T.steering.rate * dt;
        t.steerActual += clamp(t.steer - t.steerActual, -steerStep, steerStep);
        // (A front tyre down on pressure pulls her toward its side: change set 299.)
        double pulled = t.steerActual;
        if (T.track == null && t.wheels.Count > 1)
        {
            var PP = T.running.puncture;
            double a0 = 1 - t.wheels[1].pressure, a1 = 1 - t.wheels[0].pressure;
            double pull = PP.pull * (a0 * a0 - a1 * a1);
            if (pull != 0) pulled = clamp(pulled + pull * clamp(Math.Abs(t.speed) / PP.pullFull, 0, 1), -1, 1);
        }
        var (steerL, steerR) = SteerAngles(T, WHEELBASE, pulled);

        int N = t.wheels.Count;
        var TR = T.track;
        bool off0 = false, off1 = false; // (a track thrown or broken: not in this stage)
        bool TrackOff(int s) => s == 0 ? off0 : off1;

        // ---- 1. suspension: each wheel's ray, spring and load ----
        var RG = T.running;
        // (Whether she is in a rock garden's stones at all: most of the time she is nowhere near one.)
        var rocks = ground.Rocks;
        bool rocky = rocks != null && rocks.Near(pos.x, pos.z, 8);
        var logs = ground.Fallen;
        bool logged = logs != null && logs.Near(pos.x, pos.z, 8);
        for (int i = 0; i < N; i++)
        {
            var w = t.wheels[i];
            var m = MOUNTS[i];
            var c = contacts[i];
            string slot = WHEEL_SLOT[i];
            bool off = t.gone.Contains(slot);
            if (!off)
            {
                double perished = Parts.FaultIn(t, slot, "perished");
                if (perished > 0) w.pressure = Math.Max(0, w.pressure - perished * RG.perishedLeak * dt);
                double holed = Parts.FaultIn(t, slot, "punctured");
                if (holed > 0) w.pressure = Math.Max(0, w.pressure - holed * RG.puncture.leak * dt);
                if (Parts.FaultIn(t, slot, "noTyre") > 0.5 || Parts.FaultIn(t, slot, "broken") > 0.5) w.pressure = 0;
            }
            c.on = false;
            c.tyre = null;
            FittedPart fp = null;
            if (!off) t.fit?.TryGetValue(slot, out fp);
            c.tread = off ? Parts.OwnTread : Parts.TreadOf(fp?.part);
            w.steer = m.front ? (i == 0 ? steerL : steerR) : 0;
            hp.copy(m.p).applyQuaternion(quat).add(pos);
            double down = -up.y;
            double len = double.PositiveInfinity;
            c.rock = false;
            c.log = false;
            c.plank = null;
            if (down < -T.suspension.sideways)
            {
                // Where the ray meets the ground (lowered by how far this wheel has sunk): two rounds.
                // (Mud heaped on the survey, where the ground keeps it, lifts her: the soil map's berms and spoil.)
                // (Or a plank's top, where one lies under the wheel: sim/Planks.cs.)
                double ray = (hp.y - Under(ground, dig, hp.x, hp.z, w.sink, planks)) / -down;
                for (int k = 0; k < 2; k++)
                {
                    c.point.copy(hp).addScaledVector(up, -ray);
                    ray += (c.point.y - Under(ground, dig, c.point.x, c.point.z, w.sink, planks)) / -down;
                }
                c.point.copy(hp).addScaledVector(up, -ray);
                c.plank = onPlank;
                double rWheel = off ? R * RG.drum : R - TY.flatDrop * (1 - w.pressure);
                // A log's round side met by the round tyre (sim/Logs.cs, change set 373): one lying across
                // her way holds the wheel back as a kerb does, and one along it carries her on its crown.
                if (logged && logs.Against(hp.x, hp.y, hp.z, rWheel) && logs.HoldGround > c.point.y + 0.002)
                {
                    ray = (hp.y - logs.HoldGround) / -down;
                    c.point.set(logs.HoldP[0], logs.HoldP[1], logs.HoldP[2]);
                    c.edge.set(logs.HoldN[0], logs.HoldN[1], logs.HoldN[2]);
                    c.log = true;
                    c.plank = null;
                    onGap = 0;
                }
                // A boulder of a rock garden met by the round tyre (sim/Boulders.cs, change set 457): a round
                // against a round in the wheel's own plane, its axle turned by her steering.
                if (rocky)
                {
                    double ax = right.x * Math.Cos(w.steer) - fwd.x * Math.Sin(w.steer);
                    double az = right.z * Math.Cos(w.steer) - fwd.z * Math.Sin(w.steer);
                    double al = len2(ax, az);
                    if (al > 0.2 && rocks.Against(hp.x, hp.y, hp.z, rWheel, ax / al, az / al, T.wheel.width * 0.5) && rocks.HoldGround > c.point.y + 0.002)
                    {
                        ray = (hp.y - rocks.HoldGround) / -down;
                        c.point.set(rocks.HoldP[0], rocks.HoldP[1], rocks.HoldP[2]);
                        c.edge.set(rocks.HoldN[0], rocks.HoldN[1], rocks.HoldN[2]);
                        c.rock = true;
                        c.log = false;
                        c.plank = null;
                        onGap = 0;
                    }
                }
                len = ray - rWheel;
            }
            if (len >= S.maxLength)
            {
                w.length = S.maxLength;
                w.contact = false;
                w.load = 0;
                if (dig != null && len < double.PositiveInfinity) w.dug = dig.DepthAt(c.point.x, c.point.z);
                else if (double.IsPositiveInfinity(len)) w.dug = 0;
                continue;
            }
            double was = w.length;
            w.length = Math.Max(S.minLength, len);
            double closing = -PointVelocity(hp, vPoint).dot(up);
            double rimAt = S.minLength + RG.puncture.give * (1 - w.pressure);
            if (len < rimAt && was > rimAt + 1e-4 && closing > 0 && TR == null && !off) Pinch(ground, t, i, slot, w, c, closing, RG.puncture);
            Parts.CornerSprings(t, T, i, out var csk, out var csdrop, out var csc);
            double load = Math.Max(0, m.stiffness * csk * (S.maxLength - csdrop - w.length)) + m.damping * csc * closing;
            if (len < S.minLength) load += S.bumpStiffness * (S.minLength - len) + S.bumpDamping * Math.Max(0, closing);
            load = Math.Max(0, load);
            w.contact = load > 0;
            w.load = load;
            if (!w.contact) continue;

            ground.Normal(c.point.x, c.point.z, nrm);
            HeapNormal(dig, c.point.x, c.point.z, nrm);
            c.n.set(nrm[0], nrm[1], nrm[2]);
            // (Against a stone: the way it pushes, from where they touch to the wheel's centre.)
            if (c.rock || c.log) c.n.copy(c.edge);
            c.f.copy(fwd).multiplyScalar(Math.Cos(w.steer)).addScaledVector(right, Math.Sin(w.steer));
            c.f.addScaledVector(c.n, -c.f.dot(c.n)).normalize();
            c.s.crossVectors(c.f, c.n);
            PointVelocity(c.point, vPoint);
            c.vx = vPoint.dot(c.f);
            c.vy = vPoint.dot(c.s);
            c.load = load;
            c.on = true;
            w.soft = ground.Softness(c.point.x, c.point.z);
            c.rut = 0;
            if (dig != null)
            {
                if (Math.Abs(c.vx) > 0.05)
                {
                    double a = sign(c.vx) * DG.ahead;
                    double ax = c.point.x + c.f.x * a, az = c.point.z + c.f.z * a;
                    double b = DG.tread * 0.7;
                    w.dug = Math.Max(dig.DepthAt(ax, az), Math.Max(dig.DepthAt(ax + c.s.x * b, az + c.s.z * b), dig.DepthAt(ax - c.s.x * b, az - c.s.z * b)));
                }
                const double e = 0.25;
                c.rut = (dig.DepthAt(c.point.x + c.s.x * e, c.point.z + c.s.z * e) - dig.DepthAt(c.point.x - c.s.x * e, c.point.z - c.s.z * e)) / (2 * e);
            }
            else w.dug = 0;
            double kept = 1 - clamp((w.soft - DG.churnFrom) / (DG.churnFull - DG.churnFrom), 0, 1);
            c.plough = Math.Max(0, w.sink - w.dug * kept);
            c.soft = w.soft * (1 - DG.compact * kept * clamp(w.dug / DG.compactDepth, 0, 1));
            double spread = TR != null ? (TrackOff(i & 1) ? 1 : TR.spread) : PATCH * (1 + TY.footprint * (1 - Math.Max(w.pressure, TY.rim)));
            double onRim = 1 - TY.flatGripLoss * clamp((TY.rim - w.pressure) / TY.rim, 0, 1);
            int surf = ground.Surface(c.point.x, c.point.z);
            var SF = surf < SURFACES.Length ? SURFACES[surf] : SURFACES[0];
            double treadGrip = surf < c.tread.grip.Length ? c.tread.grip[surf] : 1;
            c.mu = off ? RG.drumGrip : Math.Max(0.05, TY.mu * SF.grip * treadGrip - M_.muLoss * Parts.SoftLoss(c.tread, M_.loose) * c.soft / spread) * onRim;
            c.slipPeak = lerp(TY.slipPeak, M_.slipPeakSoft, c.soft);
            c.anglePeak = lerp(TY.anglePeak * SF.angle, M_.anglePeakSoft, c.soft);
            c.slide = SF.slide;
            c.side = SF.side;
            c.pit = 0;
            if (TR == null && surf == 0)
            {
                double digs = clamp((c.soft - M_.digFrom) / (1 - M_.digFrom), 0, 1);
                double @base = Math.Max(Math.Max(w.dug * kept, M_.turf.tear), Math.Max(M_.maxSink * digs / Math.Sqrt(spread), M_.staticSink * w.soft * 1.5));
                c.pit = Math.Max(0, Math.Min(R * 0.98, w.sink - @base));
            }
            if (c.plank != null)
            {
                // On a plank: firm wood under the tyre, nothing to plough, no rut's walls; and the plank
                // feels the wheel's load (the most any wheel puts on it this tick; `full`: across a gap).
                var PL = Data.Config.kit.plank;
                w.soft = c.soft = PL.soft;
                c.rut = 0;
                c.plough = 0;
                c.pit = 0;
                c.mu = Math.Min(TY.mu, PL.mu) * onRim;
                c.slipPeak = TY.slipPeak;
                c.anglePeak = TY.anglePeak;
                c.slide = SURFACES[2].slide;
                c.side = 1;
                var pk = c.plank.piece;
                if (load > pk.load)
                {
                    pk.load = load;
                    pk.full = onGap > PL.gap;
                }
            }
            if (c.log)
            {
                // On a log's bark: firm, nothing to plough, no rut; its grip a tyre's on wet bark (CONFIG.fallen.barkMu).
                w.soft = c.soft = 0;
                c.rut = 0;
                c.plough = 0;
                c.pit = 0;
                c.mu = Math.Min(TY.mu, logs.BarkMu) * onRim;
                c.slipPeak = TY.slipPeak;
                c.anglePeak = TY.anglePeak;
                c.slide = SURFACES[2].slide;
                c.side = 1;
            }
            if (c.rock)
            {
                // On a boulder's granite: firm, nothing to plough, no rut; a tyre's grip on dry rock (CONFIG.rockGardens.mu).
                w.soft = c.soft = 0;
                c.rut = 0;
                c.plough = 0;
                c.pit = 0;
                c.mu = Math.Min(TY.mu, rocks.Mu) * onRim;
                c.slipPeak = TY.slipPeak;
                c.anglePeak = TY.anglePeak;
                c.slide = SURFACES[2].slide;
                c.side = 1;
            }
            // The ground holds the wheel up.
            Push(tmp.copy(c.n).multiplyScalar(load), c.point);
        }

        // WHAT LIES ON HER LOAD FLOOR presses down on it, at its middle.
        if (cargo > 0 && T.loadFloor != null)
        {
            hp.set(-COM.x, T.loadFloor.y - COM.y, (T.loadFloor.z[0] + T.loadFloor.z[1]) / 2 - COM.z).applyQuaternion(quat).add(pos);
            Push(tmp.set(0, -cargo * G, 0), hp);
        }

        // JACKS: each a stiff support between the ground and her axle end, that only pushes up (its foot grips the ground a little).
        if (t.jacks != null)
            foreach (var (i, lift) in t.jacks)
            {
                if (i >= N) continue;
                var J = T.running.jack;
                var m = kit.MOUNTS[i];
                double low = m.p.y - S.maxLength - J.foot;
                hp.set(m.p.x, low, m.p.z).applyQuaternion(quat).add(pos);
                double head = ground.Height(hp.x, hp.z) + low + COM.y + lift, d = head - hp.y;
                if (d <= 0) continue;
                PointVelocity(hp, vPoint);
                double up1 = Math.Max(0, J.stiffness * own * G * d - J.damping * own * vPoint.y);
                double sx = -J.damping * own * vPoint.x, sz = -J.damping * own * vPoint.z, side = len2(sx, sz), most = 0.8 * up1;
                if (side > most) { sx *= most / side; sz *= most / side; }
                Push(tmp.set(sx, up1, sz), hp);
            }

        // ---- 2. the driveline: engine, clutch, gears, differentials, brakes and the tyres' drive ----
        var en = t.engine;
        double engineOmega = Engine.RadPerSec(en.rpm);
        double ratio = Parts.FaultIn(t, "gearbox", "stripped") > 0 || t.gone.Contains("engine") || t.gone.Contains("gearbox") ? 0 : Engine.OverallRatio(T, t.gear, t.range);
        var torques = Engine.Step(t, dt, Winch.EngineDrag(t), emit);
        var rearWheels = new List<int>();
        for (int i = 2; i < N; i++) rearWheels.Add(i);
        var driven = new List<int>();
        if (TR != null) for (int i = 0; i < N; i++) driven.Add(i);
        else { if (t.fourWD) { driven.Add(0); driven.Add(1); } driven.AddRange(rearWheels); }
        double shaft = 0;
        foreach (var i in driven) shaft += t.wheels[i].omega / driven.Count;
        double clutchCapacity = Engine.StepClutch(t, en.rpm - Engine.ToRpm(shaft * ratio), dt);

        int Spin(int i) => TR != null ? (TrackOff(i & 1) ? 3 + (i & 1) : 1 + (i & 1)) : i + 1;
        int NS = TR != null ? 5 : N + 1;
        double[] Row() => new double[NS];
        double loose = TR != null ? T.wheel.inertia * N / 2 : 0;
        double[] inertia, omega;
        if (TR != null)
        {
            inertia = new[] { T.engine.inertia, TR.inertia, TR.inertia, loose, loose };
            omega = new[] { engineOmega, off0 ? (t.sprockets?[0] ?? 0) : t.wheels[0].omega, off1 ? (t.sprockets?[1] ?? 0) : t.wheels[1].omega, t.wheels[0].omega, t.wheels[1].omega };
        }
        else
        {
            inertia = new double[N + 1];
            omega = new double[N + 1];
            inertia[0] = T.engine.inertia;
            omega[0] = engineOmega;
            for (int i = 0; i < N; i++) { inertia[i + 1] = T.wheel.inertia; omega[i + 1] = t.wheels[i].omega; }
        }
        var steady = Row();
        steady[0] = torques.drive;
        var couplings = new List<Coupling>();
        var crank = Row();
        crank[0] = 1;
        couplings.Add(new Coupling(crank, 0, 5000, torques.drag));
        Coupling clutch = null;
        if (ratio != 0 && clutchCapacity > 0)
        {
            var a = Row();
            a[0] = 1;
            if (TR != null) a[1] = a[2] = -ratio / 2;
            else foreach (var i in driven) a[Spin(i)] -= ratio / driven.Count;
            clutch = new Coupling(a, 0, 5000, clutchCapacity);
            couplings.Add(clutch);
        }
        if (TR != null)
        {
            // THE STEERING LEVERS: in gear a lever slows its own track against the other; in neutral the steering gear turns the tracks against each other from the engine.
            double s = t.steerActual;
            var a = Row();
            if (ratio == 0) { a[1] = 1; a[2] = -1; a[0] = -s / TR.steerRatio; }
            else
            {
                int inner = s >= 0 ? 2 : 1;
                a[inner] = 1;
                a[3 - inner] = -(1 - Math.Pow(Math.Min(1, Math.Abs(s)), TR.leverCurve));
            }
            couplings.Add(new Coupling(a, 0, 400000, TR.steerTorque));
            for (int sd = 0; sd < 2; sd++)
            {
                double seized = TrackOff(sd) ? 0 : Parts.FaultIn(t, sd == 1 ? "trackR" : "trackL", "seized");
                if (seized > 0) { var one = Row(); one[1 + sd] = 1; couplings.Add(new Coupling(one, 0, 1e8, seized * TR.wheelSeized)); }
            }
            var both = Row();
            both[1] = both[2] = 0.5;
            couplings.Add(new Coupling(both, 0, TR.trainDrag / 0.05, TR.trainDrag));
            for (int k = 1; k <= 2; k++)
            {
                var one = Row();
                one[k] = 1;
                double lev = t.levers != null ? Math.Min(t.levers[0], t.levers[1]) : 0;
                double brk = Math.Max(t.brake, lev) * TR.brake + (t.handbrake ? TR.hand : 0);
                if (brk > 0) couplings.Add(new Coupling(one, 0, 1e8, brk));
            }
        }
        if (TR == null && t.fourWD)
        {
            var a = Row();
            a[1] = a[2] = 0.5;
            foreach (var i in rearWheels) a[i + 1] = -1.0 / rearWheels.Count;
            couplings.Add(new Coupling(a, 0, 400000, double.PositiveInfinity));
        }
        if (TR == null && N == 6) couplings.Add(new Coupling(new double[] { 0, 0, 0, 0.5, 0.5, -0.5, -0.5 }, 0, 400000, double.PositiveInfinity));
        if (TR == null && t.diffLock)
        {
            for (int i = T.diffLock.front ? 0 : 2; i < N; i += 2)
            {
                var a = Row();
                a[i + 1] = 1;
                a[i + 2] = -1;
                couplings.Add(new Coupling(a, 0, 400000, double.PositiveInfinity));
            }
        }
        double handHold = t.handbrake ? (1 - Parts.FaultIn(t, "axleRear", "slack")) * HandBite(HandPullOf(t), T.brakes.bite) : 0;
        for (int i = 0; i < N; i++)
        {
            var w = t.wheels[i];
            var c = contacts[i];
            var one = Row();
            one[Spin(i)] = 1;
            if (w.seized > 0) w.seized = Math.Max(0, w.seized - Math.Abs(w.omega) * R * dt / T.brakes.freeAfter);
            double brake = t.gone.Contains(WHEEL_SLOT[i]) ? 1e7 : t.brake * (i < 2 ? T.brakes.front : T.brakes.rear) + (t.handbrake && i >= 2 ? T.brakes.hand * handHold : 0) + w.seized * T.brakes.seized;
            if (brake > 0 && TR == null) couplings.Add(new Coupling(one, 0, 1e8, brake));
            if (!c.on) continue;
            double lighter = TR != null ? 1 / Math.Sqrt(TR.spread) : 1;
            double churn = c.load * R * (TY.rolling * c.tread.rolling * (TR != null && TrackOff(i & 1) ? TR.offRolling : 1) * (1 + TY.flatDrag * (1 - w.pressure) * (1 - w.pressure)) + M_.churnSoft * c.soft * lighter + M_.churnSink * c.plough / M_.maxSink);
            couplings.Add(new Coupling(one, 0, churn / 0.3, churn));
            double grip = c.mu * c.load;
            double k2 = grip / (c.slipPeak * Math.Max(Math.Abs(c.vx), TY.lowSpeed));
            double brush = TY.bristleStiffness * c.load / QUARTER;
            var a = Row();
            a[Spin(i)] = R;
            c.tyre = new Coupling(a, -c.vx + brush * w.bx / k2, k2, grip);
            couplings.Add(c.tyre);
        }
        var next = Driveline.Solve(inertia, omega, steady, couplings, dt);
        en.rpm = Engine.ToRpm(next[0]);
        en.torque = clutch != null ? clutch.@out : 0;
        for (int i = 0; i < N; i++) t.wheels[i].omega = next[Spin(i)];
        if (TR != null)
        {
            if (off0 || off1) t.sprockets = new[] { next[1], next[2] };
            else t.sprockets = null;
            StepTracks(t, TR, new[] { next[1], next[2] }, R, dt, emit);
        }

        // ---- 3. the tyres' forces on the chassis, and the mud's drag ----
        for (int i = 0; i < N; i++)
        {
            var w = t.wheels[i];
            var c = contacts[i];
            if (!c.on || c.tyre == null)
            {
                w.slip = 0;
                w.bx = w.by = 0;
                continue;
            }
            double grip = c.mu * c.load;
            double brush = TY.bristleStiffness * c.load / QUARTER;
            double tread = w.omega * R;
            w.slip = tread - c.vx;
            double fx = c.tyre.@out;
            double sideGrip = Math.Sqrt(Math.Max(grip * grip - fx * fx, (TY.minSide * grip) * (TY.minSide * grip))) * (TR != null ? TR.sideMu : 1) * c.side;
            double limp = TR != null ? 0 : 1 - w.pressure;
            double anglePeak = c.anglePeak * (1 + PU.angle * limp);
            if (limp > 0)
            {
                double speed0 = Math.Abs(c.vx);
                sideGrip *= 1 - PU.side * limp * limp * clamp((speed0 - PU.fast[0]) / (PU.fast[1] - PU.fast[0]), 0, 1);
                if (w.pressure < TY.rim && speed0 > PU.chew.from) Chew(t, i, PU.chew.rate * speed0 * speed0 * dt / PU.chew.from);
            }
            double ky = grip * c.side / (anglePeak * Math.Max(Math.Abs(c.vx), TY.lowSpeed));
            var TW = Data.Config.truck;
            double over = clamp((Math.Abs(c.vy) / (anglePeak * Math.Max(Math.Abs(c.vx), TY.lowSpeed)) - 1) / (TW.slideFrom - 1), 0, 1);
            if (over > 0)
            {
                double gnd = len2(c.vx, c.vy);
                double fast = clamp((gnd - TW.slideSpeed[0]) / (TW.slideSpeed[1] - TW.slideSpeed[0]), 0, 1);
                sideGrip *= 1 - (1 - c.slide) * over * (2 - over) * fast;
            }
            double fy = clamp(-ky * c.vy + brush * w.by, -sideGrip, sideGrip);
            // The brush: stepped for its value at the END of the step (change set 259: steady at any speed).
            double roll = (Math.Abs(c.vx) + Math.Abs(tread)) / TY.bristleRelax;
            double ease = 1 / (1 + roll * dt);
            w.bx = (w.bx + w.slip * dt) * ease;
            w.by = (w.by - c.vy * dt) * ease;
            double maxStretch = grip / Math.Max(1, brush);
            w.bx = clamp(w.bx, -maxStretch, maxStretch);
            w.by = clamp(w.by, -maxStretch, maxStretch);
            tmp.copy(c.f).multiplyScalar(fx).addScaledVector(c.s, fy);
            double drag = c.load * (M_.dragSoft * c.soft / (TR != null ? Math.Sqrt(TR.spread) : 1) + M_.dragSink * c.plough / M_.maxSink) * (1 + M_.dragSpeed * Math.Abs(c.vx));
            if (c.pit > 0)
            {
                var SO = M_.turf.soil;
                double h = c.pit;
                drag += c.load * Math.Min(SO.wallMost, SO.wall * Math.Sqrt(h * (2 * R - h)) / Math.Max(0.02 * R, R - h));
            }
            if (drag > 0)
            {
                double kd = drag / 0.05;
                tmp.addScaledVector(c.f, -clamp(kd * c.vx, -drag, drag));
                tmp.addScaledVector(c.s, -clamp(kd * c.vy, -drag * 0.5, drag * 0.5));
            }
            if (c.rut != 0) tmp.addScaledVector(c.s, c.load * clamp(DG.hold * c.rut, -DG.holdMax, DG.holdMax));
            Push(tmp, c.point);
        }

        // The chassis itself on the ground: each touching point grips where it landed, and slides past `mu`.
        var scrape = t.scrape ??= new List<double[]>();
        double gripK = T.mass * T.body.grip;
        int faces = T.track != null || up.y > T.suspension.sideways ? 0 : t.wheels.Count;
        var AE = T.body.axleEnd;
        int axles = T.track != null || faces != 0 || AE == null ? 0 : t.wheels.Count;
        int wheelsN = t.wheels.Count;
        int nb = BODY_POINTS.Count;
        int total = nb + wheelsN + axles;
        while (scrape.Count < Math.Max(total, nb + 2 * wheelsN)) scrape.Add(null);
        for (int i = nb + faces; i < scrape.Count; i++) if (axles == 0 || i < nb + wheelsN || i >= nb + 2 * wheelsN) scrape[i] = null;
        for (int i = 0; i < total; i++)
        {
            if (i >= nb + faces && i < nb + wheelsN) continue;
            if (i < nb) hp.copy(BODY_POINTS[i]).applyQuaternion(quat).add(pos);
            else if (i >= nb + wheelsN)
            {
                int j = i - nb - wheelsN;
                var m = MOUNTS[j];
                double @out = sign(m.p.x + COM.x); if (@out == 0) @out = 1;
                hp.copy(m.p).applyQuaternion(quat).add(pos).addScaledVector(up, -t.wheels[j].length - AE.tube).addScaledVector(right, -@out * (T.wheel.width * 0.5 + AE.inboard));
            }
            else
            {
                int j = i - nb;
                var wl = t.wheels[j];
                var m = MOUNTS[j];
                double @out = sign(m.p.x + COM.x); if (@out == 0) @out = 1;
                hp.copy(m.p).applyQuaternion(quat).add(pos).addScaledVector(up, -wl.length).addScaledVector(right, @out * (T.wheel.width * 0.5));
                tmp2.set(0, -1, 0).addScaledVector(right, right.y);
                double l = tmp2.length();
                if (l > 1e-3) hp.addScaledVector(tmp2, T.wheel.radius * Math.Min(1, l * 3) / l);
            }
            double depth = ground.Height(hp.x, hp.z) + (dig != null ? dig.HeightAt(hp.x, hp.z) : 0) - hp.y;
            // A boulder of a rock garden (sim/Boulders.cs): where the point is further into a stone than
            // into the ground, it is pushed out along the stone's surface and slides on it against the
            // rock's friction. (Her axles hang up on a stone; her sills slide off one.)
            double inRock = rocky ? rocks.Push(hp.x, hp.y, hp.z) : 0;
            if (inRock > 0 && inRock > depth)
            {
                scrape[i] = null;
                PointVelocity(hp, vPoint);
                var PN = rocks.PushN;
                double vn = vPoint.x * PN[0] + vPoint.y * PN[1] + vPoint.z * PN[2];
                double pressN = Math.Max(0, T.body.stiffness * Math.Min(inRock, rocks.Deepest) - T.body.damping * vn);
                tmp2.set(vPoint.x - vn * PN[0], vPoint.y - vn * PN[1], vPoint.z - vn * PN[2]);
                double slide = tmp2.length();
                tmp.set(PN[0] * pressN, PN[1] * pressN, PN[2] * pressN);
                if (slide > 1e-4) tmp.addScaledVector(tmp2, -Math.Min(T.body.mu * pressN, slide * 20000) / slide);
                Push(tmp, hp);
                continue;
            }
            if (depth <= 0) { scrape[i] = null; continue; }
            PointVelocity(hp, vPoint);
            double push_ = Math.Max(0, T.body.stiffness * depth - T.body.damping * vPoint.y);
            tmp.set(0, push_, 0);
            var spot = scrape[i] ??= new[] { hp.x, hp.z };
            double ex = hp.x - spot[0], ez = hp.z - spot[1];
            double fx = -gripK * ex - 20000 * vPoint.x;
            double fz = -gripK * ez - 20000 * vPoint.z;
            double most = T.body.mu * push_;
            double f = len2(fx, fz);
            if (f > most)
            {
                fx *= most / f;
                fz *= most / f;
                double e = len2(ex, ez);
                double hold = most / gripK;
                if (e > hold) { spot[0] = hp.x - ex / e * hold; spot[1] = hp.z - ez / e * hold; }
            }
            tmp.x += fx;
            tmp.z += fz;
            Push(tmp, hp);
        }
        // (The scrape list as long as the web's: points past its last are left off.)
        if (scrape.Count > total) scrape.RemoveRange(total, scrape.Count - total);

        // A wrecker's stabiliser legs: each foot a stiff spring on the ground, gripping.
        var LG = T.crane?.legs;
        if (t.jib != null && LG != null)
        {
            for (int sd = 0; sd < t.jib.legs.Length; sd++)
            {
                var foot = LegFoot(t, sd);
                hp.set(foot[0], foot[1], foot[2]).sub(COM).applyQuaternion(quat).add(pos);
                double depth = ground.Height(hp.x, hp.z) + (dig != null ? dig.HeightAt(hp.x, hp.z) : 0) - hp.y;
                double load = 0;
                if (depth > 0)
                {
                    PointVelocity(hp, vPoint);
                    load = Math.Max(0, LG.stiffness * depth - LG.damping * vPoint.y);
                    tmp.set(0, load, 0);
                    tmp2.set(vPoint.x, 0, vPoint.z);
                    double slide = tmp2.length();
                    if (slide > 1e-3) tmp.addScaledVector(tmp2, -Math.Min(LG.mu * load, slide * 200000) / slide);
                    Push(tmp, hp);
                }
                t.jib.legLoad[sd] = load;
                if (t.engine.running && t.jib.brace != 0)
                {
                    double most = LG.reach + LG.drop, ext = t.jib.legs[sd];
                    if (t.jib.brace < 0) t.jib.legs[sd] = Math.Max(0, ext - LG.rate * dt);
                    else if (load < LG.set) t.jib.legs[sd] = Math.Min(most, ext + LG.rate * dt);
                }
            }
        }

        // Posts and trees: solid. Her bumpers and sides are pushed back out of them.
        var near = ground.ObstaclesNear(pos.x, pos.z, 6, NEAR);
        int no = others?.Count ?? 0;
        for (int k = 0; k < near.Count + no; k++)
        {
            var o = k < near.Count ? near[k] : others[k - near.Count];
            if (Math.Abs(o.x - pos.x) > 6 || Math.Abs(o.z - pos.z) > 6) continue;
            foreach (var bp in BUMPER_POINTS)
            {
                hp.copy(bp).applyQuaternion(quat).add(pos);
                double dx = hp.x - o.x, dz = hp.z - o.z;
                double d = len2(dx, dz);
                if (d >= o.r || d < 1e-6) continue;
                if (o.top is double top && hp.y > top) continue;
                PointVelocity(hp, vPoint);
                double cl = -(vPoint.x * dx + vPoint.z * dz) / d;
                double f = Math.Max(0, T.body.stiffness * 2 * (o.r - d) + T.body.damping * cl);
                Push(tmp.set(dx / d * f, 0, dz / d * f), hp);
            }
        }

        // IN WATER: each point of her body under the surface is buoyed by its share and dragged against the current; her intake under water (or her bow wave) is wading.
        t.wading = 0;
        {
            var WA = T.water;
            if (ground.WaterAt(pos.x, pos.z, out _, out _, out _, out _) || ground.WaterAt(pos.x + 4, pos.z, out _, out _, out _, out _) || ground.WaterAt(pos.x - 4, pos.z, out _, out _, out _, out _)
                || ground.WaterAt(pos.x, pos.z + 4, out _, out _, out _, out _) || ground.WaterAt(pos.x, pos.z - 4, out _, out _, out _, out _))
            {
                double k = WA.drag / kit.HULL.Count;
                foreach (var p in kit.HULL)
                {
                    hp.copy(p).applyQuaternion(quat).add(pos);
                    if (!ground.WaterAt(hp.x, hp.z, out var surface, out _, out var cx, out var cz)) continue;
                    double under = clamp((surface - hp.y) / HULL_SLAB + 0.5, 0, 1);
                    if (under <= 0) continue;
                    PointVelocity(hp, vPoint);
                    tmp2.set(vPoint.x - cx, vPoint.y, vPoint.z - cz);
                    double v = tmp2.length();
                    tmp.set(0, HULL_LIFT * under, 0).addScaledVector(tmp2, -k * under * v);
                    Push(tmp, hp);
                }
                hp.copy(kit.SNORKEL != null && !t.gone.Contains("snorkel") ? kit.SNORKEL : kit.INTAKE).applyQuaternion(quat).add(pos);
                if (ground.WaterAt(hp.x, hp.z, out var surf2, out var depth2, out var cx2, out var cz2))
                {
                    double vx = vel.x - cx2, vz = vel.z - cz2;
                    double bow = Math.Min(WA.bow * (vx * vx + vz * vz) * Math.Min(1, depth2 / 0.4), WA.bowDepth * depth2);
                    t.wading = Math.Max(0, surf2 + bow - hp.y);
                }
            }
        }

        // Air drag (small at her speeds).
        double speed = vel.length();
        if (speed > 0.1) force.addScaledVector(vel, -T.drag * speed);

        // HER BOOM'S OWN WEIGHT, where it is now rather than where it is stowed (her centre of mass has it stowed): a turning pull only.
        if (t.jib != null && T.crane.boomMass > 0)
        {
            var at = JibHead(t, 0);
            var P = T.crane.pivot;
            double sl = T.crane.stowDeg * Math.PI / 180, lf = T.crane.startDeg * Math.PI / 180, half = T.crane.length / 2;
            tmp2.set((at[0] - P[0]) / 2 - Math.Sin(sl) * Math.Cos(lf) * half, (at[1] - P[1]) / 2 - Math.Sin(lf) * half, (at[2] - P[2]) / 2 - Math.Cos(sl) * Math.Cos(lf) * half).applyQuaternion(quat);
            torque.add(tmp2.cross(tmp.set(0, -T.crane.boomMass * G, 0)));
        }

        // The winch cable (a wrecker's leaves by the head of her jib); a rotator's others after it.
        double moment = 0;
        for (int line = 0; line < t.LineCount(); line++)
        {
            var w = t.Line(line);
            bool boom = Winch.OnBoom(t, line);
            var at = Leaves(t, line);
            hp.set(at[0], at[1], at[2]).sub(COM).applyQuaternion(quat).add(pos);
            bool wasSlipping = w.slipping;
            // (If the hook is on another truck: where on her, how fast that point moves, and her share of the pull.)
            // (Through a snatch block the hook may be back on her own tow hook: a double line.)
            Tow tow = null;
            if (w.hook == "anchored")
            {
                if (trucks != null) tow = TowPointWorld(trucks, w.anchor, w.via != null ? null : t.id);
                // (No list of trucks, as the golden traces' steps: her own tow hook only.)
                else if (w.via != null && w.anchor != null && w.anchor.StartsWith(t.id + "/")) tow = TowPointWorld(new Dictionary<string, TruckState> { [t.id] = t }, w.anchor);
            }
            if (w.load != null)
            {
                // (A heavy part hung on it: sim/Hoist.cs.)
                double lever = Winch.Lever(t, line);
                if (lever > 0 && t.jib.moment > 1 && !w.load.rest) lever = 0;
                Hoist.StepLoad(t, line, lever, dt, hp, PointVelocity(hp, vPoint), (x, z) => Hoist.FloorUnder(trucks, ground, x, z, t.id), Winch.Speed(t, line), winchForce);
            }
            else Winch.Step(t, dt, ground, hp, PointVelocity(hp, vPoint), winchForce, hookForce, tow?.at, tow?.vel, line, tow != null && tow.truck != t ? Data.SpecOf(tow.truck).mass : 0);
            if (winchForce.lengthSq() > 0)
            {
                Push(winchForce, hp);
                if (boom && T.crane.moment > 0)
                {
                    // Its turning pull about the foot of her boom, across her deck.
                    var P = T.crane.pivot;
                    tmp.set(at[0] - P[0], at[1] - P[1], at[2] - P[2]).applyQuaternion(quat).cross(winchForce);
                    moment += Math.Sqrt(Math.Max(0, tmp.lengthSq() - Math.Pow(tmp.dot(up), 2)));
                }
            }
            // What the hook's end pulls on: another truck (told for her own step), or this one.
            if (tow != null)
            {
                if (tow.truck == t) { if (w.tension > 0) Push(hookForce, towP.set(tow.at[0], tow.at[1], tow.at[2])); }
                else
                {
                    var pull = w.tension > 0 ? new Pull { at = tow.at, f = new[] { hookForce.x, hookForce.y, hookForce.z } } : null;
                    if (t.lines == null) tow.truck.pulled = pull;
                    else if (pull != null) (tow.truck.pulls ??= new())[t.id + "#" + line] = pull;
                    else tow.truck.pulls?.Remove(t.id + "#" + line);
                }
            }
            if (w.slipping && !wasSlipping) emit("winchSlip");
        }
        // (Eased, so that a swinging load does not chatter her cut-out.)
        if (t.jib != null && T.crane.moment > 0) t.jib.moment += (moment / T.crane.moment - t.jib.moment) * Math.Min(1, dt / 0.25);

        // ---- 4. move the chassis ----
        vel.addScaledVector(force, dt / laden);
        qInv.copy(quat).invert();
        tmp.copy(torque).applyQuaternion(qInv).multiplyScalar(own / laden);
        tmp2.copy(angVel).applyQuaternion(qInv);
        var I = T.inertia;
        double gx = (I.roll - I.yaw) * tmp2.y * tmp2.z;
        double gy = (I.pitch - I.roll) * tmp2.z * tmp2.x;
        double gz = (I.yaw - I.pitch) * tmp2.x * tmp2.y;
        tmp2.x += (tmp.x - gx) / I.pitch * dt;
        tmp2.y += (tmp.y - gy) / I.yaw * dt;
        tmp2.z += (tmp.z - gz) / I.roll * dt;
        angVel.copy(tmp2).applyQuaternion(quat);
        pos.addScaledVector(vel, dt);
        double turn = angVel.length();
        if (turn > 1e-9)
        {
            dq.setFromAxisAngle(tmp.copy(angVel).multiplyScalar(1 / turn), turn * dt);
            quat.premultiply(dq).normalize();
        }

        // ---- 5. sinking, digging in and climbing out ----
        for (int i = 0; i < N; i++)
        {
            var w = t.wheels[i];
            var c = contacts[i];
            if (!c.on)
            {
                w.sink = Math.Max(Math.Max(Math.Min(w.sink, w.dug), w.sink - 0.5 * dt), 0);
                continue;
            }
            if (c.plank != null || c.log || c.rock)
            {
                // On a log or a stone it neither digs nor marks the ground; rolling, its old sinkage is left behind.
                w.sink += (w.dug - w.sink) * Math.Min(1, Math.Abs(c.vx) * dt / M_.recoverLength);
                continue;
            }
            double digs = clamp((c.soft - M_.digFrom) / (1 - M_.digFrom), 0, 1);
            double spread = TR != null ? (TrackOff(i & 1) ? 1 : TR.spread) : PATCH * (1 + TY.footprint * (1 - Math.Max(w.pressure, TY.rim)));
            double settled = M_.staticSink * w.soft * clamp(c.load / ((TR != null && TrackOff(i & 1) ? BEARING * BARE_WHEEL : BEARING) * (spread / PATCH)), 0, 1.5);
            var TF = M_.turf;
            bool grass = ground.Surface(c.point.x, c.point.z) == 0;
            double deepest = Math.Max(Math.Max(settled, M_.maxSink * digs / Math.Sqrt(spread)), grass ? (TR != null ? TR.tear : TF.tear) : 0);
            double tearing = Math.Abs(w.slip) / spread + (TR != null ? TR.scrub * Math.Abs(c.vy) : 0);
            if (w.sink < deepest) w.sink = Math.Min(deepest, w.sink + (M_.digRate * digs + (grass ? TF.rate : 0)) * tearing * dt);
            if (grass && TR == null)
            {
                var SO = TF.soil;
                double tread = w.omega * R;
                double spin = Math.Abs(tread) > Math.Abs(c.vx) ? Math.Min(SO.spinMost, Math.Abs(tread - c.vx)) : 0;
                double wet = clamp(w.soft / SO.wet, 0, 1);
                double soilDeep = lerp(SO.deep[0], SO.deep[1], wet) * R / Math.Sqrt(spread);
                double grassy = 1 - clamp((w.soft - SO.mud[0]) / (SO.mud[1] - SO.mud[0]), 0, 1);
                if (spin > SO.spinFrom && grassy > 0 && w.sink < soilDeep) w.sink = Math.Min(soilDeep, w.sink + lerp(SO.rate[0], SO.rate[1], wet) * grassy * spin * dt / spread);
            }
            double floor = Math.Max(settled, w.dug);
            w.sink += (floor - w.sink) * Math.Min(1, Math.Abs(c.vx) * dt / M_.recoverLength);
            if (w.sink < settled) w.sink += (settled - w.sink) * Math.Min(1, dt / 0.8);
            double mark = Math.Max(w.sink, grass && c.load > 0 ? TF.press : 0);
            if (dig != null && mark >= DG.from)
            {
                double deep = dig.Mark(mark, w.soft);
                double slip = w.omega * R - c.vx;
                if (TR != null)
                {
                    for (int k = 0; k < TR.press; k++)
                    {
                        double o = ((k + 0.5) / TR.press - 0.5) * (TR.width - DG.tread);
                        dig.Press(c.point.x + c.s.x * o, c.point.z + c.s.z * o, deep, c.f.x, c.f.z, c.vx, slip, w.soft);
                    }
                }
                else dig.Press(c.point.x, c.point.z, deep, c.f.x, c.f.z, c.vx, slip, w.soft);
            }
        }

        t.pos[0] = pos.x; t.pos[1] = pos.y; t.pos[2] = pos.z;
        t.vel[0] = vel.x; t.vel[1] = vel.y; t.vel[2] = vel.z;
        t.angVel[0] = angVel.x; t.angVel[1] = angVel.y; t.angVel[2] = angVel.z;
        t.quat[0] = quat.x; t.quat[1] = quat.y; t.quat[2] = quat.z; t.quat[3] = quat.w;
        fwd.set(0, 0, -1).applyQuaternion(quat);
        t.speed = vel.dot(fwd);
    }

    /// <summary>The head of a wrecker's jib (design frame).</summary>
    public static double[] JibHead(TruckState t) => JibHead(t, Data.SpecOf(t).crane.headX);
    /// <summary>The same, `across` m to the right of the head's middle (+x of the head's own frame, in which the boom lies along +z).</summary>
    public static double[] JibHead(TruckState t, double across)
    {
        var C = Data.SpecOf(t).crane;
        var j = t.jib;
        double L = C.length + j.ext;
        double o = Math.Cos(j.luff) * L;
        return new[] { C.pivot[0] + Math.Sin(j.slew) * o + Math.Cos(j.slew) * across, C.pivot[1] + Math.Sin(j.luff) * L, C.pivot[2] + Math.Cos(j.slew) * o - Math.Sin(j.slew) * across };
    }

    /// <summary>Where one of her lines leaves her (design frame): over her jib's head, or a fairlead on her.</summary>
    public static double[] Leaves(TruckState t, int line)
    {
        if (!Winch.OnBoom(t, line)) return Winch.SpecOf(t, line).fairlead;
        return line == 0 ? JibHead(t) : JibHead(t, Winch.SpecOf(t, line).boomX.Value);
    }

    /// <summary>Where a wrecker's stabiliser leg's foot is now (design frame): `side` 0 her left, 1 her right, then a rotator's second pair the same way.</summary>
    public static double[] LegFoot(TruckState t, int side)
    {
        var L = Data.SpecOf(t).crane.legs;
        double ext = t.jib.legs[side];
        double s = side % 2 == 0 ? -1 : 1;
        return new[] { s * (L.at[0] + Math.Min(ext, L.reach)), L.at[1] - Math.Max(0, ext - L.reach), side < 2 ? L.at[2] : L.frontZ.Value };
    }

    /// <summary>One tick of a wrecker's crane: the jib slews, luffs and runs out as it is worked, with the engine running.</summary>
    public static void StepJib(TruckState t, double dt)
    {
        var j = t.jib;
        var C = Data.SpecOf(t).crane;
        if (j == null || C == null || (!t.engine.running && !C.hand)) return;
        double rad = Math.PI / 180;
        // (Over her load moment the cut-out stops what would make it worse: boom down, boom out.)
        bool cut = C.moment > 0 && j.moment > 1;
        j.slew += j.turn * C.slewRate * rad * dt;
        if (C.slewMaxDeg >= 180) j.slew = j.slew > Math.PI ? j.slew - 2 * Math.PI : j.slew <= -Math.PI ? j.slew + 2 * Math.PI : j.slew;
        else j.slew = clamp(j.slew, -C.slewMaxDeg * rad, C.slewMaxDeg * rad);
        j.luff = clamp(j.luff + (cut && j.raise < 0 ? 0 : j.raise) * C.luffRate * rad * dt, C.luffDeg[0] * rad, C.luffDeg[1] * rad);
        if (C.extend != null && j.tele != 0 && !(cut && j.tele > 0)) j.ext = clamp(j.ext + j.tele * C.extend.rate * dt, 0, C.extend.most);
    }

    /// <summary>A point given in her design frame, in the world, as she is now.</summary>
/// <summary>A tow point on a truck, where it is now (world) and how fast it moves.</summary>
    public sealed class Tow { public TruckState truck; public double[] at, vel; }

    /// <summary>
    /// A tow point named `truck-2/rear` (the web game's `towPointWorld`): the truck, the point (world) and its
    /// velocity (hers, plus her turning about her centre of mass); null if there is no such truck or point,
    /// or it is on `self`.
    /// </summary>
    public static Tow TowPointWorld(IReadOnlyDictionary<string, TruckState> trucks, string @ref, string self = null)
    {
        if (@ref == null || !@ref.Contains('/')) return null;
        int cut = @ref.IndexOf('/');
        string id = @ref.Substring(0, cut), name = @ref.Substring(cut + 1);
        if (id == self || !trucks.TryGetValue(id, out var b)) return null;
        if (!Kit.Of(Data.SpecOf(b)).TOWS.TryGetValue(name, out var p))
        {
            // (An engine's or a gearbox's lifting eye, once it can be got at.)
            var eye = Loose.PlaceOf(b.spec, name);
            if (eye?.eye == null || Loose.IsGone(b, name) || !Loose.Reachable(b, eye)) return null;
            p = eye.eye;
        }
        var at = DesignToWorld(b, p);
        double[] r = { at[0] - b.pos[0], at[1] - b.pos[1], at[2] - b.pos[2] };
        var w = b.angVel;
        return new Tow { truck = b, at = at, vel = new[] { b.vel[0] + w[1] * r[2] - w[2] * r[1], b.vel[1] + w[2] * r[0] - w[0] * r[2], b.vel[2] + w[0] * r[1] - w[1] * r[0] } };
    }

    /// <summary>A point in the world in a truck's design frame.</summary>
    public static double[] WorldToDesign(TruckState t, double[] p)
    {
        var COM = Kit.Of(Data.SpecOf(t)).COM;
        var q = new Q(-t.quat[0], -t.quat[1], -t.quat[2], t.quat[3]);
        var d = new V3(p[0] - t.pos[0], p[1] - t.pos[1], p[2] - t.pos[2]).applyQuaternion(q).add(COM);
        return new[] { d.x, d.y, d.z };
    }

    public static double[] DesignToWorld(TruckState t, double[] p)
    {
        var COM = Kit.Of(Data.SpecOf(t)).COM;
        var q = new Q(t.quat[0], t.quat[1], t.quat[2], t.quat[3]);
        var d = new V3(p[0], p[1], p[2]).sub(COM).applyQuaternion(q);
        return new[] { t.pos[0] + d.x, t.pos[1] + d.y, t.pos[2] + d.z };
    }
}
