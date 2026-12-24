using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>
/// THE OIL CHANGE (the web game's sim/oilChange.ts, names kept): oil and its filter wear by running; the sump plug under
/// her and the filter at the engine's side come out with the spanner, the old oil runs out (into the drain pan, if it is
/// under), a new filter goes on, the plug goes back, and fresh oil is poured in at the filler.
/// </summary>
public static class OilChange
{
    static OilChangeConfig O => Data.Config.oilChange;

    /// <summary>Where her sump plug and her oil filter are (design frame), from her engine's own mountings; null: she has none to change.</summary>
    public static (double[] plug, double[] filter)? Places(string kind)
    {
        var e = Loose.PlaceOf(kind, "engine");
        if (e?.foot is not double foot) return null;
        double side = e.bolts.Max(b => Math.Abs(b[0])), y = e.bolts[0][1], z0 = e.bolts.Min(b => b[2]), z1 = e.bolts.Max(b => b[2]);
        return (new[] { e.grip[0] + 0.06, foot + 0.03, z1 - 0.08 }, new[] { -side - 0.07, Math.Max(foot + 0.12, y - 0.16), (z0 + z1) / 2 });
    }

    public static ItemState PanUnder(Dictionary<string, ItemState> items, TruckState t) => items.Values.FirstOrDefault(it => it.kind == "drainPan" && it.place == "fitted" && it.on == t.id);

    /// <summary>The sump plug turned out, or back in (with a new washer: it weeps no more).</summary>
    public static bool Plug(TruckState t, bool @out)
    {
        if (Places(t.spec) == null || t.gone.Contains("engine") || t.systems.sumpOpen == @out) return false;
        t.systems.sumpOpen = @out;
        if (!@out && Parts.FaultIn(t, "engine", "leak") > 0) Parts.SetFault(t, "engine", "leak", 0);
        return true;
    }

    /// <summary>The oil filter spun off, or a new one (held, `filter`) spun on.</summary>
    public static bool Filter(Dictionary<string, ItemState> items, TruckState t, bool off, string player, string filter)
    {
        if (Places(t.spec) == null || t.gone.Contains("engine") || t.systems.filterOff == off) return false;
        if (!off)
        {
            if (!items.TryGetValue(filter ?? "", out var it) || it.kind != "oilFilter" || it.place != "held" || it.holder != player) return false;
            items.Remove(filter);
            t.systems.filterAge = 0;
        }
        t.systems.filterOff = off;
        return true;
    }

    public static bool PanPut(Dictionary<string, ItemState> items, TruckState t, string id, string player)
    {
        if (Places(t.spec) == null || !items.TryGetValue(id ?? "", out var it) || it.kind != "drainPan" || it.place != "held" || it.holder != player || PanUnder(items, t) != null) return false;
        it.place = "fitted";
        it.on = t.id;
        it.holder = null;
        return true;
    }

    /// <summary>Each tick: her oil and filter worn by running, and what is open let run out.</summary>
    public static void Step(Dictionary<string, ItemState> items, IEnumerable<TruckState> trucks, double dt)
    {
        foreach (var t in trucks)
        {
            var sy = t.systems;
            double rpm = Math.Abs(t.engine.rpm);
            if (t.engine.running && rpm > 40)
            {
                double wear = O.age.perHour * (rpm / Data.SpecOf(t).engine.idleRpm) / 3600 * dt;
                sy.oilAge = Math.Min(1, (sy.oilAge ?? 0) + wear);
                sy.filterAge = Math.Min(1, (sy.filterAge ?? 0) + wear);
            }
            if ((!sy.sumpOpen && !sy.filterOff) || sy.oilLevel <= 0) continue;
            double share = ((sy.sumpOpen ? O.drain.sump * (sy.oilLevel + 0.2) : 0) + (sy.filterOff ? O.drain.filter : 0)) * (rpm > 40 ? O.drain.running : 1) * dt;
            double gone = Math.Min(sy.oilLevel, share);
            sy.oilLevel -= gone;
            if (PanUnder(items, t) is { } pan) pan.amount = Math.Min(O.pan.litres, pan.amount + gone * Data.Config.tools.cans.sump);
        }
    }
}
