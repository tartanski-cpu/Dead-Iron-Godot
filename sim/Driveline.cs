using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// A grippy coupling between spinning things (sim/driveline.ts): it fights the slip
/// sum(a[i] x speed[i]) + b with k per unit of slip, up to `limit`.
/// </summary>
public sealed class Coupling
{
    public double[] a;
    public double b, k, limit;
    /// <summary>Out: what it carried this step (signed), and whether it slipped at its limit.</summary>
    public double @out;
    public bool slipping;
    public Coupling(double[] a, double b, double k, double limit) { this.a = a; this.b = b; this.k = k; this.limit = limit; }
}

/// <summary>
/// The driveline as a small network of spinning things joined by couplings (the clutch, the
/// transfer box, the diff lock, each tyre, each brake, rolling and mud, engine friction), solved
/// all at once for the speeds at the END of the step (implicit Euler), so a locked differential is
/// truly locked and nothing shakes. A coupling that would need more than its limit is held at its
/// limit (it slips) and the equations solved again; a few rounds settle which slip. Port of
/// sim/driveline.ts, line for line.
/// </summary>
public static class Driveline
{
    public static double[] Solve(double[] inertia, double[] omega, double[] torque, List<Coupling> couplings, double dt)
    {
        int n = inertia.Length;
        var state = new sbyte[couplings.Count];
        var x = (double[])omega.Clone();
        var m = new double[n, n];
        var rhs = new double[n];
        for (int round = 0; round < 8; round++)
        {
            Array.Clear(m);
            for (int i = 0; i < n; i++)
            {
                m[i, i] = inertia[i] / dt;
                rhs[i] = inertia[i] / dt * omega[i] + torque[i];
            }
            for (int ci = 0; ci < couplings.Count; ci++)
            {
                var c = couplings[ci];
                if (c.limit <= 0) continue;
                if (state[ci] == 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (c.a[i] == 0) continue;
                        rhs[i] -= c.k * c.b * c.a[i];
                        for (int j = 0; j < n; j++) if (c.a[j] != 0) m[i, j] += c.k * c.a[i] * c.a[j];
                    }
                }
                else for (int i = 0; i < n; i++) if (c.a[i] != 0) rhs[i] -= state[ci] * c.limit * c.a[i];
            }
            x = Gauss(m, (double[])rhs.Clone(), n);
            bool changed = false;
            for (int ci = 0; ci < couplings.Count; ci++)
            {
                var c = couplings[ci];
                if (c.limit <= 0) continue;
                double s = c.b;
                for (int i = 0; i < n; i++) s += c.a[i] * x[i];
                double want = c.k * s;
                if (state[ci] == 0)
                {
                    if (Math.Abs(want) > c.limit) { state[ci] = (sbyte)(want > 0 ? 1 : -1); changed = true; }
                }
                else if (want * state[ci] < c.limit)
                {
                    if (want * state[ci] < c.limit * 0.999) { state[ci] = 0; changed = true; }
                }
            }
            if (!changed) break;
        }
        for (int ci = 0; ci < couplings.Count; ci++)
        {
            var c = couplings[ci];
            if (c.limit <= 0) { c.@out = 0; c.slipping = false; continue; }
            double s = c.b;
            for (int i = 0; i < n; i++) s += c.a[i] * x[i];
            c.slipping = state[ci] != 0;
            c.@out = state[ci] != 0 ? state[ci] * c.limit : Math.Max(-c.limit, Math.Min(c.limit, c.k * s));
        }
        return x;
    }

    /// <summary>Gaussian elimination with pivoting (the matrix is small and well behaved). Works on `m` in place.</summary>
    static double[] Gauss(double[,] m, double[] rhs, int n)
    {
        for (int col = 0; col < n; col++)
        {
            int p = col;
            for (int r = col + 1; r < n; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[p, col])) p = r;
            if (p != col)
            {
                for (int c = 0; c < n; c++) (m[p, c], m[col, c]) = (m[col, c], m[p, c]);
                (rhs[p], rhs[col]) = (rhs[col], rhs[p]);
            }
            double d = m[col, col];
            for (int r = col + 1; r < n; r++)
            {
                double f = m[r, col] / d;
                if (f == 0) continue;
                for (int c = col; c < n; c++) m[r, c] -= f * m[col, c];
                rhs[r] -= f * rhs[col];
            }
        }
        var x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = rhs[r];
            for (int c = r + 1; c < n; c++) s -= m[r, c] * x[c];
            x[r] = s / m[r, r];
        }
        return x;
    }
}
