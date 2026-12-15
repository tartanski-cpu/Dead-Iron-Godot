using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The place's water, drawn (docs/WATER.md): its rivers and lakes as the web game lays them
/// (data/&lt;place&gt;/water.json, read by the model as sim/Water.cs) and the test pools laid on the
/// trail (data/water.json "pools"), all as one mesh and one draw call, lit as the web game's PC
/// water is (shaders/water.gdshader). The spray, foam and bow waves are scripts/WaterSpray.cs.
///
/// Each river is a ribbon in its channel, four points across (its drawn edge on each side and a
/// buried outer edge beyond, as the web game's, for when it rises), white where it falls steeply;
/// each lake its outline filled flat at its level (triangulated by the web game's own code); each
/// pool a flat disc.
/// </summary>
public partial class Water : Node3D
{
    public static JsonElement Settings;
    public static Texture2D Ripples;
    /// <summary>The look's shared numbers (sun, sky), set on every water material.</summary>
    public static readonly List<ShaderMaterial> Materials = new();

    public static JsonElement LoadJson()
    {
        if (Settings.ValueKind == JsonValueKind.Undefined)
            Settings = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://data/water.json")).RootElement.Clone();
        return Settings;
    }

    /// <summary>The ripple and foam picture (the web game's rippleTexture, exported as it is: rg the ripples' slopes, b the foam's lace, a its clumps).</summary>
    public static Texture2D RippleTexture()
    {
        if (Ripples != null) return Ripples;
        var raw = Godot.FileAccess.GetFileAsBytes("res://data/water/ripples.rgba");
        int n = (int)Math.Sqrt(raw.Length / 4);
        var img = Image.CreateFromData(n, n, false, Image.Format.Rgba8, raw);
        img.GenerateMipmaps();
        return Ripples = ImageTexture.CreateFromImage(img);
    }

    static float[] F3(JsonElement e) => new[] { (float)e[0].GetDouble(), (float)e[1].GetDouble(), (float)e[2].GetDouble() };
    static Color Col(JsonElement e) { var f = F3(e); return new Color(f[0], f[1], f[2]); }

    /// <summary>A material for one of the water's shaders, with the sun's and sky's numbers set.</summary>
    public static ShaderMaterial Material(string shader, Vector3 sunDir)
    {
        var S = LoadJson();
        var L = S.GetProperty("look");
        var sky = S.GetProperty("sky");
        var m = new ShaderMaterial { Shader = GD.Load<Shader>(shader) };
        m.SetShaderParameter("sun_dir", sunDir);
        m.SetShaderParameter("sun_light", Col(sky.GetProperty("sun")));
        m.SetShaderParameter("sky_light", Col(sky.GetProperty("ambient")));
        m.SetShaderParameter("ground_light", Col(sky.GetProperty("ground")));
        m.SetShaderParameter("horizon", Col(sky.GetProperty("horizon")));
        m.SetShaderParameter("zenith", Col(sky.GetProperty("zenith")));
        m.SetShaderParameter("reflect_most", (float)L.GetProperty("reflect").GetDouble());
        m.SetShaderParameter("glint", (float)L.GetProperty("glint").GetDouble());
        m.SetShaderParameter("shine", (float)L.GetProperty("shine").GetDouble());
        m.SetShaderParameter("ripples", RippleTexture());
        m.SetShaderParameter("lace_map", RippleTexture());
        m.SetShaderParameter("water", Col(S.GetProperty("colour")));
        m.SetShaderParameter("ripple", (float)L.GetProperty("ripple").GetDouble());
        Materials.Add(m);
        return m;
    }

