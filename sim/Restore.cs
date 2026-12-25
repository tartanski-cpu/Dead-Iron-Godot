using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace DeadIron.Sim;

/// <summary>
/// The work done on one square (4 cm cell) of a part's metal. `s`: 0 as it was, 1 bare, 2 primed, 3 painted, 4 welded, 5 a hole
/// with rusty edges, 6 filled, 7 a hole ground back to clean metal. `t`: when it became so (s); `p`: how far the next is on
/// (0..1); `f`: how flat its dent has been beaten (0..1); `c`: its colour (restore.colours).
/// </summary>
public sealed class WorkCell { public int s, c; public double t, p, f; }

/// <summary>The work on a part, by cell (`Restore.Key`): only the cells that tools have touched. What changed since the drawing last looked is kept in `changed`.</summary>
public sealed class WorkMap : Dictionary<int, WorkCell>
{
    /// <summary>Up by one at every change that shows; the cells that changed are `changed`, null when it is all to be drawn again.</summary>
    [JsonIgnore] public int version;
    [JsonIgnore] public HashSet<int> changed;
    public void Touch(int key) { version++; changed?.Add(key); }
}

/// <summary>What is being worked on: a place of a truck (or her shell), or a loose part.</summary>
public readonly record struct WorkTarget(TruckState truck, string place, LoosePart part)
{
    public static WorkTarget On(TruckState t, string place) => new(t, place, null);
    public static WorkTarget Of(LoosePart o) => new(null, o.place, o);
    public string Kind => truck != null ? truck.spec : part.kind;
    public bool Shell => truck != null && place == Restore.SHELL;
}

/// <summary>
/// RESTORING METAL (the web game's sim/restore.ts, names kept; docs/RESTORE.md): the wire brush, hammer, grinder, welder,
/// filler, primer and paint, each changing the little squares of a part's surface under it. A part's surface is its own
/// drawn skin (sim/SkinData.cs) cut into 4 cm cells; where it is thick with rust or rusted through comes from the rust
/// field (sim/RustField.cs), the same one the shader draws. Painted all over, its holes closed, it is as new.
/// </summary>
public static class Restore
{
    public const string SHELL = "shell";
    static RestoreConfig R => Data.Config.restore;

    static readonly HashSet<string> MACHINERY = new() { "starter", "radiator", "plugs", "distributor", "coil", "engine", "gearbox", "carburettor" };
    /// <summary>Whether a place is sheet metal that these tools work (not glass, a lamp, a mirror, or machinery).</summary>
    public static bool Restorable(Place p) => p != null && p.eye == null && !MACHINERY.Contains(p.id) && p.id is not ("load" or "hoops" or "snorkel")
        && !(p.id.StartsWith("screen") && p.id != "screenFrame") && !p.id.StartsWith("lamp") && !p.id.StartsWith("mirror") && p.corner == null;

    // ---- a part's surface ----

    public static int Key(int i, int j, int k) => (i + 512) << 20 | (j + 512) << 10 | (k + 512);
    public static (int i, int j, int k) Cell(int key) => ((key >> 20) - 512, (key >> 10 & 1023) - 512, (key & 1023) - 512);
    static int CellAt(double v) => (int)Math.Floor((v + R.nudge) / R.cell);
    public static int KeyAt(double[] p) => Key(CellAt(p[0]), CellAt(p[1]), CellAt(p[2]));

    /// <summary>A part's cells, each with how low the rust field comes in it and its value at its middle; and the box they fill.</summary>
    public sealed class Surface { public Dictionary<int, (float low, float mid)> cells; public int[] min, max; }

    static readonly ConcurrentDictionary<(string, string), Lazy<Surface>> surfaces = new();
    /// <summary>A place's surface (any wheel: the one wheel's that is drawn for them all), or null: nothing there to work. Worked out once; safe from any thread.</summary>
    public static Surface SurfaceOf(string kind, string place)
    {
        if (place != SHELL)
        {
            var p = Loose.PlaceOf(kind, place);
            if (!Restorable(p)) return null;
            if (p.wheel != null) place = "wheel";
        }
        return surfaces.GetOrAdd((kind, place), k => new Lazy<Surface>(() => Cut(k.Item1, k.Item2))).Value;
    }

