using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using DeadIron.Sim;
using Godot;

namespace DeadIron;

/// <summary>
/// A whole real place of the web game (one of the maps its first page lists), exported by
/// tools/export/place.test.ts into data/places/&lt;id&gt;/: its ground (sim/PlaceGround.cs) and
/// everything on it (trees, water, paths, buildings, boulders, fallen trees, names), as data.
///
/// Positions are kept in the SCENE's frame: the web game's world less (Ox, Oz), a point near the
/// start, so the numbers stay small (see PlaceGround).
/// </summary>
public sealed class Place
{
    public string Id, Name, Credits;
    public PlaceGround Ground;
    public float Ox, Oz;
    public JsonElement Meta;
    /// <summary>Five a tree: x, z (scene frame), size, habitat (1 forest, 2 scrub and lone trees, 3 a scrub place's scrub), kind (an index into trees.json's kinds).</summary>
    public float[] Trees;
    /// <summary>Pass 2's baked light (tools/bake/light.py): a byte per point of the height grid, 255 open sky; null if not baked.</summary>
    public byte[] Light;
    /// <summary>x, z (scene frame), size, kind (0 bush, 1 reeds).</summary>
    public float[] Bushes;
    public Dictionary<string, Color> Colours = new();
    public float RockFrom, RockFull;
    public Dictionary<string, float> TreeMix = new(), ScrubMix;
    public bool FlatRoofs;
    public float PlantAnchorSize, PlantTrunk;

    public static bool Exists(string id) => Godot.FileAccess.FileExists($"res://data/places/{id}/place.json");

    /// <summary>Loads data/places/&lt;id&gt;, its scene frame centred on the start (to the whole metre).</summary>
    public static Place Load(string id)
    {
        string dir = $"res://data/places/{id}";
        var p = new Place();
        var doc = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(dir + "/place.json"));
        var m = doc.RootElement;
        p.Meta = m;
        p.Id = m.GetProperty("id").GetString();
        p.Name = m.GetProperty("name").GetString();
        p.Credits = m.GetProperty("credits").GetString();
        var st = m.GetProperty("start");
        p.Ox = MathF.Round((float)st.GetProperty("x").GetDouble());
        p.Oz = MathF.Round((float)st.GetProperty("z").GetDouble());

        int nx = m.GetProperty("nx").GetInt32(), nz = m.GetProperty("nz").GetInt32();
        double cell = m.GetProperty("cell").GetDouble();
        var heights = Undelta(Bytes(dir + "/heights.d16.gzdata"), nx, m.GetProperty("base").GetInt32());
        float[][] fine = null;
        int across = 0, ftile = 1;
        double fcell = cell;
        if (m.GetProperty("fine").ValueKind == JsonValueKind.Object)
        {
            var f = m.GetProperty("fine");
            across = f.GetProperty("across").GetInt32();
            ftile = f.GetProperty("tile").GetInt32();
            fcell = f.GetProperty("cell").GetDouble();
            int side = ftile * (int)Math.Round(cell / fcell) + 1;
            var raw = Bytes(dir + "/fine.d16.gzdata");
            fine = new float[f.GetProperty("count").GetInt32()][];
            var list = f.GetProperty("list");
            var bases = f.GetProperty("bases");
            int k = 0;
            foreach (var idx in list.EnumerateArray())
            {
                var seg = new byte[side * side * 2];
                Buffer.BlockCopy(raw, k * seg.Length, seg, 0, seg.Length);
                fine[idx.GetInt32()] = Undelta(seg, side, bases[k].GetInt32());
                k++;
            }
        }
        int snx = m.GetProperty("softNx").GetInt32(), snz = m.GetProperty("softNz").GetInt32();
        double scell = m.GetProperty("softCell").GetDouble();
        byte[] plants = null;
        int pnx = 0, pnz = 0;
        double pcell = 1;
        if (m.GetProperty("plantMask").ValueKind == JsonValueKind.Object)
        {
            var pm = m.GetProperty("plantMask");
            pnx = pm.GetProperty("nx").GetInt32(); pnz = pm.GetProperty("nz").GetInt32(); pcell = pm.GetProperty("cell").GetDouble();
            plants = Bytes(dir + "/plants.u8.gzdata");
        }
        p.Ground = new PlaceGround(heights, nx, nz, cell, fine, across, ftile, fcell,
            Bytes(dir + "/soft.u8.gzdata"), Bytes(dir + "/surface.u8.gzdata"), snx, snz, scell, plants, pnx, pnz, pcell, p.Ox, p.Oz);
        // The rock gardens' stones and slabs (the web game's sim/boulders.ts, made there), moved into the scene's frame.
        var stones = new List<double[]>();
        foreach (var b in m.GetProperty("boulders").EnumerateArray())
            stones.Add(new[] { b[0].GetDouble() - p.Ox, b[1].GetDouble(), b[2].GetDouble() - p.Oz, b[3].GetDouble() });
        var slabs = new List<double[]>();
        foreach (var b in m.GetProperty("slabs").EnumerateArray())
        {
            double D(string k) => b.GetProperty(k).GetDouble();
            slabs.Add(new[] { D("x") - p.Ox, D("z") - p.Oz, D("c"), D("s"), D("a"), D("b"), D("t"), D("gx"), D("gz"), D("e"), D("cr"), D("d") });
        }
        if (stones.Count + slabs.Count > 0)
        {
            double mu = 0.95, deepest = 0.2;
            if (m.TryGetProperty("rockGardens", out var rg)) { mu = rg.GetProperty("mu").GetDouble(); deepest = rg.GetProperty("deepest").GetDouble(); }
            p.Ground.Rocks = new Sim.Boulders(stones, slabs, mu, deepest);
        }
        // The fallen trees (the web game's sim/logs.ts, as game number 1 deals them): solid where they lie.
        if (m.TryGetProperty("logs", out var lj) && lj.GetArrayLength() > 0)
        {
            double barkMu = 0.55, camber = 0.6, postGap = 0.5;
            if (m.TryGetProperty("fallen", out var fj)) { barkMu = fj.GetProperty("barkMu").GetDouble(); camber = fj.GetProperty("camber").GetDouble(); postGap = fj.GetProperty("postGap").GetDouble(); }
            var logs = new List<double[]>();
            foreach (var l in lj.EnumerateArray())
            {
                double D(string k) => l.GetProperty(k).GetDouble();
                logs.Add(new[] { D("x") - p.Ox, D("z") - p.Oz, D("yaw"), D("len"), D("r0"), D("r1") });
            }
            p.Ground.Fallen = new Sim.Logs(p.Ground, logs, barkMu, camber, postGap);
        }

