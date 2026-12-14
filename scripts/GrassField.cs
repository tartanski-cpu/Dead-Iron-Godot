using System;
using System.Collections.Generic;
using DeadIron.Sim;
using Godot;

namespace DeadIron;

/// <summary>
/// Map pass 3 (docs/MAPS.md): GRASS BY LAND CLASS. Real blades round you on the open ground of a real
/// place, after the web game's view/grassField.ts (its PC grass, change sets 186 and 435), line for
/// line where it can be: a clump of a few one-triangle blades in every `cell` m square of grass (none
/// on tracks, gravel, concrete, earth, water, steep rock or where the land cover says nothing grows;
/// a share of the squares bare, more in broad drifts, so it grows in patches), taller darker rushes on
/// wet ground, little under a tree's crown. Where each clump stands, its size, turn and colour come
/// from a fixed rule from its square's own place, so it is the same grass every time you come back.
///
/// Worked out once for each `chunk` m square of ground as it comes in range, nearest first and only
/// `budget` ms a frame, and kept; the copy list is put together again when you have moved `step` m.
/// Out to `full` m every clump is drawn; beyond it only (full / d)^2 of them, by each one's own rank,
/// each a little wider (shaders/grass.gdshader shrinks a clump away as the share comes down to its
/// rank, and over the last of the range), so the field reaches `range` m with none popping in.
/// Its colour is the place's grass, dry grass and moor, times the ground's baked light (pass 2) at
/// its foot, so grass in a hollow or under trees is as dark as the ground there. The wind bends the
/// tips in gusts that run across the ground, in the shader.
///
/// One draw call, one MultiMesh. Takes no shadow and casts none. Drawing only: nothing here is felt.
/// Its numbers are the detail level's (data/detail.json: grass, grassRange, grassFull, grassCell, ...).
/// While it is on, GroundClutter leaves the tufts and rushes to it and keeps the heather.
/// Left out from the web: lying down where a wheel pressed the ground, and the trail's wheel lines.
/// </summary>
public partial class GrassField : Node3D
{
    Place _p;
    PlaceGround _g;
    float _range = 35, _full = 12, _widest = 2.2f, _cell = 0.35f, _chunk = 7, _step = 1.5f, _budget = 2;
    float _bare = 0.15f, _canopy = 3.2f, _underTrees = 0.12f, _steepest = 0.75f, _wetFrom = 0.45f, _grassBare;
    float[] _height = { 0.2f, 0.45f }, _rush = { 0.45f, 0.85f };
    int _blades = 5, _max = 20000;
    float _width = 0.1f, _shade = 0.75f, _lightOpen = 0.92f, _lightAmount = 1;
    Color _grass, _dry, _moor;
    MultiMesh _mm;
    ShaderMaterial _mat;
    float[] _buf;
    Vector2 _last = new(1e9f, 1e9f);
    bool _pending;
    readonly Dictionary<long, Chunk> _chunks = new();
    readonly List<long> _near = new();
    // (The trees in squares of 8 m, the web frame: a trunk's x, z and radius.)
    readonly Dictionary<long, List<Vector3>> _trees = new();
    const float TreeCell = 8;

    sealed class Chunk { public float[] Data; public int N; }

    public int Count => _mm?.VisibleInstanceCount ?? 0;

    public static bool Wanted(Place p, Settings s) => s.B("grass", false) && GroundClutter.Wanted(p);

    static long Key(int a, int b) => ((long)a << 32) ^ (uint)b;

