using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>A part off a truck, a thing of its own (the web game's LoosePart).</summary>
public sealed class LoosePart
{
    public string id, kind, place, from;
    /// <summary>"held" in a hand, "lying" on the ground, "carried" on a truck's load floor, "stand" clamped in a work stand, "hook" on a crane.</summary>
    public string where;
    public string holder;
    public int hand;
    /// <summary>What it is carried on, clamped in or hung from: a truck, a stand, or "gantry".</summary>
    public string on;
    /// <summary>Where it lies (x, z: the world's, or carried, her design frame) and its turn; on a stand also rolled over (`roll`).</summary>
    public double[] at = new double[2];
    public double yaw, roll, lift;
    /// <summary>A catalogue part (a starter motor, a radiator): its condition and faults go with it.</summary>
    public FittedPart fit;
    /// <summary>How it looks, and the restoration under way on it.</summary>
    public PartLook look;
    public WorkMap work;
    /// <summary>What was said of it when it was sold (a used part), or null.</summary>
    public string note;
}

/// <summary>
/// Parts off the trucks and their bolts (the web game's sim/parts.ts, names kept): the register's places, bolts turned
/// with the spanner or the screwdriver, a part taken off by hand, laid down, picked up, carried on a load floor and put
/// back: on her, or on any truck it fits (a body part on her own kind; a catalogue part, by its tags, on any).
/// </summary>
public static class Loose
{
    static PartsConfig C => Data.Config.parts;

    static readonly Dictionary<(string, string), Place> byId = new();
    public static Place PlaceOf(string kind, string id)
    {
        if (id == null) return null;
        if (byId.TryGetValue((kind, id), out var p)) return p;
        return byId[(kind, id)] = Data.Pack(kind).places.Find(q => q.id == id);
    }
    /// <summary>The data was loaded again: forget what was kept of the last.</summary>
    internal static void Forget() => byId.Clear();

    public static bool IsGone(TruckState t, string id) => t.gone.Contains(id);
    public static bool ByHand(Place p) => p.fixing == "hand";
    public static int AllOut(Place p) => (1 << p.bolts.Count) - 1;
    public static bool IsLoose(TruckState t, Place p) => ByHand(p) || (p.bolts.Count > 0 && Parts.BoltsOut(t, p.id) == AllOut(p));
    static bool IsSlot(TruckState t, string place) => Catalogue.SlotOf(t.spec, place) != null;
    /// <summary>An extra she did not come with (an accessory), or what the game leaves off every truck: never "missing".</summary>
    public static bool Extra(Place p) => p.addon || C.leftOff.Contains(p.id);

    /// <summary>What is off her as she stands at the start: her add-ons, and for a wreck what her years have taken (the web's goneAtStart).</summary>
    public static List<string> GoneAtStart(string kind, Decay d)
    {
        var o = new List<string>();
        var more = d != null ? Decay.Stream(d.seed * 5 + 29) : null;
        foreach (var p in Data.Pack(kind).places)
        {
            bool gone = false;
            if (d != null)
            {
                var extra = Data.Config.decay.more?.Find(m => m.id == p.id);
                double roll = more();
                gone = p.drawn switch
                {
                    "door" => d.missing.doors[p.side ?? 0],
                    "bonnet" => d.missing.panels[p.side ?? 0],
                    "lid" => d.missing.panels[0],
                    _ => d.missing.parts.Contains(p.id) || (extra != null && roll < Math.Max(0, (d.age - extra.from) / (1 - extra.from)) * extra.most),
                };
            }
            if (gone || Extra(p)) o.Add(p.id);
        }
        return o;
    }

    /// <summary>Her own look: her shell's if it has been worked on, else as her years have left her (a truck that is nobody's wreck: as new).</summary>
    public static PartLook OwnLook(TruckState t)
    {
        if (t.looks != null && t.looks.TryGetValue(Restore.SHELL, out var shell)) return shell;
        return t.decay != null
            ? new PartLook { age = t.decay.age, livery = t.decay.livery, dents = Dents.Name(t.spec, t.decay), paint = t.paint }
            : new PartLook { paint = t.paint, kept = true };
    }
    /// <summary>How the part at a place on her looks.</summary>
    public static PartLook LookAt(TruckState t, string place) => t.looks != null && t.looks.TryGetValue(place, out var l) ? l : OwnLook(t);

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

    /// <summary>How far a place on her axle stands up from where it is drawn (its spring's movement); 0 for any other.</summary>
    public static double LiveOffset(TruckState t, Place p)
    {
        var i = p.wheel ?? p.corner;
        return i is int k && k < t.wheels.Count ? Data.SpecOf(t).suspension.maxLength - t.wheels[k].length : 0;
    }
    public static double BoltLift(TruckState t, Place p, int i) => i < (p.still ?? 0) ? 0 : LiveOffset(t, p);

    /// <summary>Whether a wheel (or what is on its axle's corner) carries nothing: jacked clear, or hanging in the air.</summary>
    public static bool WheelFree(TruckState t, Place p)
    {
        if ((p.wheel ?? p.corner) is not int i) return true;
        if (i >= t.wheels.Count) return false;
        var w = t.wheels[i];
        return w.load < 200 && ((t.jacks?.ContainsKey(i) ?? false) || !w.contact);
    }

    /// <summary>The tool a part's fixings want: the spanner for bolts, the screwdriver for screws (none: by hand).</summary>
    public static string ToolFor(Place p) => p.fixing == "bolts" ? "spanner" : p.fixing == "screws" ? "screwdriver" : null;

    /// <summary>How long a bolt takes to turn out or in on her (s): longer the rustier she is.</summary>
    public static double BoltTime(TruckState t) => C.boltTime[0] + (C.boltTime[1] - C.boltTime[0]) * (t?.decay?.age ?? 0);

    /// <summary>The same by the impact wrench: a rusted one takes it longer.</summary>
    public static double ImpactTime(TruckState t) => C.impact.time[0] + (C.impact.time[1] - C.impact.time[0]) * (t?.decay?.age ?? 0);

    /// <summary>A bolt (`i`) of a part on her turned out (`out`) or back in, by a player holding the tool for it.</summary>
    public static bool TurnBolt(Dictionary<string, ItemState> items, TruckState t, string place, int i, bool @out, string player)
    {
        var p = PlaceOf(t.spec, place);
        var tool = p != null ? ToolFor(p) : null;
        if (p == null || tool == null || IsGone(t, place) || !(i >= 0 && i < p.bolts.Count) || !Reachable(t, p)) return false;
        bool Has(string k) => items.TryGetValue(k, out var it) && it.place == "held" && it.holder == player && Workshop.Powered(it);
        if (!Has(tool) && !(tool == "spanner" && Has("impact"))) return false;
        int was = Parts.BoltsOut(t, place);
        int now = @out ? was | (1 << i) : was & ~(1 << i);
        if (now == was) return false;
        if (now != 0) t.unbolted[place] = now;
        else t.unbolted.Remove(place);
        return true;
    }

    /// <summary>Whether the part at `place` can be taken off her now.</summary>
    public static bool CanTakeOff(TruckState t, string place)
    {
        var p = PlaceOf(t.spec, place);
        return p != null && IsLoose(t, p) && !IsGone(t, place) && Reachable(t, p) && WheelFree(t, p);
    }

    /// <summary>What the part in her place weighs now (kg).</summary>
    public static double MassAt(TruckState t, string place)
    {
        var f = IsSlot(t, place) ? Parts.PartIn(t, place) : null;
        return (f != null ? Catalogue.PartOf(f.part)?.mass : null) ?? PlaceOf(t.spec, place)?.mass ?? 0;
    }
    public static double MassOf(LoosePart o) => (o.fit != null ? Catalogue.PartOf(o.fit.part)?.mass : null) ?? PlaceOf(o.kind, o.place)?.mass ?? 0;
    public static string LabelOf(LoosePart o) => (o.fit != null ? Catalogue.PartOf(o.fit.part)?.name : null) ?? PlaceOf(o.kind, o.place)?.label ?? "part";

    /// <summary>Which places on a truck a loose part might go in: a wheel, any wheel's; else the place it is.</summary>
    static IEnumerable<string> PlacesFor(LoosePart o, TruckState t)
    {
        if (o.fit != null && PlaceOf(o.kind, o.place)?.wheel != null) return Data.Pack(t.spec).places.Where(p => p.wheel != null).Select(p => p.id);
        return new[] { o.place };
    }

    /// <summary>What must go on her before this part can go in a place of hers (none: it goes on now); null: it does not go there at all.</summary>
    public static List<Place> MountsMissing(LoosePart o, TruckState t, string place = null)
    {
        place ??= o.place;
        var at = PlaceOf(t.spec, place);
        if (at == null || !IsGone(t, place) || !Reachable(t, at)) return null;
        if (o.fit != null)
        {
            var slot = Catalogue.SlotOf(t.spec, place);
            return slot != null && Catalogue.Fits(o.fit.part, slot) && WheelFree(t, at) ? MountsGone(t, at) : null;
        }
        return o.kind == t.spec && place == o.place && WheelFree(t, at) ? MountsGone(t, at) : null;
    }
    public static bool FitsAt(LoosePart o, TruckState t, string place) => MountsMissing(o, t, place) is { Count: 0 };
    /// <summary>The place on her a loose part goes in now (`prefer` first), or null.</summary>
    public static string FitPlace(LoosePart o, TruckState t, string prefer = null)
    {
        string any = null;
        foreach (var p in PlacesFor(o, t))
            if (FitsAt(o, t, p)) { if (prefer == null || p == prefer) return p; any ??= p; }
        return any;
    }
    public static bool FitsOn(LoosePart o, TruckState t) => FitPlace(o, t) != null;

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
        if (!CanTakeOff(t, place) || MassAt(t, place) > C.handMost) return null;
        int h = hand != 0 ? 1 : 0;
        FreeHand(parts, player, h, new[] { t.pos[0], t.pos[2] });
        return DetachPart(parts, t, place, "held", player, h);
    }

    public static double YawOf(TruckState t) { var q = t.quat; return Math.Atan2(2 * (q[3] * q[1] + q[0] * q[2]), 1 - 2 * (q[1] * q[1] + q[2] * q[2])); }

    /// <summary>A part comes off her: her place is empty, and the part is a loose one, with its condition, its look and the work done on it. Returns its id.</summary>
    public static string DetachPart(Dictionary<string, LoosePart> parts, TruckState t, string place, string where, string holder, int hand, string on = null)
    {
        var fitted = IsSlot(t, place) ? Parts.PartIn(t, place)?.Copy() : null;
        var look = LookAt(t, place).Copy();
        t.gone.Add(place);
        t.unbolted.Remove(place);
        var p = PlaceOf(t.spec, place);
        if (p.drawn == "door") t.doors[p.side ?? 0] = true;
        if (p.drawn == "bonnet") t.bonnet[p.side ?? 0] = true;
        if (p.drawn == "lid") t.bonnet = new[] { true, true };
        // (Her radiator off, the water in it is on the ground: a radiator put back is to be filled again.)
        if (place == "radiator") { t.systems.coolant = 0; t.parts.radCap = false; }
        // (A wheel keeps its tyre's pressure: how far down it is goes with it.)
        if (fitted != null && p.wheel is int w && w < t.wheels.Count) fitted.faults["low"] = 1 - t.wheels[w].pressure;
        t.fit?.Remove(place);
        t.looks?.Remove(place);
        WorkMap work = null;
        t.work?.Remove(place, out work);
        int n = 1;
        while (parts.ContainsKey($"{place}@{t.id}#{n}")) n++;
        string id = $"{place}@{t.id}#{n}";
        parts[id] = new LoosePart
        {
            id = id, kind = t.spec, place = place, from = t.id, where = where, holder = holder, hand = hand, on = on,
            at = new[] { t.pos[0], t.pos[2] }, yaw = YawOf(t), fit = fitted, look = look, work = work,
        };
        return id;
    }

    /// <summary>A hand picks up a part lying on the ground, carried on a truck or clamped in a stand.</summary>
    public static void TakePart(Dictionary<string, LoosePart> parts, string id, string player, int hand)
    {
        if (!parts.TryGetValue(id, out var o) || o.where == "held" || o.where == "hook" || MassOf(o) > C.handMost) return;
        FreeHand(parts, player, hand != 0 ? 1 : 0, o.where == "carried" ? null : o.at);
        o.where = "held";
        o.holder = player;
        o.hand = hand != 0 ? 1 : 0;
        o.on = null;
        o.roll = o.lift = 0;
    }

    /// <summary>A new part (or a used one: `wear`) of a kind of truck, lying at (x, z). Returns it, or null for a place she has not got.</summary>
    public static LoosePart NewPart(Dictionary<string, LoosePart> parts, string kind, string place, double x, double z, double yaw, double wear = 0, PartLook look = null)
    {
        if (PlaceOf(kind, place) == null) return null;
        int n = 1;
        while (parts.ContainsKey($"{place}@rack#{n}")) n++;
        string own = Catalogue.OwnPart(kind, place), id = $"{place}@rack#{n}";
        return parts[id] = new LoosePart
        {
            id = id, kind = kind, place = place, from = "rack", where = "lying", at = new[] { x, z }, yaw = yaw,
            look = look ?? new PartLook(), fit = own == null ? null : new FittedPart { part = own, wear = wear },
        };
    }

    /// <summary>Let go: it lies on the ground with its grip at (x, z), turned `yaw`.</summary>
    public static void LayPart(Dictionary<string, LoosePart> parts, string id, string player, double x, double z, double yaw)
    {
        if (!parts.TryGetValue(id, out var o) || o.where != "held" || o.holder != player || !double.IsFinite(x + z + yaw)) return;
        o.where = "lying";
        o.holder = null;
        o.on = null;
        o.lift = 0;
        o.at = new[] { x, z };
        o.yaw = yaw;
    }

    /// <summary>Put on a truck's load floor, its grip at (x, z) in her design frame, turned `yaw` to her.</summary>
    public static bool StowPart(Dictionary<string, LoosePart> parts, string id, string player, TruckState t, double x, double z, double yaw, double lift = 0)
    {
        var F = Data.SpecOf(t).loadFloor;
        if (F == null || !parts.TryGetValue(id, out var o) || o.where != "held" || o.holder != player || !double.IsFinite(x + z + yaw + lift)) return false;
        o.where = "carried";
        o.holder = null;
        o.on = t.id;
        o.at = new[] { M.clamp(x, -F.x, F.x), M.clamp(z, F.z[0], F.z[1]) };
        o.yaw = yaw;
        o.lift = M.clamp(lift, 0, 2);
        return true;
    }

    /// <summary>Offered up to its place on a truck: it goes on (loose: its bolts to be put back in).</summary>
    public static bool FitPart(Dictionary<string, LoosePart> parts, string id, string player, TruckState t, string prefer = null)
    {
        if (!parts.TryGetValue(id, out var o) || o.where != "held" || o.holder != player) return false;
        var place = FitPlace(o, t, prefer);
        if (place == null) return false;
        SeatPart(parts, o, t, place);
        return true;
    }

    /// <summary>A loose part goes into a place on her, bringing its condition, its look and its work. It goes on loose.</summary>
    public static void SeatPart(Dictionary<string, LoosePart> parts, LoosePart o, TruckState t, string place)
    {
        var p = PlaceOf(t.spec, place);
        t.gone.Remove(place);
        if (o.fit != null)
        {
            var f = o.fit.Copy();
            if (p.wheel is int w && w < t.wheels.Count)
            {
                t.wheels[w].pressure = 1 - (f.faults.TryGetValue("low", out var low) ? low : 0);
                f.faults.Remove("low");
            }
            (t.fit ??= new())[place] = f;
        }
        if (o.look != null && !o.look.Same(OwnLook(t))) (t.looks ??= new())[place] = o.look;
        // (Work half done is cells of its own kind's shape: any wheel of hers is the same shape.)
        if (o.work != null && o.kind == t.spec) (t.work ??= new())[place] = o.work;
        if (!ByHand(p)) t.unbolted[place] = AllOut(p);
        parts.Remove(o.id);
    }

    /// <summary>What the parts lying on her load floor weigh, set on her each tick (the web's weighCargo).</summary>
    public static double CargoOn(Dictionary<string, LoosePart> parts, TruckState t)
    {
        double m = 0;
        foreach (var o in parts.Values) if (o.where == "carried" && o.on == t.id) m += MassOf(o);
        return m;
    }
}