    /// <summary>
    /// The test pools (data/water.json "pools"), laid on the trail before anything reads the ground:
    /// each one's bed cut into the near square's heights (a whole place: laid over its survey, PlaceGround.Reshape),
    /// its level the ground at its middle, made level as a farm pond.
    /// Returns each as the model's pool (x, z, radius, level).
    /// </summary>
    public static List<WaterMap.Pool> LayPools(Chunk c)
    {
        var made = new List<WaterMap.Pool>();
        var S = LoadJson();
        if (!S.TryGetProperty("pools", out var pools) || c.Route.Count < 2) return made;
        // The route measured from the point nearest the start (as the test bogs are).
        int s0 = 0;
        float best = float.MaxValue;
        for (int i = 0; i < c.Route.Count; i++)
        {
            float d = new Vector2(c.Route[i].X - c.Start.X, c.Route[i].Z - c.Start.Z).Length();
            if (d < best) { best = d; s0 = i; }
        }
        foreach (var p in pools.EnumerateArray())
        {
            float along = (float)p.GetProperty("along").GetDouble(), side = (float)p.GetProperty("side").GetDouble();
            float r = (float)p.GetProperty("radius").GetDouble(), deep = (float)p.GetProperty("deep").GetDouble(), bank = (float)p.GetProperty("bank").GetDouble();
            float acc = 0;
            int k = s0;
            while (k < c.Route.Count - 1)
            {
                float step = new Vector2(c.Route[k + 1].X - c.Route[k].X, c.Route[k + 1].Z - c.Route[k].Z).Length();
                if (acc + step >= along) break;
                acc += step;
                k++;
            }
            if (k >= c.Route.Count - 1) continue;
            var a = c.Route[k];
            var dir = new Vector2(c.Route[k + 1].X - a.X, c.Route[k + 1].Z - a.Z).Normalized();
            var mid = new Vector2(a.X, a.Z) + dir * (along - acc) + new Vector2(-dir.Y, dir.X) * side;
            // Its level: the ground at its middle, a little below. The trail runs downhill and across
            // hillsides, so the pool is made level as a farm pond is: its bed dug flat-bottomed where
            // the ground is above it, built up where it is below, and a low bank round it (`lip` m above
            // the water, falling away `fall` m a metre outside) that holds it on the downhill side;
            // beyond, the ground cut back to the bank at `bank` m a metre where it stands higher.
            float level = c.HeightAt(mid.X, mid.Y) - 0.08f;
            const float lip = 0.2f, fall = 0.45f;
            float reach = r + 16, blend = 14;
            // The pond's shape over the ground `h` at distance `d` from its middle.
            float Shape(float d, float h)
            {
                if (d <= r)
                {
                    float u = d / r;
                    return level - deep * (1 - u * u) * (1 - u * u * 0.3f) - 0.04f * u * u;
                }
                float pond = Math.Max(Math.Min(h, level + (d - r) * bank), level + lip - Math.Max(0, d - r - 1) * fall);
                // Over its last `blend` m the cut and bank ease back into the ground as it was, so the edge
                // of what was reshaped is no step: on a hillside steeper than `bank` the cut never meets
                // the ground, and the step left at `reach` (metres high) opened cracks in the drawn ground.
                float t = Math.Clamp((d - (reach - blend)) / blend, 0, 1);
                t = t * t * (3 - 2 * t);
                return pond + (h - pond) * t;
            }
            float half = c.NearSize / 2;
            if (c.Place != null)
            {
                // A whole place: its ground is read from the survey (sim/PlaceGround.cs), so the pond is
                // laid over it there, for the model and the drawing alike.
                var g = c.Place.Ground;
                var before = g.Reshape;
                float mx = mid.X, mz = mid.Y;
                g.Reshape = (x, z, h) =>
                {
                    if (before != null) h = before(x, z, h);
                    double dx = x - mx, dz = z - mz;
                    if (dx * dx + dz * dz > reach * reach) return h;
                    return Shape((float)Math.Sqrt(dx * dx + dz * dz), (float)h);
                };
            }
            int c0 = (int)((mid.X - reach + half) / c.NearStep), c1 = (int)((mid.X + reach + half) / c.NearStep) + 1;
            int r0 = (int)((mid.Y - reach + half) / c.NearStep), r1 = (int)((mid.Y + reach + half) / c.NearStep) + 1;
            for (int row = Math.Max(0, r0); row <= Math.Min(c.NearN - 1, r1); row++)
                for (int col = Math.Max(0, c0); col <= Math.Min(c.NearN - 1, c1); col++)
                {
                    float d = (new Vector2(-half + col * c.NearStep, -half + row * c.NearStep) - mid).Length();
                    int i = row * c.NearN + col;
                    if (c.Place == null) c.NearH[i] = Shape(d, c.NearH[i]);
                    // (Its bed is earth: not the trail's gravel.)
                    if (d < r + 1) c.Ground[i * 2 + 1] = 0;
                }
            made.Add(new WaterMap.Pool { x = mid.X, z = mid.Y, r = r, y = level });
            GD.Print($"test water: a pool {r} m round, {deep} m deep, at {mid.X:0.0}, {level:0.00}, {mid.Y:0.0}");
        }
        return made;
    }

    /// <summary>The place's water for the model: its rivers and lakes, and the test pools.</summary>
    /// <summary>Where the place's water.json is: the stage 1 square's folder, or a whole place's (data/places/&lt;id&gt;). Set by Main.</summary>
    public static string Dir = "res://data/rubicon";

    /// <summary>data/water.json "draw": whether each part is on (and --water=off turns them all off).</summary>
    public static bool On(string part)
    {
        foreach (var a in OS.GetCmdlineUserArgs()) if (a == "--water=off") return false;
        return !LoadJson().TryGetProperty("draw", out var d) || !d.TryGetProperty(part, out var v) || v.GetBoolean();
    }

    public static WaterMap Load(Sim.Ground ground, string placeDir, List<WaterMap.Pool> pools)
    {
        var w = new WaterMap(ground);
        string path = placeDir + "/water.json";
        if (Godot.FileAccess.FileExists(path)) w.LoadJson(Godot.FileAccess.GetFileAsString(path));
        w.Pools.AddRange(pools);
        w.Rebuild();
        return w;
    }

