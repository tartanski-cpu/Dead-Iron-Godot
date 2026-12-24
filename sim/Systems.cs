using System;
using System.Collections.Generic;
using static DeadIron.Sim.M;

namespace DeadIron.Sim;

/// <summary>
/// What the engine needs to run (sim/systems.ts): the batteries, the fuel on its way to the
/// injection pump, the stop lever, oil and cooling. A fault is only a starting state: the click,
/// the groan, the dead crank with no smoke, the hunting and the overheating are all what these
/// few quantities do. Port line for line.
/// </summary>
public static class Systems
{
    public static SystemsState New(VehicleSpec T, string condition)
    {
        var EL = T.electrics; var F = T.fuelSystem; var K = T.cooling; var O = T.oil;
        var s = new SystemsState { charge = 1, health = 1, volts = EL.restVolts[1], tank = F.start, primed = 1, oilLevel = 0.9, coolant = 1, temp = K.ambient };
        if (condition == "healthy") return s;
        var age = Data.Config.oilChange.age.start;
        if (condition == "stuck" || condition == "rolled")
        {
            s.stopLever = 1;
            if (condition == "rolled") s.oilLevel = 0.7;
            s.oilAge = s.filterAge = age[condition];
            return s;
        }
        s.coolant = K.start;
        s.oilLevel = O.start;
        s.oilAge = s.filterAge = age["other"];
        s.stopLever = 1;
        s.fuelSender = F.stuckSender;
        if (condition == "jumped") { s.health = EL.flat.health; s.charge = EL.flat.health * 0.5; }
        if (condition == "abandoned") { s.tank = F.abandonedTank; s.charge = 0.8; }
        if (condition == "rushed") s.primed = 0.74;
        if (condition == "jumped") s.stopLever = 0;
        s.volts = RestVolts(T, s);
        return s;
    }

    /// <summary>
    /// A stroke of the lift pump's hand primer (`amount`: of a full stroke). With the bleed screw
    /// open, fuel is pushed up through the filter and the air goes out of the screw; shut, the air
    /// has nowhere to go and the primer goes hard after a few strokes. Tank empty: nothing.
    /// </summary>
    public static void PrimerStroke(VehicleSpec T, SystemsState s, double amount)
    {
        var F = T.fuelSystem;
        double moved = Math.Min(s.tank, F.stroke * clamp(amount, 0, 1));
        if (s.bleedOpen) s.bleedStrokes++;
        if (moved <= 0)
        {
            if (s.bleedOpen) s.bleedFlow = 0;
            return;
        }
        if (s.bleedOpen)
        {
            s.primed = Math.Min(1, s.primed + moved / F.line);
            s.tank -= moved;
            s.bleedFlow = s.primed;
        }
        else if (s.primed < F.shutLimit)
        {
            double gain = Math.Min(F.shutLimit - s.primed, moved / F.line * 0.3);
            s.primed += gain;
            s.tank -= gain * F.line;
        }
    }

    /// <summary>Working the seized stop lever by hand (`amount`: of a full push or pull). It only gives with penetrating oil on it.</summary>
    public static void WorkStopLever(VehicleSpec T, SystemsState s, double amount)
    {
        if (!s.stopSeized) return;
        var F = T.fuelSystem;
        s.stopFree = Math.Min(1, s.stopFree + Math.Abs(amount) * (s.stopOiled ? F.stopWork.oiled : F.stopWork.dry));
        if (s.stopFree >= 1) s.stopSeized = false;
    }

    static double Supply(SystemsState s) => s.boost ? 1 : clamp(s.charge, 0.01, 1);

    public static double RestVolts(VehicleSpec T, SystemsState s)
    {
        var EL = T.electrics;
        return EL.restVolts[0] + (EL.restVolts[1] - EL.restVolts[0]) * Supply(s);
    }

    static double Internal(VehicleSpec T, SystemsState s) => T.electrics.@internal / Math.Pow(Supply(s), T.electrics.internalPower);

    public sealed class StarterPart { public double weak; public bool seized, loose; }
    static readonly StarterPart SOUND = new();

