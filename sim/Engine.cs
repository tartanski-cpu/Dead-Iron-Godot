using System;
using static DeadIron.Sim.M;

namespace DeadIron.Sim;

/// <summary>
/// The engine (sim/engine.ts): a diesel (or petrol) with a governor and a flywheel, each kind her
/// own from her data. What it does comes from its state and what it is given to run on
/// (Systems: batteries, fuel, the stop lever, cooling). Each step works out the torques on the
/// crank; the driveline solve then moves the crank and the wheels together. Port line for line.
/// </summary>
public static class Engine
{
    const double RPM = 30 / Math.PI;
    public static double RadPerSec(double rpm) => rpm / RPM;
    public static double ToRpm(double omega) => omega * RPM;

    public static EngineState New(double warm = 1) => new() { clutch = 1, locked = true, hit = true, warm = warm };

    static double Chance(double n)
    {
        double x = Math.Sin(n * 12.9898 + 78.233) * 43758.5453;
        return x - Math.Floor(x);
    }

    static double Wander(double n, double span)
    {
        double i = Math.Floor(n / span), f = n / span - i, u = f * f * (3 - 2 * f);
        return Chance(i + 1000) * (1 - u) + Chance(i + 1001) * u;
    }

    public static double FullTorque(VehicleSpec T, double rpm)
    {
        var c = T.engine.torqueCurve;
        if (rpm <= c[0][0]) return c[0][1];
        for (int i = 1; i < c.Length; i++)
            if (rpm <= c[i][0])
            {
                double f = (rpm - c[i - 1][0]) / (c[i][0] - c[i - 1][0]);
                return c[i - 1][1] + (c[i][1] - c[i - 1][1]) * f;
            }
        var last = c[^1];
        return Math.Max(0, last[1] * (1 - (rpm - last[0]) / 400));
    }

    public static double GovernedRpm(TruckState t)
    {
        var E = Data.SpecOf(t).engine;
        return E.idleRpm + (E.maxRpm - E.idleRpm) * clamp(t.handThrottle, 0, 1);
    }

    /// <summary>Where the fuel rack is asked to be: the pedal moves the rack, the governor polices idle and the top; the hand throttle is a revs setting.</summary>
    public static double RackWanted(TruckState t, double rpm)
    {
        var E = Data.SpecOf(t).engine;
        double Hold(double want) => clamp((want - rpm) / E.droopRpm, 0, 1);
        double top = Hold(E.maxRpm);
        return Math.Min(top, Math.Max(Math.Max(clamp(t.throttle, 0, 1), Hold(E.idleRpm)), t.handThrottle > 0 ? Hold(GovernedRpm(t)) : 0));
    }

    public static bool DrownOpen(TruckState t) =>
        Ignition.IsPetrol(Data.SpecOf(t)) ? Parts.BoltsOut(t, "plugs") != 0 || t.gone.Contains("plugs") : t.systems.cracked;

