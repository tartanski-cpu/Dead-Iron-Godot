using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// A dented truck's (or part's) own mesh (the web game's view/truck/wreckage.ts `pressDents`): her skin with its
/// triangles cut finer where a dent reaches (her panels are big flat faces with points only at their corners) and its
/// points pushed in, each dent as deep as it still is. As the hammer beats one out only that place's points are worked
/// out and sent again. It costs triangles (a few hundred a dent), no draw call.
/// </summary>
public sealed class PressedMesh
{
    sealed class Range { public int surface, place, start, count; public Dent[] dents; public float[] scale; }

    public readonly ArrayMesh Mesh;
    readonly List<Range> _ranges = new();
    readonly List<Vector3>[] _p = new List<Vector3>[2], _n = new List<Vector3>[2];
    readonly long[] _normalAt = new long[2];
    readonly int[] _normalStride = new int[2];

    /// <summary>`dentsOf` a place's dents (none: it is left as it is); `scaleOf` how deep each still is (0..1).</summary>
    public PressedMesh(SkinMesh.Arrays metal, SkinMesh.Arrays glass, Func<int, Dent[]> dentsOf, Func<int, Dent, double> scaleOf)
    {
        var a = new[] { metal, glass };
        for (int s = 0; s < 2; s++)
        {
            a[s] = Refine(a[s], dentsOf);
            _p[s] = new List<Vector3>(a[s].P);
            _n[s] = new List<Vector3>(a[s].N);
            foreach (var (place, start, count) in a[s].ranges)
            {
                var d = dentsOf(place);
                if (d == null || d.Length == 0 || count == 0) continue;
                var r = new Range { surface = s, place = place, start = start, count = count, dents = d, scale = new float[d.Length] };
                Scale(r, scaleOf);
                _ranges.Add(r);
                Press(r, a[s].P, a[s].N, 0);
            }
        }
        Mesh = SkinMesh.Build(a[0], a[1], _p[0]);
        for (int s = 0; s < Mesh.GetSurfaceCount(); s++)
        {
            var f = (RenderingServer.ArrayFormat)(long)Mesh.SurfaceGetFormat(s);
            int n = Mesh.SurfaceGetArrayLen(s);
            _normalAt[s] = RenderingServer.MeshSurfaceGetFormatOffset(f, n, (int)Godot.Mesh.ArrayType.Normal);
            _normalStride[s] = (int)RenderingServer.MeshSurfaceGetFormatNormalTangentStride(f, n);
        }
    }

    static bool Scale(Range r, Func<int, Dent, double> scaleOf)
    {
        bool any = false;
        for (int i = 0; i < r.dents.Length; i++)
        {
            float v = (float)scaleOf(r.place, r.dents[i]);
            if (Math.Abs(v - r.scale[i]) > 0.02f || v == 0 && r.scale[i] != 0) { r.scale[i] = v; any = true; }
        }
        return any;
    }

    /// <summary>A place's dents as deep as they are now: true if they were pressed again.</summary>
    public bool Again(int place, Func<int, Dent, double> scaleOf)
    {
        bool any = false;
        foreach (var r in _ranges)
        {
            if (r.place != place || !Scale(r, scaleOf)) continue;
            var P = new Vector3[r.count];
            var N = new Vector3[r.count];
            Press(r, P, N, r.start);
            var pb = new byte[12 * r.count];
            for (int i = 0; i < r.count; i++)
            {
                BitConverter.TryWriteBytes(pb.AsSpan(12 * i), P[i].X);
                BitConverter.TryWriteBytes(pb.AsSpan(12 * i + 4), P[i].Y);
                BitConverter.TryWriteBytes(pb.AsSpan(12 * i + 8), P[i].Z);
            }
            Mesh.SurfaceUpdateVertexRegion(r.surface, 12 * r.start, pb);
            int st = _normalStride[r.surface];
            var nb = new byte[st * r.count];
            for (int i = 0; i < r.count; i++)
            {
                var o = N[i].OctahedronEncode();
                BitConverter.TryWriteBytes(nb.AsSpan(st * i), (ushort)Mathf.Clamp(o.X * 65535, 0, 65535));
                BitConverter.TryWriteBytes(nb.AsSpan(st * i + 2), (ushort)Mathf.Clamp(o.Y * 65535, 0, 65535));
            }
            Mesh.SurfaceUpdateVertexRegion(r.surface, (int)_normalAt[r.surface] + st * r.start, nb);
            any = true;
        }
        return any;
    }

    /// <summary>A smooth hollow for each dent: deepest in the middle, nothing at its edge; the facings turned with it.</summary>
    void Press(Range r, IList<Vector3> P, IList<Vector3> N, int from)
    {
        for (int i = r.start; i < r.start + r.count; i++)
        {
            var q0 = _p[r.surface][i];
            var p = q0;
            // The hollow's slope: J = 1 + sum(into x grad), and a facing goes by J's inverse turned over.
            Vector3 jx = Vector3.Right, jy = Vector3.Up, jz = Vector3.Back;
            bool moved = false;
            for (int k = 0; k < r.dents.Length; k++)
            {
                if (r.scale[k] <= 0) continue;
                var d = r.dents[k];
                var c = new Vector3((float)d.x, (float)d.y, (float)d.z);
                float rr = (float)(d.r * d.r), q = q0.DistanceSquaredTo(c) / rr;
                if (q >= 1) continue;
                var into = new Vector3((float)d.ix, (float)d.iy, (float)d.iz);
                float depth = (float)d.depth * r.scale[k];
                p += into * depth * (1 - q) * (1 - q);
                var g = (q0 - c) * (-4 * depth * (1 - q) / rr);
                jx += into * g.X;
                jy += into * g.Y;
                jz += into * g.Z;
                moved = true;
            }
            P[i - from] = p;
            var n = _n[r.surface][i];
            if (moved)
            {
                var t = jy.Cross(jz) * n.X + jz.Cross(jx) * n.Y + jx.Cross(jy) * n.Z;
                if (t.LengthSquared() > 1e-10f) n = t.Normalized();
            }
            N[i - from] = n;
        }
    }

