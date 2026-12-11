using System;

namespace DeadIron.Sim;

/// <summary>
/// A SPADE ANCHOR at her tail (the web game's sim/spade.ts, change set 455, the Morvern Brock;
/// `spade` in her vehicle file, null for none).
///
/// What is modelled: the blade on two arms, wound down by hand (`SpadeState.down`, 0 folded ..
/// 1 down, toward `want` over `wind` s). Down on the ground it is a blade dug into the soil across
/// her tail: pulled BACK (toward her tail, the way her own winch pulls her when she hauls a casualty
/// in) it holds her by a stiff spring from where it first bit (`at`, world x, z) up to what the ground
/// lets it hold (`Hold`); more than that, it ploughs back, setting itself deeper as it goes (`sink`, as
/// the real ones do on the first pull), so it holds more. Driven forward with it down, it lifts out of
/// its bite and drags along at `plough` N. The force is put on her in `Vehicle.Step`, in each of her
/// small steps, as stiff as it is.
/// </summary>
public static class Spade
{
    public static SpadeState Of(TruckState t) => t.spade ??= new SpadeState();

    /// <summary>Her spade's blade edge in her design frame, wound to `down` (0..1): the arms turned about the pivot's axis across her.</summary>
    public static void Tip(SpadeSpec S, double down, double[] o)
    {
        double a = S.down * down;
        double c = Math.Cos(a), s = Math.Sin(a);
        double tx = S.tip[0], ty = S.tip[1], tz = S.tip[2];
        // (A turn about x: up goes toward her tail, +z.)
        o[0] = S.pivot[0] + tx;
        o[1] = S.pivot[1] + ty * c - tz * s;
        o[2] = S.pivot[2] + ty * s + tz * c;
    }

    /// <summary>The ground's share of the rating where the blade is: soft enough to dig, firm enough to hold.</summary>
    public static double Soil(SpadeSpec S, double soft)
    {
        var pts = S.soil;
        if (soft <= pts[0][0]) return pts[0][1];
        for (int i = 1; i < pts.Length; i++)
        {
            double x1 = pts[i][0], y1 = pts[i][1];
            if (soft <= x1)
            {
                double x0 = pts[i - 1][0], y0 = pts[i - 1][1];
                return y0 + (y1 - y0) * (soft - x0) / (x1 - x0);
            }
        }
        return pts[^1][1];
    }

    /// <summary>What her spade holds now, biting at world (x, z) (N).</summary>
    public static double Hold(SpadeSpec S, SpadeState sp, Ground ground, double x, double z)
    {
        double set = S.setFrom + (1 - S.setFrom) * Math.Min(1, Math.Max(0, sp.sink));
        int surf = ground.Surface(x, z);
        double bySurface = surf >= 0 && surf < S.surface.Length ? S.surface[surf] : 1;
        return S.rated * set * Soil(S, ground.Softness(x, z)) * bySurface;
    }

    /// <summary>Winds her spade toward where it is wanted (in each of her steps). Folded past half way, it lets go of the ground.</summary>
    public static void Wind(SpadeSpec S, SpadeState sp, double dt)
    {
        if (sp.down == sp.want) return;
        double step = dt / S.wind;
        sp.down = sp.want > sp.down ? Math.Min(sp.want, sp.down + step) : Math.Max(sp.want, sp.down - step);
        if (sp.down < 0.9)
        {
            sp.at = null;
            sp.sink = 0;
        }
    }

    /// <summary>Is her spade moving, or holding against a pull (so she must not sleep)?</summary>
    public static bool Busy(TruckState t)
    {
        var sp = t.spade;
        return sp != null && (sp.down != sp.want || sp.load > 0);
    }
}
