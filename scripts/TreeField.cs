using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace DeadIron;

/// <summary>
/// The grown trees (docs/TREES.md): the trees of Flowduro, David's other game, with leaves and bark from
/// scans. On the places data/trees.json names; elsewhere the web game's simple shapes (PlaceThings.Trees).
/// The same trees stand in the same spots, so what the trucks and the winch meet does not change.
///
/// Each kind has a few variants, and each tree is drawn one of three ways by its distance, dissolving
/// from one to the next:
///   near  the whole tree: trunk, limbs and sprays of leaves (1,800 to 2,800 triangles)
///   mid   the same tree with fewer, bigger sprays (190 to 410)
///   far   a flat card with a photo of that tree from the right side (2 triangles)
/// Near and mid: one MultiMesh a variant, filled again with the trees round you each time you have moved
/// a few metres, so the draw calls are the number of variants however many trees there are. Cards: one
/// MultiMesh per 512 m square, all of them there all the time.
/// The distances, the number of variants and the headset's cheap shader are the detail level's
/// (data/detail.json tree*).
/// </summary>
public partial class TreeField : Node3D
{
    const string Dir = "res://data/places/_trees/";
    const float Tile = 32, Block = 512;
    const int Floats = 16;   // an instance: its transform (12), then variant, light, phase, autumn

    /// <summary>One of the pictures in a kind's file: its size and compression, in the order pack.gd wrote them.</summary>
    readonly record struct Pic(string Name, int W, int H, Image.Format F);
    static readonly Pic[] PcPics = { new("leaf", 1024, 1024, Image.Format.Dxt5), new("bark", 512, 512, Image.Format.Dxt1), new("bark_n", 512, 512, Image.Format.Dxt1),
        new("card", 1024, 768, Image.Format.Dxt5), new("card_n", 1024, 768, Image.Format.Dxt1) };
    static readonly Pic[] QuestPics = { new("leaf", 512, 512, Image.Format.Astc4X4), new("bark", 256, 256, Image.Format.Astc4X4), new("card", 1024, 768, Image.Format.Astc4X4) };

    /// <summary>The trees drawn whole or mid round the eye: a MultiMesh a variant.</summary>
    sealed class Ring
    {
        public MultiMesh[] Mm;
        public float From, To, Step;
        public Vector3 At = new(1e9f, 0, 0);
        public int Count;
    }

    readonly List<string> _species = new();
    readonly Dictionary<string, (int first, int n)> _variants = new();
    readonly List<Mesh> _nearMesh = new(), _midMesh = new();
    readonly List<Vector3> _barkTop = new();
    readonly List<Vector4> _dims = new();
    readonly List<int> _speciesOf = new();
    float[] _inst = Array.Empty<float>();
    int[] _layer = Array.Empty<int>();
    readonly Dictionary<(int, int), List<int>> _tiles = new();
    readonly ShaderMaterial[] _mats = new ShaderMaterial[3];   // near, mid, card
    Ring _near, _mid;
    bool _quest;

    public int Count { get; private set; }
    public string Drawn => $"{_near?.Count ?? 0} whole, {_mid?.Count ?? 0} mid, {Count} in all";

    static JsonElement? _data;
    static JsonElement Data => _data ??= JsonDocument.Parse(FileAccess.GetFileAsString("res://data/trees.json")).RootElement;

    /// <summary>Whether this place has the grown trees (named in data/trees.json and not switched off).</summary>
    public static bool Wanted(string place, Settings s) => s.B("grownTrees", true) && !Args.User.Contains("--oldtrees") && Data.GetProperty("places").TryGetProperty(place, out _);

    /// <summary>How far the cards are drawn: the detail level's, or the menu's tree distance if that is further.</summary>
    public static float Far(Settings s) => MathF.Max(s.F("treeCards", 900), s.F("treeRange", 650));

