using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// A real map's ground read from its files with no Godot (what scripts/Place.cs and Drive.LoadGround build in the
/// game: heights, fine squares, softness, trees, boulders, fallen trees, water), for tools that work on the maps.
/// In the web game's own frame.
/// </summary>
public sealed class PlaceFiles
{
    public PlaceGround ground;
    public JsonElement meta;
    /// <summary>The route's points (x, z), the barn's and the buildings' places.</summary>
    public double[][] route, buildings;
    public double bx, bz, byaw;
    public bool hasBarn;

    public static PlaceFiles Load(string root, string id)
    {
        string dir = Path.Combine(root, "data/places", id);
        var m = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "place.json"))).RootElement;
        var p = new PlaceFiles { meta = m };
        double N(JsonElement e, string k) => e.GetProperty(k).GetDouble();
        int I(JsonElement e, string k) => e.GetProperty(k).GetInt32();
        byte[] Bytes(string f)
        {
            using var gz = new GZipStream(File.OpenRead(Path.Combine(dir, f + ".gzdata")), CompressionMode.Decompress);
            using var o = new MemoryStream();
            gz.CopyTo(o);
            return o.ToArray();
        }
        int nx = I(m, "nx"), nz = I(m, "nz");
        double cell = N(m, "cell"), fcell = cell;
        float[][] fine = null;
        int across = 0, ftile = 1;
        if (m.GetProperty("fine").ValueKind == JsonValueKind.Object)
        {
            var f = m.GetProperty("fine");
            across = I(f, "across"); ftile = I(f, "tile"); fcell = N(f, "cell");
            int side = ftile * (int)Math.Round(cell / fcell) + 1, k = 0;
            var raw = Bytes("fine.d16");
            fine = new float[I(f, "count")][];
            foreach (var idx in f.GetProperty("list").EnumerateArray())
            {
                fine[idx.GetInt32()] = Undelta(raw.AsSpan(k * side * side * 2, side * side * 2).ToArray(), side, f.GetProperty("bases")[k].GetInt32());
                k++;
            }
        }
        var g = p.ground = new PlaceGround(Undelta(Bytes("heights.d16"), nx, I(m, "base")), nx, nz, cell, fine, across, ftile, fcell,
            Bytes("soft.u8"), Bytes("surface.u8"), I(m, "softNx"), I(m, "softNz"), N(m, "softCell"), null, 0, 0, 1, 0, 0);
        var stones = m.GetProperty("boulders").EnumerateArray().Select(b => b.EnumerateArray().Take(4).Select(v => v.GetDouble()).ToArray()).ToList();
        var slabs = m.GetProperty("slabs").EnumerateArray().Select(b => new[] { "x", "z", "c", "s", "a", "b", "t", "gx", "gz", "e", "cr", "d" }.Select(k => N(b, k)).ToArray()).ToList();
        if (stones.Count + slabs.Count > 0) g.Rocks = new Boulders(stones, slabs, 0.95, 0.2);
        double F(string k, double d) => m.TryGetProperty("fallen", out var f) ? N(f, k) : d;
        if (m.TryGetProperty("logs", out var lj) && lj.GetArrayLength() > 0)
        {
            g.Fallen = new Logs(g, lj.EnumerateArray().Select(l => new[] { "x", "z", "yaw", "len", "r0", "r1" }.Select(k => N(l, k)).ToArray()).ToList(), F("barkMu", 0.55), F("camber", 0.6), F("postGap", 0.5));
        }
        var raw32 = Bytes("trees.f32");
        var trees = new float[raw32.Length / 4];
        Buffer.BlockCopy(raw32, 0, trees, 0, raw32.Length);
        for (int i = 0; i < trees.Length; i += 5)
            if (trees[i + 2] >= Data.Config.scenery.plantAnchorSize) g.AddObstacle(new Obstacle { x = trees[i], z = trees[i + 1], r = Data.Config.scenery.plantTrunk * trees[i + 2] });
        g.Water = new WaterMap(g);
        string water = Path.Combine(dir, "water.json");
        if (File.Exists(water)) g.Water.LoadJson(File.ReadAllText(water));
        g.Water.Rebuild();
        p.route = m.GetProperty("route").EnumerateArray().Select(q => new[] { q[0].GetDouble(), q[1].GetDouble() }).ToArray();
        p.buildings = m.GetProperty("buildings").EnumerateArray().Select(b => new[] { N(b, "x"), N(b, "z") }).ToArray();
        if (m.GetProperty("barn").ValueKind == JsonValueKind.Object)
        {
            var b = m.GetProperty("barn");
            p.hasBarn = true; p.bx = N(b, "x"); p.bz = N(b, "z"); p.byaw = N(b, "yaw");
        }
        return p;
    }

    static float[] Undelta(byte[] b, int nx, int @base)
    {
        var cm = new int[b.Length / 2];
        var h = new float[cm.Length];
        for (int i = 0; i < cm.Length; i++)
        {
            cm[i] = (i == 0 ? @base : i % nx == 0 ? cm[i - nx] : cm[i - 1]) + (short)(b[2 * i] | (b[2 * i + 1] << 8));
            h[i] = cm[i] / 100f;
        }
        return h;
    }
}