    /// <summary>Her starter motor, or null if there is none in its slot.</summary>
    public static StarterPart StarterOf(TruckState t)
    {
        var p = Parts.PartIn(t, "starter");
        if (p == null) return null;
        return new StarterPart
        {
            weak = clamp(p.faults.TryGetValue("weak", out var w) ? w : 0, 0, 1),
            seized = (p.faults.TryGetValue("seized", out var s) ? s : 0) > 0.5,
            loose = Parts.BoltsOut(t, "starter") != 0,
        };
    }

    /// <summary>The starter motor on these batteries turning at `rpm` (a series motor on a real supply): torque at the crank, volts at the terminals, current as a share of a healthy stall.</summary>
    public static (double torque, double volts, double current) StarterOn(VehicleSpec T, SystemsState s, double rpm, StarterPart st = null)
    {
        st ??= SOUND;
        var EL = T.electrics;
        double v0 = RestVolts(T, s), full = EL.restVolts[1], rb = Internal(T, s);
        double rw = Data.Config.catalogue["starter"].worn * st.weak;
        double free = T.engine.starter.freeRpm * (v0 / full);
        double slip = st.seized ? 1 : st.loose ? 0.05 : clamp(1 - Math.Max(0, rpm) / free, 0, 1);
        double current = v0 / full * slip * (1 + EL.@internal) / (1 + rb + rw);
        return (st.seized || st.loose ? 0 : T.engine.starter.torque * current, v0 * (1 - rb / (1 + rb + rw) * slip), current);
    }

    public static bool FuelArrives(VehicleSpec T, SystemsState s) => (Ignition.IsPetrol(T) || s.stopLever < 0.5) && s.primed >= T.fuelSystem.fireAt;

    public static double WaterInFuel(TruckState t)
    {
        var W = Data.SpecOf(t).fuelSystem.water;
        return clamp((Parts.FaultIn(t, "fuelFilter", "water") - W.reach) / (W.drowned - W.reach), 0, 1);
    }

    public static double AirInLine(VehicleSpec T, SystemsState s)
    {
        if (Ignition.IsPetrol(T)) return 0;
        return s.primed >= T.fuelSystem.solidAt ? 0 : 1 - s.primed;
    }

