using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// A kind's skin (sim/SkinData.cs) as meshes to draw and as a surface to point at, made once a kind: her whole body in
/// one mesh (metal and glass: two draw calls), and each part of the register on its own, for one lying about. Every
/// mesh is in her design frame, so a loose part's node is put `-grip` along; what a point is of (its place, its hinge,
/// its paint) goes to shaders/truck.gdshaderinc with it.
/// </summary>
public sealed class SkinMesh
{
    /// <summary>A run of triangles of one place on one hinge, with its box (design frame, shut).</summary>
    public sealed class Chunk { public int place, hinge, start, count; public bool glass; public Aabb box; }
    /// <summary>One mesh's points, before they go to the graphics card: `ranges` each group's own points (they are together).</summary>
    public sealed class Arrays
    {
        public readonly List<Vector3> P = new(), N = new();
        public readonly List<Color> C = new();
        public readonly List<Vector2> U = new();
        public readonly List<float> Box = new();
        public readonly List<int> I = new();
        public readonly List<(int place, int start, int count)> ranges = new();
    }

    public readonly SkinData S;
    public readonly string Kind;
    /// <summary>What there is of her to point at, on her (`mode` not loose), and off her by place.</summary>
    public readonly List<Chunk> On = new();
    public readonly Dictionary<int, List<Chunk>> OffOf = new();
    /// <summary>Each place's box on her (all its chunks), design frame.</summary>
    public readonly Dictionary<int, Aabb> Boxes = new();
    /// <summary>The place's number that is "all the rest" (never comes off).</summary>
    public int Rest => S.places.Count + 1;
    readonly Vector3[] _p;
    readonly int[] _i;
    ArrayMesh _whole;
    readonly Dictionary<int, ArrayMesh> _loose = new();

    static readonly Dictionary<string, SkinMesh> _all = new();
    public static SkinMesh Of(string kind)
    {
        if (_all.TryGetValue(kind, out var m)) return m;
        var s = SkinData.Of(kind);
        return _all[kind] = s == null ? null : new SkinMesh(kind, s);
    }

    SkinMesh(string kind, SkinData s)
    {
        Kind = kind;
        S = s;
        _p = new Vector3[s.vertices];
        for (int i = 0; i < _p.Length; i++) _p[i] = new Vector3(s.pos[3 * i], s.pos[3 * i + 1], s.pos[3 * i + 2]);
        _i = s.index;
        foreach (var g in s.groups)
        {
            var had = new Dictionary<int, Chunk>();
            // (A group's triangles are put in runs by hinge; most have one.)
            int at = g.start, end = g.start + g.count;
            while (at < end)
            {
                int h = s.hinge[_i[at]], from = at;
                var box = new Aabb(_p[_i[at]], Vector3.Zero);
                for (; at < end && s.hinge[_i[at]] == h; at++) box = box.Expand(_p[_i[at]]);
                var c = new Chunk { place = g.place, hinge = h, start = from, count = at - from, glass = g.glass, box = box };
                if (g.OnHer)
                {
                    On.Add(c);
                    Boxes[g.place] = Boxes.TryGetValue(g.place, out var b) ? b.Merge(box) : box;
                }
                if (g.Off)
                {
                    if (!OffOf.TryGetValue(g.place, out var l)) OffOf[g.place] = l = new();
                    l.Add(c);
                }
            }
        }
    }

    // ---- meshes ----

    Arrays Take(IEnumerable<SkinData.Group> groups)
    {
        var a = new Arrays();
        foreach (var g in groups)
        {
            var map = new Dictionary<int, int>();
            int from = a.P.Count;
            // (three.js turns its triangles the other way from Godot.)
            for (int k = g.start; k + 2 < g.start + g.count; k += 3)
                foreach (int o in new[] { 0, 2, 1 })
                {
                    int v = _i[k + o];
                    if (!map.TryGetValue(v, out int to))
                    {
                        map[v] = to = a.P.Count;
                        a.P.Add(_p[v]);
                        a.N.Add(new Vector3(S.normal[3 * v], S.normal[3 * v + 1], S.normal[3 * v + 2]).Normalized());
                        a.C.Add(Color.Color8(S.colour[3 * v], S.colour[3 * v + 1], S.colour[3 * v + 2], S.paint[v]));
                        a.U.Add(new Vector2(g.place, S.hinge[v]));
                        for (int q = 0; q < 4; q++) a.Box.Add(S.rustBox[4 * v + q]);
                    }
                    a.I.Add(to);
                }
            a.ranges.Add((g.place, from, a.P.Count - from));
        }
        return a;
    }

