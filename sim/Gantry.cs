using System;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>Where a truck on the overhead crane's hook is held (the web game's `TruckState.slung`): the wire's top and its motion (world), its length, where it takes her (design frame), the most it pulled this tick (N).</summary>
public sealed class Slung { public double[] top, topVel, at; public double cable, tension; }

/// <summary>The crane's hook on a truck: by her lifting beam (`place` null) or a part's lifting eye in her.</summary>
public sealed class GantryHook { public string truck, place; }

/// <summary>The pendant: who holds it (null: on its hook on the wall) and in which hand (0 left, 1 right).</summary>
public sealed class Pendant { public string holder; public int hand = 1; }

/// <summary>
/// THE BARN'S OVERHEAD CRANE (the web game's sim/gantry.ts, change set 361, line for line; names kept).
///
/// What is modelled: an electric bridge crane, as in any heavy workshop. Its BRIDGE (a girder across
/// the barn's depth) runs on two runway rails along the barn (barn frame x), its TROLLEY runs along
/// the bridge (z), and the trolley's HOIST winds the wire rope that carries the HOOK. Each motion has
/// a motor that runs it at one speed, started and stopped softly (`ease`): the pendant's buttons say
/// which way. The crane's own frame is rigid: only the load moves under it.
///
/// What the hook carries is moved by the model, never set: a TRUCK, on a lifting beam over her
/// (`liftPoint`): the wire is a stiff spring that only pulls, put on her in each of her small steps
/// (`TruckState.slung`, Vehicle.cs), so she rises off her springs, hangs level, swings as the trolley
/// moves and comes down on her wheels where she is let down. The hoist has an OVERLOAD CUT-OUT: with
/// more than `rated` on the wire it will not wind in.
///
/// Not ported yet (they wait for loose parts in the port): the hook on an engine's or gearbox's lifting
/// eye in her (lifting it out once unbolted, seating one let down: `gantryParts`), and a loose part
/// hung as a pendulum (`swing`). The web game's players and their poses are not in this simulation:
/// the game checks the pendant's reach before it sends `pendant`.
///
/// The barn's frame is given (`bx`, `bz`, `yaw`, the floor's height `floor`), as Pit's is.
/// </summary>
public sealed class Gantry
{
    const double G = 9.81;
    static GantryConfig C => Data.Config.gantry;

    /// <summary>The barn: its middle (world x, z), the way its open front faces, its floor's height.</summary>
    public double bx, bz, yaw, floor;

    // ---- its state (the web game's GantryState) ----
    public double x, z, cable;
    public double[] drive = new double[3];
    public double until;
    public double[] v = new double[3];
    public Pendant pendant = new();
    public GantryHook hook;
    public double tension;
    public bool overload;

    /// <summary>A new crane, parked where it stands at the start.</summary>
    public Gantry(double bx, double bz, double yaw, double floor)
    {
        this.bx = bx; this.bz = bz; this.yaw = yaw; this.floor = floor;
        x = C.start.x; z = C.start.z; cable = C.start.cable;
    }

    /// <summary>A point of the barn (its own frame) in the world: x, z (barnPlan.ts `toWorld`).</summary>
    public (double, double) ToWorld(double lx, double lz)
    {
        double c = Math.Cos(yaw), s = Math.Sin(yaw);
        return (bx + lx * c + lz * s, bz - lx * s + lz * c);
    }

    /// <summary>A point of the crane's frame (barn frame x, z; height above the barn's floor) in the world.</summary>
    double[] World(double lx, double y, double lz)
    {
        var (wx, wz) = ToWorld(lx, lz);
        return new[] { wx, floor + y, wz };
    }

    /// <summary>Where the wire leaves the hoist's drum (world): the cable's top.</summary>
    public double[] DrumAt() => World(x, C.runway.y - C.drum, z);

