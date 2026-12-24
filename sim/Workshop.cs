using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>
/// THE BARN AS A WORKSHOP (docs/RESTORE.md): what there needs rules. The wall sockets that power tools plug into (the web
/// game's sim/generator.ts, its mains), the two work stands a part is clamped in (sim/stands.ts), and the parts washer and
/// the rebuild kits (sim/rebuild.ts). The barn's frame is given, as the crane's is. Not here: the web's generators, which
/// power the same tools out in the field.
/// </summary>
public sealed class Workshop
{
    static RestoreConfig R => Data.Config.restore;
    static GeneratorConfig P => Data.Config.generator;

    /// <summary>The barn: its middle (world), its turn, its floor's height, its width and depth inside; and its shelf over the bench.</summary>
    public readonly double bx, bz, yaw, floor, width, depth;
    /// <summary>The mains sockets: where (barn frame x, z), and the way each faces.</summary>
    public readonly List<(double x, double z, double nx, double nz)> sockets = new();
    readonly double socketY;

    public Workshop(double bx, double bz, double yaw, double floor, BarnPlan plan)
    {
        (this.bx, this.bz, this.yaw, this.floor, width, depth) = (bx, bz, yaw, floor, plan.width, plan.depth);
        const double face = 0.13;
        socketY = plan.sockets.y;
        foreach (var x in plan.sockets.back) sockets.Add((x, depth / 2 - face, 0, -1));
        foreach (int side in new[] { -1, 1 }) foreach (var z in plan.sockets.sides) sockets.Add((side * (width / 2 - face), z, -side, 0));
    }

    public double[] World(double x, double y, double z)
    {
        double c = Math.Cos(yaw), s = Math.Sin(yaw);
        return new[] { bx + x * c + z * s, floor + y, bz - x * s + z * c };
    }
    /// <summary>Whether a point (world) is under its roof.</summary>
    public bool Inside(double x, double z)
    {
        double c = Math.Cos(yaw), s = Math.Sin(yaw), ox = x - bx, oz = z - bz;
        return Math.Abs(ox * c - oz * s) < width / 2 && Math.Abs(ox * s + oz * c) < depth / 2;
    }

    // ---- the mains ----

    public double[] SocketAt(int k) => World(sockets[k].x, socketY, sockets[k].z);
    /// <summary>Whether a tool needs a lead at all, and has it plugged in.</summary>
    public static bool Powered(ItemState it) => !P.tools.ContainsKey(it.kind) || it.plug != null;
    /// <summary>A held power tool's lead into a socket, or out of the one it is in.</summary>
    public bool Plug(ItemState it, string player, int socket)
    {
        if (it.place != "held" || it.holder != player || !P.tools.ContainsKey(it.kind) || socket < 0 || socket >= sockets.Count) return false;
        string id = "mains:" + socket;
        it.plug = it.plug == id ? null : id;
        return true;
    }
    /// <summary>Where a tool's lead comes from (world), or null.</summary>
    public double[] LeadFrom(ItemState it) => it.plug != null && int.TryParse(it.plug.AsSpan("mains:".Length), out int k) && k < sockets.Count ? SocketAt(k) : null;
    /// <summary>A lead carried past its length pulls out. `at`: the hand that holds the tool (world).</summary>
    public bool PullOut(ItemState it, double[] at)
    {
        if (LeadFrom(it) is not { } s || M.len3(at[0] - s[0], at[1] - s[1], at[2] - s[2]) <= P.lead) return false;
        it.plug = null;
        return true;
    }

    // ---- the work stands ----

    /// <summary>A stand's clamp (world), by its id "stand-n"; null: no such stand.</summary>
    public double[] StandAt(string id) => id != null && id.StartsWith("stand-") && int.TryParse(id.AsSpan(6), out int k) && k >= 0 && k < R.stand.barn.Length ? World(R.stand.barn[k][0], R.stand.height, R.stand.barn[k][1]) : null;
    public static LoosePart OnStand(Dictionary<string, LoosePart> parts, string id) => parts.Values.FirstOrDefault(o => o.where == "stand" && o.on == id);
    /// <summary>Why a part will not go in a stand: "none", "heavy", "taken"; null: it goes.</summary>
    public string StandRefusal(Dictionary<string, LoosePart> parts, LoosePart o, string id) => StandAt(id) == null ? "none" : Loose.MassOf(o) > R.stand.most ? "heavy" : OnStand(parts, id) != null ? "taken" : null;
    /// <summary>A held part clamped in a stand.</summary>
    public bool Mount(Dictionary<string, LoosePart> parts, string part, string player, string id)
    {
        if (!parts.TryGetValue(part ?? "", out var o) || o.where != "held" || o.holder != player || StandRefusal(parts, o, id) != null) return false;
        var at = StandAt(id);
        o.where = "stand"; o.on = id; o.holder = null; o.at = new[] { at[0], at[2] }; o.yaw = o.roll = 0;
        return true;
    }
    /// <summary>A part in a stand turned round and rolled over.</summary>
    public static bool TurnPart(Dictionary<string, LoosePart> parts, string part, double yaw, double roll)
    {
        if (!parts.TryGetValue(part ?? "", out var o) || o.where != "stand" || !double.IsFinite(yaw + roll)) return false;
        o.yaw = Math.Atan2(Math.Sin(yaw), Math.Cos(yaw));
        o.roll = Math.Atan2(Math.Sin(roll), Math.Cos(roll));
        return true;
    }

