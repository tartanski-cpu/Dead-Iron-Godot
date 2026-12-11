using System;
using static DeadIron.Sim.M;

namespace DeadIron.Sim;

/// <summary>A petrol engine's spark (sim/ignition.ts): batteries, master switch, coil, distributor's points and cap, plugs; her stop knob is her choke.</summary>
public static class Ignition
{
    public static bool IsPetrol(VehicleSpec T) => T.engine.fuel == "petrol";

    /// <summary>Which of her plugs a fouling reaches first: a fixed share per plug from a hash of her id (FNV-1a, as the web's).</summary>
    static double PlugShare(TruckState t, int cyl)
    {
        uint h = 2166136261;
        foreach (char ch in $"{t.id}:plug:{cyl}") h = unchecked((h ^ ch) * 16777619);
        return h % 1000 / 1000.0;
    }

    static double Chance(double n)
    {
        double x = Math.Sin(n * 91.3458 + 47.853) * 43758.5453;
        return x - Math.Floor(x);
    }

    public static double SparkAtLead(TruckState t, double volts)
    {
        var T = Data.SpecOf(t);
        if (!IsPetrol(T) || !t.master) return 0;
        if (Parts.PartIn(t, "coil") == null || Parts.PartIn(t, "distributor") == null) return 0;
        if (Parts.FaultIn(t, "coil", "dead") > 0.5) return 0;
        var S = T.engine.ignition.spark;
        double v = clamp((volts - S.noVolts) / (S.lowVolts - S.noVolts), 0, 1);
        return v * clamp(1 - Parts.FaultIn(t, "distributor", "points"), 0, 1);
    }

    static bool SparkThisTime(TruckState t, double n) => Chance(n) >= Parts.FaultIn(t, "distributor", "cap");

    static bool PlugFires(TruckState t, int cyl)
    {
        if (Parts.PartIn(t, "plugs") == null) return false;
        return PlugShare(t, cyl) >= Parts.FaultIn(t, "plugs", "fouled");
    }

    public static bool CylinderSparks(TruckState t, int cyl, double n, double volts) =>
        SparkAtLead(t, volts) >= Data.SpecOf(t).engine.ignition.spark.fires && SparkThisTime(t, n) && PlugFires(t, cyl);

    public static double SparkShare(TruckState t, double volts)
    {
        var T = Data.SpecOf(t);
        if (SparkAtLead(t, volts) < T.engine.ignition.spark.fires) return 0;
        int plugs = 0;
        for (int c = 0; c < T.engine.cylinders; c++) if (PlugFires(t, c)) plugs++;
        return (double)plugs / T.engine.cylinders * clamp(1 - Parts.FaultIn(t, "distributor", "cap"), 0, 1);
    }

    public static bool ChokeWanted(TruckState t)
    {
        var T = Data.SpecOf(t);
        return IsPetrol(T) && t.engine.warm < T.engine.ignition.choke.coldBelow && !t.stop;
    }

    public static bool TooRich(TruckState t)
    {
        var T = Data.SpecOf(t);
        return IsPetrol(T) && t.engine.warm >= T.engine.ignition.choke.coldBelow && t.stop;
    }
}

/// <summary>The turbocharger as one number, the turbine's speed (sim/turbo.ts): boost its square; lag and black smoke fall out of it.</summary>
public static class TurboModel
{
    public static double SteadyBoost(VehicleSpec T, double rpm, double burnt)
    {
        var B = T.engine.turbo;
        if (!(B.gain > 0)) return 0;
        double x = clamp((Math.Max(0, rpm) * clamp(burnt, 0, 1) - B.spoolRpm) / (B.fullRpm - B.spoolRpm), 0, 1);
        return x * x * (3 - 2 * x);
    }
    public static double BoostOf(EngineState e) => e.turbo * e.turbo;
    public static double AirLimit(VehicleSpec T, double rpm, double boost)
    {
        double g = T.engine.turbo.gain;
        if (!(g > 0)) return 1;
        return Math.Min(1, (1 + g * boost) / (1 + g * SteadyBoost(T, rpm, 1)));
    }
    public static void Step(VehicleSpec T, EngineState e, double rpm, double burnt, double dt)
    {
        var B = T.engine.turbo;
        if (!(B.gain > 0)) { e.turbo = 0; return; }
        double target = Math.Sqrt(SteadyBoost(T, rpm, burnt));
        double s = e.turbo;
        e.turbo = s + (target - s) * Math.Min(1, dt / (target > s ? B.rise : B.fall));
    }
}