    /// <summary>Where the hook is (world: its mouth): hung on the wire, or on what it is latched to.</summary>
    public double[] HookAt(Simulation s)
    {
        var top = DrumAt();
        var t = hook != null && s.trucks.TryGetValue(hook.truck, out var h) ? h : null;
        if (t != null) return Vehicle.DesignToWorld(t, LiftPoint(t, hook.place));
        return new[] { top[0], top[1] - cable, top[2] };
    }

    /// <summary>Where the pendant's hook is on the wall (world).</summary>
    public double[] PendantHome() => World(C.pendant.x, C.pendant.y, C.pendant.z);

    /// <summary>A truck's highest point (her design frame), by kind.</summary>
    static readonly System.Collections.Generic.Dictionary<string, double> TOPS = new();
    static double TopOf(TruckState t)
    {
        if (!TOPS.TryGetValue(t.spec, out var y))
        {
            y = Data.SpecOf(t).body.points.Max(p => p[1]);
            TOPS[t.spec] = y;
        }
        return y;
    }

    /// <summary>Where the hook takes a truck (her design frame): her lifting beam's middle over her centre of mass, or a part's lifting eye in her.</summary>
    public static double[] LiftPoint(TruckState t, string place)
    {
        var com = Data.SpecOf(t).com;
        return new[] { com[0], TopOf(t) + C.beam, com[2] };
    }

    /// <summary>The lifting beam's slings (her design frame): from the beam's two ends down to her four corners, at her bumpers' height.</summary>
    public static (double[][] beam, double[][] feet) SlingPoints(TruckState t)
    {
        var R = Data.SpecOf(t).body.rub;
        var top = LiftPoint(t, null);
        double half = R.half * 0.9;
        double e0 = R.ends[0] + 0.25, e1 = R.ends[1] - 0.25;
        return (new[] { new[] { 0, top[1], e0 }, new[] { 0, top[1], e1 } },
            new[] { new[] { -half, R.y + 0.1, e0 }, new[] { half, R.y + 0.1, e0 }, new[] { -half, R.y + 0.1, e1 }, new[] { half, R.y + 0.1, e1 } });
    }

    // ---- the pendant ----

    /// <summary>A player takes the pendant in a hand (`take`), or lets go of it: it goes back on its hook on the wall, and the crane stops.</summary>
    public bool TakePendant(string player, bool take, int hand)
    {
        var P = pendant;
        if (!take)
        {
            if (P.holder != player) return false;
            P.holder = null;
            drive[0] = drive[1] = drive[2] = 0;
            return true;
        }
        if (P.holder != null && P.holder != player) return false;
        P.holder = player;
        P.hand = hand != 0 ? 1 : 0;
        return true;
    }

    /// <summary>The pendant's buttons as its holder presses them: the bridge, the trolley and the hoist (each -1..1; the hoist's + winds in).</summary>
    public bool Drive(Simulation s, string player, double bridge, double trolley, double hoist)
    {
        if (pendant.holder != player || !double.IsFinite(bridge + trolley + hoist)) return false;
        drive[0] = M.clamp(bridge, -1, 1);
        drive[1] = M.clamp(trolley, -1, 1);
        drive[2] = M.clamp(hoist, -1, 1);
        until = s.time + C.hold;
        return true;
    }

    /// <summary>What the hook would latch onto now: a truck's lifting beam within `reach` of it.</summary>
    public string Latchable(Simulation s)
    {
        if (hook != null) return null;
        var h = HookAt(s);
        double R = C.reach, bestD = double.MaxValue;
        string best = null;
        foreach (var t in s.trucks.Values)
        {
            if (M.len2(t.pos[0] - h[0], t.pos[2] - h[2]) > 12) continue;
            var top = Vehicle.DesignToWorld(t, LiftPoint(t, null));
            double d = M.len3(top[0] - h[0], top[1] - h[1], top[2] - h[2]);
            if (d < R && d < bestD) { bestD = d; best = t.id; }
        }
        return best;
    }

