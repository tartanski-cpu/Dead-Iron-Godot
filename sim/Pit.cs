using System;

namespace DeadIron.Sim;

/// <summary>
/// THE BARN'S INSPECTION PIT (the web game's world/pit.ts and the pit's part of sim/terrain.ts
/// groundHeight, inPit, keepInPit; line for line): a walk-in pit down the middle of one bay, steps
/// at its back end. Laid out in the barn's own frame (x across, +z to the back wall, the open front
/// at -depth / 2); the barn stands at (bx, bz) turned by yaw, its floor at `floor` (the survey at its
/// middle). Numbers from data/barn/barn.json "pit" (the web game's CONFIG.made.barn.pit).
/// </summary>
public sealed class Pit
{
    /// <summary>Its middle across the barn and half its width; its front and back ends (barn frame, m).</summary>
    public double x, half, from, to;
    /// <summary>How deep its floor is below the barn's floor, how many treads climb out, each tread's length and rise (m).</summary>
    public double depth, run, rise;
    public int steps;
    /// <summary>Feet more than this below the floor are down in it (kept between its walls, `body` m off them).</summary>
    public double deep = 0.9, body = 0.22;
    /// <summary>The barn: its middle, its turn, its floor's height.</summary>
    public double bx, bz, yaw, floor;

    double cs, sn;
    // The pit's mouth as a box in the place's axes: all but a few points are passed by four comparisons.
    double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;

    /// <summary>Works out what the tests below need, once its numbers are in.</summary>
    public Pit Ready()
    {
        cs = Math.Cos(yaw); sn = Math.Sin(yaw);
        foreach (var lx in new[] { x - half, x + half })
            foreach (var lz in new[] { from, to })
            {
                ToWorld(lx, lz, out var wx, out var wz);
                minX = Math.Min(minX, wx); maxX = Math.Max(maxX, wx);
                minZ = Math.Min(minZ, wz); maxZ = Math.Max(maxZ, wz);
            }
        return this;
    }

    /// <summary>The web game's barnPlan.ts toWorld / toBarn.</summary>
    public void ToWorld(double lx, double lz, out double wx, out double wz) { wx = bx + lx * cs + lz * sn; wz = bz - lx * sn + lz * cs; }
    public void ToBarn(double wx, double wz, out double lx, out double lz) { double ox = wx - bx, oz = wz - bz; lx = ox * cs - oz * sn; lz = ox * sn + oz * cs; }

    /// <summary>Whether a point of the barn's frame is over the pit's mouth.</summary>
    public bool Over(double lx, double lz) => lx > x - half && lx < x + half && lz > from && lz < to;

    /// <summary>How far below the barn's floor the ground is at a point of the barn's frame: 0 off the pit, a tread's depth on the steps, else its floor's.</summary>
    public double Drop(double lx, double lz)
    {
        if (!Over(lx, lz)) return 0;
        // (Tread 0 is the top one, at the pit's back end.)
        int k = (int)Math.Floor((to - lz) / run);
        return k < steps ? (k + 1) * rise : depth;
    }

    /// <summary>The ground's height over the pit (the floor less its drop), or NaN where (x, z) is not over it.</summary>
    public double HeightAt(double wx, double wz)
    {
        if (!(wx > minX && wx < maxX && wz > minZ && wz < maxZ)) return double.NaN;
        ToBarn(wx, wz, out var lx, out var lz);
        double d = Drop(lx, lz);
        return d > 0 ? floor - d : double.NaN;
    }

    /// <summary>Down in it: over its mouth with your feet more than `deep` below the floor.</summary>
    public bool In(double wx, double wz, double feet)
    {
        if (feet > floor - deep) return false;
        ToBarn(wx, wz, out var lx, out var lz);
        return Over(lx, lz);
    }

    /// <summary>Kept between its walls while down in it: (x, z) moved to `body` inside its sides and front end; its back end is its steps.</summary>
    public void KeepIn(ref double wx, ref double wz)
    {
        ToBarn(wx, wz, out var lx, out var lz);
        double cx = Math.Clamp(lx, x - half + body, x + half - body);
        double cz = Math.Max(lz, from + body);
        if (cx == lx && cz == lz) return;
        ToWorld(cx, cz, out wx, out wz);
    }
}
