using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// THE DIG MAP (the web game's sim/dig.ts): the ground remembers where wheels have pressed it.
/// How far the ground has been pressed below the survey, in steps of `unit` m, on a fine square
/// grid (`cell` m), kept only where wheels have been, in tiles of `tile` x `tile` points made the
/// first time a wheel enters one. Beside the depth each point keeps how far mud has been pushed
/// UP there (the berm either side of a rut). At most `maxTiles` tiles: past that, the one no
/// wheel has touched for longest goes back to surveyed ground. (Not ported yet: the shovel, and
/// sending presses to other players.)
/// </summary>
public sealed class DigMap : IDig
{
    const int KEY = 32768;
    readonly DigConfig D;
    readonly int N;
    readonly Dictionary<long, byte[]> tiles = new();
    readonly Dictionary<long, long> lastPressed = new();
    long lastKey = long.MinValue;
    byte[] lastTile;
    long presses;
    /// <summary>Where the map has changed since the drawing last looked (x, z in metres, two numbers each).</summary>
    public readonly List<double> touched = new();
    /// <summary>Set when a tile weathers away or the map is wiped: the drawing starts its picture again.</summary>
    public bool wiped;

    public DigMap(DigConfig d = null) { D = d ?? Data.Config.dig; N = D.tile; }

    public int Size => tiles.Count;

    byte[] Tile(int ti, int tj, bool make)
    {
        long key = (long)(ti + KEY) * 65536 + (tj + KEY);
        if (key == lastKey && (lastTile != null || !make)) return lastTile;
        tiles.TryGetValue(key, out var t);
        if (t == null && make) tiles[key] = t = new byte[2 * N * N];
        if (make) lastPressed[key] = presses;
        lastKey = key;
        lastTile = t;
        return t;
    }

    /// <summary>The depth at grid point (i, j), in units.</summary>
    public int At(int i, int j)
    {
        int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
        var t = Tile(ti, tj, false);
        return t != null ? t[(j - tj * N) * N + (i - ti * N)] : 0;
    }

    int Change(int i, int j)
    {
        int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
        var t = Tile(ti, tj, false);
        if (t == null) return 0;
        int k = (j - tj * N) * N + (i - ti * N);
        return t[N * N + k] - t[k];
    }

    static int FloorDiv(int a, int b) => (int)Math.Floor((double)a / b);

    /// <summary>How far the surface at (x, z) stands above the survey (m; negative in a rut, positive on a berm). For the chassis, feet and drawing.</summary>
    public double HeightAt(double x, double z)
    {
        if (tiles.Count == 0) return 0;
        double fx = x / D.cell - 0.5, fz = z / D.cell - 0.5;
        int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
        double u = fx - i, v = fz - j;
        return ((Change(i, j) * (1 - u) + Change(i + 1, j) * u) * (1 - v) + (Change(i, j + 1) * (1 - u) + Change(i + 1, j + 1) * u) * v) * D.unit;
    }