    // ---- the parts washer and the rebuild kits ----

    /// <summary>The washer's tray (world).</summary>
    public double[] WasherAt() => World(-3.45, 0.9, depth / 2 - 0.7);
    /// <summary>How much dirt is on a machine part (0..1).</summary>
    public static double GrimeOf(FittedPart f) => f.grime ?? f.wear;

    /// <summary>A part held in the washer's tray, its hand at `at` (world), for `dt` s.</summary>
    public bool Wash(Dictionary<string, LoosePart> parts, string part, string player, double[] at, double dt)
    {
        if (!parts.TryGetValue(part ?? "", out var o) || o.fit == null || o.where != "held" || o.holder != player || !(dt > 0)) return false;
        var w = WasherAt();
        if (!(M.len3(at[0] - w[0], at[1] - w[1], at[2] - w[2]) <= R.wash.reach)) return false;
        o.fit.grime = Math.Max(0, GrimeOf(o.fit) - Math.Min(dt, 0.2) / R.wash.time);
        if (o.fit.grime <= 0) o.fit.faults.Remove("fouled");
        return true;
    }

    /// <summary>Why a kit will not rebuild a part: "wrong" (not its kind), "down" (set it down first), "workshop" (in the barn only), "dirty" (wash it first); null: it goes.</summary>
    public string RebuildRefusal(Simulation s, ItemState item, LoosePart o)
    {
        if (!R.kits.TryGetValue(item.kind, out var kit) || o.fit == null || Catalogue.PartOf(o.fit.part)?.family != kit.family) return "wrong";
        if (o.where is not ("lying" or "carried" or "stand")) return "down";
        var at = o.where == "carried" ? s.trucks.TryGetValue(o.on ?? "", out var t) ? new[] { t.pos[0], t.pos[2] } : null : o.at;
        if (at == null || !Inside(at[0], at[1])) return "workshop";
        // (An engine is too heavy to lift into the washer: it is cleaned down as it is rebuilt.)
        return GrimeOf(o.fit) > R.wash.clean && Loose.MassOf(o) <= Data.Config.parts.handMost ? "dirty" : null;
    }

    /// <summary>A held kit worked at a part for `dt` s: "working", "done", or why not.</summary>
    public string Rebuild(Simulation s, string player, string part, double dt)
    {
        var item = s.items.Values.FirstOrDefault(it => it.place == "held" && it.holder == player && R.kits.ContainsKey(it.kind));
        if (item == null || !s.parts.TryGetValue(part ?? "", out var o)) return "none";
        if (RebuildRefusal(s, item, o) is { } no) return no;
        var kit = R.kits[item.kind];
        item.amount += Math.Min(dt, 0.2);
        if (item.amount < kit.time) return "working";
        foreach (var f in kit.fixes) o.fit.faults.Remove(f);
        o.fit.wear = Math.Min(o.fit.wear, R.rebuilt);
        o.fit.grime = Math.Min(GrimeOf(o.fit), R.rebuilt);
        o.note = null;
        s.items.Remove(item.id);
        return "done";
    }

    // ---- what is delivered ----

    static readonly double[] PALLETS = { 6.3, 8.3, 10.3, 12.1 };
    /// <summary>Where an ordered part is put down: the emptiest of four pallets by the back wall; one too heavy for hands, clear of them under the overhead crane (the web leaves it out on the yard for a wrecker).</summary>
    public (double x, double z, double yaw) DeliveryAt(Dictionary<string, LoosePart> parts, bool heavy)
    {
        (double, double, double) best = default;
        int least = int.MaxValue;
        foreach (var px in PALLETS)
        {
            var p = World(px, 0, heavy ? depth / 2 - 3.6 : depth / 2 - 1.2);
            int n = parts.Values.Count(o => o.where == "lying" && M.len2(o.at[0] - p[0], o.at[1] - p[2]) < 0.9);
            if (n < least) { least = n; best = (p[0], p[2], yaw); }
        }
        return best;
    }
}
