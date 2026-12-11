using System;

namespace DeadIron.Sim;

/// <summary>
/// The front winch (the web game's sim/winch.ts): a drum driven from the engine, a cable out
/// through the bumper, and a hook carried to something solid. The cable is a spring that only
/// pulls: once the hook is on an anchor and the cable out is shorter than the way to it, it pulls
/// her nose toward the anchor. At the winch's limit its safety clutch slips and the cable creeps
/// back out. Winding is done by the engine, faster with more revs, and it loads the engine.
/// Not ported yet: a hook on another truck (towing), the snatch block, a crane's hung load.
/// </summary>
public static class Winch
{
    const double RPM = 30 / Math.PI;
    /// <summary>A wrecker's hook lying on the ground hangs from her jib again once drawn within this (m, across) of under the head.</summary>
    const double CRANE_LIFT = 0.6;
    static readonly V3 a = new(), u = new(), u2 = new();

    public static WinchState New(VehicleSpec T) => new() { cable = T.winch.minCable, hook = "home" };

    /// <summary>How fast the drum winds now (m/s): nothing with the engine stopped.</summary>
    public static double Speed(TruckState t)
    {
        var T = Data.SpecOf(t);
        if (T.crane != null && T.crane.hand) return T.winch.speed;
        return t.engine.running ? T.winch.speed * t.engine.rpm / T.winch.speedRpm : 0;
    }

    public static bool CraneWorks(TruckState t) => t.engine.running || (Data.SpecOf(t).crane?.hand ?? false);

    /// <summary>The torque winding takes off the crank (N m): the cable's pull times the line speed, over the engine's speed.</summary>
    public static double EngineDrag(TruckState t)
    {
        var W = Data.SpecOf(t).winch;
        if (t.winchLever <= 0 || !t.engine.running || t.winch.hook != "anchored") return 0;
        return t.winch.tension * W.speed * RPM / (W.speedRpm * W.efficiency);
    }

    /// <summary>One step. `fairlead`: where the cable leaves her (world) and how fast that point moves. `out`: the cable's force on her there (N).</summary>
    public static void Step(TruckState t, double dt, Ground ground, V3 fairlead, V3 fairleadVel, V3 @out, V3 outHook = null)
    {
        var T = Data.SpecOf(t);
        var W = T.winch;
        var w = t.winch;
        @out.set(0, 0, 0);
        outHook?.set(0, 0, 0);
        w.tension = 0;
        w.slipping = false;
        double speed = Speed(t);
        if (w.hook == "home" || w.hookPos == null)
        {
            if (t.jib == null) { w.cable = W.minCable; return; }
            // A wrecker's hook hangs from her jib's head: the hoist lets it down and winds it up.
            var C = T.crane;
            double empty = CraneWorks(t) ? Math.Max(speed, C.hookSpeed) : 0;
            if (t.winchLever > 0) w.cable = Math.Max(Math.Min(w.cable, C.hookDrop), w.cable - empty * dt);
            else if (t.winchLever < 0) w.cable = Math.Min(W.maxCable, Math.Max(w.cable, C.hookDrop) + empty * dt);
            double floor = ground.Height(fairlead.x, fairlead.z) + 0.06;
            if (fairlead.y - Math.Max(C.hookDrop, w.cable) <= floor)
            {
                w.hook = "ground";
                w.hookPos = new[] { fairlead.x, floor, fairlead.z };
                w.cable = Math.Min(W.maxCable, fairlead.y - floor);
            }
            return;
        }
        if (w.hook == "anchored")
        {
            var anchor = ground.AnchorById(w.anchor);
            if (anchor != null) w.hookPos = ground.AnchorPoint(anchor);
            else { w.hook = "ground"; w.anchor = null; }
        }
        a.set(w.hookPos[0], w.hookPos[1], w.hookPos[2]);
        u.subVectors(a, fairlead);
        double d = u.length();
        if (d > 1e-6) u.multiplyScalar(1 / d);
        u2.copy(u).negate();

        if (w.hook == "held") { w.cable = M.clamp(d, W.minCable, W.maxCable); return; }
        double run = t.jib != null && w.hook == "ground" && CraneWorks(t) ? Math.Max(speed, T.crane.hookSpeed) : speed;
        if (t.winchLever > 0) w.cable = Math.Max(W.minCable, w.cable - run * dt);
        else if (t.winchLever < 0) w.cable = Math.Min(W.maxCable, w.cable + run * dt);

        if (w.hook == "ground")
        {
            if (t.jib != null && t.winchLever > 0 && d > w.cable)
            {
                var p = a.copy(fairlead).addScaledVector(u, w.cable);
                if (M.len2(p.x - fairlead.x, p.z - fairlead.z) < CRANE_LIFT && p.y > ground.Height(p.x, p.z) + 0.06)
                {
                    w.hook = "home";
                    w.hookPos = null;
                    w.cable = Math.Max(W.minCable, fairlead.y - p.y);
                    return;
                }
            }
            // Lying loose: a shortening cable drags it along.
            if (d > w.cable)
            {
                a.copy(fairlead).addScaledVector(u, w.cable);
                a.y = ground.Height(a.x, a.z) + 0.06;
                w.hookPos = new[] { a.x, a.y, a.z };
            }
            if (w.cable <= W.minCable + 0.02 && t.winchLever > 0) { w.hook = "home"; w.hookPos = null; }
            return;
        }

        // Hooked on: the cable pulls once it is taut.
        double stretch = d - w.cable;
        if (stretch <= 0) return;
        double opening = -fairleadVel.dot(u);
        double tension = Math.Max(0, W.stiffness * stretch + W.damping * opening);
        if (tension > W.pull)
        {
            tension = W.pull;
            w.cable = Math.Min(W.maxCable, Math.Max(w.cable, d - W.pull / W.stiffness));
            w.slipping = true;
        }
        w.tension = tension;
        @out.copy(u).multiplyScalar(tension);
        outHook?.copy(u2).multiplyScalar(tension);
    }
}