    /// <summary>How far the ground at (x, z) has been pressed down (m). The wheels read this.</summary>
    public double DepthAt(double x, double z)
    {
        if (tiles.Count == 0) return 0;
        double fx = x / D.cell - 0.5, fz = z / D.cell - 0.5;
        int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
        double u = fx - i, v = fz - j;
        return ((At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v) * D.unit;
    }

    /// <summary>A tyre presses the ground at (x, z) down to `depth` m (ground once pressed does not spring back).</summary>
    public void Press(double x, double z, double depth)
    {
        int units = (int)Math.Min(255, M.round(depth / D.unit));
        if (units <= 0) return;
        int xc = (int)M.round(x * 100), zc = (int)M.round(z * 100);
        presses++;
        Apply(xc, zc, units);
        while (tiles.Count > D.maxTiles)
        {
            long oldest = -1, when = long.MaxValue;
            foreach (var kv in lastPressed) if (kv.Value < when) { when = kv.Value; oldest = kv.Key; }
            Forget(oldest);
        }
    }

    void Forget(long key)
    {
        if (!tiles.Remove(key)) return;
        lastPressed.Remove(key);
        lastKey = long.MinValue;
        lastTile = null;
        wiped = true;
    }

    /// <summary>Under the tread the ground goes down to the depth (a berm there flattened); in a band outside it mud is pushed up.</summary>
    public bool Apply(int xc, int zc, int units)
    {
        double cx = xc / 100.0 / D.cell - 0.5, cz = zc / 100.0 / D.cell - 0.5;
        double r = D.tread / D.cell + 1;
        double band = D.bermWidth / D.cell;
        double @out = r + band;
        bool changed = false;
        for (int j = (int)Math.Ceiling(cz - @out); j <= (int)Math.Floor(cz + @out); j++)
        {
            for (int i = (int)Math.Ceiling(cx - @out); i <= (int)Math.Floor(cx + @out); i++)
            {
                double dist = M.len2(i - cx, j - cz);
                if (dist > @out) continue;
                int down = (int)M.round(units * Math.Min(1, r - dist));
                int up = dist > r ? (int)M.round(units * D.berm * (1 - (dist - r) / band)) : 0;
                if (down <= 0 && up <= 0) continue;
                int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
                var t = Tile(ti, tj, true);
                int k = (j - tj * N) * N + (i - ti * N);
                if (down > 0)
                {
                    if (down > t[k]) { t[k] = (byte)down; changed = true; }
                    if (t[N * N + k] != 0) { t[N * N + k] = 0; changed = true; }
                }
                else if (t[k] == 0 && up > t[N * N + k]) { t[N * N + k] = (byte)up; changed = true; }
            }
        }
        if (changed) { touched.Add(xc / 100.0); touched.Add(zc / 100.0); }
        return changed;
    }

    // ---- as the vehicle model asks it (IDig): the web game's own rules ----
    /// <summary>The dig map keeps no heap a wheel can ride on: berms are felt only by the chassis.</summary>
    public double LiftAt(double x, double z) => 0;
    /// <summary>A bog's mark is shallower: churned mud slumps back (the web game's vehicle.ts).</summary>
    public double Mark(double mark, double soft)
    {
        double churn = M.clamp((soft - D.churnFrom) / (D.churnFull - D.churnFrom), 0, 1);
        return mark * (1 - D.slump * churn);
    }
    public void Press(double x, double z, double depth, double fx, double fz, double vx, double slip, double soft) => Press(x, z, depth);
    /// <summary>Nothing moves by itself in the dig map.</summary>
    public void Step(double dt) { }

    /// <summary>The ground as surveyed again (a new game).</summary>
    /// <summary>
    /// A shovel's stroke at (x, z) (the web's `spade` and `applySpade`). `fill` false: a spadeful comes out, first
    /// off any mud pushed up there, then out of the ground. `fill` true: a spadeful lands, first filling what has
    /// been pressed or dug down there, the rest as a heap. A rounded patch: all of it at the middle, none at the edge.
    /// </summary>
    public void Spade(double x, double z, bool fill)
    {
        var S = Data.Config.kit.shovel;
        int units = (int)Math.Round(S.depth / D.unit);
        int xc = (int)Math.Round(x * 100), zc = (int)Math.Round(z * 100);
        double cx = xc / 100.0 / D.cell - 0.5, cz = zc / 100.0 / D.cell - 0.5;
        double r = S.radius / D.cell;
        bool changed = false;
        for (int j = (int)Math.Ceiling(cz - r); j <= (int)Math.Floor(cz + r); j++)
            for (int i = (int)Math.Ceiling(cx - r); i <= (int)Math.Floor(cx + r); i++)
            {
                double d = Math.Sqrt((i - cx) * (i - cx) + (j - cz) * (j - cz)) / r;
                int amount = (int)Math.Round(units * (1 - d * d));
                if (d >= 1 || amount <= 0) continue;
                int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
                var t = Tile(ti, tj, true);
                int k = (j - tj * N) * N + (i - ti * N);
                int first = fill ? k : N * N + k, then = fill ? N * N + k : k;
                int off = Math.Min(t[first], amount);
                t[first] = (byte)(t[first] - off);
                amount -= off;
                if (amount > 0 && t[first] == 0) t[then] = (byte)Math.Min(255, t[then] + amount);
                changed = true;
            }
        if (changed)
        {
            double o = S.radius * 0.6, px = xc / 100.0, pz = zc / 100.0;
            touched.AddRange(new[] { px, pz, px - o, pz, px + o, pz, px, pz - o, px, pz + o });
        }
    }

    public void Clear()
    {
        tiles.Clear();
        lastPressed.Clear();
        lastKey = long.MinValue;
        lastTile = null;
        touched.Clear();
        wiped = true;
    }
}
