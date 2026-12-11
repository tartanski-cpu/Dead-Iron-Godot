using System;

namespace DeadIron.Sim;

/// <summary>
/// What the dials read (the web game's src/sim/gauges.ts, line for line): `Readings` for the
/// needles and warning lamps, `Incline` for the inclinometer. The dials only show these: nothing
/// here changes her.
/// </summary>
public static class Gauges
{
    public struct Readings
    {
        public double oil, coolant, volts, fuel, rpm;
        public bool lampOil, lampTemp, lampCharge;
    }

    public static Readings Read(TruckState t)
    {
        var s = t.systems;
        double rpm = Math.Abs(t.engine.rpm);
        if (!t.master) return new Readings { oil = s.oilPressure, coolant = 40, volts = 0, fuel = 0, rpm = rpm };
        var T = Data.SpecOf(t);
        var D = T.dash;
        return new Readings
        {
            oil = s.oilPressure,
            coolant = s.temp,
            volts = s.volts,
            fuel = s.fuelSender ?? s.tank / T.fuelSystem.capacity,
            rpm = rpm,
            lampOil = s.oilPressure < D.oilWarn,
            lampTemp = s.temp >= D.tempWarn,
            lampCharge = !t.engine.running,
        };
    }

    /// <summary>
    /// How far she leans, in degrees: `roll` her right side down is +, `pitch` her nose up is +.
    /// Read from her attitude (a purely mechanical instrument: it reads with the master switch off).
    /// </summary>
    public static (double roll, double pitch) Incline(double[] quat)
    {
        double x = quat[0], y = quat[1], z = quat[2], w = quat[3];
        double rightY = 2 * (x * y + w * z);
        double fwdY = -2 * (y * z - w * x);
        double deg = 180 / Math.PI;
        return (-Math.Asin(Math.Max(-1, Math.Min(1, rightY))) * deg, Math.Asin(Math.Max(-1, Math.Min(1, fwdY))) * deg);
    }
}
