using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// WATER (the web game's sim/water.ts, W2): where it is, how high its surface stands, how deep it
/// is and which way it runs. The burns and rivers are each a ribbon `width` m either side of their
/// line, their surface the height the place gives; the pools are flat and round; a real place's
/// lakes stand at their own level wherever their outline holds and the ground is below it. No
/// weather yet (no spate), and no sea.
///
/// Kept in squares `BUCKET` m a side, each listing the stretches of river, the pools and the lakes
/// that reach into it, so asking is a few short sums however much water the place has.
/// The data is the web game's own, exported with the place (tools/export/water.test.ts).
/// </summary>
public sealed class WaterMap
{
    const double BUCKET = 25;

    public sealed class Reach
    {
        public double ax, az, bx, bz, half, ay, by, current;
        public int down;
    }
    public sealed class Pool { public double x, z, r, y; }
    public sealed class Lake
    {
        public double y, x0, z0, cell;
        public int w, h;
        public byte[] mask;
        /// <summary>Whether (x, z) is inside the lake's outline (by the nearest grid point).</summary>
        public bool Inside(double x, double z)
        {
            int i = (int)Math.Round((x - x0) / cell), j = (int)Math.Round((z - z0) / cell);
            return i >= 0 && j >= 0 && i < w && j < h && mask[j * w + i] == 1;
        }
    }
    /// <summary>A river or burn as laid: its line, half its width, its surface at each point, its current.</summary>
    public sealed class Stream { public double[][] pts; public double width, current; public double[] level; }

    sealed class Bucket { public readonly List<Reach> reaches = new(); public readonly List<Pool> pools = new(); public readonly List<Lake> lakes = new(); }

    public readonly List<Stream> Streams = new();
    public readonly List<Pool> Pools = new();
    public readonly List<Lake> Lakes = new();
    readonly Ground ground;
    Dictionary<(long, long), Bucket> buckets;

    public WaterMap(Ground ground) { this.ground = ground; }

    /// <summary>After adding streams, pools or lakes: the squares made again.</summary>
    public void Rebuild() => buckets = null;

    Dictionary<(long, long), Bucket> Build()
    {
        var map = new Dictionary<(long, long), Bucket>();
        Bucket At(long i, long j) { if (!map.TryGetValue((i, j), out var b)) map[(i, j)] = b = new Bucket(); return b; }
        void Cover(double x0, double z0, double x1, double z1, Action<Bucket> add)
        {
            for (long i = (long)Math.Floor(x0 / BUCKET); i <= (long)Math.Floor(x1 / BUCKET); i++)
                for (long j = (long)Math.Floor(z0 / BUCKET); j <= (long)Math.Floor(z1 / BUCKET); j++) add(At(i, j));
        }
        foreach (var s in Streams)
        {
            int n = s.pts.Length;
            // (Downstream: toward the lower end.)
            int down = s.level[0] >= s.level[n - 1] ? 1 : -1;
            for (int k = 0; k + 1 < n; k++)
            {
                var r = new Reach { ax = s.pts[k][0], az = s.pts[k][1], bx = s.pts[k + 1][0], bz = s.pts[k + 1][1], half = s.width, ay = s.level[k], by = s.level[k + 1], current = s.current, down = down };
                double w = s.width;
                Cover(Math.Min(r.ax, r.bx) - w, Math.Min(r.az, r.bz) - w, Math.Max(r.ax, r.bx) + w, Math.Max(r.az, r.bz) + w, b => b.reaches.Add(r));
            }
        }
        foreach (var p in Pools) Cover(p.x - p.r, p.z - p.r, p.x + p.r, p.z + p.r, b => b.pools.Add(p));
        foreach (var L in Lakes) Cover(L.x0, L.z0, L.x0 + L.w * L.cell, L.z0 + L.h * L.cell, b => b.lakes.Add(L));
        return map;
    }

    /// <summary>The water at (x, z): false where there is none; else its surface, depth over the ground and current (m/s east, south).</summary>
    public bool At(double x, double z, out double surface, out double depth, out double cx, out double cz)
    {
        surface = depth = cx = cz = 0;
        buckets ??= Build();
        if (!buckets.TryGetValue(((long)Math.Floor(x / BUCKET), (long)Math.Floor(z / BUCKET)), out var b)) return false;
        bool found = false;
        double best = 0;
        // (The nearest stretch of river decides: at a bend or where rivers meet, the water here is the nearest one's.)
        double bestD = double.PositiveInfinity;
        double? ground = null;
        foreach (var r in b.reaches)
        {
            double dx = r.bx - r.ax, dz = r.bz - r.az;
            double l2 = dx * dx + dz * dz;
            if (l2 == 0) l2 = 1;
            double u = Math.Min(1, Math.Max(0, ((x - r.ax) * dx + (z - r.az) * dz) / l2));
            double d = M.len2(r.ax + dx * u - x, r.az + dz * u - z);
            if (d > r.half) continue;
            double y = r.ay + (r.by - r.ay) * u;
            if (d < bestD)
            {
                bestD = d;
                best = y;
                found = true;
                // The current: along the reach, downstream, fastest at its middle line and slack at its edges.
                double l = Math.Sqrt(l2);
                double q = Math.Min(1, d / r.half);
                double v = r.current * r.down * (1 - q * q);
                cx = dx / l * v;
                cz = dz / l * v;
            }
        }
        foreach (var p in b.pools)
        {
            if (M.len2(p.x - x, p.z - z) < p.r && (!found || p.y > best)) { best = p.y; found = true; cx = 0; cz = 0; }
        }
        // (A lake stands at its own level: its outline is the map's.)
        foreach (var L in b.lakes)
        {
            if ((!found || L.y > best) && L.Inside(x, z) && (ground ??= this.ground.Height(x, z)) < L.y) { best = L.y; found = true; cx = 0; cz = 0; }
        }
        if (!found) return false;
        surface = best;
        depth = Math.Max(0, best - (ground ?? this.ground.Height(x, z)));
        return true;
    }

    /// <summary>The place's water from its exported file (data/&lt;place&gt;/water.json): streams and lakes.</summary>
    public void LoadJson(string text)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        var root = doc.RootElement;
        foreach (var s in root.GetProperty("streams").EnumerateArray())
        {
            var pts = new List<double[]>();
            foreach (var p in s.GetProperty("pts").EnumerateArray()) pts.Add(new[] { p[0].GetDouble(), p[1].GetDouble() });
            var lvl = new List<double>();
            foreach (var v in s.GetProperty("level").EnumerateArray()) lvl.Add(v.GetDouble());
            Streams.Add(new Stream { pts = pts.ToArray(), width = s.GetProperty("width").GetDouble(), current = s.GetProperty("current").GetDouble(), level = lvl.ToArray() });
        }
        foreach (var L in root.GetProperty("lakes").EnumerateArray())
        {
            string m = L.GetProperty("mask").GetString();
            var mask = new byte[m.Length];
            for (int i = 0; i < m.Length; i++) mask[i] = (byte)(m[i] - '0');
            Lakes.Add(new Lake { y = L.GetProperty("y").GetDouble(), x0 = L.GetProperty("x0").GetDouble(), z0 = L.GetProperty("z0").GetDouble(), cell = L.GetProperty("cell").GetDouble(), w = L.GetProperty("w").GetInt32(), h = L.GetProperty("h").GetInt32(), mask = mask });
        }
        Rebuild();
    }
}
