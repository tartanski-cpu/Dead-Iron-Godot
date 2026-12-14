using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>A part off a truck, a thing of its own (the web game's LoosePart): in a hand, or lying on the ground.</summary>
public sealed class LoosePart
{
    public string id, kind, place, from;
    /// <summary>"held" or "lying".</summary>
    public string where;
    public string holder;
    public int hand;
    /// <summary>Where it lies (x, z) and its turn.</summary>
    public double[] at = new double[2];
    public double yaw;
    /// <summary>A catalogue part (a starter motor, a radiator): its condition and faults go with it.</summary>
    public FittedPart fit;
}

/// <summary>
/// Parts off the trucks and their bolts (the web game's sim/parts.ts, the parts of steps R1 to R3
/// the engine bay uses: the register's places, bolts turned out and in with the spanner, a part
/// taken off by hand, laid down, picked up and put back). Line for line where it is ported; not yet:
/// cranes, load floors, stands, looks, restoration work, wheels and coils.
/// </summary>
public static class Loose
{
    public static Place PlaceOf(string kind, string id) => Data.Pack(kind).places.Find(p => p.id == id);
    public static bool IsGone(TruckState t, string id) => t.gone.Contains(id);
    public static bool ByHand(Place p) => p.fixing == "hand";
    public static int AllOut(Place p) => (1 << p.bolts.Count) - 1;
    public static bool IsLoose(TruckState t, Place p) => ByHand(p) || (p.bolts.Count > 0 && Parts.BoltsOut(t, p.id) == AllOut(p));
    static bool IsSlot(TruckState t, string place) => Data.Pack(t.spec).slots.Exists(s => s.id == place);

    /// <summary>What is in a part's way on her now: the parts over it still on, and whether her bonnet must be opened first.</summary>
    public static (List<Place> parts, bool shut) InTheWay(TruckState t, Place p)
    {
        var parts = (p.under ?? new()).Where(id => !IsGone(t, id)).Select(id => PlaceOf(t.spec, id)).Where(q => q != null).ToList();
        // (And what hangs on it, still on her.)
        foreach (var q in Data.Pack(t.spec).places) if (q.on != null && q.on.Contains(p.id) && !IsGone(t, q.id) && !parts.Contains(q)) parts.Add(q);
        return (parts, p.open && !(t.bonnet[0] || t.bonnet[1]));
    }

    /// <summary>What a part hangs on that is not on her now: it cannot go on until they are.</summary>
    public static List<Place> MountsGone(TruckState t, Place p) => (p.on ?? new()).Where(id => IsGone(t, id)).Select(id => PlaceOf(t.spec, id)).Where(q => q != null).ToList();

    /// <summary>Whether a part can be got at: nothing over it, her bonnet open if it needs that.</summary>
    public static bool Reachable(TruckState t, Place p)
    {
        if (p.cab && t.bonnet[0] && t.bonnet[1]) return false;
        var w = InTheWay(t, p);
        return w.parts.Count == 0 && !w.shut;
    }

    /// <summary>The tool a part's fixings want: the spanner for bolts, the screwdriver for screws (none: by hand).</summary>
    public static string ToolFor(Place p) => p.fixing == "bolts" ? "spanner" : p.fixing == "screws" ? "screwdriver" : null;

    /// <summary>How long a bolt takes to turn out or in on her (s): no wreck's rust in the port yet, so the sound truck's.</summary>
    public static double BoltTime(TruckState t) => Data.Config.parts.boltTime[0];

    /// <summary>A bolt (`i`) of a part on her turned out (`out`) or back in, by a player holding the tool for it.</summary>
    public static bool TurnBolt(Dictionary<string, ItemState> items, TruckState t, string place, int i, bool @out, string player)
    {
        var p = PlaceOf(t.spec, place);
        var tool = p != null ? ToolFor(p) : null;
        if (p == null || tool == null || IsGone(t, place) || !(i >= 0 && i < p.bolts.Count) || !Reachable(t, p)) return false;
        if (!items.TryGetValue(tool, out var it) || it.place != "held" || it.holder != player) return false;
        int was = Parts.BoltsOut(t, place);
        int now = @out ? was | (1 << i) : was & ~(1 << i);
        if (now == was) return false;
        if (now != 0) t.unbolted[place] = now;
        else t.unbolted.Remove(place);
        return true;
    }

    /// <summary>Whether the part at `place` can be taken off her by hand now.</summary>
    public static bool CanTakeOff(TruckState t, string place)
    {
        var p = PlaceOf(t.spec, place);
        return p != null && IsLoose(t, p) && !IsGone(t, place) && Reachable(t, p) && p.wheel == null;
    }

    /// <summary>What the part in her place weighs now (kg).</summary>
    public static double MassAt(TruckState t, string place) => PlaceOf(t.spec, place)?.mass ?? 0;

    /// <summary>Whether a loose part goes on her at its place now (the same kind's place, empty, got at, its mounts on).</summary>
    public static bool FitsOn(LoosePart o, TruckState t)
    {
        var p = PlaceOf(t.spec, o.place);
        return p != null && o.kind == t.spec && IsGone(t, o.place) && Reachable(t, p) && MountsGone(t, p).Count == 0;
    }

    static void FreeHand(Dictionary<string, LoosePart> parts, string player, int hand, double[] stand)
    {
        foreach (var o in parts.Values)
            if (o.where == "held" && o.holder == player && o.hand == hand)
            {
                o.where = "lying";
                o.holder = null;
                if (stand != null) o.at = new[] { stand[0] + 0.6, stand[1] };
            }
    }

    /// <summary>A hand takes a part off her: her place is then empty, and the part is a thing of its own, in that hand. Returns its id.</summary>
    public static string TakeOff(Dictionary<string, LoosePart> parts, TruckState t, string place, string player, int hand)
    {
        if (!CanTakeOff(t, place) || MassAt(t, place) > Data.Config.parts.handMost) return null;
        int h = hand != 0 ? 1 : 0;
        FreeHand(parts, player, h, new[] { t.pos[0], t.pos[2] });
        return DetachPart(parts, t, place, "held", player, h);
    }

    /// <summary>A part comes off her: her place is empty, and the part is a loose one. Returns its id.</summary>
    public static string DetachPart(Dictionary<string, LoosePart> parts, TruckState t, string place, string where, string holder, int hand)
    {
        var fitted = IsSlot(t, place) ? Parts.PartIn(t, place) : null;
        t.gone.Add(place);
        t.unbolted.Remove(place);
        var p = PlaceOf(t.spec, place);
        if (p.drawn == "bonnet") t.bonnet[p.side ?? 0] = true;
        if (p.drawn == "lid") t.bonnet = new[] { true, true };
        // (Her radiator off, the water in it is on the ground: a radiator put back is to be filled again.)
        if (place == "radiator")
        {
            t.systems.coolant = 0;
            t.parts.radCap = false;
        }
        t.fit?.Remove(place);
        int n = 1;
        while (parts.ContainsKey($"{place}@{t.id}#{n}")) n++;
        string id = $"{place}@{t.id}#{n}";
        var q = t.quat;
        double yaw = Math.Atan2(2 * (q[3] * q[1] + q[0] * q[2]), 1 - 2 * (q[1] * q[1] + q[2] * q[2]));
        parts[id] = new LoosePart
        {
            id = id, kind = t.spec, place = place, from = t.id, where = where, holder = holder, hand = hand,
            at = new[] { t.pos[0], t.pos[2] }, yaw = yaw,
            fit = fitted == null ? null : new FittedPart { part = fitted.part, wear = fitted.wear, faults = new Dictionary<string, double>(fitted.faults) },
        };
        return id;
    }

    /// <summary>A hand picks up a part lying on the ground.</summary>
    public static void TakePart(Dictionary<string, LoosePart> parts, string id, string player, int hand)
    {
        if (!parts.TryGetValue(id, out var o) || o.where == "held" || (PlaceOf(o.kind, o.place)?.mass ?? 0) > Data.Config.parts.handMost) return;
        FreeHand(parts, player, hand != 0 ? 1 : 0, o.at);
        o.where = "held";
        o.holder = player;
        o.hand = hand != 0 ? 1 : 0;
    }

    /// <summary>Let go: it lies on the ground with its grip at (x, z), turned `yaw`.</summary>
    public static void LayPart(Dictionary<string, LoosePart> parts, string id, string player, double x, double z, double yaw)
    {
        if (!parts.TryGetValue(id, out var o) || o.where != "held" || o.holder != player || !double.IsFinite(x + z + yaw)) return;
        o.where = "lying";
        o.holder = null;
        o.at = new[] { x, z };
        o.yaw = yaw;
    }

    /// <summary>Offered up to its place on a truck: it goes on (loose: its bolts to be put back in).</summary>
    public static bool FitPart(Dictionary<string, LoosePart> parts, string id, string player, TruckState t)
    {
        if (!parts.TryGetValue(id, out var o) || o.where != "held" || o.holder != player || !FitsOn(o, t)) return false;
        SeatPart(parts, o, t);
        return true;
    }

    /// <summary>A loose part goes into its place on her. It goes on loose.</summary>
    public static void SeatPart(Dictionary<string, LoosePart> parts, LoosePart o, TruckState t)
    {
        t.gone.Remove(o.place);
        if (o.fit != null) (t.fit ??= new())[o.place] = new FittedPart { part = o.fit.part, wear = o.fit.wear, faults = new Dictionary<string, double>(o.fit.faults) };
        var p = PlaceOf(t.spec, o.place);
        if (!ByHand(p)) t.unbolted[o.place] = AllOut(p);
        parts.Remove(o.id);
    }
}
