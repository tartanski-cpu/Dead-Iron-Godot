using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// THE KINETIC ROPE (the web game's sim/rope.ts, line for line; CONFIG.kit.rope): a stretchy rope between
/// two trucks' tow hooks, for snatching a stuck one free with a run-up.
///
/// What is modelled: a spring that only pulls, between the two hooks. Slack, it does nothing. Stretched,
/// it pulls both trucks toward each other with the same force, which each feels in her own step
/// (`TruckState.snatch`). The towing truck's motion goes into the stretch and comes out as a long pull on
/// the stuck one: more than a steady tow could give, because it is the towing truck's weight in motion
/// that is pulling, not her tyres' grip. Pulled over its strength it breaks; pulled hard it frays, and a
/// frayed rope is weaker. Nothing here decides whether the stuck truck comes out.
/// </summary>
public static class Rope
{
    static RopeConfig R => Data.Config.kit.rope;

    /// <summary>A held rope's end goes on a tow hook: the first end, then (on another truck, within the rope's length) the second, and it is rigged.</summary>
    public static bool HookRope(Dictionary<string, KitPiece> kit, IReadOnlyDictionary<string, TruckState> trucks, string id, string player, string @ref)
    {
        if (!kit.TryGetValue(id ?? "", out var k) || k.kind != "rope" || k.place != "held" || k.holder != player || k.health <= 0) return false;
        var at = Vehicle.TowPointWorld(trucks, @ref);
        if (at == null) return false;
        if (k.ends[0] == null)
        {
            k.ends = new[] { @ref, null };
            return true;
        }
        var first = Vehicle.TowPointWorld(trucks, k.ends[0]);
        if (first == null || first.truck == at.truck) return false;
        if (M.len3(at.at[0] - first.at[0], at.at[1] - first.at[1], at.at[2] - first.at[2]) > R.length + 0.3) return false;
        k.ends = new[] { k.ends[0], @ref };
        k.place = "rigged";
        k.holder = null;
        return true;
    }

    /// <summary>Each tick, before the trucks: every rigged rope's pull on its two trucks.</summary>
    public static void Step(Dictionary<string, KitPiece> kit, IReadOnlyDictionary<string, TruckState> trucks, double dt, Action<string> emit)
    {
        foreach (var t in trucks.Values) t.snatch = null;
        foreach (var k in kit.Values)
        {
            if (k.kind != "rope" || k.place != "rigged") continue;
            var a = Vehicle.TowPointWorld(trucks, k.ends[0]);
            var b = Vehicle.TowPointWorld(trucks, k.ends[1]);
            if (a == null || b == null)
            {
                // (A truck has gone: a new game.)
                k.place = "stowed";
                k.ends = new string[2];
                continue;
            }
            double dx = b.at[0] - a.at[0], dy = b.at[1] - a.at[1], dz = b.at[2] - a.at[2];
            double d = M.len3(dx, dy, dz);
            double stretch = d - R.length;
            if (stretch <= 0 || d < 1e-6) continue;
            double ux = dx / d, uy = dy / d, uz = dz / d;
            // How fast it is stretching.
            double opening = (b.vel[0] - a.vel[0]) * ux + (b.vel[1] - a.vel[1]) * uy + (b.vel[2] - a.vel[2]) * uz;
            double f = Math.Max(0, R.stiffness * stretch + R.damping * opening);
            double strength = R.strength * (R.worn + (1 - R.worn) * k.health);
            if (f > R.frayFrom * strength) k.health = Math.Max(0, k.health - R.fray * (f / strength) * dt);
            if (f > strength)
            {
                // It parts, and lies where its middle was.
                k.health = 0;
                k.place = "laid";
                k.ends = new string[2];
                k.at = new[] { (a.at[0] + b.at[0]) / 2, (a.at[2] + b.at[2]) / 2 };
                k.yaw = Math.Atan2(-ux, -uz);
                emit("crack");
                continue;
            }
            a.truck.snatch = new Pull { at = a.at, f = new[] { ux * f, uy * f, uz * f } };
            b.truck.snatch = new Pull { at = b.at, f = new[] { -ux * f, -uy * f, -uz * f } };
        }
    }
}