    /// <summary>
    /// The pendant's latch button: the hook on whatever is within reach of it, or off what it holds.
    /// Off a truck only once her wheels bear most of her weight (`release`). Returns "on", "off" or null.
    /// </summary>
    public string Latch(Simulation s, string player)
    {
        if (pendant.holder != player) return null;
        if (hook != null)
        {
            var t = s.trucks.TryGetValue(hook.truck, out var h) ? h : null;
            if (t != null && (t.slung?.tension ?? 0) > (1 - C.release) * TruckMass(t) * G) return null;
            if (t != null) t.slung = null;
            hook = null;
            return "off";
        }
        var to = Latchable(s);
        if (to == null) return null;
        var top = DrumAt();
        hook = new GantryHook { truck = to };
        var tt = s.trucks[to];
        var at = Vehicle.DesignToWorld(tt, LiftPoint(tt, null));
        // (The wire as long as it reaches: slack, until the hoist winds in.)
        cable = M.clamp(M.len3(at[0] - top[0], at[1] - top[1], at[2] - top[2]) + 0.02, C.cable.min, C.cable.max);
        return "on";
    }

    /// <summary>A truck's mass now, with what she carries.</summary>
    static double TruckMass(TruckState t) => Data.SpecOf(t).mass + (t.cargo ?? 0);

    /// <summary>
    /// Each tick, before the trucks are stepped: the motors run the bridge, the trolley and the hoist as
    /// the pendant says (eased; stopped by the overload cut-out and at the ends of their travel); a
    /// truck on the hook is given the wire's top and length for her steps.
    /// </summary>
    public void Step(Simulation s, double dt)
    {
        var K = C;
        if (pendant.holder == null || s.time > until) drive[0] = drive[1] = drive[2] = 0;
        // The hook's truck gone: off her.
        var hooked = hook != null && s.trucks.TryGetValue(hook.truck, out var h0) ? h0 : null;
        if (hook != null && hooked == null) hook = null;
        // Overload: the cut-out stops the hoist winding in while the wire holds more than its rating.
        overload = tension > K.rated * G;
        double w0 = drive[0] * K.speed.bridge, w1 = drive[1] * K.speed.trolley, w2 = (overload && drive[2] > 0 ? 0 : drive[2]) * K.speed.hoist;
        double[] want = { w0, w1, w2 };
        double[] topS = { K.speed.bridge, K.speed.trolley, K.speed.hoist };
        for (int i = 0; i < 3; i++)
        {
            double step = topS[i] / K.ease * dt;
            v[i] += M.clamp(want[i] - v[i], -step, step);
        }
        var was = DrumAt();
        var R = K.runway;
        var T = K.trolley;
        double nx = M.clamp(x + v[0] * dt, R.from, R.to);
        double nz = M.clamp(z + v[1] * dt, T.from, T.to);
        if (nx != x + v[0] * dt) v[0] = 0;
        if (nz != z + v[1] * dt) v[1] = 0;
        x = nx;
        z = nz;
        // (The hoist: + winds the wire in.)
        double nc = M.clamp(cable - v[2] * dt, K.cable.min, K.cable.max);
        if (nc != cable - v[2] * dt) v[2] = 0;
        cable = nc;
        var now = DrumAt();
        var topVel = new[] { (now[0] - was[0]) / dt, 0, (now[2] - was[2]) / dt };
        // A truck on the hook: her steps pull her on the wire (Vehicle.cs). Its tension is what her steps found last tick.
        tension = 0;
        if (hook != null && hooked != null)
        {
            tension = hooked.slung?.tension ?? 0;
            hooked.slung = new Slung { top = now, topVel = topVel, cable = cable, at = LiftPoint(hooked, hook.place), tension = 0 };
        }
    }

    /// <summary>Whether a world point is under the crane's reach (inside the barn, within its travel).</summary>
    public bool UnderCrane(double wx, double wz)
    {
        double c = Math.Cos(yaw), sn = Math.Sin(yaw);
        double ox = wx - bx, oz = wz - bz;
        double lx = ox * c - oz * sn, lz = ox * sn + oz * c;
        return lx > C.runway.from - 0.5 && lx < C.runway.to + 0.5 && lz > C.trolley.from - 0.5 && lz < C.trolley.to + 0.5;
    }
}