    static Surface Cut(string kind, string place)
    {
        var S = SkinData.Of(kind);
        if (S == null) return null;
        int n = place == "wheel" ? S.Wheel : S.NumberOf(place);
        if (n < 0) return null;
        var prone = new Dictionary<int, (double most, double sum, int count)>();
        double step = R.cell / 2;
        foreach (var g in S.groups)
        {
            if (g.place != n || g.glass || !(n == 0 ? g.OnHer : g.Off)) continue;
            for (int t = g.start; t < g.start + g.count; t += 3)
            {
                int a = S.index[t], b = S.index[t + 1], c = S.index[t + 2];
                if (!SkinData.IsMetal(S.paint[a])) continue;
                double D(int u, int v) => M.len3(S.pos[3 * u] - S.pos[3 * v], S.pos[3 * u + 1] - S.pos[3 * v + 1], S.pos[3 * u + 2] - S.pos[3 * v + 2]);
                int m = Math.Max(1, (int)Math.Ceiling(Math.Max(D(a, b), Math.Max(D(a, c), D(b, c))) / step));
                for (int i = 0; i <= m; i++)
                    for (int j = 0; j <= m - i; j++)
                    {
                        double wb = (double)i / m, wc = (double)j / m, wa = 1 - wb - wc;
                        double At(int k) => S.pos[3 * a + k] * wa + S.pos[3 * b + k] * wb + S.pos[3 * c + k] * wc;
                        double Box(int k) => S.rustBox[4 * a + k] * wa + S.rustBox[4 * b + k] * wb + S.rustBox[4 * c + k] * wc;
                        double y = At(1), pr = RustField.Prone(Box(0), Box(1), Box(2), Box(3), y);
                        int key = Key(CellAt(At(0)), CellAt(y), CellAt(At(2)));
                        prone[key] = prone.TryGetValue(key, out var was) ? (Math.Max(was.most, pr), was.sum + pr, was.count + 1) : (pr, pr, 1);
                    }
            }
        }
        if (prone.Count == 0) return null;
        var o = new Surface { cells = new(prone.Count), min = new[] { 999, 999, 999 }, max = new[] { -999, -999, -999 } };
        foreach (var (key, p) in prone)
        {
            var (i, j, k) = Cell(key);
            double mid = RustField.RustAt((i + 0.5) * R.cell, (j + 0.5) * R.cell, (k + 0.5) * R.cell, p.sum / p.count), low = mid;
            for (int a = 0; a < 8; a++) low = Math.Min(low, RustField.RustAt((i + (a & 1)) * R.cell, (j + (a >> 1 & 1)) * R.cell, (k + (a >> 2 & 1)) * R.cell, p.most));
            o.cells[key] = ((float)low, (float)mid);
            o.min[0] = Math.Min(o.min[0], i); o.min[1] = Math.Min(o.min[1], j); o.min[2] = Math.Min(o.min[2], k);
            o.max[0] = Math.Max(o.max[0], i); o.max[1] = Math.Max(o.max[1], j); o.max[2] = Math.Max(o.max[2], k);
        }
        return o;
    }

    static string Canon(string kind, string place) => place != SHELL && Loose.PlaceOf(kind, place)?.wheel != null ? "wheel" : place;
    static readonly HashSet<int> NONE = new();
    static readonly ConcurrentDictionary<(string, string, int), HashSet<int>> holeSets = new();
    /// <summary>The cells of a place rusted through, for how far gone it is (0..1).</summary>
    public static HashSet<int> HoleCells(string kind, string place, double holes)
    {
        int h = (int)M.round(holes * 100);
        if (h <= 0 || Canon(kind, place) == "wheel") return NONE;
        return holeSets.GetOrAdd((kind, place, h), k =>
        {
            double cut = RustField.HoleCut(holes) + R.field.ragged * 0.5;
            return SurfaceOf(kind, place)?.cells.Where(c => c.Value.low < cut).Select(c => c.Key).ToHashSet() ?? NONE;
        });
    }
    static readonly ConcurrentDictionary<(string, string, int, int), HashSet<int>> thickSets = new();
    /// <summary>The cells under thick scale, which a wire brush hardly touches.</summary>
    public static HashSet<int> ThickCells(string kind, string place, double rust, double holes) => thickSets.GetOrAdd((kind, Canon(kind, place), (int)M.round(rust * 100), (int)M.round(holes * 100)), k =>
    {
        double cut = RustField.ThickCut(rust, holes);
        return cut > 0 ? SurfaceOf(kind, place)?.cells.Where(c => c.Value.mid < cut).Select(c => c.Key).ToHashSet() ?? NONE : NONE;
    });

