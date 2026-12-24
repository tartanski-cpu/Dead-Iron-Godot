using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>A dent (the web game's Dent): where its middle is (her design frame), which way it was pushed, how wide (m) and how deep.</summary>
public sealed class Dent { public double x, y, z, ix, iy, iz, r, depth; }

/// <summary>
/// A wreck's dents (the web game's view/truck/wreckage.ts `dealDents`): dealt over the outside of her body from her
/// number and her age, so a wreck's are always the same ones, and a door off her takes its own dents to another truck.
/// They are named by what they are dealt from, `kind|number|age` (PartLook.dents): nothing else has to be kept.
/// Dealt over the skin's points, which are not quite the web's: a given wreck's dents are elsewhere on her there.
/// </summary>
public static class Dents
{
    public static string Name(string kind, Decay d) => FormattableString.Invariant($"{kind}|{d.seed:R}|{d.age:R}");

    static readonly Dictionary<string, Dent[]> dealt = new();
    static readonly Dent[] NONE = Array.Empty<Dent>();

    public static Dent[] Of(string name)
    {
        if (string.IsNullOrEmpty(name)) return NONE;
        lock (dealt)
        {
            if (dealt.TryGetValue(name, out var d)) return d;
            var p = name.Split('|');
            return dealt[name] = p.Length < 3 ? NONE : Deal(p[0], double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), double.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    static readonly int[][] FACES = { new[] { 1, 0, 0 }, new[] { -1, 0, 0 }, new[] { 1, 0, 0 }, new[] { -1, 0, 0 }, new[] { 0, 0, -1 }, new[] { 0, 0, 1 }, new[] { 0, 1, 0 } };
    const double CELL = 0.25;

    static Dent[] Deal(string kind, double seed, double age)
    {
        var W = Data.Config.decay.wreck;
        var S = SkinData.Of(kind);
        if (W == null || S == null) return NONE;
        var r = Decay.Stream(seed * 7 + 13);
        // Her body's painted sheet: the points a dent may start from.
        var pts = new List<int>();
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var g in S.groups)
        {
            if (!g.OnHer || g.glass) continue;
            var id = S.IdOf(g.place);
            if (id == null || (id != Restore.SHELL && !Restore.Restorable(Loose.PlaceOf(kind, id)))) continue;
            for (int i = g.start; i < g.start + g.count; i++)
            {
                int v = S.index[i];
                if (S.paint[v] % 128 != SkinData.ARMY) continue;
                pts.Add(v);
                lo = Math.Min(lo, S.pos[3 * v + 1]);
                hi = Math.Max(hi, S.pos[3 * v + 1]);
            }
        }
        if (pts.Count == 0) return NONE;
        double low = lo + (hi - lo) * 0.22;
        int count = (int)M.round(W.dents[0] + (W.dents[1] - W.dents[0]) * age);
        (double a, double b, double c) Across(int[] f, int v)
        {
            double x = S.pos[3 * v], y = S.pos[3 * v + 1], z = S.pos[3 * v + 2];
            return f[0] != 0 ? (y, z, x * f[0]) : f[2] != 0 ? (x, y, z * f[2]) : (x, z, y);
        }
        // The outermost point of each 25 cm square, seen from each side: a dent goes in the outside.
        var outer = new Dictionary<(int, int, int), Dictionary<(int, int), double>>();
        Dictionary<(int, int), double> OuterOf(int[] f)
        {
            var key = (f[0], f[1], f[2]);
            if (outer.TryGetValue(key, out var m)) return m;
            m = new();
            foreach (int v in pts)
            {
                var (a, b, c) = Across(f, v);
                var cell = ((int)M.round(a / CELL), (int)M.round(b / CELL));
                if (!m.TryGetValue(cell, out var was) || c > was) m[cell] = c;
            }
            return outer[key] = m;
        }
        // (An open driver's well is kept clear, as the web's `wellClear`.)
        var well = W.wellClear != null && W.wellClear.Contains(kind) ? Data.Pack(kind).spec.driverEye : null;
        var o = new List<Dent>();
        for (int k = 0; k < count; k++)
        {
            var f = FACES[(int)Math.Floor(r() * FACES.Length)];
            for (int tries = 0; tries < 60; tries++)
            {
                int v = pts[(int)Math.Floor(r() * pts.Count)];
                double x = S.pos[3 * v], y = S.pos[3 * v + 1], z = S.pos[3 * v + 2];
                if (y < low || (S.normal[3 * v] * f[0] + S.normal[3 * v + 1] * f[1] + S.normal[3 * v + 2] * f[2]) / 127.0 < 0.75) continue;
                if (well != null && M.len2(x - well[0], z - well[2]) < W.wellRadius) continue;
                var (a, b, c) = Across(f, v);
                if (OuterOf(f)[((int)M.round(a / CELL), (int)M.round(b / CELL))] - c > W.skin) continue;
                double rad = W.radius[0] + (W.radius[1] - W.radius[0]) * r();
                o.Add(new Dent { x = x, y = y, z = z, ix = -f[0], iy = -f[1], iz = -f[2], r = rad, depth = (W.depth[0] + (W.depth[1] - W.depth[0]) * r()) * (0.45 + 0.55 * age) });
                break;
            }
        }
        return o.ToArray();
    }
}
