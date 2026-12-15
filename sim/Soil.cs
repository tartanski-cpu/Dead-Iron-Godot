using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DeadIron.Sim;

/// <summary>
/// What the vehicle model asks of the ground's memory of wheels. Two answers: the web game's dig
/// map (<see cref="DigMap"/>: depth pressed, a berm a fixed share of it, nothing moves after) and
/// the soil map (<see cref="SoilMap"/>: mud that keeps its volume and moves).
/// </summary>
public interface IDig
{
    /// <summary>How far the ground at (x, z) has been pressed below the survey (m, 0 or more). The wheels read this.</summary>
    double DepthAt(double x, double z);
    /// <summary>How far the surface stands above the survey (m; negative in a rut). For the chassis.</summary>
    double HeightAt(double x, double z);
    /// <summary>How far mud heaped on the survey (a berm, thrown spoil) lifts a wheel there (m, 0 or more).</summary>
    double LiftAt(double x, double z);
    /// <summary>How deep a wheel sunk `mark` m into ground of softness `soft` leaves its mark.</summary>
    double Mark(double mark, double soft);
    /// <summary>A tyre presses (x, z) down to `depth` m below the survey. (fx, fz) her tyre's heading, `vx` her speed along it, `slip` her tread's speed less that (spinning: positive forward), `soft` the ground's softness.</summary>
    void Press(double x, double z, double depth, double fx, double fz, double vx, double slip, double soft);
    /// <summary>Once a tick, after the trucks: whatever the ground does by itself.</summary>
    void Step(double dt);
    void Clear();
    /// <summary>A shovel's stroke at (x, z) (CONFIG.kit.shovel): `fill` false a spadeful comes out, true one lands.</summary>
    void Spade(double x, double z, bool fill);
}

/// <summary>The soil map's numbers (data/deform.json, "soil"). Every one is described there.</summary>
public sealed class SoilConfig
{
    public double cell = 0.1;
    public int tile = 64, maxTiles = 400;
    public double tread = 0.16, bermWidth = 0.3, from = 0.008;
    public double compactFirm = 0.8, compactBog = 0.1;
    public double bow = 0.35, bowFrom = 0.3, bowGap = 0.05;
    public double throwFrom = 0.4, throwFull = 4, throwMost = 0.7, throwNear = 0.5, throwFar = 2.2, throwSpread = 0.35, throwSplat = 0.25;
    public double reposeFirm = 1.4, reposeBog = 0.12, flowFirm = 6, flowBog = 0.5;
    public double slumpHz = 15, activeSeconds = 30, settled = 1e-6;
    /// <summary>How deep a tyre's mark is on each kind of ground, by the model's surface (0 grass, 1 gravel, 2 tarmac, 3 a track's earth), times its sinkage.</summary>
    public double[] marks = { 1, 0, 0, 0.6 };
    /// <summary>Above this softness the ground is mud whatever it is mapped as: it takes the full mark.</summary>
    public double mudFrom = 0.45;

    static readonly JsonSerializerOptions Options = new() { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip };
    public static SoilConfig FromJson(string json) => JsonSerializer.Deserialize<SoilConfig>(json, Options);
}

/// <summary>
/// THE SOIL MAP: the ground's surface on a fine square grid (`cell` m), kept as how far it stands
/// above or below the survey, only where wheels have been (tiles of `tile` points, at most
/// `maxTiles`). What it models, beyond the web game's dig map:
///
/// 1. Mud keeps its volume. A tyre pressing ground down to its sinkage moves what it pressed: soil
///    never pressed before is partly squeezed (firm ground compacts, `compactFirm`; a bog is
///    mostly water and hardly does, `compactBog`); the rest, and all of any loose mud already
///    moved once, goes somewhere: out to the sides as berms, ahead of a rolling wheel as a bow
///    wave (`bow`), and behind a spinning one, flung (`throw*`).
/// 2. Mud moves after. Any slope steeper than the soil can stand (`repose*`, by softness) slumps
///    toward the low side at a rate (`flow*`): firm earth keeps a rut's wall; a bog's rut oozes
///    half full again in a few seconds, and its berms sag.
/// 3. The wheels feel it all: the rut's depth ahead and its walls (as the dig map), and now the
///    heaps too (<see cref="LiftAt"/>: a wheel rides up onto spoil and berms and presses them).
///
/// A plain C# class, no Godot: the drawing reads it (<see cref="Fill"/>, <see cref="Version"/>,
/// <see cref="Thrown"/>).
/// </summary>
public sealed class SoilMap : IDig
{
    sealed class Tile
    {
        public float[] h, low, churn, soft, dir;
        public byte[] surf;
        public double touched;
        public bool settled;
        /// <summary>The map's edit count when this tile was last changed (for the drawing's redraw of only what changed).</summary>
        public long edited;
    }