    /// <summary>The data was loaded again: forget what was worked out from the last.</summary>
    internal static void Forget() { surfaces.Clear(); holeSets.Clear(); thickSets.Clear(); dentSets.Clear(); behind.Clear(); }

    // ---- its condition ----

    /// <summary>How rusty a part is, and how far rusted through (0..1 each), from its look.</summary>
    public static (double rust, double holes) ConditionOf(PartLook look)
    {
        double from = Data.Config.decay.holesFrom;
        return (look.rust ?? look.age, look.holes ?? (look.kept ? 0 : Math.Max(0, (look.age - from) / (1 - from))));
    }
    public static PartLook LookOf(WorkTarget w) => w.truck != null ? Loose.LookAt(w.truck, w.place) : w.part.look ??= new PartLook { kept = true };
    public static double HolesOf(WorkTarget w) => Canon(w.Kind, w.place) == "wheel" ? 0 : ConditionOf(LookOf(w)).holes;
    public static double RustOf(WorkTarget w) => ConditionOf(LookOf(w)).rust;
    /// <summary>The work done on it, or null.</summary>
    public static WorkMap MapOf(WorkTarget w) => w.truck == null ? w.part.work : w.truck.work != null && w.truck.work.TryGetValue(w.place, out var m) ? m : null;

    /// <summary>A look of its own for what is worked on (until then it looked as she does), and its map.</summary>
    static WorkMap Begin(WorkTarget w)
    {
        if (w.truck == null) return w.part.work ??= new WorkMap();
        var t = w.truck;
        t.looks ??= new();
        if (!t.looks.ContainsKey(w.place)) t.looks[w.place] = Loose.OwnLook(t).Copy();
        t.work ??= new();
        return t.work.TryGetValue(w.place, out var m) ? m : t.work[w.place] = new WorkMap();
    }

    /// <summary>What a tool finds at a point of it, as a hand would judge it: "rust", "thick", "bare", "primed", "painted", "patch", "hole" or "clean hole".</summary>
    public static string SurfaceAt(WorkTarget w, double[] p)
    {
        var S = SurfaceOf(w.Kind, w.place);
        if (S == null || Nearest(S, p, R.cell * 2.5) is not int key) return null;
        int s = StateAt(w, MapOf(w), key);
        if (s == 0) return ThickCells(w.Kind, w.place, RustOf(w), HolesOf(w)).Contains(key) ? "thick" : RustOf(w) < 0.3 ? "painted" : "rust";
        return s switch { 1 => "bare", 2 => "primed", 3 => "painted", 5 => "hole", 7 => "clean hole", _ => "patch" };
    }
    static int StateAt(WorkTarget w, WorkMap m, int key) => m != null && m.TryGetValue(key, out var c) ? c.s : HoleCells(w.Kind, w.place, HolesOf(w)).Contains(key) ? 5 : 0;

    static int? Nearest(Surface S, double[] p, double reach)
    {
        int ci = CellAt(p[0]), cj = CellAt(p[1]), ck = CellAt(p[2]), r = (int)Math.Ceiling(reach / R.cell);
        int? best = null;
        double bestD = reach * reach;
        for (int i = ci - r; i <= ci + r; i++)
            for (int j = cj - r; j <= cj + r; j++)
                for (int k = ck - r; k <= ck + r; k++)
                {
                    double dx = (i + 0.5) * R.cell - p[0], dy = (j + 0.5) * R.cell - p[1], dz = (k + 0.5) * R.cell - p[2], d = dx * dx + dy * dy + dz * dz;
                    if (d < bestD && S.cells.ContainsKey(Key(i, j, k))) { best = Key(i, j, k); bestD = d; }
                }
        return best;
    }

    // ---- the tools ----

    public static readonly string[] TOOLS = { "brush", "hammer", "grinder", "welder", "patchKit", "primer", "paint" };

    static WorkTool ToolOf(string kind) => kind switch { "brush" => R.brush, "grinder" => R.grinder, "welder" => R.welder, "patchKit" => R.patch, "primer" => R.primer, "paint" => R.paint, _ => null };

