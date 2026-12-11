using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// THE FAULT MODEL (the web game's sim/faults.ts): every fault a truck can be found with, as data.
/// Each names the system it belongs to, the slot it lives on (null: a supply run out), how it is
/// DEALT onto a truck (a starting state, no more) and how much of it she has NOW (0 once put
/// right). What a fault does is never written here: the engine and her systems read the state and
/// every symptom follows from it. Ported so far: the faults of the engine bay worked by hand
/// (stage 5, step 1: docs/ENGINES.md); the rest of the web game's list comes with the steps that
/// need them.
/// </summary>
public sealed class FaultDef
{
    public string id, system, slot;
    /// <summary>What putting it right takes: 1 a quick fix with what a truck carries, 2 a part carried out, 3 a crane, 4 a low loader.</summary>
    public int needs;
    /// <summary>What it is, in plain words (for the docs and the checks: the game never says it).</summary>
    public string what;
    public Action<TruckState, Func<double>> deal;
    public Func<TruckState, double> present;
}

public static class Faults
{
    /// <summary>The share between two numbers dealt for a fault (the web's `between`).</summary>
    static double Between(double[] r, double u) => r[0] + (r[1] - r[0]) * u;

    public static readonly FaultDef[] FAULTS =
    {
        new()
        {
            id = "flatBatteries", system = "electrical", needs = 1, slot = "battery",
            what = "A worn-out pair of batteries, nearly flat: the starter clicks or groans, the volts collapse.",
            deal = (t, r) => { var EL = Data.SpecOf(t).electrics; t.systems.health = EL.flat.health; t.systems.charge = Between(EL.flat.charge, r()); },
            present = t => t.systems.health < 0.5 || t.systems.charge < 0.45 ? 1 : 0,
        },
        new()
        {
            id = "emptyTank", system = "fuel", needs = 1, slot = null,
            what = "The tank is dry.",
            deal = (t, _) => t.systems.tank = 0,
            present = t => t.systems.tank <= 0.5 ? 1 : 0,
        },
        new()
        {
            id = "airInLine", system = "fuel", needs = 1, slot = "fuelFilter",
            what = "The fuel line, filter and pump are full of air: she cranks with no smoke (bleed and prime).",
            deal = (t, _) => t.systems.primed = 0,
            present = t => Math.Max(0, Data.SpecOf(t).fuelSystem.solidAt - t.systems.primed),
        },
        new()
        {
            id = "waterInFilter", system = "fuel", needs = 1, slot = "fuelFilter",
            what = "Water in the fuel filter's bowl: she cranks with white smoke and will not fire, or runs rough and dies.",
            deal = (t, r) => Parts.SetFault(t, "fuelFilter", "water", Between(Data.SpecOf(t).fuelSystem.water.dealt, r())),
            present = t => Math.Max(0, Parts.FaultIn(t, "fuelFilter", "water") - Data.SpecOf(t).fuelSystem.water.reach),
        },
        new()
        {
            id = "seizedStop", system = "fuel", needs = 1, slot = "injection",
            what = "The injection pump's stop lever has rusted solid at stop: she cranks with no smoke though fuel reaches the pump.",
            deal = (t, _) => t.systems.stopSeized = true,
            present = t => t.systems.stopSeized ? 1 : 0,
        },
        // (Her coil springs and shock absorbers, the web's change set 381: sim/coils.ts in the web game, Parts.CornerSprings here. Only a kind that has them, the Laird.)
        new()
        {
            id = "saggedSpring", system = "suspension", needs = 2, slot = "spring3",
            what = "A coil spring sagged with age: it has lost some of its length, so she sits down on that corner, leans, and comes onto her bump stop on every big bump. The jack and a new spring.",
            deal = (t, r) => Parts.SetFault(t, "spring3", "sagged", Between(Data.SpecOf(t).running.coils.dealt.sagged, r())),
            present = t => t.gone.Contains("spring3") ? 0 : Parts.FaultIn(t, "spring3", "sagged"),
        },
        new()
        {
            id = "brokenSpring", system = "suspension", needs = 2, slot = "spring0",
            what = "A coil spring with its bottom turn snapped off: that corner drops and rides hard. The jack, the shock absorber off, and a new spring.",
            deal = (t, _) => Parts.SetFault(t, "spring0", "broken", 1),
            present = t => t.gone.Contains("spring0") ? 0 : Parts.FaultIn(t, "spring0", "broken"),
        },
        new()
        {
            id = "leakingDamper", system = "suspension", needs = 2, slot = "damper1",
            what = "A shock absorber that has lost its oil past its seal: that corner bounces on and on after a bump, and she wallows. The jack and a new shock absorber.",
            deal = (t, r) => Parts.SetFault(t, "damper1", "leaking", Between(Data.SpecOf(t).running.coils.dealt.leaking, r())),
            present = t => t.gone.Contains("damper1") ? 0 : Parts.FaultIn(t, "damper1", "leaking"),
        },
    };

    /// <summary>The faults each starting condition deals (the web's CONDITION_FAULTS, the ones ported).</summary>
    public static readonly Dictionary<string, string[]> CONDITION_FAULTS = new()
    {
        ["batteries"] = new[] { "flatBatteries" },
        ["fuel"] = new[] { "emptyTank", "airInLine" },
        ["stop"] = new[] { "seizedStop" },
        ["water"] = new[] { "waterInFilter" },
        ["abandoned"] = new[] { "seizedStop", "airInLine" },
        ["sagged"] = new[] { "saggedSpring" },
        ["snapped"] = new[] { "brokenSpring" },
        ["damper"] = new[] { "leakingDamper" },
    };

    static FaultDef ById(string id) => Array.Find(FAULTS, f => f.id == id);

    /// <summary>Deals her condition's faults onto her (`random`: how bad, 0..1; the golden traces deal with 0.5).</summary>
    public static void AtStart(TruckState t, string condition, double random = 0.5) => AtStart(t, condition, () => random);

    public static void AtStart(TruckState t, string condition, Func<double> random)
    {
        if (!CONDITION_FAULTS.TryGetValue(condition, out var ids)) return;
        foreach (var id in ids) ById(id)?.deal(t, random);
    }

    /// <summary>The faults she has now, by id (for the checks and the readout's debug line; the game never names them).</summary>
    public static List<string> FaultsOf(TruckState t)
    {
        var o = new List<string>();
        foreach (var f in FAULTS) if (f.present(t) > 0) o.Add(f.id);
        return o;
    }
}