    const int KEY = 32768;
    readonly SoilConfig C;
    readonly Ground ground;
    readonly int N;
    readonly double area;
    readonly Dictionary<long, Tile> tiles = new();
    readonly List<long> active = new();
    long lastKey = long.MinValue;
    Tile lastTile;
    double time, acc;
    uint presses;

    /// <summary>Goes up whenever the surface changes: the drawing redraws when it has moved.</summary>
    public long Version;
    long edits;
    /// <summary>Counts changes to tiles (each tile keeps the count at its last change): see <see cref="Changed"/>.</summary>
    public long Edits => edits;
    /// <summary>Goes up when tiles are forgotten or all cleared: the drawing must then redraw the whole of its patch.</summary>
    public long Rebuilt;
    /// <summary>Mud flung by spinning tyres since the drawing last looked: x, z, landing x, landing z, volume (m³), five numbers each.</summary>
    public readonly List<double> Thrown = new();
    /// <summary>Totals, for the tests and the readout: m³ moved, compacted, flung; the volume the surface stands above the survey (should not change but by compaction).</summary>
    public double Moved, Compacted, Flung;

    public SoilMap(Ground ground, SoilConfig c)
    {
        this.ground = ground;
        C = c;
        N = c.tile;
        area = c.cell * c.cell;
    }

    public int Size => tiles.Count;
    public SoilConfig Config => C;

    static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    static long Key(int ti, int tj) => (long)(ti + KEY) * 65536 + (tj + KEY);

    Tile Get(int ti, int tj, bool make)
    {
        long key = Key(ti, tj);
        if (key == lastKey && lastTile != null) { if (make) Wake(lastTile, key); return lastTile; }
        tiles.TryGetValue(key, out var t);
        if (t == null && make) t = New(ti, tj, key);
        if (t != null) { lastKey = key; lastTile = t; if (make) Wake(t, key); }
        return t;
    }

    void Wake(Tile t, long key)
    {
        if (t.settled || time - t.touched > C.activeSeconds) { if (!active.Contains(key)) active.Add(key); }
        t.touched = time;
        t.settled = false;
        t.edited = ++edits;
    }