    /// <summary>What a tool makes of a cell in state `s` (-1: nothing). Metal bare a while has begun to bloom, and is brushed or ground again.</summary>
    static int Makes(string tool, int s, double time, WorkCell c, int colour)
    {
        bool old = c != null && time - c.t > R.rerust * 0.05;
        return tool switch
        {
            "grinder" when s == 5 || (s == 7 && old) => 7,
            "brush" or "grinder" => s is 0 or 2 or 3 || (s == 1 && old) ? 1 : -1,
            "primer" => s is 1 or 4 or 6 ? 2 : -1,
            "paint" => s == 2 || (s == 3 && c.c != colour) ? 3 : -1,
            "welder" => s == 7 ? 4 : -1,
            "patchKit" => s == 7 ? 6 : -1,
            _ => -1,
        };
    }

    /// <summary>The middles of the squares a tool still has to do on a part, taken in the usual order (ground, closed, brushed, beaten, primed, painted): the checks work by it.</summary>
    public static List<double[]> Left(WorkTarget w, string tool)
    {
        var o = new List<double[]>();
        if (SurfaceOf(w.Kind, w.place) is not { } S) return o;
        var map = MapOf(w);
        void Add(int key) { var (i, j, k) = Cell(key); o.Add(new[] { (i + 0.5) * R.cell, (j + 0.5) * R.cell, (k + 0.5) * R.cell }); }
        if (tool == "hammer")
        {
            foreach (var d in Dents.Of(LookOf(w).dents)) foreach (var (key, _) in DentCells(w.Kind, w.place, d).cells) if ((map != null && map.TryGetValue(key, out var c) ? c.f : 0) < 1) Add(key);
            return o;
        }
        foreach (int key in S.cells.Keys)
        {
            int s = StateAt(w, map, key);
            if (tool switch { "grinder" => s == 5, "welder" or "patchKit" => s == 7, "brush" => s == 0, "primer" => s is 1 or 4 or 6, "paint" => s == 2, _ => false }) Add(key);
        }
        return o;
    }

    /// <summary>Why a tool will not do its work on this, or null: "power" (not plugged in), "empty", "gone" (too far rusted to save), "big" (holes too big for filler), "straight" (no dents).</summary>
    public static string Refusal(Simulation s, WorkTarget w, ItemState tool)
    {
        if (!Workshop.Powered(tool)) return "power";
        if (tool.kind == "patchKit" && tool.amount <= 0) return "empty";
        double holes = HolesOf(w);
        if (tool.kind is "welder" or "patchKit" && holes > R.saveable && !w.Shell) return "gone";
        if (tool.kind == "patchKit" && holes > R.smallHoles) return "big";
        if (tool.kind == "hammer" && LookOf(w).dents == null) return "straight";
        return null;
    }

    /// <summary>A tool held on a part at a point `p` of its kind's design frame for `dt` s. Returns how many cells it is changing (0: it does nothing there).</summary>
    public static int WorkAt(Simulation s, WorkTarget w, ItemState tool, double[] p, double dt)
    {
        var S = SurfaceOf(w.Kind, w.place);
        if (S == null || !(dt > 0) || !double.IsFinite(p[0] + p[1] + p[2]) || Refusal(s, w, tool) != null) return 0;
        string T = tool.kind;
        if (T == "hammer") return Hammer(s, w, S, p, dt);
        var W = ToolOf(T);
        if (W == null) return 0;
        int r = (int)Math.Ceiling(W.radius / R.cell), ci = CellAt(p[0]), cj = CellAt(p[1]), ck = CellAt(p[2]);
        var thick = T == "brush" ? ThickCells(w.Kind, w.place, RustOf(w), HolesOf(w)) : null;
        int colour = T == "paint" ? tool.colour : 0, touched = 0;
        var map = MapOf(w);
        for (int i = -r; i <= r; i++)
            for (int j = -r; j <= r; j++)
                for (int k = -r; k <= r; k++)
                {
                    if ((i * i + j * j + k * k) * R.cell * R.cell > W.radius * W.radius) continue;
                    int key = Key(ci + i, cj + j, ck + k);
                    if (!S.cells.ContainsKey(key)) continue;
                    WorkCell c = null;
                    map?.TryGetValue(key, out c);
                    int state = c?.s ?? StateAt(w, null, key), to = Makes(T, state, s.time, c, colour);
                    if (to < 0) continue;
                    touched++;
                    map ??= Begin(w);
                    if (c == null) map[key] = c = new WorkCell { s = state };
                    c.p += dt / W.time * (thick != null && state == 0 && thick.Contains(key) ? R.thick.brush : 1);
                    if (c.p < 1) continue;
                    c.s = to; c.t = s.time; c.p = 0; c.c = to == 3 ? colour : 0;
                    map.Touch(key);
                }
        if (touched == 0) return 0;
        if (T == "patchKit") tool.amount = Math.Max(0, tool.amount - dt);
        if (W.cost > 0)
        {
            s.spend.TryGetValue(T, out double owed);
            owed += W.cost * dt;
            if (owed >= R.chargeEvery)
            {
                double pounds = Math.Floor(owed);
                owed -= pounds;
                s.Charge(T switch { "grinder" => "Grinding discs", "welder" => "Welding rods and patch steel", "primer" => "Primer", _ => "Paint" }, pounds);
            }
            s.spend[T] = owed;
        }
        Finish(w);
        return touched;
    }