    public void Build(Place p, Settings s, IReadOnlyList<string> kinds, Func<double, double, double, double> hash)
    {
        _quest = s.B("treeCheap", false);
        var spec = new (string name, float h, float w)?[kinds.Count];
        foreach (var k in Data.GetProperty("places").GetProperty(p.Id).EnumerateObject())
        {
            int at = -1;
            for (int i = 0; i < kinds.Count; i++) if (kinds[i] == k.Name) at = i;
            if (at < 0) continue;
            string name = k.Value[0].GetString();
            spec[at] = (name, (float)k.Value[1].GetDouble(), (float)k.Value[2].GetDouble());
            if (!_species.Contains(name)) _species.Add(name);
        }
        Load(Math.Max(1, s.I("treeVariants", 3)));

        var t = p.Trees;
        var inst = new List<float>(t.Length / 5 * Floats);
        var layers = new List<int>(t.Length / 5);
        var blocks = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < t.Length; i += 5)
        {
            if (spec[(int)t[i + 4]] is not { } sp) continue;
            float x = t[i], z = t[i + 1], size = t[i + 2];
            // (Everything about a tree from where it stands, as the web game does, so it is the same tree every time and for everyone.)
            float R(double salt, double lo, double hi) => (float)(lo + (hi - lo) * hash(x + p.Ox, z + p.Oz, salt));
            float yaw = R(1, 0, Math.PI * 2), h = size * sp.h * R(2, 0.9, 1.1), w = size * sp.w * R(3, 0.88, 1.14);
            var (first, n) = _variants[sp.name];
            int layer = first + Math.Min(n - 1, (int)R(4, 0, n));
            // Stands turn together: whole patches are further into autumn than others.
            float patch = MathF.Sin(x * 0.019f + 1.3f) * MathF.Sin(z * 0.023f - 0.7f) * 0.5f + 0.5f;
            float most = Data.GetProperty("turned").TryGetProperty(sp.name, out var tu) ? (float)tu.GetDouble() : 0;
            float turned = most * Math.Clamp(patch * 0.8f + R(5, -0.45, 0.35), 0, 1);
            float c = MathF.Cos(yaw), sn = MathF.Sin(yaw);
            int id = layers.Count;
            inst.AddRange(new[] { c * w, 0, sn * w, x, 0, h, 0, p.HeightAt(x, z) - 0.15f, -sn * w, 0, c * w, z, layer, R(6, 0.82, 1.14), R(7, 0, 1), turned });
            layers.Add(layer);
            Put(_tiles, (Floor(x / Tile), Floor(z / Tile)), id);
            Put(blocks, (Floor(x / Block), Floor(z / Block)), id);
        }
        _inst = inst.ToArray();
        _layer = layers.ToArray();
        Count = _layer.Length;

