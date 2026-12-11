using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// Her parts as the model asks about them (the web game's sim/catalogue.ts and sim/parts.ts, the
/// part of them the vehicle reads): what is in a slot, a fault of the part there, which places are
/// off her. A part she came with and that nothing has happened to is not listed (`fit` holds only
/// what differs), and has no faults.
/// </summary>
public static class Parts
{
    /// <summary>How worn her own parts are (no wreck's decay yet in the port: `decay.own`).</summary>
    public static double OwnWear(TruckState t) => Data.Config.decay.own;

    static bool HasSlot(TruckState t, string slot)
    {
        foreach (var s in Data.Pack(t.spec).slots) if (s.id == slot) return true;
        return false;
    }

    /// <summary>What is in a slot of hers now (null: the slot is empty, or she has no such slot).</summary>
    public static FittedPart PartIn(TruckState t, string slot)
    {
        if (t.gone.Contains(slot)) return null;
        if (t.fit != null && t.fit.TryGetValue(slot, out var f)) return f;
        return HasSlot(t, slot) ? new FittedPart { part = slot, wear = OwnWear(t) } : null;
    }

    /// <summary>A fault of the part in a slot of hers (0: none).</summary>
    public static double FaultIn(TruckState t, string slot, string fault)
    {
        if (t.gone.Contains(slot)) return 0;
        return t.fit != null && t.fit.TryGetValue(slot, out var f) && f.faults.TryGetValue(fault, out var v) ? v : 0;
    }

    public static void SetFault(TruckState t, string slot, string fault, double amount)
    {
        var f = PartIn(t, slot);
        if (f == null) return;
        var faults = new Dictionary<string, double>(f.faults) { [fault] = amount };
        (t.fit ??= new())[slot] = new FittedPart { part = f.part, wear = f.wear, faults = faults };
    }

    public static int BoltsOut(TruckState t, string place) => t.unbolted.TryGetValue(place, out var b) ? b : 0;

    /// <summary>What is off her at the start: her add-ons and what she comes without (`parts.leftOff`).</summary>
    public static List<string> GoneAtStart(string kind)
    {
        var o = new List<string>();
        foreach (var p in Data.Pack(kind).places) if (p.addon || Data.Config.parts.leftOff.Contains(p.id)) o.Add(p.id);
        return o;
    }

    /// <summary>Her mass less what is off her, plus her add-ons that are on (sim/parts.ts goneMass).</summary>
    public static double GoneMass(TruckState t)
    {
        double m = 0;
        var left = Data.Config.parts.leftOff;
        foreach (var p in Data.Pack(t.spec).places)
        {
            bool off = t.gone.Contains(p.id), extra = p.addon || left.Contains(p.id);
            if (off && !extra) m += p.mass;
            if (!off && extra) m -= p.mass;
        }
        return m;
    }

    /// <summary>A wheel part's tread (sim/tyres.ts treadOf): her own tyres unless a tread's tag is on the part.</summary>
    public static readonly Tread OwnTread = new() { label = "Her own tyres", grip = new double[] { 1, 1, 1, 1 }, mud = 1, rolling = 1 };
    static readonly Dictionary<string, Tread> byPart = new();
    public static Tread TreadOf(string part)
    {
        if (part == null || !part.Contains(':')) return OwnTread;
        if (byPart.TryGetValue(part, out var t)) return t;
        var tags = new List<string>(part[(part.IndexOf(':') + 1)..].Split('-'));
        t = OwnTread;
        foreach (var (id, tr) in Data.Config.tyres.treads) if (tags.Contains(id)) { t = tr; break; }
        if (t == OwnTread && tags.Contains("balloon") && Data.Config.tyres.treads.TryGetValue("sand", out var sand)) t = sand;
        return byPart[part] = t;
    }
    public static double SoftLoss(Tread t, string loose) => loose == "snow" ? 1 / (t.snow ?? 1) : loose == "sand" ? 1 / (t.sand ?? 1) : t.mud;

    /// <summary>One corner's spring and shock absorber, where she has them as parts (sim/coils.ts): stiffness and damping against her own, the drop of a sagged spring.</summary>
    public static void CornerSprings(TruckState t, VehicleSpec T, int i, out double k, out double drop, out double c)
    {
        k = 1; drop = 0; c = 1;
        if (!T.slots.TryGetValue("spring", out var sl) || sl == null) return;
        var C = T.running.coils;
        string sp = "spring" + i, dp = "damper" + i;
        if (t.gone.Contains(sp)) k = 0;
        else
        {
            FittedPart f = null;
            t.fit?.TryGetValue(sp, out f);
            double wear = f != null ? f.wear : OwnWear(t);
            bool broken = f != null && f.faults.TryGetValue("broken", out var b) && b > 0.5;
            double sagged = f != null && f.faults.TryGetValue("sagged", out var s) ? s : 0;
            drop = sagged * C.sag + wear * C.wearSag + (broken ? C.broken.drop : 0);
            if (broken) k = C.broken.stiffer;
        }
        if (t.gone.Contains(dp)) c = C.damperGone;
        else
        {
            FittedPart f = null;
            t.fit?.TryGetValue(dp, out f);
            double wear = f != null ? f.wear : OwnWear(t);
            double leaking = f != null && f.faults.TryGetValue("leaking", out var l) ? l : 0;
            c = System.Math.Max(C.damperGone, (1 - leaking * C.leaking) * (1 - wear * C.damperWear));
        }
    }
}