    /// <summary>Triangles cut finer near the dents: an edge is halved by its own length and where it lies alone, so two triangles that share it cut it alike and no crack opens.</summary>
    static SkinMesh.Arrays Refine(SkinMesh.Arrays a, Func<int, Dent[]> dentsOf)
    {
        var o = new SkinMesh.Arrays();
        // (Each range's triangles follow in the index list in the ranges' order.)
        int at = 0;
        foreach (var (place, start, count) in a.ranges)
        {
            int from = o.P.Count;
            for (int i = start; i < start + count; i++)
            {
                o.P.Add(a.P[i]); o.N.Add(a.N[i]); o.C.Add(a.C[i]); o.U.Add(a.U[i]);
                for (int q = 0; q < 4; q++) o.Box.Add(a.Box[4 * i + q]);
            }
            var tris = new List<(int, int, int)>();
            for (; at < a.I.Count && a.I[at] >= start && a.I[at] < start + count; at += 3) tris.Add((a.I[at] - start + from, a.I[at + 1] - start + from, a.I[at + 2] - start + from));
            var dents = dentsOf(place);
            if (dents != null && dents.Length > 0)
                for (int pass = 0; pass < 7; pass++)
                {
                    var mid = new Dictionary<(Vector3, Vector3), bool>();
                    var made = new Dictionary<(int, int), int>();
                    bool Cut(int i, int j)
                    {
                        var (p, q) = (o.P[i], o.P[j]);
                        bool turn = p.X != q.X ? p.X > q.X : p.Y != q.Y ? p.Y > q.Y : p.Z > q.Z;
                        var key = turn ? (q, p) : (p, q);
                        if (mid.TryGetValue(key, out bool had)) return had;
                        float len = p.DistanceTo(q);
                        bool cut = false;
                        foreach (var d in dents)
                        {
                            if (len < d.r * 0.3) continue;
                            var c = new Vector3((float)d.x, (float)d.y, (float)d.z);
                            var near = Geometry3D.GetClosestPointToSegment(c, key.Item1, key.Item2);
                            if (near.DistanceSquaredTo(c) < d.r * d.r * 1.1) { cut = true; break; }
                        }
                        return mid[key] = cut;
                    }
                    int Half(int i, int j)
                    {
                        var key = i < j ? (i, j) : (j, i);
                        if (made.TryGetValue(key, out int m)) return m;
                        made[key] = m = o.P.Count;
                        // (From the same end always, so both sides' new points are the very same place.)
                        o.P.Add((o.P[i] + o.P[j]) / 2);
                        var n = o.N[i] + o.N[j];
                        o.N.Add(n.LengthSquared() > 1e-8f ? n.Normalized() : o.N[i]);
                        var c = (o.C[i] + o.C[j]) / 2;
                        c.A = o.C[i].A;
                        o.C.Add(c);
                        o.U.Add(o.U[i]);
                        for (int q = 0; q < 4; q++) o.Box.Add((o.Box[4 * i + q] + o.Box[4 * j + q]) / 2);
                        return m;
                    }
                    var next = new List<(int, int, int)>(tris.Count);
                    bool any = false;
                    foreach (var (x, y, z) in tris)
                    {
                        bool A = Cut(x, y), B = Cut(y, z), C = Cut(z, x);
                        int n = (A ? 1 : 0) + (B ? 1 : 0) + (C ? 1 : 0);
                        if (n == 0) { next.Add((x, y, z)); continue; }
                        any = true;
                        // (Turned so that the cut edges come first.)
                        var (p, q, r) = n == 1 ? (A ? (x, y, z) : B ? (y, z, x) : (z, x, y)) : n == 2 ? (!C ? (x, y, z) : !A ? (y, z, x) : (z, x, y)) : (x, y, z);
                        int pq = Half(p, q);
                        if (n == 1) { next.Add((p, pq, r)); next.Add((pq, q, r)); continue; }
                        int qr = Half(q, r);
                        if (n == 2) { next.Add((pq, q, qr)); next.Add((p, pq, qr)); next.Add((p, qr, r)); continue; }
                        int rp = Half(r, p);
                        next.Add((p, pq, rp)); next.Add((pq, q, qr)); next.Add((rp, qr, r)); next.Add((pq, qr, rp));
                    }
                    tris = next;
                    if (!any) break;
                }
            foreach (var (x, y, z) in tris) { o.I.Add(x); o.I.Add(y); o.I.Add(z); }
            o.ranges.Add((place, from, o.P.Count - from));
        }
        return o;
    }
}
