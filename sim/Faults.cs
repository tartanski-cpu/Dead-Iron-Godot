using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// THE FAULT MODEL (the web game's sim/faults.ts): every fault a truck can be found with, as data.
/// Each names the system it belongs to, the slot it lives on (null: a supply run out), how it is
/// DEALT onto a truck (a starting state, no more) and how much of it she has NOW (0 once put
/// right). What a fault does is never written here: the engine and her systems read the state and
/// every symptom follows from it. A fault that is a part's own (`Parts.SetFault`) goes with the part when it comes off.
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
            present = t => Parts.FaultIn(t, "spring3", "sagged"),
        },
        new()
        {
            id = "brokenSpring", system = "suspension", needs = 2, slot = "spring0",
            what = "A coil spring with its bottom turn snapped off: that corner drops and rides hard. The jack, the shock absorber off, and a new spring.",
            deal = (t, _) => Parts.SetFault(t, "spring0", "broken", 1),
            present = t => Parts.FaultIn(t, "spring0", "broken"),
        },
        new()
        {
            id = "leakingDamper", system = "suspension", needs = 2, slot = "damper1",
            what = "A shock absorber that has lost its oil past its seal: that corner bounces on and on after a bump, and she wallows. The jack and a new shock absorber.",
            deal = (t, r) => Parts.SetFault(t, "damper1", "leaking", Between(Data.SpecOf(t).running.coils.dealt.leaking, r())),
            present = t => Parts.FaultIn(t, "damper1", "leaking"),
        },
        new() { id = "seizedStarter", system = "electrical", needs = 2, slot = "starter", what = "The starter motor has seized: one clunk, the volts sag and hold, nothing turns.",
            deal = (t, _) => Parts.SetFault(t, "starter", "seized", 1), present = t => Parts.FaultIn(t, "starter", "seized") },
        new() { id = "weakStarter", system = "electrical", needs = 2, slot = "starter", what = "The starter motor's brushes are worn out: she turns too slowly to fire, the volts hardly dip.",
            deal = (t, r) => Parts.SetFault(t, "starter", "weak", 0.82 + 0.18 * r()), present = t => Parts.FaultIn(t, "starter", "weak") },
        new() { id = "lowCompression", system = "engine", needs = 3, slot = "engine", what = "A worn engine, low on compression: she spins over freely but will not fire cold (starting spray gets her going); weak and smoky when she runs. Rebuilt in the barn, or another engine.",
            deal = (t, r) => Parts.SetFault(t, "engine", "compression", Between(Data.SpecOf(t).engine.worn.dealt, r())), present = t => Parts.FaultIn(t, "engine", "compression") },
        new() { id = "seizedEngine", system = "engine", needs = 3, slot = "engine", what = "The engine has seized: the starter clunks in and strains, nothing turns, and in gear her wheels will not roll. Rebuilt in the barn, or another engine.",
            deal = (t, _) => Parts.SetFault(t, "engine", "seized", 1), present = t => Parts.FaultIn(t, "engine", "seized") },
        new() { id = "drownedEngine", system = "engine", needs = 1, slot = "engine", what = "Water in the cylinders: she will not turn at all. Crack the injectors (a petrol engine: the plugs out), turn her over to blow it out, do them up.",
            deal = (t, _) => Parts.SetFault(t, "engine", "water", 0.6), present = t => Parts.FaultIn(t, "engine", "water") },
        new() { id = "deadCoil", system = "ignition", needs = 2, slot = "coil", what = "A petrol engine's ignition coil has failed: no spark at any plug. She cranks well and never fires, not even on starting spray.",
            deal = (t, _) => Parts.SetFault(t, "coil", "dead", 1), present = t => Parts.FaultIn(t, "coil", "dead") },
        new() { id = "dirtyPoints", system = "ignition", needs = 1, slot = "distributor", what = "The distributor's contact points are dirty and burnt: little or no spark. Cleaned with the screwdriver.",
            deal = (t, r) => Parts.SetFault(t, "distributor", "points", Between(Data.SpecOf(t).engine.ignition.dealt.points, r())), present = t => Parts.FaultIn(t, "distributor", "points") },
        new() { id = "crackedCap", system = "ignition", needs = 2, slot = "distributor", what = "The distributor's cap is cracked: the spark tracks to earth, the cylinders miss in spells, or none fires. A new cap, or a new distributor.",
            deal = (t, r) => Parts.SetFault(t, "distributor", "cap", Between(Data.SpecOf(t).engine.ignition.dealt.cap, r())), present = t => Parts.FaultIn(t, "distributor", "cap") },
        new() { id = "fouledPlugs", system = "ignition", needs = 2, slot = "plugs", what = "Her spark plugs are fouled with oil and soot: the spark reaches the leads but the plugs will not fire. A new set.",
            deal = (t, r) => Parts.SetFault(t, "plugs", "fouled", Between(Data.SpecOf(t).engine.ignition.dealt.fouled, r())), present = t => Parts.FaultIn(t, "plugs", "fouled") },
        new() { id = "gummedCarb", system = "fuel", needs = 2, slot = "carburettor", what = "The carburettor has gummed up: slow to fill and to fire, she will not idle though she runs opened up. Off, washed and rebuilt with its kit, or a new one.",
            deal = (t, r) => Parts.SetFault(t, "carburettor", "gummed", Between(Data.SpecOf(t).engine.ignition.dealt.gummed, r())), present = t => Parts.FaultIn(t, "carburettor", "gummed") },
        new() { id = "jammedSelector", system = "drivetrain", needs = 1, slot = "gearbox", what = "The gear selector has rusted solid: the lever will not go into any gear. Penetrating oil on the selector, under her, and work the lever.",
            deal = (t, _) => Parts.SetFault(t, "gearbox", "jammed", 1), present = t => Parts.FaultIn(t, "gearbox", "jammed") },
        new() { id = "strippedGearbox", system = "drivetrain", needs = 4, slot = "gearbox", what = "The gearbox's teeth are stripped: the lever goes into gear, the engine revs, and nothing drives. Her engine out, then her gearbox, and another in.",
            deal = (t, _) => Parts.SetFault(t, "gearbox", "stripped", 1), present = t => Parts.FaultIn(t, "gearbox", "stripped") },
        new() { id = "thrownTrack", system = "drivetrain", needs = 1, slot = "trackL", what = "A track has ridden off its sprocket: that side drives nothing. Slacken its tensioner, creep her straight until the sprocket has taken it up, do the tensioner up again.",
            deal = (t, r) => Parts.SetFault(t, r() < 0.5 ? "trackL" : "trackR", "thrown", 1), present = t => Math.Max(Parts.FaultIn(t, "trackL", "thrown"), Parts.FaultIn(t, "trackR", "thrown")) },
        new() { id = "brokenTrack", system = "drivetrain", needs = 2, slot = "trackL", what = "A track has parted at a link and lies off her: that side drives nothing. A spare link and its pin join it; it is then a thrown track.",
            deal = (t, r) => { string side = r() < 0.5 ? "trackL" : "trackR"; Parts.SetFault(t, side, "broken", 1); Parts.SetFault(t, side, "thrown", 1); }, present = t => Math.Max(Parts.FaultIn(t, "trackL", "broken"), Parts.FaultIn(t, "trackR", "broken")) },
        new() { id = "seizedRoadWheel", system = "drivetrain", needs = 1, slot = "trackL", what = "A road wheel's bearing has rusted solid: its track is dragged over it, and she labours. Penetrating oil on its hub.",
            deal = (t, r) => Parts.SetFault(t, r() < 0.5 ? "trackL" : "trackR", "seized", 1), present = t => Math.Max(Parts.FaultIn(t, "trackL", "seized"), Parts.FaultIn(t, "trackR", "seized")) },
        new() { id = "stuckBrakes", system = "brakes", needs = 1, slot = "axleRear", what = "Her rear brakes have rusted on: the wheels drag, the engine labours. Driven gently to and fro, they wear free.",
            deal = (t, _) => { for (int i = 2; i < t.wheels.Count; i++) t.wheels[i].seized = 1; }, present = t => { double m = 0; foreach (var w in t.wheels) m = Math.Max(m, w.seized); return m; } },
        new() { id = "slackHandbrake", system = "brakes", needs = 1, slot = "axleRear", what = "Her handbrake does not hold: its shoes are worn and its cable stretched. The spanner on the adjuster at the drum behind her transfer box, under her, a few turns.",
            deal = (t, r) => Parts.SetFault(t, "axleRear", "slack", Between(Data.SpecOf(t).brakes.slack, r())), present = t => Parts.FaultIn(t, "axleRear", "slack") },
        new() { id = "flatTyre", system = "tyres", needs = 1, slot = "wheel2", what = "A tyre down flat: she sits low on that corner, drags and steers heavily. The foot pump.",
            deal = (t, _) => t.wheels[2].pressure = 0, present = t => { for (int i = 0; i < t.wheels.Count; i++) if (t.wheels[i].pressure < 0.5 && !t.gone.Contains("wheel" + i)) return 1; return 0; } },
        new() { id = "perishedTyre", system = "tyres", needs = 2, slot = "wheel3", what = "A perished tyre: it leaks down again after it is pumped up. Another wheel puts it right.",
            deal = (t, r) => { Parts.SetFault(t, "wheel3", "perished", Between(Data.SpecOf(t).running.dealt.perished, r())); t.wheels[3].pressure = 0.3; }, present = t => WheelFault(t, "perished") },
        new() { id = "missingTyre", system = "tyres", needs = 2, slot = "wheel1", what = "A wheel with no tyre on it: she is on the bare rim. The jack and another wheel.",
            deal = (t, _) => { Parts.SetFault(t, "wheel1", "noTyre", 1); t.wheels[1].pressure = 0; }, present = t => WheelFault(t, "noTyre") },
        new() { id = "brokenWheel", system = "tyres", needs = 2, slot = "wheel0", what = "A broken wheel: its rim is cracked and buckled and holds no air. The jack and another wheel.",
            deal = (t, _) => { Parts.SetFault(t, "wheel0", "broken", 1); t.wheels[0].pressure = 0; }, present = t => WheelFault(t, "broken") },
        new() { id = "puncturedTyre", system = "tyres", needs = 2, slot = "wheel2", what = "A punctured tyre: a hole pinched in it by a hard hit on stones. The pump only buys time. The jack and another wheel.",
            deal = (t, _) => Parts.SetFault(t, "wheel2", "punctured", 0.5), present = t => WheelFault(t, "punctured") },
        new() { id = "oilLeak", system = "lubrication", needs = 1, slot = "engine", what = "The sump plug weeps: oil drips from under her and the level falls; run dry she overheats and seizes. The plug out (a pan under it) and back in, then fresh oil to the dipstick.",
            deal = (t, r) => Parts.SetFault(t, "engine", "leak", 0.5 + 0.5 * r()), present = t => Parts.FaultIn(t, "engine", "leak") },
        new() { id = "radiatorLeak", system = "cooling", needs = 2, slot = "radiator", what = "The radiator leaks: water drips from under her nose and the level falls, fast once she is hot.",
            deal = (t, r) => Parts.SetFault(t, "radiator", "leak", Between(Data.SpecOf(t).cooling.leak.dealt, r())), present = t => Parts.FaultIn(t, "radiator", "leak") },
    };
    static double WheelFault(TruckState t, string fault) { double m = 0; for (int i = 0; i < t.wheels.Count; i++) m = Math.Max(m, Parts.FaultIn(t, "wheel" + i, fault)); return m; }

    /// <summary>The faults each starting condition deals (the web's CONDITION_FAULTS).</summary>
    public static readonly Dictionary<string, string[]> CONDITION_FAULTS = new()
    {
        ["batteries"] = new[] { "flatBatteries" }, ["fuel"] = new[] { "emptyTank", "airInLine" }, ["stop"] = new[] { "seizedStop" }, ["starter"] = new[] { "seizedStarter" }, ["weakStarter"] = new[] { "weakStarter" },
        ["leak"] = new[] { "radiatorLeak" }, ["oilLeak"] = new[] { "oilLeak" }, ["water"] = new[] { "waterInFilter" }, ["worn"] = new[] { "lowCompression" }, ["seized"] = new[] { "seizedEngine" },
        ["coil"] = new[] { "deadCoil" }, ["points"] = new[] { "dirtyPoints" }, ["cap"] = new[] { "crackedCap" }, ["plugs"] = new[] { "fouledPlugs" }, ["gummed"] = new[] { "gummedCarb" },
        ["selector"] = new[] { "jammedSelector" }, ["stripped"] = new[] { "strippedGearbox" }, ["thrown"] = new[] { "thrownTrack" }, ["link"] = new[] { "brokenTrack" }, ["roadWheel"] = new[] { "seizedRoadWheel" },
        ["brakes"] = new[] { "stuckBrakes" }, ["handbrake"] = new[] { "slackHandbrake" }, ["tyre"] = new[] { "flatTyre" }, ["perished"] = new[] { "perishedTyre" }, ["noTyre"] = new[] { "missingTyre" },
        ["broken"] = new[] { "brokenWheel" }, ["punctured"] = new[] { "puncturedTyre" }, ["drowned"] = new[] { "drownedEngine" },
        ["sagged"] = new[] { "saggedSpring" }, ["snapped"] = new[] { "brokenSpring" }, ["damper"] = new[] { "leakingDamper" },
        ["abandoned"] = new[] { "seizedStop", "airInLine" }, ["rolled"] = new[] { "airInLine" },
    };

    public static FaultDef ById(string id) => Array.Find(FAULTS, f => f.id == id);
    /// <summary>Whether a kind can have a fault: she has the part it lives on.</summary>
    public static bool Applies(FaultDef f, string kind) => f.slot == null || Catalogue.SlotOf(kind, f.slot) != null;
    /// <summary>A fault as this kind has it: its own, its stand-in on a petrol engine, or none.</summary>
    static FaultDef ForKind(string id, string kind)
    {
        if (ById(id) is { } f && Applies(f, kind)) return f;
        return id == "seizedStop" && ById("dirtyPoints") is { } g && Applies(g, kind) ? g : null;
    }
    public static bool Fits(string condition, string kind) => !CONDITION_FAULTS.TryGetValue(condition, out var ids) || Array.TrueForAll(ids, id => ForKind(id, kind) != null);

    /// <summary>Deals her condition's faults onto her (`random`: how bad, 0..1; the golden traces deal with 0.5).</summary>
    public static void AtStart(TruckState t, string condition, double random = 0.5) => AtStart(t, condition, () => random);

    public static void AtStart(TruckState t, string condition, Func<double> random)
    {
        if (!CONDITION_FAULTS.TryGetValue(condition, out var ids)) return;
        foreach (var id in ids) ForKind(id, t.spec)?.deal(t, random);
    }

    /// <summary>The faults she has now, by id (for the checks and the readout's debug line; the game never names them).</summary>
    public static List<string> FaultsOf(TruckState t)
    {
        var o = new List<string>();
        foreach (var f in FAULTS) if (f.present(t) > 0) o.Add(f.id);
        return o;
    }
}
