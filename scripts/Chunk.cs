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
    public float HeightAt(float x, float z)
    {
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