    /// <summary>Her metal and her glass on her (glass null: none).</summary>
    public (Arrays metal, Arrays glass) TakeOn() => (Take(S.groups.Where(g => g.OnHer && !g.glass)), Take(S.groups.Where(g => g.OnHer && g.glass)));
    public (Arrays metal, Arrays glass) TakeOff(int place) => (Take(S.groups.Where(g => g.Off && !g.glass && g.place == place)), Take(S.groups.Where(g => g.Off && g.glass && g.place == place)));

    /// <summary>One mesh of up to two surfaces: metal, then glass. `was` where each point stood before it was pressed (a dented one).</summary>
    public static ArrayMesh Build(Arrays metal, Arrays glass, List<Vector3> was = null)
    {
        var m = new ArrayMesh();
        Add(m, metal, was);
        Add(m, glass, null);
        // (A hinge or a tipping cab takes her points beyond where they stand at rest.)
        var b = m.GetAabb();
        m.CustomAabb = b.Grow(Math.Min(1.2f, b.Size.Length() * 0.25f));
        return m;
    }

    static void Add(ArrayMesh m, Arrays a, List<Vector3> was)
    {
        if (a == null || a.I.Count == 0) return;
        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = a.P.ToArray();
        arr[(int)Mesh.ArrayType.Normal] = a.N.ToArray();
        arr[(int)Mesh.ArrayType.Color] = a.C.ToArray();
        arr[(int)Mesh.ArrayType.TexUV] = a.U.ToArray();
        arr[(int)Mesh.ArrayType.Custom0] = a.Box.ToArray();
        arr[(int)Mesh.ArrayType.Index] = a.I.ToArray();
        var f = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
        if (was != null)
        {
            var o = new float[3 * was.Count];
            for (int i = 0; i < was.Count; i++) { o[3 * i] = was[i].X; o[3 * i + 1] = was[i].Y; o[3 * i + 2] = was[i].Z; }
            arr[(int)Mesh.ArrayType.Custom1] = o;
            f |= (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift);
        }
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr, null, null, f);
    }

    /// <summary>Her whole body, undented (shared by every truck of the kind).</summary>
    public ArrayMesh Whole
    {
        get
        {
            if (_whole != null) return _whole;
            var (m, g) = TakeOn();
            return _whole = Build(m, g);
        }
    }

    /// <summary>A place's number, the one wheel standing for all of hers (-1: not of the register).</summary>
    public int NumberOf(string place) => place != null && place.StartsWith("wheel") && S.Wheel >= 0 ? S.Wheel : S.NumberOf(place);

    /// <summary>One part on its own, undented, still in her design frame (null: it has no shape).</summary>
    public ArrayMesh LoosePart(string place)
    {
        int n = NumberOf(place);
        if (n < 0 || !OffOf.ContainsKey(n)) return null;
        if (_loose.TryGetValue(n, out var m)) return m;
        var (a, g) = TakeOff(n);
        return _loose[n] = Build(a, g);
    }

    /// <summary>A loose part's box, about its grip (`grip` in the design frame).</summary>
    public Aabb BoxOf(string place, Vector3 grip)
    {
        var b = new Aabb();
        bool any = false;
        if (OffOf.TryGetValue(NumberOf(place), out var l)) foreach (var c in l) { b = any ? b.Merge(c.box) : c.box; any = true; }
        b.Position -= grip;
        return b;
    }

    // ---- pointing at her ----

    /// <summary>What a look or a tool meets: how far, which place, where (design frame, shut) and which way the metal faces there.</summary>
    public struct Hit { public float d; public int place; public Vector3 at, n; public bool glass; }

    static bool RayBox(Aabb b, Vector3 o, Vector3 inv, float most)
    {
        var a = (b.Position - o) * inv;
        var c = (b.End - o) * inv;
        float t0 = Math.Max(Math.Max(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y)), Math.Min(a.Z, c.Z));
        float t1 = Math.Min(Math.Min(Math.Max(a.X, c.X), Math.Max(a.Y, c.Y)), Math.Max(a.Z, c.Z));
        return t1 >= Math.Max(0, t0) && t0 < most;
    }

    /// <summary>
    /// The first of her surface along a line in her design frame, of the places `on` lets through; `turn` how each
    /// hinge stands (null: all shut).
    /// </summary>
    public bool Ray(IReadOnlyList<Chunk> chunks, Vector3 from, Vector3 dir, float most, Func<int, bool> on, Transform3D[] turn, out Hit hit)
    {
        hit = default;
        hit.d = most;
        bool any = false;
        foreach (var c in chunks)
        {
            if (!on(c.place)) continue;
            var (o, d) = (from, dir);
            if (turn != null && c.hinge > 0) { var back = turn[c.hinge].AffineInverse(); (o, d) = (back * from, back.Basis * dir); }
            var inv = new Vector3(1 / (Math.Abs(d.X) < 1e-9f ? 1e-9f : d.X), 1 / (Math.Abs(d.Y) < 1e-9f ? 1e-9f : d.Y), 1 / (Math.Abs(d.Z) < 1e-9f ? 1e-9f : d.Z));
            if (!RayBox(c.box, o, inv, hit.d)) continue;
            for (int k = c.start; k < c.start + c.count; k += 3)
            {
                var a = _p[_i[k]];
                var e1 = _p[_i[k + 1]] - a;
                var e2 = _p[_i[k + 2]] - a;
                var q = d.Cross(e2);
                float det = e1.Dot(q);
                if (Math.Abs(det) < 1e-12f) continue;
                float f = 1 / det;
                var s = o - a;
                float u = f * s.Dot(q);
                if (u < 0 || u > 1) continue;
                var r = s.Cross(e1);
                float v = f * d.Dot(r);
                if (v < 0 || u + v > 1) continue;
                float t = f * e2.Dot(r);
                if (t < 0 || t >= hit.d) continue;
                var n = e1.Cross(e2).Normalized();
                hit = new Hit { d = t, place = c.place, at = o + d * t, n = n.Dot(d) > 0 ? -n : n, glass = c.glass };
                any = true;
            }
        }
        return any;
    }

    /// <summary>The nearest of her surface to a point (design frame) within `most`.</summary>
    public bool Near(IReadOnlyList<Chunk> chunks, Vector3 p, float most, Func<int, bool> on, Transform3D[] turn, out Hit hit)
    {
        hit = default;
        hit.d = most;
        bool any = false;
        foreach (var c in chunks)
        {
            if (!on(c.place)) continue;
            var o = turn != null && c.hinge > 0 ? turn[c.hinge].AffineInverse() * p : p;
            if (!c.box.Grow(hit.d).HasPoint(o)) continue;
            for (int k = c.start; k < c.start + c.count; k += 3)
            {
                var (a, b, e) = (_p[_i[k]], _p[_i[k + 1]], _p[_i[k + 2]]);
                var q = Closest(o, a, b, e);
                float d = q.DistanceTo(o);
                if (d >= hit.d) continue;
                hit = new Hit { d = d, place = c.place, at = q, n = (b - a).Cross(e - a).Normalized(), glass = c.glass };
                any = true;
            }
        }
        return any;
    }

    /// <summary>The nearest point of a triangle.</summary>
    static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac, ap) = (b - a, c - a, p - a);
        float d1 = ab.Dot(ap), d2 = ac.Dot(ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        float d3 = ab.Dot(bp), d4 = ac.Dot(bp);
        if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = ab.Dot(cp), d6 = ac.Dot(cp);
        if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        float den = 1 / (va + vb + vc);
        return a + ab * (vb * den) + ac * (vc * den);
    }

    /// <summary>Which way a part's surface faces nearest a point of it (its bolts' heads).</summary>
    public Vector3 Facing(string place, Vector3 at)
    {
        int n = NumberOf(place);
        return OffOf.TryGetValue(n, out var l) && Near(l, at, 1, _ => true, null, out var h) ? h.n : Vector3.Up;
    }
}
