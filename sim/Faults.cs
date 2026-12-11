using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// A fault is only a starting state (sim/faults.ts): a condition deals its faults onto her, and
/// the model does the rest. The conditions the golden traces use are here; the rest of the web
/// game's faults come with the maintenance stage.
/// </summary>
public static class Faults
{
    /// <summary>The share between two numbers dealt for a fault (the web's `between`); the golden traces deal with 0.5.</summary>
    static double Between(double[] r, double u) => r[0] + (r[1] - r[0]) * u;

    public static void AtStart(TruckState t, string condition, double random = 0.5)
    {
        var T = Data.SpecOf(t);
        switch (condition)
        {
            case "batteries":
                t.systems.health = T.electrics.flat.health;
                t.systems.charge = Between(T.electrics.flat.charge, random);
                break;
            case "fuel":
                t.systems.tank = 0;
                t.systems.primed = 0;
                break;
        }
    }
}