    /// <summary>One step of the engine's own doings. Returns the steady torque on the crank (combustion and starter) and what it takes to turn her (N m).</summary>
    public static (double drive, double drag) Step(TruckState t, double dt, double extraDrag, Action<string> emit)
    {
        var T = Data.SpecOf(t);
        var E = T.engine;
        var e = t.engine;
        var s = t.systems;
        double rpm = e.rpm;
        double drive = 0;

        if (T.trailer != null) return (0, 0);
        if (t.gone.Contains("engine"))
        {
            e.rpm = 0; e.running = false; e.cranking = false; e.engaged = false; e.catching = 0; e.fuel = 0; e.torque = 0; e.injecting = false; e.firing = 0; e.turbo = 0;
            Systems.Step(t, dt, 0, 0, null);
            return (0, 0);
        }

        // The starter.
        double starterCurrent = 0;
        double? starterVolts = null;
        var motor = Systems.StarterOf(t);
        bool was = e.engaged;
        e.cranking = false;
        e.engaged = false;
        e.solenoidWait = Math.Max(0, e.solenoidWait - dt);
        if (motor != null && t.master && t.starter && !e.running && rpm < E.starter.freeRpm * 1.5 && e.solenoidWait <= 0)
        {
            var st = Systems.StarterOn(T, s, rpm, motor);
            if (st.volts < T.electrics.dropOutVolts)
            {
                e.solenoidWait = T.electrics.clickPeriod;
                starterVolts = st.volts;
                emit("click");
            }
            else
            {
                e.engaged = true;
                if (!was) emit("clunk");
                e.cranking = !motor.seized;
                drive += st.torque;
                starterCurrent = st.current;
                starterVolts = st.volts;
            }
        }
        else if (motor != null && e.solenoidWait > 0 && t.master && t.starter) starterVolts = Systems.StarterOn(T, s, 0, motor).volts;

        bool petrol = Ignition.IsPetrol(T);
        double volts = starterVolts ?? s.volts;
        double spark = petrol ? Ignition.SparkShare(t, volts) : 1;
        var IG = E.ignition;

        bool fuelOn = Systems.FuelArrives(T, s) && !e.seized;
        e.injecting = fuelOn && rpm > 40;

        double water = Systems.WaterInFuel(t);
        var W = E.worn;
        double comp = Parts.FaultIn(t, "engine", "compression");
        double gummed = petrol ? Parts.FaultIn(t, "carburettor", "gummed") : 0;
        var ET = E.ether;
        double ether = s.ether ?? 0;
        bool etherFires = ether > 0.02 && rpm > ET.fireRpm;
        // WATER IN HER CYLINDERS: drawn in while she turns with her intake under water.
        var DR = E.drown;
        bool open = DrownOpen(t);
        double drowned = Parts.FaultIn(t, "engine", "water");
        double wading = t.wading ?? 0;
        if (wading > 0 && Math.Abs(rpm) > 20)
        {
            double was2 = drowned;
            drowned = Math.Min(1, drowned + DR.ingest * (Math.Abs(rpm) / 1000) * (0.4 + 8 * wading) * dt);
            if (was2 < DR.lockAt && drowned >= DR.lockAt && !open)
            {
                emit("knock");
                if (Math.Abs(rpm) > DR.bendRpm) Parts.SetFault(t, "engine", "compression", Math.Min(1, Parts.FaultIn(t, "engine", "compression") + DR.bend * Math.Min(2, Math.Abs(rpm) / DR.bendRpm)));
                if (e.running) { e.running = false; e.catching = 0; }
            }
            Parts.SetFault(t, "engine", "water", drowned);
        }
        if (drowned > 0 && open && Math.Abs(rpm) > 5)
        {
            drowned = Math.Max(0, drowned - DR.expel * (Math.Abs(rpm) / 60) * dt);
            Parts.SetFault(t, "engine", "water", drowned);
        }
        bool locked = drowned >= DR.lockAt && !open;
        double fireRpm = E.starter.fireRpm * (1 + W.fireRise * comp * (1 - 0.6 * e.warm)) * (etherFires ? 1 - ET.fireLess : 1) * (Ignition.ChokeWanted(t) && !etherFires ? IG.choke.coldFire : 1);
        if (!e.running)
        {
            if (rpm > fireRpm && spark > 0 && !open && !locked && ((fuelOn && water < 1) || etherFires)) e.catching += dt;
            else e.catching = Math.Max(0, e.catching - dt * 2);
            if (e.catching >= E.starter.fireTime)
            {
                e.running = true;
                e.catching = 0;
                emit("start");
            }
        }
        else if (rpm < E.stallRpm)
        {
            e.running = false;
            e.catching = 0;
            emit((petrol ? !t.master : t.stop) ? "stop" : "stall");
        }
        else if (Parts.FaultIn(t, "engine", "scuff") >= 1)
        {
            e.running = false;
            e.catching = 0;
            Parts.SetFault(t, "engine", "seized", 1);
            emit("knock");
        }
        else if (s.temp >= T.cooling.seizeAt)
        {
            e.running = false;
            e.seized = true;
            e.catching = 0;
            emit("overheat");
        }
        if (e.seized && s.temp < T.cooling.restartBelow) e.seized = false;

        var FS = E.firstStart;
        e.warm = clamp(e.warm + (e.running ? dt / FS.warmTime : -dt / FS.coolTime), 0, 1);
        e.through = clamp((e.through ?? (e.running ? 1 : 0)) + (e.running ? dt / Data.Config.truck.shake.settleTime : -dt / FS.coolTime), 0, 1);

        // Each cylinder as it comes round fires or misses.
        e.phase += Math.Max(0, rpm) / 60 * (E.cylinders / 2.0) * dt;
        while (e.phase >= 1)
        {
            e.phase -= 1;
            e.firing++;
            var A = T.fuelSystem.air;
            double air = Systems.AirInLine(T, s);
            double spell = Wander(e.firing, A.spell);
            double flow = e.fuel * Math.Max(0, rpm) / 1000;
            var WA = T.fuelSystem.water;
            double wet = water >= 1 ? 1 : clamp(water * (WA.missBase + WA.missLoad * flow) * spell * 2, 0, 0.97);
            double coldMiss = petrol ? FS.missCold * (t.stop ? IG.choke.coldEven : IG.choke.coldThin) : FS.missCold;
            double starved = gummed * (IG?.carb?.gumMiss ?? 0) * (petrol ? clamp(1 - Math.Max(0, rpm) / IG.carb.gumClears, 0, 1) : 0);
            double miss = Math.Max((1 - e.warm) * (coldMiss + W.missCold * comp) + clamp(air * (A.missBase + A.missLoad * flow) * spell * 2, 0, 0.97) + (Ignition.TooRich(t) ? IG.choke.richMiss : 0) + starved, wet);
            bool lit = !petrol || Ignition.CylinderSparks(t, (int)(e.firing % E.cylinders), e.firing, volts);
            e.hit = lit && (Chance(e.firing) >= miss || etherFires) && !open && !locked;
            if (etherFires)
            {
                if ((s.ether ?? 0) > ET.knockAbove)
                {
                    emit("knock");
                    Parts.SetFault(t, "engine", "compression", Math.Min(1, Parts.FaultIn(t, "engine", "compression") + ET.wear));
                }
                s.ether = Math.Max(0, (s.ether ?? 0) - ET.use);
            }
        }
        e.rough += ((e.running && !e.hit ? 1 : 0) - e.rough) * Math.Min(1, dt / 0.35);
        if (e.rough < 1e-9) e.rough = 0;

        double want = 0;
        if (e.running && fuelOn) want = RackWanted(t, rpm);
        e.fuel += (want - e.fuel) * Math.Min(1, dt / 0.06);
        if (!e.running) e.fuel = 0;
        e.settled = e.running ? (e.settled ?? e.fuel) + (e.fuel - (e.settled ?? e.fuel)) * Math.Min(1, dt / E.oldSmoke.lag) : 0;
        e.sooted = e.running ? (e.sooted ?? e.fuel) + (e.fuel - (e.sooted ?? e.fuel)) * Math.Min(1, dt / E.oldSmoke.clear) : 0;
        double burnt = Math.Min(e.fuel, TurboModel.AirLimit(T, rpm, TurboModel.BoostOf(e)));
        double friction = (E.friction + E.frictionPerRpm * Math.Abs(rpm)) * (1 + T.oil.scuffFriction * Parts.FaultIn(t, "engine", "scuff"));
        double derate = Systems.HeatDerate(T, s);
        double combustion = e.hit ? (burnt * (1 - W.power * comp) + (etherFires ? ET.torque : 0)) * (FullTorque(T, rpm) + friction) * derate : 0;
        drive += combustion;
        TurboModel.Step(T, e, rpm, e.running ? burnt : 0, dt);

        double atFlywheel = Math.Max(0, combustion - friction);
        Systems.Step(t, dt, atFlywheel * RadPerSec(Math.Max(0, rpm)), starterCurrent, starterVolts);

        bool seizedSolid = Parts.FaultIn(t, "engine", "seized") > 0.5 || locked;
        double drag = seizedSolid ? E.seizedDrag : friction + (e.running ? 0 : E.stoppedDrag * (open ? 0.2 : 1) * (1 - W.dragLess * comp) * (e.seized ? 4 : 1)) + extraDrag;
        return (drive, drag);
    }