    public void Build(Place p, Settings s)
    {
        _p = p;
        _g = p.Ground;
        _range = s.F("grassRange", _range); _full = s.F("grassFull", _full); _cell = s.F("grassCell", _cell);
        _max = s.I("grassMax", _max); _budget = s.F("grassBudget", _budget); _widest = s.F("grassWidest", _widest);
        _blades = s.I("grassBlades", _blades);
        _shade = s.F("placeGroundShade", 0.75f);
        _lightOpen = s.F("groundLightOpen", 0.92f);
        _lightAmount = s.F("groundLight", 1);
        _grass = p.C("grass", new Color(0.4f, 0.45f, 0.3f)).SrgbToLinear();
        _dry = p.C("grassDry", _grass).SrgbToLinear();
        _moor = p.C("moor", _grass).SrgbToLinear();
        // (Where the place has its verge photos, the ground near you IS them (place_layers): the blades take
        // their mean colours, so the grass is the colour of the ground it grows from.)
        float tex = s.F("placeTexShade", 0.8f);
        var v0 = MeanOf($"res://data/places/{p.Id}/tex/verge-0.jpg");
        var v1 = MeanOf($"res://data/places/{p.Id}/tex/verge-1.jpg");
        if (v0 is Color a) { _grass = a * tex; _shade = 1; }
        if (v1 is Color b) _dry = _grass.Lerp(b * tex, 0.35f);   // (the patches' picture is browner: only a hint of it, as the ground mixes it)
        if (p.Meta.TryGetProperty("grassBare", out var gb) && gb.ValueKind == System.Text.Json.JsonValueKind.Number) _grassBare = (float)gb.GetDouble();

        // The trunks, by square, in the web's frame (the trees are kept in the scene's).
        var t = p.Trees;
        for (int i = 0; i < t.Length; i += 5)
        {
            float x = t[i] + p.Ox, z = t[i + 1] + p.Oz;
            var k = Key((int)MathF.Floor(x / TreeCell), (int)MathF.Floor(z / TreeCell));
            if (!_trees.TryGetValue(k, out var l)) _trees[k] = l = new List<Vector3>();
            l.Add(new Vector3(x, z, 0.25f * MathF.Max(0.6f, t[i + 2])));
        }

        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/grass.gdshader") };
        _mat.SetShaderParameter("range", _range);
        _mat.SetShaderParameter("fade_over", _range * (_full < _range ? 0.15f : 0.3f));
        _mat.SetShaderParameter("full", _full);
        _mat.SetShaderParameter("widest", _widest);
        _mat.SetShaderParameter("wind_amp", s.F("grassWindAmp", 0.12f));
        _mat.SetShaderParameter("wind_speed", s.F("grassWindSpeed", 1.8f));
        _mat.SetShaderParameter("wind_across", s.F("grassWindAcross", 9));
        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            InstanceCount = _max, VisibleInstanceCount = 0, Mesh = Clump(),
        };
        _buf = new float[_max * 20];
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _mm, MaterialOverride = _mat, Name = "Grass",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 16384,
        });
    }

    /// <summary>A picture's mean colour, linear (null if there is none).</summary>
    static Color? MeanOf(string path)
    {
        if (!ResourceLoader.Exists(path)) return null;
        var img = GD.Load<Texture2D>(path).GetImage();
        if (img.IsCompressed()) img.Decompress();
        img.Convert(Image.Format.Rgb8);
        var d = img.GetData();
        double r = 0, g = 0, b = 0; int n = 0;
        for (int i = 0; i + 2 < d.Length; i += 3 * 7, n++)
        {
            var c = new Color(d[i] / 255f, d[i + 1] / 255f, d[i + 2] / 255f).SrgbToLinear();
            r += c.R; g += c.G; b += c.B;
        }
        return n == 0 ? null : new Color((float)(r / n), (float)(g / n), (float)(b / n));
    }

    /// <summary>A clump a metre tall: `blades` blades round one foot, each ONE triangle leaning out as it rises; darker at the foot (the web's clumpShape).</summary>
    Mesh Clump()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int b = 0; b < _blades; b++)
        {
            float a = b / (float)_blades * Mathf.Pi * 2 + (b % 3) * 0.7f;
            float dx = MathF.Cos(a), dz = MathF.Sin(a);
            float lean = 0.2f + 0.24f * ((b * 7) % 5) / 4f;
            float tall = 0.65f + 0.35f * ((b * 3) % 4) / 3f;
            void V(float x, float y, float z, float u) { st.SetNormal(Vector3.Up); float k = 0.62f + 0.45f * u; st.SetColor(new Color(k, k, k)); st.AddVertex(new Vector3(x, y, z)); }
            V(dx * 0.04f - dz * _width, 0, dz * 0.04f + dx * _width, 0);
            V(dx * 0.04f + dz * _width, 0, dz * 0.04f - dx * _width, 0);
            V(dx * (lean + 0.04f), tall, dz * (lean + 0.04f), 1);
        }
        return st.Commit();
    }

    /// <summary>A number from 0 to 1 made from a square's place and a salt (the web's `chance`).</summary>
    static float Chance(int cx, int cz, int salt)
    {
        unchecked
        {
            int h = cx * 374761393 + cz * 668265263 + salt * 2147483647;
            h = (h ^ (int)((uint)h >> 13)) * 1274126177;
            return (float)((uint)(h ^ (int)((uint)h >> 16)) / 4294967296.0);
        }
    }

    /// <summary>The ground's baked light at a point of the web frame (1 in the open), as the ground's shader reads it.</summary>
    float LightAt(double x, double z)
    {
        var l = _p.Light;
        if (l == null || l.Length != _g.Nx * _g.Nz) return 1;
        double fc = Math.Clamp((x + _g.HalfX) / _g.Cell, 0, _g.Nx - 1.001), fr = Math.Clamp((z + _g.HalfZ) / _g.Cell, 0, _g.Nz - 1.001);
        int c = (int)fc, r = (int)fr;
        double u = fc - c, v = fr - r;
        int i = r * _g.Nx + c;
        double raw = ((l[i] * (1 - u) + l[i + 1] * u) * (1 - v) + (l[i + _g.Nx] * (1 - u) + l[i + _g.Nx + 1] * u) * v) / 255;
        // (As place_light in shaders/place_layers.gdshaderinc: open sky reads `light_open`, which is 1.)
        return (float)(1 + (Math.Min(1, raw / _lightOpen) - 1) * _lightAmount);
    }

    bool Made(double x, double z) => _g.WebSurface(x, z) != 0;

    /// <summary>The clumps of one `chunk` m square of ground, worked out the first time it is wanted, in order of rank.</summary>
    Chunk Work(int kx, int kz)
    {
        int per = (int)MathF.Round(_chunk / _cell);
        var rows = new List<(float rank, float[] d)>(per * per / 2);
        var near = new List<Vector3>();
        float mx = (kx + 0.5f) * _chunk, mz = (kz + 0.5f) * _chunk, reach = _chunk * 0.75f + _canopy;
        for (int a = (int)MathF.Floor((mx - reach) / TreeCell); a <= (int)MathF.Floor((mx + reach) / TreeCell); a++)
            for (int b = (int)MathF.Floor((mz - reach) / TreeCell); b <= (int)MathF.Floor((mz + reach) / TreeCell); b++)
                if (_trees.TryGetValue(Key(a, b), out var l)) near.AddRange(l);
        for (int j = 0; j < per; j++)
            for (int i = 0; i < per; i++)
            {
                int cx = kx * per + i, cz = kz * per + j;
                // (Patches: a share of squares left bare, more of them in broad drifts.)
                float patch = 0.5f + 0.5f * MathF.Sin(cx * _cell * 0.13f + 1.1f) * MathF.Cos(cz * _cell * 0.11f - 0.4f);
                if (Chance(cx, cz, 11) < MathF.Max(_bare + 0.35f * patch * patch, _grassBare)) continue;
                double x = (cx + Chance(cx, cz, 12)) * _cell, z = (cz + Chance(cx, cz, 13)) * _cell;
                // (Off made ground as it is drawn: the square and a little round it.)
                if (Made(x, z) || Made(x + 0.3, z) || Made(x - 0.3, z) || Made(x, z + 0.3) || Made(x, z - 0.3)) continue;
                if (!_g.WebPlants(x, z)) continue;
                if (_g.WaterAt(x - _g.ox, z - _g.oz, out _, out var depth, out _, out _) && depth > 0) continue;
                bool blocked = false, shaded = false;
                foreach (var o in near)
                {
                    float dd = MathF.Sqrt((float)((x - o.X) * (x - o.X) + (z - o.Y) * (z - o.Y)));
                    if (dd < o.Z + 0.25f) blocked = true;
                    else if (dd < _canopy * (o.Z / 0.25f)) shaded = true;
                }
                if (blocked || (shaded && Chance(cx, cz, 17) > _underTrees)) continue;
                double h = _g.WebHeight(x, z);
                double hx = _g.WebHeight(x - 0.5, z) - _g.WebHeight(x + 0.5, z), hz = _g.WebHeight(x, z - 0.5) - _g.WebHeight(x, z + 0.5);
                if (1 / Math.Sqrt(hx * hx + hz * hz + 1) < _steepest) continue;
                bool wet = _g.WebSoftness(x, z) > _wetFrom;
                float vary = Chance(cx, cz, 14);
                var r = wet ? _rush : _height;
                float tall = r[0] + (r[1] - r[0]) * vary * vary, wide = tall * (wet ? 0.5f : 0.9f);
                var basis = new Basis(Vector3.Up, Chance(cx, cz, 15) * Mathf.Pi * 2).Scaled(new Vector3(wide, tall, wide));
                Color tint = wet ? _moor * (0.8f + 0.25f * vary)
                    : _grass.Lerp(_dry, MathF.Min(1, patch * 0.8f + 0.4f * Chance(cx, cz, 16))) * (0.85f + 0.25f * vary);
                tint = tint * _shade * LightAt(x, z);
                float rank = Chance(cx, cz, 18);
                var o3 = new Vector3((float)(x - _g.ox), (float)h - 0.02f, (float)(z - _g.oz));
                rows.Add((rank, new[]
                {
                    basis.X.X, basis.Y.X, basis.Z.X, o3.X,
                    basis.X.Y, basis.Y.Y, basis.Z.Y, o3.Y,
                    basis.X.Z, basis.Y.Z, basis.Z.Z, o3.Z,
                    tint.R, tint.G, tint.B, 1,
                    rank, 0, 0, 0,
                }));
            }
        // (In order of rank, so the first of the list are the ones kept furthest off.)
        rows.Sort((a, b) => a.rank.CompareTo(b.rank));
        var c = new Chunk { Data = new float[rows.Count * 20], N = rows.Count };
        for (int n = 0; n < rows.Count; n++) Array.Copy(rows[n].d, 0, c.Data, n * 20, 20);
        return c;
    }

    /// <summary>Each frame: where your eyes are; when you have moved `step` m (or squares are still to do), the copy list gathered again.</summary>
    public void Update(Vector3 eyeScene)
    {
        if (_mm == null) return;
        _mat.SetShaderParameter("eye", eyeScene);
        float ex = (float)(eyeScene.X + _g.ox), ez = (float)(eyeScene.Z + _g.oz);
        if (!_pending && new Vector2(ex - _last.X, ez - _last.Y).Length() < _step) return;
        _last = new Vector2(ex, ez);
        int k0x = (int)MathF.Floor((ex - _range) / _chunk), k1x = (int)MathF.Floor((ex + _range) / _chunk);
        int k0z = (int)MathF.Floor((ez - _range) / _chunk), k1z = (int)MathF.Floor((ez + _range) / _chunk);
        _near.Clear();
        for (int kz = k0z; kz <= k1z; kz++)
            for (int kx = k0x; kx <= k1x; kx++)
            {
                float nx = Math.Clamp(ex, kx * _chunk, (kx + 1) * _chunk), nz = Math.Clamp(ez, kz * _chunk, (kz + 1) * _chunk);
                float d = new Vector2(nx - ex, nz - ez).Length();
                if (d > _range) continue;
                _near.Add((long)MathF.Floor(d) * 1_000_000 + (kz - k0z) * 1000 + (kx - k0x));
            }
        _near.Sort();
        ulong until = Time.GetTicksUsec() + (ulong)(_budget * 1000);
        int n = 0;
        _pending = false;
        foreach (var v in _near)
        {
            int d = (int)(v / 1_000_000), kz = k0z + (int)(v % 1_000_000 / 1000), kx = k0x + (int)(v % 1000);
            var key = Key(kx, kz);
            if (!_chunks.TryGetValue(key, out var c))
            {
                if (Time.GetTicksUsec() > until) { _pending = true; continue; }
                _chunks[key] = c = Work(kx, kz);
            }
            float share = d <= _full ? 1 : _full * _full / (d * (float)d);
            int take = Math.Min((int)MathF.Ceiling(c.N * share), _max - n);
            if (take <= 0) continue;
            Array.Copy(c.Data, 0, _buf, n * 20, take * 20);
            n += take;
        }
        RenderingServer.MultimeshSetBuffer(_mm.GetRid(), _buf);
        _mm.VisibleInstanceCount = n;
        // (Squares well out of range are forgotten.)
        if (_chunks.Count > _near.Count * 2 + 200)
        {
            var gone = new List<long>();
            foreach (var kv in _chunks)
            {
                int kx = (int)(kv.Key >> 32), kz = (int)(uint)kv.Key;
                if (new Vector2((kx + 0.5f) * _chunk - ex, (kz + 0.5f) * _chunk - ez).Length() > _range * 1.5f) gone.Add(kv.Key);
            }
            foreach (var k in gone) _chunks.Remove(k);
        }
    }
}