    /// <summary>The hammer and dolly: the whole of each dent under it comes up a little at every blow; off a dent it does nothing.</summary>
    static int Hammer(Simulation s, WorkTarget w, Surface S, double[] p, double dt)
    {
        if (Nearest(S, p, R.hammer.reach) is not int near) return 0;
        var (ni, nj, nk) = Cell(near);
        double x = (ni + 0.5) * R.cell, y = (nj + 0.5) * R.cell, z = (nk + 0.5) * R.cell;
        double step = dt / (R.hammer.blows * R.hammer.strike);
        int touched = 0;
        var map = MapOf(w);
        var done = new HashSet<int>();
        foreach (var d in Dents.Of(LookOf(w).dents))
        {
            // (The web beats every dent of a loose panel at once; here only those the hammer is over.)
            if (M.len3(d.x - x, d.y - y, d.z - z) > d.r + R.hammer.reach) continue;
            foreach (var (key, _) in DentCells(w.Kind, w.place, d).cells)
            {
                WorkCell c = null;
                map?.TryGetValue(key, out c);
                int state = c?.s ?? StateAt(w, null, key);
                if (state is 5 or 7 || (c?.f ?? 0) >= 1 || !done.Add(key)) continue;
                touched++;
                map ??= Begin(w);
                if (c == null) map[key] = c = new WorkCell { s = state };
                c.f = Math.Min(1, c.f + step);
                // (Beaten flat through its paint: it is bare there, to be painted again.)
                if (c.f >= 1 && state is 2 or 3) { c.s = 1; c.t = s.time; c.p = 0; c.c = 0; map.Touch(key); }
            }
        }
        if (touched > 0) { map.version++; Finish(w); }
        return touched;
    }

    // ---- dents ----

    static readonly ConcurrentDictionary<(string, string, Dent), (List<(int key, double w)> cells, double sum)> dentSets = new();
    static readonly ConcurrentDictionary<string, Lazy<HashSet<int>>> behind = new();
    /// <summary>The shell's cells close behind a part that comes off: no hammer reaches them.</summary>
    static HashSet<int> ShellBehind(string kind) => behind.GetOrAdd(kind, k => new Lazy<HashSet<int>>(() =>
    {
        var o = new HashSet<int>();
        var sh = SurfaceOf(k, SHELL);
        if (sh == null) return o;
        var parts = new HashSet<int>();
        foreach (var pl in Data.Pack(k).places) if (pl.wheel == null && SurfaceOf(k, pl.id) is { } S) parts.UnionWith(S.cells.Keys);
        foreach (int key in sh.cells.Keys)
        {
            var (i, j, l) = Cell(key);
            for (int a = 0; a < 27; a++) if (parts.Contains(Key(i + a % 3 - 1, j + a / 3 % 3 - 1, l + a / 9 - 1))) { o.Add(key); break; }
        }
        return o;
    })).Value;