    Tile New(int ti, int tj, long key)
    {
        var t = new Tile { h = new float[N * N], low = new float[N * N], churn = new float[N * N], soft = new float[N * N], dir = new float[N * N], surf = new byte[N * N], touched = time };
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                double x = (ti * N + i + 0.5) * C.cell, z = (tj * N + j + 0.5) * C.cell;
                t.soft[j * N + i] = (float)ground.Softness(x, z);
                t.surf[j * N + i] = (byte)ground.Surface(x, z);
            }
        tiles[key] = t;
        active.Add(key);
        while (tiles.Count > C.maxTiles) Forget();
        return t;
    }

    void Forget()
    {
        long oldest = 0;
        double when = double.MaxValue;
        foreach (var kv in tiles) if (kv.Value.touched < when) { when = kv.Value.touched; oldest = kv.Key; }
        tiles.Remove(oldest);
        active.Remove(oldest);
        lastKey = long.MinValue;
        lastTile = null;
        Version++;
        Rebuilt++;
    }

    double Bilinear(double x, double z, bool churn)
    {
        if (tiles.Count == 0) return 0;
        double fx = x / C.cell - 0.5, fz = z / C.cell - 0.5;
        int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
        double u = fx - i, v = fz - j;
        Sample(i, j, out float h00, out float c00); Sample(i + 1, j, out float h10, out float c10);
        Sample(i, j + 1, out float h01, out float c01); Sample(i + 1, j + 1, out float h11, out float c11);
        return churn
            ? (c00 * (1 - u) + c10 * u) * (1 - v) + (c01 * (1 - u) + c11 * u) * v
            : (h00 * (1 - u) + h10 * u) * (1 - v) + (h01 * (1 - u) + h11 * u) * v;
    }

    /// <summary>The height and how worked the mud is at grid point (i, j) (0 where no wheel has been).</summary>
    void Sample(int i, int j, out float h, out float churn)
    {
        int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
        var t = Get(ti, tj, false);
        if (t == null) { h = churn = 0; return; }
        int k = (j - tj * N) * N + (i - ti * N);
        h = t.h[k];
        churn = t.churn[k];
    }

    /// <summary>
    /// A shovel's stroke (the web's DigMap.spade, on the soil map): a rounded spadeful, all of its depth at the
    /// middle and none at its edge, taken out of the surface or laid on it; the volume taken is the volume laid.
    /// The walls of a hole slump by the soil's own rule.
    /// </summary>
    public void Spade(double x, double z, bool fill)
    {
        var S = Data.Config.kit.shovel;
        double cx = x / C.cell - 0.5, cz = z / C.cell - 0.5, r = S.radius / C.cell;
        for (int j = (int)Math.Ceiling(cz - r); j <= (int)Math.Floor(cz + r); j++)
            for (int i = (int)Math.Ceiling(cx - r); i <= (int)Math.Floor(cx + r); i++)
            {
                double d = M.len2(i - cx, j - cz) / r;
                if (d >= 1) continue;
                double dh = S.depth * (1 - d * d) * (fill ? 1 : -1);
                int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
                var t = Get(ti, tj, true);
                int k = (j - tj * N) * N + (i - ti * N);
                t.h[k] += (float)dh;
                if (t.h[k] < t.low[k]) t.low[k] = t.h[k];
                t.churn[k] = 1;
            }
        Version++;
    }

    public double HeightAt(double x, double z) => Bilinear(x, z, false);
    public double DepthAt(double x, double z) => Math.Max(0, -Bilinear(x, z, false));
    public double LiftAt(double x, double z) => Math.Max(0, Bilinear(x, z, false));
    /// <summary>A bog's rut is not made shallower here (the dig map's rule): its walls slump by themselves.</summary>
    public double Mark(double mark, double soft) => mark;

    // ---- the press ----

    public void Press(double x, double z, double depth, double fx, double fz, double vx, double slip, double soft)
    {
        // The land class: gravel and rock take no rut, a track's earth a shallow one, grass a pressed one; mud (soft enough, on any of them) the full mark.
        int surf = ground.Surface(x, z);
        double scale = soft >= C.mudFrom ? 1 : surf < C.marks.Length ? C.marks[surf] : 1;
        depth *= scale;
        if (depth < C.from) return;
        presses++;
        float heading = (float)Math.Atan2(fx, fz);
        double cx = x / C.cell - 0.5, cz = z / C.cell - 0.5;
        double r = C.tread / C.cell + 1;
        double target = -depth;
        // Squeeze the footprint down; count what was moved and what was pressed into itself.
        double loose = 0, fresh = 0;
        double share = M.lerp(C.compactFirm, C.compactBog, M.clamp(soft, 0, 1));
        for (int j = (int)Math.Ceiling(cz - r); j <= (int)Math.Floor(cz + r); j++)
            for (int i = (int)Math.Ceiling(cx - r); i <= (int)Math.Floor(cx + r); i++)
            {
                double dist = M.len2(i - cx, j - cz);
                if (dist > r) continue;
                double t = target * Math.Min(1, r - dist);
                int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
                var tl = Get(ti, tj, true);
                int k = (j - tj * N) * N + (i - ti * N);
                double h = tl.h[k];
                if (h <= t) continue;
                // Below the deepest it was ever pressed is soil never moved: part of it squeezes.
                double virgin = Math.Max(0, Math.Min(h, tl.low[k]) - t);
                fresh += virgin;
                loose += h - t - virgin;
                tl.h[k] = (float)t;
                if (t < tl.low[k]) tl.low[k] = (float)t;
                tl.churn[k] = 1;
                tl.dir[k] = heading;
            }
        double moved = (loose + fresh * (1 - share)) * area;
        Compacted += fresh * share * area;
        if (moved <= 1e-9) return;
        Moved += moved;
        Version++;
        double sx = -fz, sz = fx;            // her tyre's side
        double dir = Math.Sign(vx);
        // Flung behind a spinning tyre (its tread at the ground runs back against the slip).
        double spin = Math.Abs(slip);
        double thrown = spin > C.throwFrom ? moved * C.throwMost * M.clamp((spin - C.throwFrom) / (C.throwFull - C.throwFrom), 0, 1) : 0;
        if (thrown > 0)
        {
            double back = -Math.Sign(slip);
            double far = M.lerp(C.throwNear, C.throwFar, M.clamp(spin / C.throwFull, 0, 1)) * (0.75 + 0.5 * Hash(presses * 2u));
            double side = (Hash(presses * 2u + 1) * 2 - 1) * C.throwSpread;
            double lx = x + fx * back * far + sx * side, lz = z + fz * back * far + sz * side;
            Splat(lx, lz, C.throwSplat, thrown);
            Flung += thrown;
            if (Thrown.Count < 500) { Thrown.Add(x); Thrown.Add(z); Thrown.Add(lx); Thrown.Add(lz); Thrown.Add(thrown); }
            moved -= thrown;
        }
        // Ahead of a rolling tyre in soft ground, a bow of mud it pushes along.
        if (Math.Abs(vx) > 0.1 && soft > C.bowFrom)
        {
            double ahead = moved * C.bow * M.clamp((soft - C.bowFrom) / (1 - C.bowFrom), 0, 1);
            double a = C.tread + C.bowGap + C.cell;
            Splat(x + fx * dir * a, z + fz * dir * a, C.tread, ahead);
            moved -= ahead;
        }
        // The rest out to the sides: the berms.
        Berm(cx, cz, r, sx, sz, moved);
    }

    /// <summary>A deterministic number in 0..1 from a count (no Random: the model must replay the same).</summary>
    static double Hash(uint n)
    {
        n ^= n >> 16; n *= 0x7feb352d; n ^= n >> 15; n *= 0x846ca68b; n ^= n >> 16;
        return (n & 0xffffff) / (double)0x1000000;
    }

    void Berm(double cx, double cz, double r, double sx, double sz, double volume)
    {
        double band = C.bermWidth / C.cell, @out = r + band;
        double sum = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int j = (int)Math.Ceiling(cz - @out); j <= (int)Math.Floor(cz + @out); j++)
                for (int i = (int)Math.Ceiling(cx - @out); i <= (int)Math.Floor(cx + @out); i++)
                {
                    double dx = i - cx, dz = j - cz;
                    double dist = M.len2(dx, dz);
                    if (dist <= r || dist > @out) continue;
                    double lat = (dx * sx + dz * sz) / dist;
                    double w = (1 - (dist - r) / band) * lat * lat;
                    if (w <= 0) continue;
                    if (pass == 0) { sum += w; continue; }
                    Add(i, j, volume * w / sum);
                }
            if (sum <= 0) return;
        }
    }

    /// <summary>A volume of mud laid in a cone of `radius` m about (x, z).</summary>
    void Splat(double x, double z, double radius, double volume)
    {
        double cx = x / C.cell - 0.5, cz = z / C.cell - 0.5, r = Math.Max(1, radius / C.cell);
        double sum = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int j = (int)Math.Ceiling(cz - r); j <= (int)Math.Floor(cz + r); j++)
                for (int i = (int)Math.Ceiling(cx - r); i <= (int)Math.Floor(cx + r); i++)
                {
                    double w = 1 - M.len2(i - cx, j - cz) / r;
                    if (w <= 0) continue;
                    if (pass == 0) { sum += w; continue; }
                    Add(i, j, volume * w / sum);
                }
            if (sum <= 0) return;
        }
    }

    void Add(int i, int j, double volume)
    {
        int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
        var t = Get(ti, tj, true);
        int k = (j - tj * N) * N + (i - ti * N);
        double dh = volume / area;
        t.h[k] += (float)dh;
        t.churn[k] = (float)Math.Max(t.churn[k], Math.Min(1, t.churn[k] + dh / 0.02));
    }

    // ---- slumping ----

    public void Step(double dt)
    {
        time += dt;
        acc += dt;
        double step = 1 / C.slumpHz;
        while (acc >= step)
        {
            acc -= step;
            for (int a = active.Count - 1; a >= 0; a--)
            {
                long key = active[a];
                if (!tiles.TryGetValue(key, out var t) || t.settled || time - t.touched > C.activeSeconds) { active.RemoveAt(a); continue; }
                int ti = (int)(key / 65536) - KEY, tj = (int)(key % 65536) - KEY;
                double moved = Relax(t, ti, tj, step);
                edits++;
                if (moved < C.settled) t.settled = true;
                else Version++;
            }
        }
    }

    /// <summary>One pass over a tile: every slope steeper than its soil stands is eased toward it, mud going from the high side to the low (volume kept).</summary>
    double Relax(Tile t, int ti, int tj, double dt)
    {
        double total = 0;
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int k = j * N + i;
                // To the +x neighbour and the +z neighbour: each edge once.
                for (int e = 0; e < 2; e++)
                {
                    Tile o = t;
                    int ok;
                    if (e == 0)
                    {
                        if (i + 1 < N) ok = k + 1;
                        else { o = Get(ti + 1, tj, false); ok = j * N; }
                    }
                    else
                    {
                        if (j + 1 < N) ok = k + N;
                        else { o = Get(ti, tj + 1, false); ok = i; }
                    }
                    double ha = t.h[k], hb = o != null ? o.h[ok] : 0;
                    double diff = ha - hb;
                    double soft = Math.Max(t.soft[k], o != null ? o.soft[ok] : t.soft[k]);
                    double most = M.lerp(C.reposeFirm, C.reposeBog, soft) * C.cell;
                    double over = Math.Abs(diff) - most;
                    if (over <= 0) continue;
                    double rate = 1 - Math.Exp(-M.lerp(C.flowFirm, C.flowBog, soft) * dt);
                    double m = over * 0.5 * rate * Math.Sign(diff);
                    if (o == null)
                    {
                        o = e == 0 ? Get(ti + 1, tj, true) : Get(ti, tj + 1, true);
                        if (o == null) continue;
                    }
                    t.h[k] -= (float)m;
                    o.h[ok] += (float)m;
                    t.edited = o.edited = edits + 1;
                    if (m > 0) o.churn[ok] = Math.Max(o.churn[ok], 0.5f);
                    else t.churn[k] = Math.Max(t.churn[k], 0.5f);
                    total += Math.Abs(m);
                }
            }
        return total;
    }

    // ---- for the drawing and the tests ----

    /// <summary>The surface's height above the survey (m) and how worked the mud is (0..1) at n by n points `step` m apart from (x0, z0), row by row.</summary>
    public void Fill(double x0, double z0, int n, double step, float[] h, float[] churn, float[] dir = null) => Fill(x0, z0, n, step, h, churn, dir, 0, 0, n, n);

    /// <summary>As <see cref="Fill(double, double, int, double, float[], float[], float[])"/>, only the points of columns c0..c1-1 and rows r0..r1-1.</summary>
    public void Fill(double x0, double z0, int n, double step, float[] h, float[] churn, float[] dir, int c0, int r0, int c1, int r1)
    {
        for (int r = r0; r < r1; r++)
        {
            double fz = (z0 + r * step) / C.cell - 0.5;
            int j = (int)Math.Floor(fz);
            float v = (float)(fz - j);
            for (int c = c0; c < c1; c++)
            {
                double fx = (x0 + c * step) / C.cell - 0.5;
                int i = (int)Math.Floor(fx);
                float u = (float)(fx - i);
                Sample(i, j, out float h00, out float c00); Sample(i + 1, j, out float h10, out float c10);
                Sample(i, j + 1, out float h01, out float c01); Sample(i + 1, j + 1, out float h11, out float c11);
                h[r * n + c] = (h00 * (1 - u) + h10 * u) * (1 - v) + (h01 * (1 - u) + h11 * u) * v;
                churn[r * n + c] = (c00 * (1 - u) + c10 * u) * (1 - v) + (c01 * (1 - u) + c11 * u) * v;
                if (dir != null) dir[r * n + c] = Dir(u < 0.5f ? i : i + 1, v < 0.5f ? j : j + 1);
            }
        }
    }

    /// <summary>Which way the last tyre over grid point (i, j) was heading (radians from +z), for its tread's print.</summary>
    float Dir(int i, int j)
    {
        int ti = FloorDiv(i, N), tj = FloorDiv(j, N);
        var t = Get(ti, tj, false);
        return t == null ? 0 : t.dir[(j - tj * N) * N + (i - ti * N)];
    }

    /// <summary>All the mud standing above or below the survey, summed (m³): what the wheels moved, less what they squeezed.</summary>
    public double Volume()
    {
        double v = 0;
        foreach (var t in tiles.Values) foreach (var h in t.h) v += h;
        return v * area;
    }

    public void Clear()
    {
        tiles.Clear();
        active.Clear();
        lastKey = long.MinValue;
        lastTile = null;
        Thrown.Clear();
        Moved = Compacted = Flung = 0;
        Version++;
        Rebuilt++;
    }

    /// <summary>
    /// The grid cells (i0..i1, j0..j1, whole tiles) of every tile changed since the edit count `since`
    /// (<see cref="Edits"/> as last read); false if none was.
    /// </summary>
    public bool Changed(long since, out int i0, out int j0, out int i1, out int j1)
    {
        i0 = j0 = int.MaxValue; i1 = j1 = int.MinValue;
        foreach (var kv in tiles)
        {
            if (kv.Value.edited <= since) continue;
            int ti = (int)(kv.Key / 65536) - KEY, tj = (int)(kv.Key % 65536) - KEY;
            i0 = Math.Min(i0, ti * N); j0 = Math.Min(j0, tj * N);
            i1 = Math.Max(i1, ti * N + N - 1); j1 = Math.Max(j1, tj * N + N - 1);
        }
        return i1 >= i0;
    }

    /// <summary>The grid's cell size (m).</summary>
    public double Cell => C.cell;
}
