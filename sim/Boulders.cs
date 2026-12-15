using System;
using System.Collections.Generic;
using static DeadIron.Sim.M;

namespace DeadIron.Sim;

/// <summary>
/// ROCK GARDENS (the web game's sim/boulders.ts, change set 457: the Rubicon's Big Sluice), its
/// questions ported line for line. The stones and slabs themselves are made by the web game from the
/// route and a fixed random stream, and exported with the place (tools/export/place.test.ts), so they
/// are the same stones here.
///
/// Each stone is a SPHERE of granite, its centre below the ground so only its cap shows. A tyre meets
/// it as a round against a round in the wheel's upright plane (`Against`): a stone higher than about a
/// wheel's radius is a wall, a lower one is climbed, and a tyre on its shoulder is pushed off sideways.
/// A SLAB (a granite sheet or ledge) is an upright box with rounded edges, its top a plane, met by
/// points round the lower part of the tread. Her body's points are pushed out of a stone along its
/// normal, with friction (`Push`). Kept in plain arrays with a 4 m grid by place: no garbage.
/// </summary>
public sealed class Boulders
{
    public readonly double[] BX, BY, BZ, BR;
    public readonly double[] SX, SZ, SC, SS, SA, SB, ST, SGX, SGZ, SE, SCR, SD;
    /// <summary>A tyre's grip on dry granite (CONFIG.rockGardens.mu) and the deepest a body point is felt inside a stone (`deepest`).</summary>
    public readonly double Mu, Deepest;
    const double CELL = 4;
    readonly Dictionary<long, List<int>> grid = new(), sgrid = new();
    readonly double biggest;

    static long Key(long i, long j) => (i + 4096) * 8192 + (j + 4096);

    /// <param name="stones">Each stone's centre and radius (x, y, z, r), in the ground's own frame.</param>
    /// <param name="slabs">Each slab's x, z, cos, sin, a, b, top, gx, gz, edge, corner, dome.</param>
    public Boulders(List<double[]> stones, List<double[]> slabs, double mu, double deepest)
    {
        Mu = mu; Deepest = deepest;
        int n = stones.Count, m = slabs.Count;
        BX = new double[n]; BY = new double[n]; BZ = new double[n]; BR = new double[n];
        for (int i = 0; i < n; i++)
        {
            var s = stones[i];
            BX[i] = s[0]; BY[i] = s[1]; BZ[i] = s[2]; BR[i] = s[3];
            biggest = Math.Max(biggest, s[3]);
            File(grid, i, s[0], s[2], s[3]);
        }
        SX = new double[m]; SZ = new double[m]; SC = new double[m]; SS = new double[m]; SA = new double[m]; SB = new double[m];
        ST = new double[m]; SGX = new double[m]; SGZ = new double[m]; SE = new double[m]; SCR = new double[m]; SD = new double[m];
        for (int i = 0; i < m; i++)
        {
            var s = slabs[i];
            SX[i] = s[0]; SZ[i] = s[1]; SC[i] = s[2]; SS[i] = s[3]; SA[i] = s[4]; SB[i] = s[5];
            ST[i] = s[6]; SGX[i] = s[7]; SGZ[i] = s[8]; SE[i] = s[9]; SCR[i] = s[10]; SD[i] = s[11];
            File(sgrid, i, s[0], s[1], Math.Sqrt(s[4] * s[4] + s[5] * s[5]) + s[9]);
        }
    }

    static void File(Dictionary<long, List<int>> into, int n, double x, double z, double r)
    {
        for (long i = (long)Math.Floor((x - r) / CELL); i <= (long)Math.Floor((x + r) / CELL); i++)
            for (long j = (long)Math.Floor((z - r) / CELL); j <= (long)Math.Floor((z + r) / CELL); j++)
            {
                long k = Key(i, j);
                if (!into.TryGetValue(k, out var l)) into[k] = l = new List<int>();
                l.Add(n);
            }
    }

    // A slab's solid at a point of its own frame (lx along, lz across): how far out of its rounded-plan core
    // (`out`, with the way out dx, dz), its top there and that top's slope.
    double shOut, shDx, shDz, shTop, shGx, shGz;
    void Shape(int s, double lx, double lz)
    {
        double c = SCR[s];
        double qx = Math.Abs(lx) - (SA[s] - c), qz = Math.Abs(lz) - (SB[s] - c);
        double ox = Math.Max(qx, 0), oz = Math.Max(qz, 0);
        double o = len2(ox, oz);
        if (o > 1e-9)
        {
            shOut = o - c;
            shDx = sign(lx) * ox / o;
            shDz = sign(lz) * oz / o;
        }
        else
        {
            shOut = Math.Max(qx, qz) - c;
            double sx = sign(lx), sz = sign(lz);
            shDx = qx >= qz ? (sx != 0 ? sx : 1) : 0;
            shDz = qx >= qz ? 0 : (sz != 0 ? sz : 1);
        }
        double A = SA[s] + SE[s], B = SB[s] + SE[s];
        double u = lx / A, v = lz / B;
        double rho = u * u + v * v;
        double dome = rho < 1 ? SD[s] * (1 - rho) : 0;
        shTop = ST[s] + SGX[s] * lx + SGZ[s] * lz + dome - SE[s];
        shGx = SGX[s] - (rho < 1 ? 2 * SD[s] * lx / (A * A) : 0);
        shGz = SGZ[s] - (rho < 1 ? 2 * SD[s] * lz / (B * B) : 0);
    }