    /// <summary>The surface, one mesh: rivers, lakes and pools.</summary>
    public void Build(Chunk c, WaterMap map, string placeDir, Vector3 sunDir)
    {
        var S = LoadJson();
        var L = S.GetProperty("look");
        var blue = Col(S.GetProperty("colour")).SrgbToLinear();
        var still = new Color(blue.R * 0.85f, blue.G * 0.9f, blue.B);
        float wind = (float)L.GetProperty("wind").GetDouble();
        float fallSlope = (float)L.GetProperty("fallSlope").GetDouble();
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetCustomFormat(0, SurfaceTool.CustomFormat.RgbaFloat);
        int count = 0;
        void Point(float x, float y, float z, Color col, float fx, float fz, float white)
        {
            st.SetColor(col);
            st.SetCustom(0, new Color(fx, fz, white, 0));
            st.AddVertex(new Vector3(x, y, z));
            count++;
        }
        float H(float x, float z) => c.HeightAt(x, z);
        // Rivers: ribbons, four points across (the outer edge, buried, then the drawn edge, on each side).
        const float widen = 2.5f;
        foreach (var s in map.Streams)
        {
            int n = s.pts.Length;
            int down = s.level[n - 1] <= s.level[0] ? 1 : -1;
            float speed = (float)s.current;
            int base0 = count;
            for (int i = 0; i < n; i++)
            {
                var a = s.pts[Math.Max(0, i - 1)];
                var b = s.pts[Math.Min(n - 1, i + 1)];
                float l = (float)M.len2(b[0] - a[0], b[1] - a[1]);
                if (l == 0) l = 1;
                float nx = -(float)(b[1] - a[1]) / l, nz = (float)(b[0] - a[0]) / l;
                float x = (float)s.pts[i][0], z = (float)s.pts[i][1], y = (float)s.level[i];
                // How steeply it falls here: white water on a steep bed, and faster.
                float fall = Math.Abs((float)(s.level[Math.Min(n - 1, i + 1)] - s.level[Math.Max(0, i - 1)])) / l;
                float wh = Math.Clamp((fall - fallSlope * 0.5f) / (fallSlope * 0.5f), 0, 1);
                float fx = (float)(b[0] - a[0]) / l * down * speed * (1 + 2 * wh);
                float fz = (float)(b[1] - a[1]) / l * down * speed * (1 + 2 * wh);
                foreach (var (sd, outer) in new[] { (-1, 1), (-1, 0), (1, 0), (1, 1) })
                {
                    float px = x + nx * sd * ((float)s.width + outer * widen), pz = z + nz * sd * ((float)s.width + outer * widen);
                    float py = outer == 1 ? Math.Min(y, H(px, pz) - 0.3f) : Math.Max(y, H(px, pz) - 0.05f);
                    // (Slack at its edges.)
                    Point(px, py, pz, blue, fx * (outer == 1 ? 0.1f : 0.35f), fz * (outer == 1 ? 0.1f : 0.35f), wh);
                }
            }
            for (int i = 0; i + 1 < n; i++)
                for (int k = 0; k < 3; k++)
                {
                    int q = base0 + i * 4 + k;
                    st.AddIndex(q); st.AddIndex(q + 4); st.AddIndex(q + 1);
                    st.AddIndex(q + 1); st.AddIndex(q + 4); st.AddIndex(q + 5);
                }
        }
        // Lakes: each outline filled flat at its level, islands left out (triangulated by the web game).
        string path = placeDir + "/water.json";
        if (Godot.FileAccess.FileExists(path))
        {
            using var doc = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
            foreach (var lake in doc.RootElement.GetProperty("lakes").EnumerateArray())
            {
                float y = (float)lake.GetProperty("y").GetDouble();
                int base0 = count;
                var v = lake.GetProperty("verts");
                for (int i = 0; i + 1 < v.GetArrayLength(); i += 2) Point((float)v[i].GetDouble(), y, (float)v[i + 1].GetDouble(), still, wind * 0.7f, wind * 0.7f, 0);
                foreach (var t in lake.GetProperty("tris").EnumerateArray()) st.AddIndex(base0 + t.GetInt32());
            }
        }
        // Pools: flat discs.
        foreach (var p in map.Pools)
        {
            int base0 = count;
            const int N = 40;
            Point((float)p.x, (float)p.y, (float)p.z, still, wind * 0.7f, wind * 0.7f, 0);
            for (int k = 0; k < N; k++)
            {
                float ang = k * Mathf.Tau / N;
                Point((float)p.x + MathF.Cos(ang) * (float)p.r, (float)p.y, (float)p.z + MathF.Sin(ang) * (float)p.r, still, wind * 0.7f, wind * 0.7f, 0);
                st.AddIndex(base0); st.AddIndex(base0 + 1 + (k + 1) % N); st.AddIndex(base0 + 1 + k);
            }
        }
        if (count == 0) return;
        var mesh = st.Commit();
        var mi = new MeshInstance3D { Name = "Surface", Mesh = mesh, MaterialOverride = Material("res://shaders/water.gdshader", sunDir), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(mi);
        Triangles = mesh.GetFaces().Length / 3;
    }

    /// <summary>The surface's triangles (for the readout).</summary>
    public int Triangles;
}
