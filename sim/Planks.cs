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
    /// <summary>A lifting bag: the large one ("large") or the small (null); laid flat with its hose still in hand; its gas (m3 at the air's pressure) and the height it stands (m).</summary>
    public string size;
    public bool down;
    public double gas, lift;
    /// <summary>What a rigged piece's ends are on: a lifting bag's hose on `truck/exhaust`.</summary>
    public string[] ends = new string[2];
    /// <summary>The shovel: when it last made a stroke (s of the world's time).</summary>
    public double last = -9;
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
        if (kind != "plank" && kind != "anchor" && kind != "strap") return null;
        int h = hand != 0 ? 1 : 0;
        foreach (var o in kit.Values) if (o.place == "held" && o.holder == player && o.hand == h) return null;
        int n = 1;
        while (kit.ContainsKey($"{kind}-{n}@shelf")) n++;
        var id = $"{kind}-{n}@shelf";
        kit[id] = new KitPiece { id = id, kind = kind, place = "held", holder = player, hand = h };
        return id;
    }

    /// <summary>The kinds of her kit that are worked so far (the rest of her loadout comes with the stages that work it).</summary>
    public static readonly string[] WORKED = { "plank", "strap", "rope", "shovel", "bag" };

    /// <summary>
    /// Her recovery kit, new, stowed on her (the web game's `newKit`): her kind's own loadout
    /// (CONFIG.kit.loadout, else `perTruck`), of the kinds worked so far.
    /// </summary>
    public static void NewKit(Dictionary<string, KitPiece> kit, TruckState t)
    {
        var K = Data.Config.kit;
        LoadoutConfig l = null;
        var counts = K.loadout != null && K.loadout.TryGetValue(t.spec, out l) && l.kit != null ? l.kit : K.perTruck;
        if (counts == null || Data.SpecOf(t).kitStow == null) return;
        foreach (var kind in WORKED)
        {
            if (!counts.TryGetValue(kind, out int n)) continue;
            for (int i = 1; i <= n; i++)
            {
                var id = $"{kind}-{i}@{t.id}";
                kit[id] = new KitPiece { id = id, kind = kind, place = "stowed", on = t.id, hand = 1 };
                if (kind == "bag" && l?.bagSize != null) kit[id].size = l.bagSize;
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
        k.down = false; k.gas = 0; k.lift = 0; k.ends = new string[2];
    }

    /// <summary>A piece in a hand put back on the shelves.</summary>
    public static bool ToShelf(Dictionary<string, KitPiece> kit, string id, string player)
    {
        if (!kit.TryGetValue(id, out var k) || k.place != "held" || k.holder != player) return false;
        kit.Remove(id);
        return true;
    }

    /// <summary>
    /// A stroke of the shovel by whoever holds it (the web's `shovelStroke`): empty, it takes a spadeful out of
    /// the ground at (x, z); full, it throws it to land there. Returns whether a stroke was made.
    /// </summary>
    public static bool ShovelStroke(Dictionary<string, KitPiece> kit, IDig dig, string id, string player, double x, double z, double time)
    {
        if (!kit.TryGetValue(id ?? "", out var k) || k.kind != "shovel" || k.place != "held" || k.holder != player || !double.IsFinite(x + z)) return false;
        if (time - k.last < Data.Config.kit.shovel.stroke) return false;
        dig.Spade(x, z, k.full);
        k.full = !k.full;
        k.last = time;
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
        for (int line = 0; line < t.LineCount(); line++)
        {
            var w = t.Line(line);
            var via = w.via;
            if (via == null) continue;
            double load = via.load;
            if (!kit.TryGetValue(via.strap, out var k) || k.place != "rigged") { w.via = null; continue; }
            double strength = S.rating * (S.worn + (1 - S.worn) * k.health);
            if (load > S.fatigueFrom * strength) k.health = Math.Max(0, k.health - S.fray * dt);
            if (load > strength)
            {
                k.health = 0;
                k.place = "laid";
                k.anchor = null;
                k.yaw = 0;
                w.via = null;
                emit("crack");
            }
        }
    }

    /// <summary>A hand takes a piece (off her, or up off the ground). What that hand held of the kit goes back on its truck first (`isTruck`), or one that is no truck's is put down at `feet`.</summary>
    public static void Take(Dictionary<string, KitPiece> kit, string id, string player, int hand, double[] feet, Func<string, bool> isTruck = null, Func<string, bool> cableThrough = null, Func<string, bool> underLoad = null, bool end = false)
    {
        if (!kit.TryGetValue(id, out var k) || k.place == "held") return;
        // (Not the strap while a cable runs through its block; not a ground anchor with a hook or a strap on it.)
        if (k.kind == "strap" && cableThrough != null && cableThrough(id)) return;
        if (k.kind == "anchor" && underLoad != null && underLoad(id)) return;
        k.anchor = null;
        // A rigged rope is taken by one end (`end`: the second): that end comes off, the other stays on.
        if (k.kind == "rope") k.ends = k.place == "rigged" ? new[] { k.ends[end ? 0 : 1], null } : new string[2];
        // The lifting bag: by its hose's end (`end`), the hose comes up (off a tailpipe) and the bag stays lying; by the bag, it is picked up empty.
        bool hoseOnly = false;
        if (k.kind == "bag")
        {
            bool lying = k.place == "laid" || k.place == "rigged";
            if (lying && end) { k.down = true; k.ends = new string[2]; hoseOnly = true; }
            else { k.down = false; k.gas = 0; k.lift = 0; k.load = 0; k.ends = new string[2]; }
        }
        foreach (var o in kit.Values)
        {
            if (o.place != "held" || o.holder != player || o.hand != (hand != 0 ? 1 : 0)) continue;
            if (!string.IsNullOrEmpty(o.on) && isTruck != null && isTruck(o.on)) { Stow(kit, o.id, player, o.on); continue; }
            o.place = "laid"; o.holder = null; if (!(o.kind == "bag" && o.down)) { o.at = feet ?? o.at; o.yaw = 0; } o.sink = 0; o.full = false; o.anchor = null;
        }
        k.place = "held";
        k.holder = player;
        k.hand = hand != 0 ? 1 : 0;
        if (!hoseOnly) k.load = 0;
    }

    /// <summary>Let go on the ground: it lies with its middle at (x, z), along `yaw`.</summary>
    public static void Lay(Dictionary<string, KitPiece> kit, string id, string player, double x, double z, double yaw)
    {
        if (!kit.TryGetValue(id, out var k) || k.place != "held" || k.holder != player || !double.IsFinite(x + z + yaw)) return;
        k.place = "laid";
        k.holder = null;
        // (A rope let go comes off any tow hook it was on.)
        if (k.kind == "rope") k.ends = new string[2];
        // (A lifting bag already laid under her, its hose let go: it stays where it lies.)
        if (k.kind == "bag" && k.down) return;
        k.at = new[] { x, z };
        k.yaw = yaw;
        k.sink = 0;
        k.full = false;
        k.anchor = null;
    }
    // ---- the ground anchor (the web game's sim/kit.ts `anchorSoil`, `anchorHold`, `stepAnchors`; sim/terrain.ts `useKitAnchors`) ----

    static AnchorConfig A => Data.Config.kit.anchor;

    /// <summary>
    /// A ground anchor lying whole on the ground is an anchor like a tree, `ground:&lt;its id&gt;`, where it lies
    /// now (it drags as it digs in): put into the ground's anchors, and taken out once it is not.
    /// </summary>
    public static void UseKitAnchors(Dictionary<string, KitPiece> kit, Ground g)
    {
        List<string> gone = null;
        foreach (var id in g.KitAnchors)
            if (!(kit.TryGetValue(id.Substring(7), out var k) && k.kind == "anchor" && k.place == "laid" && k.health > 0)) (gone ??= new()).Add(id);
        if (gone != null) foreach (var id in gone) { g.Anchors.Remove(id); g.KitAnchors.Remove(id); }
        foreach (var k in kit.Values)
        {
            if (k.kind != "anchor" || k.place != "laid" || k.health <= 0) continue;
            var id = "ground:" + k.id;
            if (!g.Anchors.TryGetValue(id, out var a)) { g.Anchors[id] = a = new Anchor { id = id, kind = "ground" }; g.KitAnchors.Add(id); }
            a.x = k.at[0];
            a.z = k.at[1];
        }
    }

    /// <summary>How much of its rating a ground anchor holds at softness `soft` (CONFIG.kit.anchor.soil: points along the softness).</summary>
    public static double AnchorSoil(double soft)
    {
        var pts = A.soil;
        if (soft <= pts[0][0]) return pts[0][1];
        for (int i = 1; i < pts.Length; i++)
        {
            double x1 = pts[i][0], y1 = pts[i][1];
            if (soft <= x1)
            {
                double x0 = pts[i - 1][0], y0 = pts[i - 1][1];
                return y0 + ((y1 - y0) * (soft - x0)) / (x1 - x0);
            }
        }
        return pts[pts.Length - 1][1];
    }

    /// <summary>What a ground anchor lying here holds now (N): by the ground under it and how deep it is set (`sink`, 0 laid .. 1 set).</summary>
    public static double AnchorHold(KitPiece k, Ground g)
    {
        double set = A.setFrom + (1 - A.setFrom) * Math.Min(1, Math.Max(0, k.sink));
        int surf = g.Surface(k.at[0], k.at[1]);
        double bySurface = surf >= 0 && surf < A.surface.Length ? A.surface[surf] : 1;
        return A.rated * set * AnchorSoil(g.Softness(k.at[0], k.at[1])) * bySurface;
    }

    /// <summary>A ground anchor with a hook or a strap on it (the web's `underLoad`, its anchor line): not taken up.</summary>
    public static bool AnchorInUse(Dictionary<string, KitPiece> kit, IEnumerable<TruckState> trucks, string id)
    {
        if (!kit.TryGetValue(id, out var k) || k.kind != "anchor" || k.place != "laid") return false;
        var gid = "ground:" + id;
        foreach (var t in trucks) for (int n = 0; n < t.LineCount(); n++) if (t.Line(n).hook == "anchored" && t.Line(n).anchor == gid) return true;
        foreach (var o in kit.Values) if (o.anchor == gid && o.place != "stowed") return true;
        return false;
    }

    /// <summary>
    /// THE GROUND ANCHORS PULLED (the web's `stepAnchors`): before the straps, each one lying on the ground takes
    /// the pulls on it this tick (a winch's hook on its shackle, the strap and block round it), added as forces
    /// along the ground toward what pulls. More than it holds, it drags that way, as fast as the excess allows up
    /// to `drag` m/s, setting itself deeper as it goes; the hook or block on it go with it. `load`: what pulled on it.
    /// </summary>
    public static void StepAnchors(Dictionary<string, KitPiece> kit, IEnumerable<TruckState> trucks, Ground g, double dt)
    {
        foreach (var k in kit.Values)
        {
            if (k.kind != "anchor" || k.place != "laid" || k.health <= 0) continue;
            var id = "ground:" + k.id;
            double fx = 0, fz = 0;
            void Toward(double x, double z, double f)
            {
                double dx = x - k.at[0], dz = z - k.at[1];
                double l = Math.Sqrt(dx * dx + dz * dz);
                if (l < 0.05 || !(f > 0)) return;
                fx += (f * dx) / l;
                fz += (f * dz) / l;
            }
            foreach (var t in trucks)
            for (int line = 0; line < t.LineCount(); line++)
            {
                var w = t.Line(line);
                // Her winch's hook on its shackle: toward her, or toward the block it runs through.
                if (w.hook == "anchored" && w.anchor == id)
                {
                    var block = w.via != null && kit.TryGetValue(w.via.strap, out var sk) ? BlockAt(sk, g) : null;
                    if (block != null) Toward(block[0], block[2], w.tension);
                    else Toward(t.pos[0], t.pos[2], w.tension * Math.Max(1, w.falls));
                }
                // The strap round it, with her cable through its block: the block's load, toward her.
                if (w.via != null && kit.TryGetValue(w.via.strap, out var st) && st.anchor == id) Toward(t.pos[0], t.pos[2], w.via.load);
            }
            double pull = Math.Sqrt(fx * fx + fz * fz);
            k.load = pull;
            // (Pulled, it swings round on its shackle to face the pull: its forward, -z at yaw 0, toward it.)
            if (pull > A.turnFrom) k.yaw = Math.Atan2(-fx, -fz);
            double hold = AnchorHold(k, g);
            if (pull <= hold || pull < 1) continue;
            double step = Math.Min(A.drag * dt, (pull - hold) / A.give);
            k.at = new[] { k.at[0] + (fx / pull) * step, k.at[1] + (fz / pull) * step };
            k.sink = Math.Min(1, k.sink + step / A.setLength);
        }
    }
}