    /// <summary>A slab's shape at (lx, lz) of its own frame, for the drawing (the web game's `slabShape`): how far out of its core
    /// and which way, and its top there.</summary>
    public (double Out, double Dx, double Dz, double Top) SlabShape(int s, double lx, double lz)
    {
        Shape(s, lx, lz);
        return (shOut, shDx, shDz, shTop);
    }

    int slabWin = -1;
    double slabH;
    /// <summary>The top of the slabs at (x, z) (-infinity where there is none).</summary>
    public double SlabTop(double x, double z)
    {
        slabWin = -1;
        if (SX.Length == 0) return double.NegativeInfinity;
        if (!sgrid.TryGetValue(Key((long)Math.Floor(x / CELL), (long)Math.Floor(z / CELL)), out var l)) return double.NegativeInfinity;
        double top = double.NegativeInfinity;
        int win = -1;
        double wl = 0, wz = 0;
        for (int q = 0; q < l.Count; q++)
        {
            int s = l[q];
            double dx = x - SX[s], dz = z - SZ[s];
            double lx = dx * SC[s] + dz * SS[s], lz = -dx * SS[s] + dz * SC[s];
            Shape(s, lx, lz);
            double e = SE[s];
            double h = Math.Max(0, shOut);
            if (h >= e) continue;
            double y = shTop + Math.Sqrt(e * e - h * h);
            if (y <= top) continue;
            top = y; win = s; wl = lx; wz = lz;
        }
        if (win >= 0)
        {
            Shape(win, wl, wz);
            slabWin = win;
            slabH = Math.Max(0, shOut);
        }
        return top;
    }

    void SlabNormal(double[] o)
    {
        int s = slabWin;
        double nx, ny, nz;
        if (slabH < 1e-6) { nx = -shGx; ny = 1; nz = -shGz; }
        else
        {
            double e = SE[s];
            nx = shDx * slabH; nz = shDz * slabH;
            ny = Math.Sqrt(Math.Max(0, e * e - slabH * slabH));
        }
        double m = len3(nx, ny, nz);
        nx /= m; ny /= m; nz /= m;
        o[0] = nx * SC[s] - nz * SS[s];
        o[1] = ny;
        o[2] = nx * SS[s] + nz * SC[s];
    }

    /// <summary>Whether any stone or slab is within `r` m of (x, z).</summary>
    public bool Near(double x, double z, double r)
    {
        if (BX.Length == 0 && SX.Length == 0) return false;
        for (long i = (long)Math.Floor((x - r) / CELL); i <= (long)Math.Floor((x + r) / CELL); i++)
            for (long j = (long)Math.Floor((z - r) / CELL); j <= (long)Math.Floor((z + r) / CELL); j++)
                if (grid.ContainsKey(Key(i, j)) || sgrid.ContainsKey(Key(i, j))) return true;
        return false;
    }

    /// <summary>Where a stone holds a wheel up (set by `Against`): the height under the wheel's centre it would rest at, as the ground's; where they touch; the push.</summary>
    public double HoldGround;
    public readonly double[] HoldP = new double[3], HoldN = { 0, 1, 0 };