        float near = s.F("treeNear", 38), mid = s.F("treeMid", 115), far = Far(s);
        Set("near_m", near);
        Set("mid_m", mid);
        Set("far_m", far);
        Set("shadow_m", MathF.Min(s.F("treeShadow", 60), mid));
        // (A ring reaches past its distance by the dissolve and by how far you may move before it is filled again.)
        _near = NewRing(_nearMesh, _mats[0], 0, near, MathF.Max(1.5f, near * 0.06f), false);
        // (Where trees cast shadows the mid tree casts them for the whole ones too, so its ring starts at your feet.)
        _mid = NewRing(_midMesh, _mats[1], _quest ? near * 0.93f : 0, mid, MathF.Max(2, mid * 0.05f), !_quest);
        var quad = CardMesh();
        foreach (var (key, ids) in blocks)
        {
            var mm = NewMultiMesh(quad, ids.Count);
            var buf = new float[ids.Count * Floats];
            for (int i = 0; i < ids.Count; i++) Array.Copy(_inst, ids[i] * Floats, buf, i * Floats, Floats);
            mm.Buffer = buf;
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm, MaterialOverride = _mats[2], Name = $"Cards_{key.Item1}_{key.Item2}", ExtraCullMargin = 16,
                VisibilityRangeEnd = far + Block * 0.71f,
                CastShadow = _quest ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            });
        }
    }

    /// <summary>The scene's sun and sky light, for the headset's shader, which works its own light out (linear colours; the way to the sun).</summary>
    public void Light(Vector3 toSun, Vector3 sun, Vector3 sky)
    {
        Set("sun_dir", toSun);
        Set("sun_light", sun);
        Set("sky_light", sky);
    }

    /// <summary>Each frame: where you look from, and the trees round you if you have moved.</summary>
    public void Update(Vector3 eye)
    {
        if (_near == null) return;
        Set("eye", eye);
        // (One ring a frame at most, unless you have jumped.)
        if (!Fill(_near, eye) || _mid.At.DistanceTo(eye) > _mid.To) Fill(_mid, eye);
    }

    readonly List<int>[] _pick = new List<int>[48];

    bool Fill(Ring g, Vector3 eye)
    {
        if (g.At.DistanceTo(eye) < g.Step) return false;
        g.At = eye;
        for (int i = 0; i < g.Mm.Length; i++) (_pick[i] ??= new()).Clear();
        float hi = g.To + g.Step + 0.5f, lo = MathF.Max(0, g.From - g.Step - 0.5f);
        int r = (int)MathF.Ceiling(hi / Tile), c0 = Floor(eye.X / Tile), c1 = Floor(eye.Z / Tile);
        for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (!_tiles.TryGetValue((c0 + dx, c1 + dz), out var ids)) continue;
                foreach (int id in ids)
                {
                    int o = id * Floats;
                    float d = new Vector3(_inst[o + 3], _inst[o + 7], _inst[o + 11]).DistanceTo(eye);
                    if (d < hi && d >= lo) _pick[_layer[id]].Add(id);
                }
            }
        g.Count = 0;
        for (int v = 0; v < g.Mm.Length; v++)
        {
            var mm = g.Mm[v];
            var ids = _pick[v];
            g.Count += ids.Count;
            if (ids.Count > mm.InstanceCount) mm.InstanceCount = ids.Count + ids.Count / 2;
            if (ids.Count > 0)
            {
                var buf = new float[mm.InstanceCount * Floats];
                for (int i = 0; i < ids.Count; i++) Array.Copy(_inst, ids[i] * Floats, buf, i * Floats, Floats);
                mm.Buffer = buf;
            }
            mm.VisibleInstanceCount = ids.Count;
        }
        return true;
    }

    Ring NewRing(List<Mesh> meshes, Material mat, float from, float to, float step, bool shadow)
    {
        var g = new Ring { From = from, To = to, Step = step, Mm = new MultiMesh[meshes.Count] };
        for (int v = 0; v < meshes.Count; v++)
        {
            g.Mm[v] = NewMultiMesh(meshes[v], 24);
            g.Mm[v].VisibleInstanceCount = 0;
            // (Always round you, so never out of the picture: no box to work out each time it is filled.)
            g.Mm[v].CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f));
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = g.Mm[v], MaterialOverride = mat, Name = $"{(meshes == _midMesh ? "Mid" : "Near")}_{v}",
                CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        return g;
    }

    static MultiMesh NewMultiMesh(Mesh mesh, int n) => new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = n };

    void Set(string k, Variant v) { foreach (var m in _mats) m.SetShaderParameter(k, v); }

    static int Floor(float v) => (int)MathF.Floor(v);

    static void Put(Dictionary<(int, int), List<int>> d, (int, int) key, int id)
    {
        if (!d.TryGetValue(key, out var l)) d[key] = l = new();
        l.Add(id);
    }

    // ---- loading ----

    void Load(int most)
    {
        var pics = _quest ? QuestPics : PcPics;
        var layers = pics.ToDictionary(q => q.Name, _ => new Godot.Collections.Array<Image>());
        for (int si = 0; si < _species.Count; si++)
        {
            string name = _species[si];
            int first = _nearMesh.Count, n = Shapes(name, si, most);
            _variants[name] = (first, n);
            var blob = Place.Bytes(Dir + name + (_quest ? ".quest" : ".pc") + ".gzdata");
            int at = 0;
            void Take(Pic q)
            {
                int bytes = Image.CreateEmpty(q.W, q.H, true, q.F).GetData().Length;
                layers[q.Name].Add(Image.CreateFromData(q.W, q.H, true, q.F, blob.AsSpan(at, bytes).ToArray()));
                at += bytes;
            }
            foreach (var q in pics) if (!q.Name.StartsWith("card")) Take(q);
            for (int v = 0; v < n; v++) foreach (var q in pics) if (q.Name.StartsWith("card")) Take(q);
        }
        string how = _quest ? ", unshaded" : "", def = _quest ? "#define QUEST\n" : "";
        string Code(string more, string file) => $"shader_type spatial;\nrender_mode cull_disabled, world_vertex_coords, alpha_to_coverage{how};\n{def}{more}#include \"res://shaders/{file}.gdshaderinc\"\n";
        var codes = new[] { Code("#define NEAR\n", "tree_mesh"), Code("", "tree_mesh"), Code("", "tree_card") };
        for (int i = 0; i < 3; i++)
        {
            var m = _mats[i] = new ShaderMaterial { Shader = new Shader { Code = codes[i] } };
            m.SetShaderParameter("bark_top", _barkTop.ToArray());
            m.SetShaderParameter("species_of", _speciesOf.ToArray());
            m.SetShaderParameter("dims", new Godot.Collections.Array<Vector4>(_dims));
            m.SetShaderParameter("leaf_px", (float)pics[0].W);
            m.SetShaderParameter("through", (float)Data.GetProperty(i == 2 ? "throughCard" : "through").GetDouble());
        }
        foreach (var q in pics)
        {
            var tex = new Texture2DArray();
            tex.CreateFromImages(layers[q.Name]);
            for (int i = 0; i < 3; i++) if (i == 2 == q.Name.StartsWith("card")) _mats[i].SetShaderParameter(q.Name + "_t", tex);
        }
    }

    /// <summary>A kind's shapes: for each variant its near and its mid tree. At most `most` variants; returns how many.</summary>
    int Shapes(string name, int si, int most)
    {
        var b = Place.Bytes(Dir + name + ".mesh.gzdata");
        int hl = BitConverter.ToInt32(b, 0), at = 4 + hl, n = 0;
        var head = JsonDocument.Parse(b.AsMemory(4, hl)).RootElement;
        var bt = head.GetProperty("bark_top");
        _barkTop.Add(new Vector3((float)bt[0].GetDouble(), (float)bt[1].GetDouble(), (float)bt[2].GetDouble()));
        foreach (var m in head.GetProperty("meshes").EnumerateArray())
        {
            int nv = m.GetProperty("v").GetInt32(), ni = m.GetProperty("i").GetInt32();
            bool near = m.GetProperty("lod").GetInt32() == 0;
            if (near && n == most) break;
            float[] Read(int c) { var f = new float[c]; Buffer.BlockCopy(b, at, f, 0, c * 4); at += c * 4; return f; }
            static Vector3[] V3(float[] f) { var o = new Vector3[f.Length / 3]; for (int i = 0; i < o.Length; i++) o[i] = new Vector3(f[3 * i], f[3 * i + 1], f[3 * i + 2]); return o; }
            static Vector2[] V2(float[] f) { var o = new Vector2[f.Length / 2]; for (int i = 0; i < o.Length; i++) o[i] = new Vector2(f[2 * i], f[2 * i + 1]); return o; }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = V3(Read(nv * 3));
            arrays[(int)Mesh.ArrayType.Normal] = V3(Read(nv * 3));
            arrays[(int)Mesh.ArrayType.TexUV] = V2(Read(nv * 2));
            arrays[(int)Mesh.ArrayType.TexUV2] = V2(Read(nv * 2));
            var cf = Read(nv * 4);
            var col = new Color[nv];
            for (int i = 0; i < nv; i++) col[i] = new Color(cf[4 * i], cf[4 * i + 1], cf[4 * i + 2], cf[4 * i + 3]);
            arrays[(int)Mesh.ArrayType.Color] = col;
            var idx = new int[ni];
            Buffer.BlockCopy(b, at, idx, 0, ni * 4);
            at += ni * 4;
            arrays[(int)Mesh.ArrayType.Index] = idx;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            if (near)
            {
                _nearMesh.Add(mesh);
                _speciesOf.Add(si);
                // (The card's photo: half its width, and how high its middle is; pack from Flowduro's bake.gd.)
                _dims.Add(new Vector4((float)m.GetProperty("r").GetDouble() * 1.03f, (float)m.GetProperty("top").GetDouble() * 0.5f, 0, 0));
                n++;
            }
            else _midMesh.Add(mesh);
        }
        return n;
    }

    static ArrayMesh CardMesh()
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[] { new(-1, 0, 0), new(1, 0, 0), new(1, 10, 0), new(-1, 10, 0) };
        arrays[(int)Mesh.ArrayType.Normal] = new[] { Vector3.Up, Vector3.Up, Vector3.Up, Vector3.Up };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 2, 1, 0, 3, 2 };
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }
}