    static (List<(int key, double w)> cells, double sum) DentCells(string kind, string place, Dent d) => dentSets.GetOrAdd((kind, Canon(kind, place), d), _ =>
    {
        var o = new List<(int, double)>();
        double sum = 0;
        var S = SurfaceOf(kind, place);
        if (S == null) return (o, 0);
        var hidden = place == SHELL ? ShellBehind(kind) : NONE;
        int r = (int)Math.Ceiling(d.r / R.cell), ci = CellAt(d.x), cj = CellAt(d.y), ck = CellAt(d.z);
        for (int i = ci - r; i <= ci + r; i++)
            for (int j = cj - r; j <= cj + r; j++)
                for (int k = ck - r; k <= ck + r; k++)
                {
                    int key = Key(i, j, k);
                    if (!S.cells.ContainsKey(key) || hidden.Contains(key)) continue;
                    double dx = (i + 0.5) * R.cell - d.x, dy = (j + 0.5) * R.cell - d.y, dz = (k + 0.5) * R.cell - d.z;
                    double q = (dx * dx + dy * dy + dz * dz) / (d.r * d.r);
                    if (q >= 1 || Math.Abs(dx * d.ix + dy * d.iy + dz * d.iz) > R.hammer.slab) continue;
                    o.Add((key, 1 - q));
                    sum += 1 - q;
                }
        return (o, sum);
    });

    /// <summary>How far a dent of a part has been beaten out (0..1); -1: it is not on this part.</summary>
    public static double DentFlatness(string kind, string place, WorkMap map, Dent d)
    {
        var (cells, sum) = DentCells(kind, place, d);
        if (sum <= 0) return -1;
        if (map == null) return 0;
        double f = 0;
        foreach (var (key, w) in cells) if (map.TryGetValue(key, out var c)) f += w * c.f;
        return Math.Min(1, f / sum / R.hammer.dentFull);
    }

    /// <summary>How deep the worst dent left on it is, as a share of what it was.</summary>
    public static double DentOf(WorkTarget w)
    {
        var look = LookOf(w);
        double left = 0;
        foreach (var d in Dents.Of(look.dents))
        {
            double f = DentFlatness(w.Kind, w.place, MapOf(w), d);
            if (f >= 0) left = Math.Max(left, 1 - f);
        }
        return (look.dent ?? 1) * left;
    }

    /// <summary>Where a hammer would do good within `r` of `p` (her design frame): points on the dents left, how deep each is (0..1), and the way out of the metal.</summary>
    public static void DentMarks(WorkTarget w, double[] p, double r, int most, List<(double[] at, double[] n, double left)> into)
    {
        var look = LookOf(w);
        double deep = look.dent ?? 1;
        if (look.dents == null || deep <= 0) return;
        var map = MapOf(w);
        var seen = new HashSet<int>();
        foreach (var d in Dents.Of(look.dents))
        {
            if (M.len3(d.x - p[0], d.y - p[1], d.z - p[2]) > r + d.r) continue;
            if (DentFlatness(w.Kind, w.place, map, d) is < 0 or >= 1) continue;
            foreach (var (key, q) in DentCells(w.Kind, w.place, d).cells)
            {
                double left = deep * q * (1 - (map != null && map.TryGetValue(key, out var c) ? c.f : 0));
                if (left <= R.hammer.marks.min || !seen.Add(key)) continue;
                if (into.Count >= most) return;
                var (i, j, k) = Cell(key);
                into.Add((new[] { (i + 0.5) * R.cell, (j + 0.5) * R.cell, (k + 0.5) * R.cell }, new[] { -d.ix, -d.iy, -d.iz }, left));
            }
        }
    }

    // ---- done ----

