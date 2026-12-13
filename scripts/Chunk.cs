using System;
using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// A square of a real place, exported from the web game by tools/export/terrain.test.ts:
/// the near square on a 1 m grid (heights, softness, surface), a wider square round it on an
/// 8 m grid, its trees and its trail. Coordinates are metres from the square's centre,
/// x east, z south (the web game's frame, which is Godot's too: y up, forward -z).
/// </summary>
public sealed class Chunk
{
    public string Name;
    public int NearN, FarN;
    public float NearSize, FarSize, NearStep, FarStep;
    public float[] NearH, FarH;
    /// <summary>Two bytes a near point: softness 0..255, surface (0 grass, 1 track, 2 gravel/rock).</summary>
    public byte[] Ground;
    /// <summary>x, y, z, size, habitat.</summary>
    public List<float[]> Trees = new();
    public List<Vector3> Route = new();
    public Vector3 Start;
    public float StartYaw;
    /// <summary>
    /// The whole place this square is cut from (data/places/, scripts/Place.cs), or null for the
    /// stage 1 square alone. With a place, the near square is the place's own ground round the start
    /// sampled every metre (its softness and surface are where the test bogs are laid), and the
    /// heights everywhere are the place's.
    /// </summary>
    public Place Place;

    /// <summary>The near square of a whole place: 1 km round the start, on a 1 m grid (the scene's origin is its middle).</summary>
    public static Chunk FromPlace(Place p)
    {
        var c = new Chunk { Place = p, Name = p.Name, NearSize = 1024, NearStep = 1, NearN = 1025, FarSize = 1024, FarStep = 1, FarN = 1025 };
        int n = c.NearN;
        float half = c.NearSize / 2;
        c.NearH = new float[n * n];
        c.Ground = new byte[n * n * 2];
        var g = p.Ground;
        for (int r = 0; r < n; r++)
            for (int col = 0; col < n; col++)
            {
                float x = -half + col, z = -half + r;
                int i = r * n + col;
                c.NearH[i] = (float)g.SurveyHeight(x, z);
                c.Ground[i * 2] = (byte)Math.Round(Math.Clamp(g.WebSoftness(x + g.ox, z + g.oz), 0, 1) * 255);
                c.Ground[i * 2 + 1] = (byte)g.WebSurface(x + g.ox, z + g.oz);
            }
        c.FarH = c.NearH;
        // The place's ground reads the near square's bytes inside it (where the test bogs go).
        g.Overlay = c.Ground; g.OverlayN = n; g.OverlayStep = c.NearStep;
        for (int i = 0; i < p.Trees.Length; i += 5)
        {
            float x = p.Trees[i], z = p.Trees[i + 1];
            c.Trees.Add(new[] { x, p.HeightAt(x, z), z, p.Trees[i + 2], p.Trees[i + 3] });
        }
        c.Route = p.Line(p.Meta.GetProperty("route"));
        c.Start = p.Start(out c.StartYaw);
        return c;
    }

    public static Chunk Load(string dir)
    {
        var c = new Chunk();
        var d = Json.ParseString(FileAccess.GetFileAsString(dir + "/chunk.json")).AsGodotDictionary();
        c.Name = d["name"].AsString();
        var near = d["near"].AsGodotDictionary();
        var far = d["far"].AsGodotDictionary();
        c.NearN = (int)near["n"].AsDouble();
        c.NearSize = (float)near["size"].AsDouble();
        c.NearStep = (float)near["step"].AsDouble();
        c.FarN = (int)far["n"].AsDouble();
        c.FarSize = (float)far["size"].AsDouble();
        c.FarStep = (float)far["step"].AsDouble();
        c.NearH = Heights(FileAccess.GetFileAsBytes(dir + "/near_h.r16"), (float)near["lo"].AsDouble(), (float)near["hi"].AsDouble());
        c.FarH = Heights(FileAccess.GetFileAsBytes(dir + "/far_h.r16"), (float)far["lo"].AsDouble(), (float)far["hi"].AsDouble());
        c.Ground = FileAccess.GetFileAsBytes(dir + "/near_ground.rg8");
        foreach (var t in d["trees"].AsGodotArray())
        {
            var a = t.AsGodotArray();
            c.Trees.Add(new[] { (float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble(), (float)a[3].AsDouble(), (float)a[4].AsDouble() });
        }
        foreach (var p in d["route"].AsGodotArray())
        {
            var a = p.AsGodotArray();
            c.Route.Add(new Vector3((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble()));
        }
        var s = d["start"].AsGodotArray();
        c.Start = new Vector3((float)s[0].AsDouble(), (float)s[1].AsDouble(), (float)s[2].AsDouble());
        c.StartYaw = (float)s[3].AsDouble();
        return c;
    }

    static float[] Heights(byte[] raw, float lo, float hi)
    {
        var h = new float[raw.Length / 2];
        float k = (hi - lo) / 65535f;
        for (int i = 0; i < h.Length; i++) h[i] = lo + (raw[2 * i] | (raw[2 * i + 1] << 8)) * k;
        return h;
    }

    /// <summary>The near grid's height at a point index (clamped to the grid).</summary>
    public float NearAt(int col, int row)
    {
        col = Math.Clamp(col, 0, NearN - 1);
        row = Math.Clamp(row, 0, NearN - 1);
        return NearH[row * NearN + col];
    }

    public float FarAt(int col, int row)
    {
        col = Math.Clamp(col, 0, FarN - 1);
        row = Math.Clamp(row, 0, FarN - 1);
        return FarH[row * FarN + col];
    }

    /// <summary>The ground's height under (x, z): the near grid where it reaches, else the far one. Bilinear.</summary>
    /// <summary>What feet stand on: the ground with the barn's pit in it (sim Ground.Height), else HeightAt.</summary>
    public float FeetAt(float x, float z) => Place != null ? (float)Place.Ground.Height(x, z) : HeightAt(x, z);

    public float HeightAt(float x, float z)
    {
        if (Place != null) return Place.HeightAt(x, z);
        float half = NearSize / 2;
        if (x > -half && x < half && z > -half && z < half)
            return Bilinear(NearH, NearN, (x + half) / NearStep, (z + half) / NearStep);
        float fh = FarSize / 2;
        return Bilinear(FarH, FarN, Math.Clamp((x + fh) / FarStep, 0, FarN - 1.001f), Math.Clamp((z + fh) / FarStep, 0, FarN - 1.001f));
    }

    static float Bilinear(float[] h, int n, float u, float v)
    {
        int c = Math.Clamp((int)u, 0, n - 2), r = Math.Clamp((int)v, 0, n - 2);
        float fu = u - c, fv = v - r;
        float a = h[r * n + c], b = h[r * n + c + 1], d = h[(r + 1) * n + c], e = h[(r + 1) * n + c + 1];
        return (a * (1 - fu) + b * fu) * (1 - fv) + (d * (1 - fu) + e * fu) * fv;
    }
}