    /// <summary>One step of everything but the crank. `shaftPower`: W at the flywheel. `starterCurrent`: the starter's draw (share of stall).</summary>
    public static void Step(TruckState t, double dt, double shaftPower, double starterCurrent, double? starterVolts)
    {
        var T = Data.SpecOf(t);
        var EL = T.electrics; var F = T.fuelSystem; var K = T.cooling; var O = T.oil;
        var s = t.systems;
        var e = t.engine;
        double rpm = Math.Abs(e.rpm);

        // CENTRAL TYRE INFLATION (a big truck's own: systems.ts; the Ranger's kit is not ported), as the AIR lever is set. Air out through
        // the wheels' valves, whether she runs or not, down to the system's floor; air in from the
        // engine's compressor, as fast as the revs drive it, up to road pressure.
        var CT = t.ctis != 0 ? Data.SpecOf(t).ctis : null;
        if (CT != null)
            foreach (var w in t.wheels)
            {
                if (t.ctis < 0 && w.pressure > CT.floor) w.pressure = Math.Max(CT.floor, w.pressure - CT.deflate * dt);
                else if (t.ctis > 0 && t.engine.running) w.pressure = Math.Min(1, w.pressure + CT.inflate * clamp(Math.Abs(t.engine.rpm) / CT.ratedRpm, 0, 1) * dt);
            }

        if (!s.stopSeized) s.stopLever += clamp((t.stop ? 1 : 0) - s.stopLever, -dt * 6, dt * 6);

        s.charge = Math.Max(0, s.charge - starterCurrent * EL.crankDrain * dt);
        bool charging = e.running && rpm > EL.chargeRpm;
        if (charging) s.charge = Math.Min(s.health, s.charge + EL.chargeRate * dt);
        s.volts = charging ? EL.chargeVolts : (starterVolts ?? RestVolts(T, s));

        if (e.running)
        {
            var B = BurnOf(T);
            double burn = ((shaftPower / 1000) * B.bsfc / B.density / 3600 + B.idleBurn / 3600 * rpm / T.engine.idleRpm) * dt;
            if (s.tank > 0) s.tank = Math.Max(0, s.tank - burn);
            else s.primed = Math.Max(0, s.primed - burn / F.line);
        }
        if (s.tank <= 0 && rpm > 40) s.primed = Math.Max(0, s.primed - F.dryDraw * dt);
        else if (Ignition.IsPetrol(T) && s.tank > 0 && rpm > 40 && s.primed < 1)
        {
            double gum = Parts.FaultIn(t, "carburettor", "gummed");
            var C = T.engine.ignition.carb;
            double fill = Math.Min(1 - s.primed, C.refill * (1 - gum * (1 - C.gumFill)) * (rpm / 150) * dt);
            s.primed += fill;
            s.tank = Math.Max(0, s.tank - fill * F.line);
        }
        if (e.running)
        {
            if (s.bleedOpen) s.primed = Math.Max(0, s.primed - dt * 0.15);
            else if (s.primed >= F.solidAt && s.tank > 0) s.primed = Math.Min(1, s.primed + F.selfPurge * dt);
        }
        if (t.parts.drain && Parts.PartIn(t, "fuelFilter") != null)
        {
            var W = F.water;
            double water = Parts.FaultIn(t, "fuelFilter", "water");
            if (water > 0) Parts.SetFault(t, "fuelFilter", "water", Math.Max(0, water - W.drain * dt));
            else s.tank = Math.Max(0, s.tank - W.drainFuel * dt);
            s.primed = Math.Max(0, s.primed - W.drainAir * dt);
        }

        if (s.ether is double et && et != 0) s.ether = Math.Max(0, et - T.engine.ether.evaporate * dt);
        double worn = Parts.FaultIn(t, "engine", "compression");
        if (worn > 0 && e.running) s.oilLevel = Math.Max(0, s.oilLevel - worn * T.engine.worn.oilUse * (rpm / T.engine.idleRpm) * dt);

        double bar = Math.Min(O.reliefBar, rpm / T.engine.idleRpm * O.barAtIdle);
        bar *= clamp(s.oilLevel / O.lowLevel, 0, 1);
        bar *= 1 - O.hotThin * clamp((s.temp - 90) / 30, 0, 1);
        var OC = Data.Config.oilChange.age;
        double oa = s.oilAge ?? 0, fa = s.filterAge ?? 0;
        bar *= clamp(1 - OC.sludge * oa * oa - OC.clog * fa * fa, 0, 1);
        if (s.filterOff) bar *= 0.1;
        s.oilPressure += (bar - s.oilPressure) * Math.Min(1, dt / O.buildTime);
        double oilLeak = t.gone.Contains("engine") ? 0 : Parts.FaultIn(t, "engine", "leak");
        if (oilLeak > 0 && s.oilLevel > 0) s.oilLevel = Math.Max(0, s.oilLevel - oilLeak * (O.leak.standing + (e.running ? (O.leak.running - O.leak.standing) * clamp(rpm / T.engine.idleRpm, 0.5, 2) : 0)) * dt);
        double starved = e.running ? clamp(1 - s.oilPressure / (O.barAtIdle * O.starveBelow), 0, 1) : 0;
        if (starved > 0 && !t.gone.Contains("engine")) Parts.SetFault(t, "engine", "scuff", Math.Min(1, Parts.FaultIn(t, "engine", "scuff") + starved * O.scuffRate * clamp(rpm / T.engine.idleRpm, 0.3, 3) * dt));

        // COOLING: heat into her water from the work, out through her radiator (sized for her own engine).
        var KC = CoolingOf(T);
        double ra = clamp(rpm / KC.ratedRpm, 0, 1.3);
        double sludge = 1 + K.oldOilFriction * Math.Max(oa, fa);
        double frictionPower = (T.engine.friction + T.engine.frictionPerRpm * rpm) * (1 + O.scuffFriction * Parts.FaultIn(t, "engine", "scuff")) * sludge * (rpm * Math.PI / 30);
        double labour = Math.Min(K.labour.most, Math.Pow(1 / Math.Max(ra, 0.2), K.labour.power));
        double engineWear = t.fit != null && t.fit.TryGetValue("engine", out var ef) ? ef.wear : Parts.OwnWear(t);
        double wearHeat = Math.Max(worn, engineWear * K.wornShare);
        double oilShort = K.oilShare * clamp(1 - s.oilLevel, 0, 1);
        double heatIn = e.running
            ? (K.shaftToCoolant * Math.Max(0, shaftPower) * labour + K.frictionToCoolant * frictionPower) * (1 + K.worn * wearHeat + oilShort) + KC.idleHeat * rpm / T.engine.idleRpm + O.starveHeat * KC.scale * starved * rpm / T.engine.idleRpm
            : 0;
        double open = clamp((s.temp - K.thermostat[0]) / (K.thermostat[1] - K.thermostat[0]), 0, 1);
        double ram = Math.Abs(t.speed) / K.air.ramFull;
        double air = Math.Pow(Math.Sqrt(ra * ra + ram * ram), K.air.power);
        double radWear = t.fit != null && t.fit.TryGetValue("radiator", out var rf) ? rf.wear : Parts.OwnWear(t);
        double core = 1 - K.clogged * radWear;
        double ua = e.running ? KC.ua * air * core * open * Math.Pow(clamp(s.coolant, 0, 1), K.levelPower) + KC.stoppedUa * 0.5 : KC.stoppedUa;
        s.temp += (heatIn - ua * (s.temp - K.ambient)) / KC.capacity * K.speedUp * dt;
        if (s.temp > K.boilAt) s.coolant = Math.Max(0, s.coolant - K.boilOff * (s.temp - K.boilAt) / 10 * dt);
        double leak = Parts.FaultIn(t, "radiator", "leak");
        if (leak > 0 && s.coolant > 0)
        {
            double hot = e.running ? clamp((s.temp - K.thermostat[0]) / (K.boilAt - K.thermostat[0]), 0, 1) : 0;
            s.coolant = Math.Max(0, s.coolant - leak * (K.leak.cold + (K.leak.hot - K.leak.cold) * hot) * dt);
        }
    }

