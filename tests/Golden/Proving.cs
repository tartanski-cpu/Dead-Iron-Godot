using System;
using System.IO;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>The web game's proving ground, exported exactly (tools/export/proving.test.ts): heights, softness, surfaces, posts, trees, the wading pool.</summary>
public static class Proving
{
    public static GridGround Load(string dir)
    {
        var g = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "ground.json"))).RootElement;
        int nx = g.GetProperty("nx").GetInt32(), nz = g.GetProperty("nz").GetInt32();
        int snx = g.GetProperty("softNx").GetInt32(), snz = g.GetProperty("softNz").GetInt32();
        var raw = File.ReadAllBytes(Path.Combine(dir, "heights.f32"));
        var h = new float[nx * nz];
        Buffer.BlockCopy(raw, 0, h, 0, h.Length * 4);
        var ground = new GridGround(h, nx, nz, g.GetProperty("cell").GetDouble(),
            File.ReadAllBytes(Path.Combine(dir, "softness.u8")), File.ReadAllBytes(Path.Combine(dir, "surface.u8")),
            snx, snz, g.GetProperty("softCell").GetDouble());
        foreach (var o in g.GetProperty("obstacles").EnumerateArray())
            ground.AddObstacle(new Obstacle { x = o[0].GetDouble(), z = o[1].GetDouble(), r = o[2].GetDouble() });
        foreach (var a in g.GetProperty("anchors").EnumerateArray())
        {
            var an = new Anchor { id = a.GetProperty("id").GetString(), kind = a.GetProperty("kind").GetString(), x = a.GetProperty("x").GetDouble(), z = a.GetProperty("z").GetDouble() };
            ground.Anchors[an.id] = an;
        }
        foreach (var p in g.GetProperty("tarns").EnumerateArray())
            ground.Pools.Add(new[] { p.GetProperty("x").GetDouble(), p.GetProperty("z").GetDouble(), p.GetProperty("r").GetDouble(), p.GetProperty("y").GetDouble() });
        return ground;
    }
}
