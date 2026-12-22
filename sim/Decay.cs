using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DeadIron.Sim;

/// <summary>
/// How a wreck has decayed (the web game's sim/decay.ts): a small record dealt from a number when she is put
/// on the map and kept in her state. Her AGE drives the rest: how rusty, what has gone from her, which tyres
/// are down, whether her rear brakes have rusted on, how low her water and oil are.
/// </summary>
public sealed class Decay
{
    public double seed, age;
    public int livery;
    public Missing missing = new();
    public double troubleCoolant, troubleOil;
    public double[] tyres = { 1, 1, 1, 1 };
    public bool[] brakes = new bool[2];

    public sealed class Missing { public bool[] doors = new bool[2], panels = new bool[2]; public List<string> parts = new(); }

    /// <summary>A small random stream from a number (the same number, the same stream): the web's `stream`.</summary>
    public static Func<double> Stream(double seed)
    {
        long s = (long)(Math.Abs(Math.Floor(seed)) % 2147483646) + 1;
        return () => ((s = s * 16807 % 2147483647) - 1) / 2147483646.0;
    }

    /// <summary>A wreck's decay, dealt from `seed`, her age somewhere in `ages` (0 a good runner .. 1 thirty years in a hedge).</summary>
    public static Decay Deal(double seed, double[] ages)
    {
        var D = Data.Config.decay;
        var r = Stream(seed);
        r();
        double age = ages[0] + (ages[1] - ages[0]) * r();
        double Chance(double from) => Math.Max(0, (age - from) / (1 - from));
        bool Gone() => r() < Chance(D.missingFrom) * D.missingMost;
        // (Drawn in the web's order: the stream must keep step with it.)
        var d = new Decay { seed = seed, age = M.round(age * 1000) / 1000, livery = (int)Math.Floor(r() * D.liveries.Count) };
        d.missing.doors = new[] { Gone(), Gone() };
        d.missing.panels = new[] { Gone(), Gone() };
        foreach (var p in D.parts) if (r() < Chance(p.from) * p.most) d.missing.parts.Add(p.id);
        d.troubleCoolant = r();
        d.troubleOil = r();
        for (int i = 0; i < 4; i++) d.tyres[i] = r() < Chance(D.tyresFrom) * D.tyresMost ? r() < 0.5 ? D.soft : D.flat : 1;
        for (int i = 0; i < 2; i++) d.brakes[i] = r() < Chance(D.brakesFrom) * D.brakesMost;
        return d;
    }

    /// <summary>What her age has done to what she runs on (the web's applyDecay): the older, the lower her water and oil, the blacker her oil.</summary>
    public static void Apply(VehicleSpec T, SystemsState s, Decay d)
    {
        s.coolant = Math.Min(s.coolant, 1 - (1 - T.cooling.start) * d.age * (0.5 + 0.5 * d.troubleCoolant));
        s.oilLevel = Math.Min(s.oilLevel, 0.9 - (0.9 - T.oil.start) * d.age * d.troubleOil);
        double by = Data.Config.oilChange.age.byAge * d.age;
        s.oilAge = Math.Max(s.oilAge ?? 0, by);
        s.filterAge = Math.Max(s.filterAge ?? 0, by);
    }
}