    public sealed class Cooling { public double ratedRpm, ratedPower, scale, ua, stoppedUa, capacity, idleHeat; }
    static readonly Dictionary<VehicleSpec, Cooling> cooling = new();

    /// <summary>Her radiator sized for her own engine (change set 260): carries her full power at her rated revs in high summer.</summary>
    public static Cooling CoolingOf(VehicleSpec T)
    {
        if (cooling.TryGetValue(T, out var c)) return c;
        var K = T.cooling; var E = T.engine; var D = K.design;
        double ratedPower = 0, ratedRpm = E.maxRpm;
        for (double rpm = E.idleRpm; rpm <= E.maxRpm; rpm += 10)
        {
            double p = CurveAt(E.torqueCurve, rpm) * rpm * (Math.PI / 30);
            if (p > ratedPower) { ratedPower = p; ratedRpm = rpm; }
        }
        double scale = ratedPower / (D.refKw * 1000);
        double idleHeat = K.idleHeat * scale;
        double friction = (E.friction + E.frictionPerRpm * ratedRpm) * ratedRpm * (Math.PI / 30);
        double heat = K.shaftToCoolant * ratedPower + K.frictionToCoolant * friction + idleHeat * ratedRpm / E.idleRpm;
        return cooling[T] = new Cooling { ratedRpm = ratedRpm, ratedPower = ratedPower, scale = scale, ua = heat / (D.temp - D.ambient), stoppedUa = K.stoppedUa * scale, capacity = K.capacity * scale, idleHeat = idleHeat };
    }

    static double CurveAt(double[][] c, double rpm)
    {
        if (rpm <= c[0][0]) return c[0][1];
        for (int i = 1; i < c.Length; i++) if (rpm <= c[i][0]) return c[i - 1][1] + (c[i][1] - c[i - 1][1]) * (rpm - c[i - 1][0]) / (c[i][0] - c[i - 1][0]);
        return c[^1][1];
    }

    public static double HeatDerate(VehicleSpec T, SystemsState s)
    {
        var K = T.cooling;
        return 1 - (1 - K.derateTo) * clamp((s.temp - K.derate[0]) / (K.derate[1] - K.derate[0]), 0, 1);
    }

    public static Burn BurnOf(VehicleSpec T)
    {
        var F = T.fuelSystem;
        var P = F.petrol ?? Data.Config.truck.fuelSystem.petrol;
        return T.engine.fuel == "petrol" ? P : new Burn { bsfc = F.bsfc, idleBurn = F.idleBurn, density = F.density ?? 0.84 };
    }
}
