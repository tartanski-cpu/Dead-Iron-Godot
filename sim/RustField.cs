using System;

namespace DeadIron.Sim;

/// <summary>
/// WHERE RUST IS DEEPEST (the web game's sim/rustField.ts, line for line): one smooth field over every truck's
/// design frame, 0..1, lowest where the rust has eaten deepest. A part's metal is rusted THROUGH where the field is
/// under `HoleCut`, THICK scale where it is under `ThickCut`, and its paint gone to surface rust under `BloomCut`.
/// The rules (sim/Restore.cs) and the drawing (shaders/rust.gdshaderinc) work out the SAME field from the same
/// whole-number hash: change both together, or the holes seen and the holes the tools find part company.
/// </summary>
public static class RustField
{
    static RestoreConfig R => Data.Config.restore;

    public static double Hash(int i, int j, int k)
    {
        unchecked
        {
            uint h = ((uint)(i + 4096) * 0x8da6b343u) ^ ((uint)(j + 4096) * 0xd8163841u) ^ ((uint)(k + 4096) * 0xcb1ab31fu);
            // (Math.imul's sign does not show: the shift here is the web's `>>>`.)
            h = (h ^ (h >> 13)) * 0x2c1b3c6du;
            h ^= h >> 16;
            return h / 4294967296.0;
        }
    }

    static double Noise(double x, double y, double z)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y), k = (int)Math.Floor(z);
        double u = x - i, v = y - j, w = z - k;
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); w = w * w * (3 - 2 * w);
        double L(int a, int b) { double h = Hash(i, a, b); return h + (Hash(i + 1, a, b) - h) * u; }
        double p = L(j, k), q = L(j + 1, k), r = L(j, k + 1), s = L(j + 1, k + 1);
        double ab = p + (q - p) * v, cd = r + (s - r) * v;
        return ab + (cd - ab) * w;
    }

    /// <summary>The field at a point of her design frame (m).</summary>
    public static double At(double x, double y, double z)
    {
        var F = R.field;
        return F.coarse * Noise(x * F.coarseScale, y * F.coarseScale, z * F.coarseScale) + (1 - F.coarse) * Noise(x * F.fineScale + 17.3, y * F.fineScale + 5.1, z * F.fineScale + 11.7);
    }

    static double Smooth(double a, double b, double x) { double t = Math.Min(1, Math.Max(0, (x - a) / (b - a))); return t * t * (3 - 2 * t); }

    /// <summary>How much a point is a place where rust starts (0..1): a panel's edge, an upright one's bottom, low on her. `b` is the drawing's rust box.</summary>
    public static double Prone(double b0, double b1, double b2, double b3, double y)
    {
        var E = R.prone;
        double p = (1 - Smooth(E.lowFrom, E.lowTo, y)) * E.low;
        if (b0 + b1 > 1e-4)
        {
            bool lying = b2 > 50;
            double loB = lying ? b2 - 100 : b2;
            double e = Math.Min(Math.Min(b0, b1), Math.Min(loB, b3));
            double edge = (1 - Smooth(0, E.edge, e)) * E.edgeWeight;
            double bottom = lying ? 0 : (1 - Smooth(0, E.bottom, b0)) * E.bottomWeight;
            p += Math.Max(edge, bottom);
        }
        return Math.Min(1, p);
    }

    /// <summary>The field where rust has started, at a point with its `Prone`.</summary>
    public static double RustAt(double x, double y, double z, double prone) => At(x, y, z) + R.prone.strength * (R.prone.mean - prone);

    static double[] table;
    static readonly object gate = new();
    /// <summary>The field's value under which `share` of a surface lies, from a table worked out once from a fixed stream of points.</summary>
    public static double CutFor(double share)
    {
        if (!(share > 0)) return -1;
        lock (gate)
            if (table == null)
            {
                const int n = 40000;
                var vals = new double[n];
                uint s = 12345;
                double Rnd() { unchecked { s = s * 1103515245u + 12345u; } return s / 4294967296.0 * 6 - 3; }
                for (int k = 0; k < n; k++) { double a = Rnd(), b = Rnd(), c = Rnd(); vals[k] = At(a, b, c); }
                Array.Sort(vals);
                var t = new double[101];
                for (int k = 0; k <= 100; k++) t[k] = vals[Math.Min(n - 1, (int)Math.Floor(k / 100.0 * (n - 1)))];
                table = t;
            }
        double x = Math.Min(1, share) * 100;
        int i = Math.Min(99, (int)Math.Floor(x));
        return table[i] + (table[i + 1] - table[i]) * (x - i);
    }

    /// <summary>The cut under which the paint has gone to surface rust, by how rusty a part is (0..1): -1 none.</summary>
    public static double BloomCut(double rust)
    {
        var B = R.prone.bloom;
        return CutFor(B.most * Math.Max(0, Math.Min(1, (rust - B.from) / (1 - B.from))));
    }

    /// <summary>The cut under which a part is rusted through (`holes` 0..1): -1 none.</summary>
    public static double HoleCut(double holes) => holes > 0 ? CutFor(holes * R.holeShare) : -1;

    /// <summary>The cut under which its rust is thick scale, round every hole and more the rustier it is: -1 none.</summary>
    public static double ThickCut(double rust, double holes)
    {
        var T = R.thick;
        double share = holes * R.holeShare + T.share * Math.Max(0, (rust - T.from) / (1 - T.from));
        return share > 0 ? CutFor(Math.Min(T.most, share)) : -1;
    }
}
