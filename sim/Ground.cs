using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>A solid upright (a post, a tree's trunk): the trucks' bumpers and sides are pushed out of it.</summary>
public sealed class Obstacle { public double x, z, r; public double? top; }

/// <summary>Something a winch hook can be made fast to: a post, a tree.</summary>
public sealed class Anchor { public string id, kind; public double x, z; }

/// <summary>
/// The ground as the model asks it (the web game's sim/terrain.ts): height, softness (0 hard,
/// 1 bog), surface (0 grass, 1 gravel, 2 tarmac/concrete, 3 a track's earth), the solid uprights
/// near a point, and the anchors. One implementation reads a grid (GridGround); a place is data.
/// </summary>
public abstract class Ground
{
    /// <summary>The surveyed ground's height (m).</summary>
    public abstract double SurveyHeight(double x, double z);
    /// <summary>What everything that stands or rolls reads (the survey, less a pit where there is one).</summary>
    public virtual double Height(double x, double z) => SurveyHeight(x, z);
    /// <summary>The ground's softness as the wheels feel it (the web's `groundSoftness`: the designed softness with no weather).</summary>
    public abstract double Softness(double x, double z);
    public abstract int Surface(double x, double z);
    /// <summary>A rock garden's stones and slabs on this ground, in its own frame (sim/Boulders.cs); null for none.</summary>
    public Boulders Rocks;
    /// <summary>The fallen trees across the tracks (sim/Logs.cs), or null.</summary>
    public Logs Fallen;

    /// <summary>The ground's up (unit), from the heights 0.4 m either side (sim/terrain.ts groundNormal).</summary>
    public void Normal(double x, double z, double[] o)
    {
        const double e = 0.4;
        double dx = (Height(x + e, z) - Height(x - e, z)) / (2 * e);
        double dz = (Height(x, z + e) - Height(x, z - e)) / (2 * e);
        double l = M.len3(dx, 1, dz);
        o[0] = -dx / l; o[1] = 1 / l; o[2] = -dz / l;
    }

    // ---- solid uprights, by an 8 m grid (asked by place, never all of them: there may be thousands) ----
    const double GRID = 8;
    readonly Dictionary<(long, long), List<Obstacle>> grid = new();
    public void AddObstacle(Obstacle o)
    {
        var k = ((long)Math.Floor(o.x / GRID), (long)Math.Floor(o.z / GRID));
        if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<Obstacle>();
        list.Add(o);
    }
    public List<Obstacle> ObstaclesNear(double x, double z, double r, List<Obstacle> o)
    {
        o.Clear();
        if (!double.IsFinite(x + z + r) || r > 1000 || Math.Abs(x) > 1e7 || Math.Abs(z) > 1e7) return o;
        for (long gz = (long)Math.Floor((z - r) / GRID); gz <= (long)Math.Floor((z + r) / GRID); gz++)
            for (long gx = (long)Math.Floor((x - r) / GRID); gx <= (long)Math.Floor((x + r) / GRID); gx++)
                if (grid.TryGetValue((gx, gz), out var list)) o.AddRange(list);
        return o;
    }

    // ---- anchors ----
    public readonly Dictionary<string, Anchor> Anchors = new();
    /// <summary>The ids in Anchors that are ground anchors of the kit (sim/Planks.cs UseKitAnchors), so the trees need not be looked through each tick.</summary>
    public readonly HashSet<string> KitAnchors = new();
    public static double AnchorHeight(string kind) => kind == "post" ? 0.75 : kind == "tree" ? 0.6 : 0.1;
    public Anchor AnchorById(string id) => id != null && Anchors.TryGetValue(id, out var a) ? a : null;
    /// <summary>Where the cable goes round an anchor (world).</summary>
    public double[] AnchorPoint(Anchor a) => new[] { a.x, Height(a.x, a.z) + AnchorHeight(a.kind), a.z };

    /// <summary>Still water: a pool (x, z, radius, level) stands at its level within its radius.</summary>
    public readonly List<double[]> Pools = new();

    /// <summary>The place's water (sim/Water.cs, the web's sim/water.ts), when it has been loaded: then it answers WaterAt, its own pools too.</summary>
    public WaterMap Water;

    /// <summary>Water at a point (the web's waterAt; pools only so far, no burns, lakes or sea): its surface, depth over the ground and current.</summary>
    public virtual bool WaterAt(double x, double z, out double surface, out double depth, out double cx, out double cz)
    {
        // (A place's own water, rivers, lakes and pools, where it has been given: sim/Water.cs.)
        if (Water != null) return Water.At(x, z, out surface, out depth, out cx, out cz);
        surface = depth = cx = cz = 0;
        bool found = false;
        foreach (var p in Pools)
        {
            if (M.len2(p[0] - x, p[1] - z) < p[2] && (!found || p[3] > surface)) { surface = p[3]; found = true; }
        }
        if (!found) return false;
        depth = Math.Max(0, surface - Height(x, z));
        return true;
    }
}

/// <summary>
/// The ground on a square grid of heights (each cell split on the diagonal from its (+x, -z)
/// corner to its (-x, +z) corner, as the web game's), with softness and surface on a grid of
/// their own, centred on the origin.
/// </summary>
public sealed class GridGround : Ground
{
    readonly float[] H;
    readonly byte[] S, SURF;
    readonly int nx, nz, softNx, softNz;
    readonly double cell, softCell, halfX, halfZ, softHalfX, softHalfZ;

    /// <param name="heights">nx by nz heights (m), row by row from -z.</param>
    /// <param name="softness">softNx by softNz, 0..255 (bog at 255).</param>
    /// <param name="surface">softNx by softNz.</param>
    public GridGround(float[] heights, int nx, int nz, double cell, byte[] softness, byte[] surface, int softNx, int softNz, double softCell)
    {
        H = heights; this.nx = nx; this.nz = nz; this.cell = cell;
        S = softness; SURF = surface; this.softNx = softNx; this.softNz = softNz; this.softCell = softCell;
        halfX = (nx - 1) * cell / 2; halfZ = (nz - 1) * cell / 2;
        softHalfX = (softNx - 1) * softCell / 2; softHalfZ = (softNz - 1) * softCell / 2;
    }

    public override double SurveyHeight(double x, double z)
    {
        double fc = M.clamp((x + halfX) / cell, 0, nx - 1.0001);
        double fr = M.clamp((z + halfZ) / cell, 0, nz - 1.0001);
        int c = (int)Math.Floor(fc), r = (int)Math.Floor(fr);
        double u = fc - c, v = fr - r;
        double h00 = H[r * nx + c], h10 = H[r * nx + c + 1], h01 = H[(r + 1) * nx + c], h11 = H[(r + 1) * nx + c + 1];
        if (u + v <= 1) return h00 + u * (h10 - h00) + v * (h01 - h00);
        return h11 + (1 - u) * (h01 - h11) + (1 - v) * (h10 - h11);
    }

    public override double Softness(double x, double z)
    {
        double fc = M.clamp((x + softHalfX) / softCell, 0, softNx - 1.0001);
        double fr = M.clamp((z + softHalfZ) / softCell, 0, softNz - 1.0001);
        int c = (int)Math.Floor(fc), r = (int)Math.Floor(fr);
        double u = fc - c, v = fr - r;
        int i = r * softNx + c;
        return ((S[i] * (1 - u) + S[i + 1] * u) * (1 - v) + (S[i + softNx] * (1 - u) + S[i + softNx + 1] * u) * v) / 255;
    }

    public override int Surface(double x, double z)
    {
        int c = (int)M.round((x + softHalfX) / softCell), r = (int)M.round((z + softHalfZ) / softCell);
        if (c < 0 || r < 0 || c >= softNx || r >= softNz) return 0;
        return SURF[r * softNx + c];
    }
}