    /// <summary>The automatic clutch: how much torque it can carry this step (N m). `slipRpm`: engine against gearbox.</summary>
    public static double StepClutch(TruckState t, double slipRpm, double dt)
    {
        var T = Data.SpecOf(t);
        var E = T.engine;
        var C = T.clutch;
        var e = t.engine;
        if (t.gear == 0)
        {
            e.clutch = 1;
            e.locked = false;
            return 0;
        }
        if (!e.running)
        {
            e.clutch = Math.Min(1, e.clutch + dt / C.takeUpTime);
            e.locked = true;
            return e.clutch * C.capacity;
        }
        double throttle = Math.Max(t.throttle, t.handThrottle);
        double idle = E.idleRpm;
        double target;
        if (throttle > C.throttleOn)
        {
            target = 1;
            if (!e.locked) target = clamp((e.rpm - C.biteRpm) / C.biteBand, 0, 1);
        }
        else
        {
            double wheelRpm = e.rpm - slipRpm;
            target = Math.Max(e.rpm, wheelRpm) > idle + C.releaseAboveIdle && t.brake < C.brakeOut ? 1 : 0;
            if (target == 0) e.locked = false;
        }
        double rate = dt / C.takeUpTime;
        e.clutch += clamp(target - e.clutch, -rate * 4, rate);
        if (e.clutch > 0.98 && Math.Abs(slipRpm) < 15) e.locked = true;
        if (e.clutch < 0.5) e.locked = false;
        return e.clutch * C.capacity;
    }

    /// <summary>Engine to wheel in this gear and range (signed: reverse negative; 0 in neutral).</summary>
    public static double OverallRatio(VehicleSpec T, int gear, int range)
    {
        var G = T.gearbox;
        int k = gear + 1;
        double g = k >= 0 && k < G.gears.Length ? G.gears[k] : 0;
        return g * (range >= 1 ? 1 : G.lowRange) * G.axle;
    }
}
