using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>A piece of the recovery kit (the web game's KitPiece, sim/world.ts): so far only planks are worked.</summary>
public sealed class KitPiece
{
    public string id, kind;
    /// <summary>"stowed", "held", "laid" or "rigged".</summary>
    public string place = "held";
    /// <summary>The truck it belongs on ("" for one off the shelves).</summary>
    public string on = "";
    public string holder;
    public int hand;
    public double[] at = new double[2];
    public double yaw;
    /// <summary>A plank's strength left (1 new .. 0 broken); how far it has been pressed into the ground (m); the most a wheel has put on it this tick (N).</summary>
    public double health = 1, sink, load;
    /// <summary>The tree or post a strap is rigged round (its anchor id), or null.</summary>
    public string anchor;
    /// <summary>Set for a tick when the wheel that loaded it most was over a gap under it.</summary>
    public bool full;
}

/// <summary>A laid, unbroken plank as the wheels need it: its middle, its direction, and the ground's height at its two ends.</summary>
public sealed class PlankLine
{
    public KitPiece piece;
    public double x, z, ux, uz, e0, e1;
}

/// <summary>
/// PLANKS (the web game's sim/kit.ts, the planks' part, line for line; shop.ts kitFromShelf / kitToShelf).
/// A plank laid on the ground lies straight between its ends where the ground between is lower (a
/// span) and on the ground where it is higher, pressed in by its `sink`. A wheel over it stands on its
/// top (Vehicle.cs `Under`): firm wood, its own grip, no digging. Each tick after the trucks it settles
/// into soft ground by the wheels' loads, and over its strength (less across a gap) it cracks.
/// Drive-up ramps, the shovel, straps, ropes and the rest are still to come.
/// </summary>
public static class Planks
{
    static PlankConfig P => Data.Config.kit.plank;

    /// <summary>The ground's surface as it is now: the survey, with its ruts and heaps.</summary>
    static double Surface(Ground g, IDig dig, double x, double z) => g.Height(x, z) + (dig != null ? dig.HeightAt(x, z) : 0);

    /// <summary>Every plank lying whole on the ground (worked out once a tick, for the trucks' steps).</summary>
    public static List<PlankLine> Lines(Dictionary<string, KitPiece> kit, Ground g, IDig dig)
    {
        var out_ = new List<PlankLine>();
        foreach (var k in kit.Values)
        {
            if (k.kind != "plank" || k.place != "laid" || k.health <= 0) continue;
            // (yaw 0 lies along z; positive turns it as a truck's heading turns.)
            double ux = -Math.Sin(k.yaw), uz = -Math.Cos(k.yaw);
            double h = P.length / 2;
            out_.Add(new PlankLine { piece = k, x = k.at[0], z = k.at[1], ux = ux, uz = uz, e0 = Surface(g, dig, k.at[0] - ux * h, k.at[1] - uz * h), e1 = Surface(g, dig, k.at[0] + ux * h, k.at[1] + uz * h) });
        }
        return out_;
    }

    /// <summary>Is (x, z) over this plank? If so `top` is its top's height there and `gap` how far the ground is below its underside.</summary>
    public static bool Top(PlankLine p, double x, double z, Ground g, IDig dig, out double top, out double gap)
    {
        top = gap = 0;
        double dx = x - p.x, dz = z - p.z;
        double a = dx * p.ux + dz * p.uz;
        double h = P.length / 2;
        if (Math.Abs(a) > h || Math.Abs(dx * p.uz - dz * p.ux) > P.width / 2) return false;
        double here = Surface(g, dig, x, z);
        double line = p.e0 + (p.e1 - p.e0) * ((a + h) / (2 * h));
        double @base = Math.Max(line, here);
        gap = @base - here;
        top = @base + P.thick - p.piece.sink;
        return true;
    }

    /// <summary>
    /// Each tick, after the trucks: what the wheels' loads have done to each plank (`load`: the most one
    /// wheel put on it this tick, and `full`, by the wheel that did). It settles into soft ground; over
    /// its strength it cracks.
    /// </summary>
    public static void Step(Dictionary<string, KitPiece> kit, Ground g, double dt, Action<string> emit)
    {
        var M = Data.Config.truck.mud;
        foreach (var k in kit.Values)
        {
            if (k.kind != "plank" || k.place != "laid" || k.load <= 0) continue;
            double load = k.load;
            bool spanning = k.full;
            k.load = 0;
            k.full = false;
            if (k.health <= 0) continue;
            var B = P;
            // Settling: as a tyre would there, but with the load spread; and creeping on down while it is stood on.
            double soft = g.Softness(k.at[0], k.at[1]);
            double settle = M.staticSink * soft * Math.Min(1.5, load / 17000) * B.spread;
            if (k.sink < settle) k.sink += (settle - k.sink) * Math.Min(1, dt / 0.5);
            k.sink = Math.Min(B.maxSink, k.sink + B.creep * soft * dt);
            // Cracking: over its strength (less across a gap), and tiring near it.
            double limit = spanning ? B.bridgeLoad : B.groundLoad;
            double over = load / limit;
            if (over > 1) k.health -= (over - 1) * B.crackRate * dt;
            else if (over > B.fatigueFrom) k.health -= B.fatigue * dt;
            if (k.health <= 0)
            {
                k.health = 0;
                emit("crack");
            }
        }
    }

    /// <summary>A plank off the shelves into a hand (the web game pays for it: the port has no money yet). Returns its id, or null if that hand holds one.</summary>
    public static string FromShelf(Dictionary<string, KitPiece> kit, string kind, string player, int hand)
    {
        if (kind != "plank") return null;
        int h = hand != 0 ? 1 : 0;
        foreach (var o in kit.Values) if (o.place == "held" && o.holder == player && o.hand == h) return null;
        int n = 1;
        while (kit.ContainsKey($"{kind}-{n}@shelf")) n++;
        var id = $"{kind}-{n}@shelf";
        kit[id] = new KitPiece { id = id, kind = kind, place = "held", holder = player, hand = h };
        return id;
    }

    /// <summary>The kinds of her kit that are worked so far (the rest of her loadout comes with the stages that work it).</summary>
    public static readonly string[] WORKED = { "plank", "strap" };

    /// <summary>
    /// Her recovery kit, new, stowed on her (the web game's `newKit`): her kind's own loadout
    /// (CONFIG.kit.loadout, else `perTruck`), of the kinds worked so far.
    /// </summary>
    public static void NewKit(Dictionary<string, KitPiece> kit, TruckState t)
    {
        var K = Data.Config.kit;
        var counts = K.loadout != null && K.loadout.TryGetValue(t.spec, out var l) && l.kit != null ? l.kit : K.perTruck;
        if (counts == null || Data.SpecOf(t).kitStow == null) return;
        foreach (var kind in WORKED)
        {
            if (!counts.TryGetValue(kind, out int n)) continue;
            for (int i = 1; i <= n; i++)
            {
                var id = $"{kind}-{i}@{t.id}";
                kit[id] = new KitPiece { id = id, kind = kind, place = "stowed", on = t.id, hand = 1 };
            }
        }
    }

    /// <summary>Put back on a truck (any that carries kit: a mate's plank can ride home on yours): the web's `stowKit`.</summary>
    public static void Stow(Dictionary<string, KitPiece> kit, string id, string player, string truck)
    {
        if (!kit.TryGetValue(id, out var k) || k.place != "held" || k.holder != player) return;
        k.place = "stowed";
        k.holder = null;
        k.on = truck;
        k.sink = 0;
        k.full = false;
        k.anchor = null;
    }

    /// <summary>A piece in a hand put back on the shelves.</summary>
    public static bool ToShelf(Dictionary<string, KitPiece> kit, string id, string player)
    {
        if (!kit.TryGetValue(id, out var k) || k.place != "held" || k.holder != player) return false;
        kit.Remove(id);
        return true;
    }

    /// <summary>The strap, let go at a tree or a post: it goes round it (one strap to an anchor). The web's `rigStrap`.</summary>
    public static bool RigStrap(Dictionary<string, KitPiece> kit, Ground g, string id, string player, string anchorId)
    {
        var anchor = g.AnchorById(anchorId);
        if (!kit.TryGetValue(id ?? "", out var k) || k.kind != "strap" || k.place != "held" || k.holder != player || anchor == null || k.health <= 0) return false;
        foreach (var o in kit.Values) if (o.place == "rigged" && o.anchor == anchorId) return false;
        k.place = "rigged";
        k.holder = null;
        k.anchor = anchorId;
        k.at = new[] { anchor.x, anchor.z };
        return true;
    }

    /// <summary>Where a rigged strap's snatch block is (world): at the point of its tree; null if it is not rigged. The web's `blockAt`.</summary>
    public static double[] BlockAt(KitPiece k, Ground g)
    {
        var a = k != null && k.kind == "strap" && k.place == "rigged" ? g.AnchorById(k.anchor) : null;
        return a != null ? g.AnchorPoint(a) : null;
    }

    /// <summary>
    /// Each tick, after the trucks (the web's `stepKit`, its strap part): what the two lines put on each
    /// snatch block this tick, against what its strap will take. Above `fatigueFrom` of it, it frays; over
    /// it, it parts: the block falls away and the cable runs straight (and slack) to the hook.
    /// </summary>
    public static void StepStraps(Dictionary<string, KitPiece> kit, IEnumerable<TruckState> trucks, double dt, Action<string> emit)
    {
        var S = Data.Config.kit.strap;
        foreach (var t in trucks)
        {
            var via = t.winch.via;
            if (via == null) continue;
            double load = via.load;
            if (!kit.TryGetValue(via.strap, out var k) || k.place != "rigged") { t.winch.via = null; continue; }
            double strength = S.rating * (S.worn + (1 - S.worn) * k.health);
            if (load > S.fatigueFrom * strength) k.health = Math.Max(0, k.health - S.fray * dt);
            if (load > strength)
            {
                k.health = 0;
                k.place = "laid";
                k.anchor = null;
                k.yaw = 0;
                t.winch.via = null;
                emit("crack");
            }
        }
    }

    /// <summary>A hand takes a piece (off her, or up off the ground). What that hand held of the kit goes back on its truck first (`isTruck`), or one that is no truck's is put down at `feet`.</summary>
    public static void Take(Dictionary<string, KitPiece> kit, string id, string player, int hand, double[] feet, Func<string, bool> isTruck = null, Func<string, bool> cableThrough = null)
    {
        if (!kit.TryGetValue(id, out var k) || k.place == "held") return;
        // (Not the strap while a cable runs through its block.)
        if (k.kind == "strap" && cableThrough != null && cableThrough(id)) return;
        k.anchor = null;
        foreach (var o in kit.Values)
        {
            if (o.place != "held" || o.holder != player || o.hand != (hand != 0 ? 1 : 0)) continue;
            if (!string.IsNullOrEmpty(o.on) && isTruck != null && isTruck(o.on)) { Stow(kit, o.id, player, o.on); continue; }
            o.place = "laid"; o.holder = null; o.at = feet ?? o.at; o.yaw = 0; o.sink = 0; o.full = false; o.anchor = null;
        }
        k.place = "held";
        k.holder = player;
        k.hand = hand != 0 ? 1 : 0;
        k.load = 0;
    }

    /// <summary>Let go on the ground: it lies with its middle at (x, z), along `yaw`.</summary>
    public static void Lay(Dictionary<string, KitPiece> kit, string id, string player, double x, double z, double yaw)
    {
        if (!kit.TryGetValue(id, out var k) || k.place != "held" || k.holder != player || !double.IsFinite(x + z + yaw)) return;
        k.place = "laid";
        k.holder = null;
        k.at = new[] { x, z };
        k.yaw = yaw;
        k.sink = 0;
        k.full = false;
        k.anchor = null;
    }
}