    /// <summary>A round tyre against the stones and slabs: wheel centre over (hx, hz) (`hy` its mounting's
    /// height), radius `R`, axle across (ax, az) (level, unit), tread `hw` each side. The highest wins.</summary>
    public bool Against(double hx, double hy, double hz, double R, double ax, double az, double hw)
    {
        if (BX.Length == 0 && SX.Length == 0) return false;
        double best = double.NegativeInfinity;
        double reachOut = R + biggest;
        long i0 = (long)Math.Floor((hx - reachOut) / CELL), i1 = (long)Math.Floor((hx + reachOut) / CELL);
        long j0 = (long)Math.Floor((hz - reachOut) / CELL), j1 = (long)Math.Floor((hz + reachOut) / CELL);
        double fx = -az, fz = ax;
        for (long i = i0; i <= i1; i++)
            for (long j = j0; j <= j1; j++)
            {
                if (!grid.TryGetValue(Key(i, j), out var l)) continue;
                for (int q = 0; q < l.Count; q++)
                {
                    int b = l[q];
                    double r = BR[b];
                    double dx = hx - BX[b], dz = hz - BZ[b];
                    double across = dx * ax + dz * az;
                    double @out = Math.Abs(across) - hw;
                    if (@out >= r) continue;
                    double re = @out > 0 ? Math.Sqrt(r * r - @out * @out) : r;
                    double s = dx * fx + dz * fz;
                    double reach = R + re;
                    if (Math.Abs(s) >= reach) continue;
                    double yc = BY[b] + Math.Sqrt(reach * reach - s * s);
                    if (yc <= best || hy - yc > 1) continue;
                    best = yc;
                    double lat = @out > 0 ? sign(across) * @out : 0;
                    double k = re / reach;
                    double px = BX[b] + ax * lat + fx * s * k, pz = BZ[b] + az * lat + fz * s * k;
                    double py = BY[b] + (yc - BY[b]) * k;
                    HoldP[0] = px; HoldP[1] = py; HoldP[2] = pz;
                    HoldN[0] = (px - BX[b]) / r; HoldN[1] = (py - BY[b]) / r; HoldN[2] = (pz - BZ[b]) / r;
                }
            }
        if (SX.Length > 0)
            for (int li = -1; li <= 1; li++)
                for (int k = -5; k <= 5; k++)
                {
                    double phi = k * 0.25;
                    double sp = Math.Sin(phi) * R;
                    double xs = hx + ax * li * hw + fx * sp, zs = hz + az * li * hw + fz * sp;
                    double t = SlabTop(xs, zs);
                    if (slabWin < 0) continue;
                    double yc = t + Math.Cos(phi) * R;
                    if (yc <= best || hy - yc > 1) continue;
                    best = yc;
                    HoldP[0] = xs; HoldP[1] = t; HoldP[2] = zs;
                    SlabNormal(HoldN);
                }
        if (double.IsNegativeInfinity(best)) return false;
        HoldGround = best - R;
        return true;
    }

    /// <summary>The surface normal of the stone last found by `Push`.</summary>
    public readonly double[] PushN = { 0, 1, 0 };

    /// <summary>A point of her body against the stones: how far inside the deepest (m), its normal in `PushN`; 0 for none.</summary>
    public double Push(double x, double y, double z)
    {
        long ck = Key((long)Math.Floor(x / CELL), (long)Math.Floor(z / CELL));
        double deepest = 0;
        if (SX.Length > 0 && sgrid.TryGetValue(ck, out var sl))
            for (int q = 0; q < sl.Count; q++)
            {
                int s = sl[q];
                double dx = x - SX[s], dz = z - SZ[s];
                double lx = dx * SC[s] + dz * SS[s], lz = -dx * SS[s] + dz * SC[s];
                double e = SE[s];
                Shape(s, lx, lz);
                double hp = shOut, qy = y - shTop;
                if (hp >= e || qy >= e) continue;
                double depth, nx = 0, ny = 0, nz = 0;
                if (hp <= 0 && qy <= 0)
                {
                    depth = e - Math.Max(hp, qy);
                    if (qy >= hp) ny = 1;
                    else { nx = shDx; nz = shDz; }
                }
                else
                {
                    double oh = Math.Max(hp, 0), oy = Math.Max(qy, 0);
                    double d = len2(oh, oy);
                    if (d >= e) continue;
                    depth = e - d;
                    nx = shDx * oh / d; ny = oy / d; nz = shDz * oh / d;
                }
                if (depth <= deepest) continue;
                deepest = depth;
                PushN[0] = nx * SC[s] - nz * SS[s];
                PushN[1] = ny;
                PushN[2] = nx * SS[s] + nz * SC[s];
            }
        if (BX.Length == 0 || !grid.TryGetValue(ck, out var l)) return deepest;
        for (int q = 0; q < l.Count; q++)
        {
            int b = l[q];
            double dx = x - BX[b], dy = y - BY[b], dz = z - BZ[b];
            double d2 = dx * dx + dy * dy + dz * dz;
            double r = BR[b];
            if (d2 >= r * r) continue;
            double d = Math.Sqrt(d2);
            double depth = r - d;
            if (depth <= deepest || d < 1e-6) continue;
            deepest = depth;
            PushN[0] = dx / d; PushN[1] = dy / d; PushN[2] = dz / d;
        }
        return deepest;
    }

    /// <summary>The top of the stones and slabs at (x, z) (-infinity where there are none): where your feet stand.</summary>
    public double Top(double x, double z)
    {
        double top = SlabTop(x, z);
        if (BX.Length == 0 || !grid.TryGetValue(Key((long)Math.Floor(x / CELL), (long)Math.Floor(z / CELL)), out var l)) return top;
        for (int q = 0; q < l.Count; q++)
        {
            int b = l[q];
            double dx = x - BX[b], dz = z - BZ[b];
            double h2 = BR[b] * BR[b] - dx * dx - dz * dz;
            if (h2 > 0) top = Math.Max(top, BY[b] + Math.Sqrt(h2));
        }
        return top;
    }
}
