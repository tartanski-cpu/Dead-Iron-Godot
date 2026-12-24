using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>A tool or a supply (the web game's ItemState, the parts the engine bay uses).</summary>
public sealed class ItemState
{
    public string id, kind;
    /// <summary>"home" (on the bench, or in the backpack), "held" (in a hand), "fitted" (on a truck).</summary>
    public string place = "home";
    public string holder, on;
    public int hand = 1;
    public double amount;
    /// <summary>The compression gauge or spark tester fitted: which cylinder it is on, and the highest it has read (bar).</summary>
    public int? cyl;
    public double peak;
    /// <summary>The paint can's colour (restore.colours); the wheel a jack is under; the socket a power tool is plugged into ("mains:n"); bought off the shelves.</summary>
    public int colour;
    public int? wheel;
    public string plug;
    public bool shelf;
}

/// <summary>
/// Tools and supplies, and what using them does to the truck (the web game's sim/items.ts, line for
/// line where it is ported). The player's hands decide where a thing is and when it is used
/// (scripts/Toolkit.cs); these are the rules for what that changes:
///   - the booster pack, let go at the open battery locker, goes on her batteries (and comes off
///     again in the hand, or by itself if she is driven away with it on);
///   - the charged pair of batteries, let go there, takes the old pair's place for good;
///   - a can pours only into its own open filler: diesel into the tank, water into the radiator,
///     oil into the engine;
///   - the can of penetrating oil wets the pump's stop lever (its own intent, stopOil).
///   - the jack stands under an axle end and is worked up and down; the compression gauge and the spark
///     tester screw into a cylinder and are read; starting spray goes in at her air intake.
/// (The spanner and the screwdriver change nothing here: a bolt's turn is its own intent. The tools that
/// work her metal are in sim/Restore.cs.)
/// </summary>
public static class Items
{
    static ToolsConfig TL => Data.Config.tools;

    /// <summary>The backpack's tools the engine bay needs, and the bench's things.</summary>
    public static readonly string[] BACKPACK = { "spanner", "screwdriver", "impact", "oilcan", "multimeter", "gauge", "tester", "tyreGauge", "pump", "brush", "hammer", "grinder", "welder", "primer", "paint" };
    public static readonly string[] BENCH = { "booster", "batteries", "jerry", "water", "engineOil", "jack", "spray", "drainPan" };

    public static Dictionary<string, ItemState> NewItems()
    {
        var items = new Dictionary<string, ItemState>();
        foreach (var kind in BACKPACK) items[kind] = new ItemState { id = kind, kind = kind, amount = FullOf(kind) };
        foreach (var kind in BENCH) items[kind] = new ItemState { id = kind, kind = kind, amount = FullOf(kind) };
        return items;
    }

    public static double FullOf(string kind) => kind switch
    {
        "jerry" => TL.cans.jerry,
        "water" => TL.cans.water,
        "engineOil" => TL.cans.engineOil,
        "spray" => SPRAY,
        "patchKit" => Data.Config.restore.cans,
        "link" => 2,
        _ => 0,
    };

    /// <summary>Seconds of spray in a can (the web's engine.ether.can).</summary>
    const double SPRAY = 40;

    public static void PutBack(ItemState it)
    {
        if (it.kind == "drainPan") it.amount = 0;
        it.plug = null;
        it.cyl = null;
        it.peak = 0;
        it.place = "home";
        it.on = null;
    }

    /// <summary>A player takes a thing in a hand (0 left, 1 right). What that hand held goes home.</summary>
    public static void TakeItem(Dictionary<string, ItemState> items, Dictionary<string, TruckState> trucks, TruckState t, string id, string player, int hand)
    {
        if (!items.TryGetValue(id, out var it) || (it.place == "held" && it.holder != player)) return;
        // The charged pair, once fitted, stays fitted.
        if (it.kind == "batteries" && it.place == "fitted") return;
        if (it.kind == "jack" && it.place == "fitted" && it.wheel is int jw && trucks.TryGetValue(it.on ?? "", out var up))
        {
            // (Not from under her while it holds her up.)
            if (up.jacks != null && up.jacks.TryGetValue(jw, out var high) && high > 0) return;
            up.jacks?.Remove(jw);
        }
        it.wheel = null;
        it.cyl = null;
        it.peak = 0;
        foreach (var other in items.Values)
            if (other != it && other.place == "held" && other.holder == player && other.hand == hand) DropItem(items, t, other.id, player, false);
        if (it.kind == "booster" && it.place == "fitted")
        {
            if (trucks.TryGetValue(it.on ?? t?.id ?? "", out var was)) was.systems.boost = false;
        }
        it.on = null;
        it.place = "held";
        it.holder = player;
        it.hand = hand != 0 ? 1 : 0;
    }

    /// <summary>A player lets go of a thing. `fit`: it was let go at its place on the truck (the open locker).</summary>
    public static void DropItem(Dictionary<string, ItemState> items, TruckState t, string id, string player, bool fit)
    {
        if (!items.TryGetValue(id, out var it) || it.place != "held" || it.holder != player) return;
        it.holder = null;
        PutBack(it);
        if (!fit || t == null || !t.parts.locker) return;
        if (it.kind == "booster")
        {
            it.place = "fitted";
            it.on = t.id;
            t.systems.boost = true;
        }
        else if (it.kind == "batteries")
        {
            it.place = "fitted";
            it.on = t.id;
            t.systems.health = 1;
            t.systems.charge = 1;
        }
    }

    /// <summary>A held can pours `litres` into the filler it belongs to, if that is open. Returns what went in.</summary>
    public static double PourItem(Dictionary<string, ItemState> items, TruckState t, string id, string player, double litres)
    {
        if (!items.TryGetValue(id, out var it) || it.place != "held" || it.holder != player) return 0;
        var sys = t.systems;
        double room = 0;
        if (it.kind == "jerry" && t.parts.fuelCap) room = Data.SpecOf(t).fuelSystem.capacity - sys.tank;
        else if (it.kind == "water" && t.parts.radCap && !(t.gone?.Contains("radiator") ?? false)) room = (1 - sys.coolant) * TL.cans.radiator;
        else if (it.kind == "engineOil" && t.parts.oilCap) room = (1 - sys.oilLevel) * TL.cans.sump;
        double poured = M.clamp(litres, 0, Math.Min(it.amount, Math.Max(0, room)));
        if (poured <= 0) return 0;
        it.amount -= poured;
        if (it.kind == "jerry") sys.tank += poured;
        else if (it.kind == "water") sys.coolant = Math.Min(1, sys.coolant + poured / TL.cans.radiator);
        else
        {
            // Fresh oil mixed with what is left in her: her oil is as worn as the mix (sim/oilChange.ts).
            double add = poured / TL.cans.sump;
            sys.oilAge = sys.oilLevel + add > 0 ? ((sys.oilAge ?? 0) * Math.Max(0, sys.oilLevel)) / (Math.Max(0, sys.oilLevel) + add) : 0;
            sys.oilLevel = Math.Min(1, sys.oilLevel + add);
        }
        return poured;
    }

    static ItemState Held(Dictionary<string, ItemState> items, string id, string player, string kind) => items.TryGetValue(id ?? "", out var it) && it.kind == kind && it.place == "held" && it.holder == player ? it : null;

    /// <summary>Starting spray into her air intake for `seconds`. Returns how much went in.</summary>
    public static double SprayEther(Dictionary<string, ItemState> items, TruckState t, string id, string player, double seconds)
    {
        if (Held(items, id, player, "spray") is not { } it) return 0;
        double go = M.clamp(seconds, 0, Math.Min(0.5, it.amount));
        if (!(go > 0)) return 0;
        it.amount -= go;
        t.systems.ether = (t.systems.ether ?? 0) + go;
        return go;
    }

    /// <summary>A cylinder's own share of the engine's wear: some are worse than others, always the same ones.</summary>
    public static double WearShare(TruckState t, int cyl)
    {
        uint h = 2166136261;
        foreach (char ch in $"{t.id}:{cyl}") h = unchecked((h ^ ch) * 16777619);
        return 0.5 + 0.5 * (h % 1000 / 999.0);
    }
    /// <summary>What a compression gauge on a cylinder reads (bar) at an engine speed.</summary>
    public static double CompressionAt(TruckState t, int cyl, double rpm)
    {
        var C = Data.SpecOf(t).engine.compressionBar;
        return C.sound * (1 - Parts.FaultIn(t, "engine", "compression") * WearShare(t, cyl)) * M.clamp((Math.Abs(rpm) - 20) / (C.fullAt - 20), 0, 1);
    }
    /// <summary>The compression gauge, or on a petrol engine the spark tester, put on a cylinder: it stays there to be read from the seat.</summary>
    public static bool FitGauge(Dictionary<string, ItemState> items, TruckState t, string id, string player, int cyl)
    {
        var T = Data.SpecOf(t);
        if (!items.TryGetValue(id ?? "", out var it) || !(it.kind == "gauge" || (it.kind == "tester" && T.engine.fuel == "petrol")) || it.place != "held" || it.holder != player) return false;
        if (!(t.bonnet[0] || t.bonnet[1]) || t.gone.Contains("engine") || cyl < 0 || cyl >= T.engine.cylinders) return false;
        it.place = "fitted"; it.on = t.id; it.holder = null; it.cyl = cyl; it.peak = 0;
        return true;
    }

    /// <summary>The jack stood under an axle end, not yet touching.</summary>
    public static bool PlaceJack(Dictionary<string, ItemState> items, TruckState t, Ground ground, string id, string player, int wheel)
    {
        if (Held(items, id, player, "jack") is not { } it || wheel < 0 || wheel >= t.wheels.Count || Data.SpecOf(t).track != null || t.jacks?.ContainsKey(wheel) == true) return false;
        it.place = "fitted"; it.on = t.id; it.holder = null; it.wheel = wheel;
        // (Just under the axle as she stands now. The web sets it to her height at rest, which throws one down on flat tyres into the air.)
        (t.jacks ??= new())[wheel] = M.clamp(Vehicle.JackLift(t, wheel, ground) - 0.02, -Data.SpecOf(t).running.jack.under, 0);
        return true;
    }
    public static bool WorkJack(TruckState t, int wheel, double seconds, bool up)
    {
        if (t.jacks == null || !t.jacks.TryGetValue(wheel, out var now)) return false;
        var J = Data.SpecOf(t).running.jack;
        // (Not let down onto a hub with no wheel on it: she would drop on her brake drum.)
        double under = t.gone.Contains("wheel" + wheel) ? Math.Min(now, 0.02) : -J.under;
        t.jacks[wheel] = M.clamp(now + (up ? J.lift : -J.lower) * M.clamp(seconds, 0, 0.5), under, J.most);
        return true;
    }

    /// <summary>The distributor's points cleaned with the screwdriver, her bonnet open.</summary>
    public static bool CleanPoints(Dictionary<string, ItemState> items, TruckState t, string player, double seconds)
    {
        if (Held(items, "screwdriver", player, "screwdriver") == null || !(t.bonnet[0] || t.bonnet[1]) || Parts.PartIn(t, "distributor") == null) return false;
        double dirt = Parts.FaultIn(t, "distributor", "points");
        if (dirt <= 0) return false;
        double left = Math.Max(0, dirt - Data.SpecOf(t).engine.ignition.points.clean * M.clamp(seconds, 0, 0.5));
        Parts.SetFault(t, "distributor", "points", left < 0.02 ? 0 : left);
        return true;
    }

    /// <summary>A tyre pumped up (the foot pump) or let down (the tyre gauge's bleed) for `seconds`. One with a hole, off its rim or cracked will not hold it.</summary>
    public static bool Tyre(Dictionary<string, ItemState> items, TruckState t, string player, int wheel, double seconds, bool up)
    {
        string kind = up ? "pump" : "tyreGauge", slot = "wheel" + wheel;
        if (Held(items, kind, player, kind) == null || wheel < 0 || wheel >= t.wheels.Count || t.gone.Contains(slot) || Data.SpecOf(t).track != null) return false;
        if (Parts.FaultIn(t, slot, "noTyre") > 0 || Parts.FaultIn(t, slot, "broken") > 0) return false;
        double dt = M.clamp(seconds, 0, 0.5);
        t.wheels[wheel].pressure = M.clamp(t.wheels[wheel].pressure + dt * (up ? TL.pump.perSecond : -TL.tyreGauge.bleed), 0, 1);
        return true;
    }

    /// <summary>Each tick: driven off with the booster pack's leads still on, they pull off and it is left behind (it goes home).</summary>
    public static void StepItems(Dictionary<string, ItemState> items, TruckState t)
    {
        foreach (var g in items.Values)
        {
            if (g.kind is not ("gauge" or "tester") || g.place != "fitted" || g.on != t.id || g.cyl is not int c) continue;
            if (Math.Abs(t.speed) > TL.boosterSlipSpeed) { PutBack(g); continue; }
            if (g.kind == "gauge") g.peak = Math.Max(g.peak, CompressionAt(t, c, t.engine.rpm));
        }
        foreach (var b in items.Values)
        {
            if (b.kind != "booster" || b.place != "fitted" || (b.on ?? t.id) != t.id || Math.Abs(t.speed) <= TL.boosterSlipSpeed) continue;
            PutBack(b);
            t.systems.boost = false;
        }
    }
}