        p.Trees = Floats(dir + "/trees.f32.gzdata");
        if (Godot.FileAccess.FileExists(dir + "/light.u8.gzdata")) p.Light = Bytes(dir + "/light.u8.gzdata");
        for (int i = 0; i < p.Trees.Length; i += 5) { p.Trees[i] -= p.Ox; p.Trees[i + 1] -= p.Oz; }
        p.Bushes = Floats(dir + "/bushes.f32.gzdata");
        for (int i = 0; i < p.Bushes.Length; i += 4) { p.Bushes[i] -= p.Ox; p.Bushes[i + 1] -= p.Oz; }

        var col = m.GetProperty("colours");
        foreach (var c in col.EnumerateObject())
            if (c.Value.ValueKind == JsonValueKind.Number && c.Value.GetDouble() > 1) p.Colours[c.Name] = Hex(c.Value.GetInt32());
        p.RockFrom = (float)col.GetProperty("rockFrom").GetDouble();
        p.RockFull = (float)col.GetProperty("rockFull").GetDouble();
        var sc = m.GetProperty("scenery");
        foreach (var t in sc.GetProperty("treeMix").EnumerateObject()) p.TreeMix[t.Name] = (float)t.Value.GetDouble();
        if (sc.GetProperty("scrubMix").ValueKind == JsonValueKind.Object)
        {
            p.ScrubMix = new();
            foreach (var t in sc.GetProperty("scrubMix").EnumerateObject()) p.ScrubMix[t.Name] = (float)t.Value.GetDouble();
        }
        p.FlatRoofs = sc.GetProperty("flatRoofs").ValueKind == JsonValueKind.True;
        p.PlantAnchorSize = (float)m.GetProperty("plantAnchorSize").GetDouble();
        p.PlantTrunk = (float)m.GetProperty("plantTrunk").GetDouble();
        return p;
    }

    public static Color Hex(int v) => new(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
    public Color C(string name, Color fallback) => Colours.TryGetValue(name, out var c) ? c : fallback;

    /// <summary>The ground's height in the scene's frame.</summary>
    public float HeightAt(float x, float z) => (float)Ground.SurveyHeight(x, z);

    /// <summary>A line of the place's (web frame, [[x, z], ...]) in the scene's frame, at ground height.</summary>
    public List<Vector3> Line(JsonElement pts)
    {
        var l = new List<Vector3>(pts.GetArrayLength());
        foreach (var q in pts.EnumerateArray())
        {
            float x = (float)q[0].GetDouble() - Ox, z = (float)q[1].GetDouble() - Oz;
            l.Add(new Vector3(x, HeightAt(x, z), z));
        }
        return l;
    }

    /// <summary>The start in the scene's frame (x, ground, z) and its heading.</summary>
    public Vector3 Start(out float yaw)
    {
        var st = Meta.GetProperty("start");
        yaw = (float)st.GetProperty("yaw").GetDouble();
        float x = (float)st.GetProperty("x").GetDouble() - Ox, z = (float)st.GetProperty("z").GetDouble() - Oz;
        return new Vector3(x, HeightAt(x, z), z);
    }

    public static byte[] Bytes(string path)
    {
        var raw = Godot.FileAccess.GetFileAsBytes(path);
        using var gz = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress);
        using var o = new MemoryStream();
        gz.CopyTo(o);
        return o.ToArray();
    }

    static float[] Floats(string path)
    {
        var b = Bytes(path);
        var f = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
        return f;
    }

    /// <summary>Heights from centimetre steps along each row (a row's first from the first of the row before; the very first from `base`).</summary>
    static float[] Undelta(byte[] b, int nx, int @base)
    {
        int n = b.Length / 2;
        var cm = new int[n];
        var h = new float[n];
        for (int i = 0; i < n; i++)
        {
            int d = (short)(b[2 * i] | (b[2 * i + 1] << 8));
            int prev = i == 0 ? @base : i % nx == 0 ? cm[i - nx] : cm[i - 1];
            cm[i] = prev + d;
            h[i] = cm[i] / 100f;
        }
        return h;
    }
}