    /// <summary>Painted nearly all over with its holes closed (but for a stray square or two), a part is restored: it takes the look of a new one in the colour most of it was painted, and its map is dropped.</summary>
    static bool Finish(WorkTarget w)
    {
        var map = MapOf(w);
        var S = SurfaceOf(w.Kind, w.place);
        if (map == null || S == null) return false;
        var colours = new Dictionary<int, int>();
        int painted = 0;
        foreach (var c in map.Values) if (c.s == 3) { painted++; colours[c.c] = colours.GetValueOrDefault(c.c) + 1; }
        if (painted < (w.Shell ? R.shellDone : R.done) * S.cells.Count) return false;
        var holed = HoleCells(w.Kind, w.place, HolesOf(w));
        if (holed.Count(k => !map.TryGetValue(k, out var c) || c.s is 5 or 7) > R.strays * holed.Count) return false;
        double left = DentOf(w), dent = left <= R.hammer.dentLeft ? 0 : M.round(left * 10) / 10;
        int colour = colours.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key;
        var look = LookOf(w);
        if (w.Shell)
        {
            // (Her shell's look is her own: what had none of its own keeps the old one.)
            var t = w.truck;
            foreach (var pl in Data.Pack(t.spec).places) if (!Loose.IsGone(t, pl.id) && !t.looks.ContainsKey(pl.id)) t.looks[pl.id] = look.Copy();
        }
        look.age = 0;
        look.rust = 0;
        look.holes = 0;
        look.dent = dent;
        if (dent == 0) look.dents = null;
        look.paint = PaintOf(w.Kind, colour) ?? look.paint;
        if (w.truck != null) { w.truck.work.Remove(w.place); FoldLooks(w.truck); }
        else w.part.work = null;
        return true;
    }
    /// <summary>A colour of the paint can as a look's paint (null: her maker's own).</summary>
    public static string PaintOf(string kind, int colour) => colour > 0 && colour < R.colours.Count && R.colours[colour].colour is int hex ? $"{kind}:#{hex:x6}" : null;

    /// <summary>A part that looks just as her shell does needs no look of its own.</summary>
    static void FoldLooks(TruckState t)
    {
        if (t.looks == null || !t.looks.TryGetValue(SHELL, out var hers)) return;
        foreach (var k in t.looks.Keys.ToList()) if (k != SHELL && t.work?.ContainsKey(k) != true && t.looks[k].Same(hers)) t.looks.Remove(k);
    }

    /// <summary>How the work stands, each a share of the whole part (0..1); `open` how many cells of hole are left; `cells` how many it has.</summary>
    public static (double bare, double primed, double painted, double patched, int open, int cells) Shares(WorkTarget w)
    {
        var S = SurfaceOf(w.Kind, w.place);
        if (S == null) return default;
        var map = MapOf(w);
        var look = ConditionOf(LookOf(w));
        if (map == null) return (0, 0, look.rust < 0.05 ? 1 : 0, 0, HoleCells(w.Kind, w.place, look.holes).Count, S.cells.Count);
        int b = 0, p = 0, d = 0, f = 0;
        foreach (var c in map.Values) { if (c.s == 1) b++; else if (c.s == 2) p++; else if (c.s == 3) d++; else if (c.s is 4 or 6) f++; }
        int open = HoleCells(w.Kind, w.place, look.holes).Count(k => !map.TryGetValue(k, out var c) || c.s is 5 or 7);
        double n = S.cells.Count;
        return (b / n, p / n, d / n, f / n, open, S.cells.Count);
    }

    /// <summary>How much of a whole truck is as good as new, by her metal's area (0..1): what is missing from her counts as not done.</summary>
    public static double RestoredShare(TruckState t)
    {
        double all = 0, done = 0;
        void Add(string place)
        {
            var S = SurfaceOf(t.spec, place);
            if (S == null) return;
            all += S.cells.Count;
            if (place != SHELL && Loose.IsGone(t, place)) return;
            var w = WorkTarget.On(t, place);
            if (RustOf(w) < 0.05 && MapOf(w) == null) done += S.cells.Count;
            else done += Shares(w).painted * S.cells.Count;
        }
        Add(SHELL);
        foreach (var p in Data.Pack(t.spec).places) if (!Loose.Extra(p)) Add(p.id);
        return all > 0 ? done / all : 1;
    }

    /// <summary>Bare metal left out rusts again, and a hole ground clean: the time for the primer has gone by.</summary>
    public static void Step(Simulation s)
    {
        void Rust(WorkMap map)
        {
            if (map == null) return;
            List<int> drop = null;
            foreach (var (k, c) in map)
            {
                if (c.s is not (1 or 7) || s.time - c.t <= R.rerust) continue;
                c.p = c.t = 0;
                c.s = c.s == 7 ? 5 : 0;
                map.Touch(k);
                if (c.s == 0 && c.f == 0) (drop ??= new()).Add(k);
            }
            if (drop != null) foreach (int k in drop) map.Remove(k);
        }
        foreach (var t in s.trucks.Values) if (t.work != null) foreach (var m in t.work.Values) Rust(m);
        foreach (var o in s.parts.Values) Rust(o.work);
    }
}
