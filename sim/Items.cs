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
/// (The spanner changes nothing here: its turn is the bleed screw's own intent.)
/// </summary>
public static class Items
{
    static ToolsConfig TL => Data.Config.tools;

    /// <summary>The backpack's tools the engine bay needs, and the bench's things.</summary>
    public static readonly string[] BACKPACK = { "spanner", "oilcan" };
    public static readonly string[] BENCH = { "booster", "batteries", "jerry", "water", "engineOil" };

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
        _ => 0,
    };

    public static void PutBack(ItemState it)
    {
        it.place = "home";
        it.on = null;
    }

    /// <summary>A player takes a thing in a hand (0 left, 1 right). What that hand held goes home.</summary>
    public static void TakeItem(Dictionary<string, ItemState> items, Dictionary<string, TruckState> trucks, TruckState t, string id, string player, int hand)
    {
        if (!items.TryGetValue(id, out var it) || (it.place == "held" && it.holder != player)) return;
        // The charged pair, once fitted, stays fitted.
        if (it.kind == "batteries" && it.place == "fitted") return;
        foreach (var other in items.Values)
            if (other != it && other.place == "held" && other.holder == player && other.hand == hand) DropItem(items, t, other.id, player, false);
        if (it.kind == "booster" && it.place == "fitted")
        {
            if (trucks.TryGetValue(it.on ?? t.id, out var was)) was.systems.boost = false;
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
        if (!fit || !t.parts.locker) return;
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

    /// <summary>Each tick: driven off with the booster pack's leads still on, they pull off and it is left behind (it goes home).</summary>
    public static void StepItems(Dictionary<string, ItemState> items, TruckState t)
    {
        foreach (var b in items.Values)
        {
            if (b.kind != "booster" || b.place != "fitted" || (b.on ?? t.id) != t.id || Math.Abs(t.speed) <= TL.boosterSlipSpeed) continue;
            PutBack(b);
            t.systems.boost = false;
        }
    }
}
