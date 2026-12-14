using System;
using System.Text.Json;
using Godot;

namespace DeadIron;

/// <summary>
/// Things standing on the ground near you: the web game's view/groundClutter.ts (stage G4), line for
/// line where it can be. Tufts of grass, taller rushes on wet ground, a country's heather, within
/// `range` m of your eyes. Where each stands is worked out by a fixed rule from the ground itself (a
/// point in every 1.5 m square, kept or not by a number made from the square's own place), so it is
/// the same every time you come back; nothing is stored. Made again when you have moved `step` m.
/// Two MultiMeshes (blades, lumps): two draw calls whatever the count. Each sinks into the ground
/// toward the edge of the range (shaders/clutter.gdshader, every frame), so none pops in; beyond
/// `full` they thin out, each kept one wider. Drawn only: nothing here is felt by a wheel or a foot.
/// The place's own numbers are its `clutter` (the web game's CONFIG.terrain.clutter with its country laid on).
/// </summary>
public partial class GroundClutter : Node3D
{
    Place _p;
    float _range = 34, _full = 14, _widest = 1.7f, _cell = 1.5f, _step = 2, _wetFrom = 0.45f, _tufts = 0.42f, _rushes = 0.55f, _heath, _blade = 2;
    float[] _tuft = { 0.14f, 0.3f }, _rush = { 0.3f, 0.55f }, _heathSize = { 0.3f, 0.6f };
    Color[] _tuftColours, _heathColours = { Hex(0x5a4048) };
    int _maxBlades = 1100, _maxLumps = 300;
    MultiMesh _blades, _lumps;
    ShaderMaterial _mat;
    Vector2 _at = new(1e9f, 1e9f);
    Color _grass, _dry, _moor;
    float _shade;

    static Color Hex(int v) => new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);

    public static bool Wanted(Place p) =>
        !(p.Meta.TryGetProperty("bareSoft", out var b) && b.ValueKind == JsonValueKind.True)
        && !(p.Meta.TryGetProperty("clutter", out var k) && k.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.False);

    public void Build(Place p, Settings s)
    {
        _p = p;
        if (p.Meta.TryGetProperty("clutter", out var k))
        {
            float F(string n, float f) => k.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.Number ? (float)e.GetDouble() : f;
            float[] Pair(string n, float[] f) => k.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.Array ? new[] { (float)e[0].GetDouble(), (float)e[1].GetDouble() } : f;
            Color[] Cols(string n, Color[] f)
            {
                if (!k.TryGetProperty(n, out var e) || e.ValueKind != JsonValueKind.Array) return f;
                var c = new Color[e.GetArrayLength()];
                for (int i = 0; i < c.Length; i++) c[i] = Hex(e[i].GetInt32());
                return c;
            }
            _range = F("range", _range); _full = F("full", _full); _widest = F("widest", _widest); _cell = F("cell", _cell);
            _step = F("step", _step); _wetFrom = F("wetFrom", _wetFrom); _tufts = F("tufts", _tufts); _rushes = F("rushes", _rushes);
            _heath = F("heath", _heath); _blade = F("blade", _blade);
            _tuft = Pair("tuft", _tuft); _rush = Pair("rush", _rush); _heathSize = Pair("heathSize", _heathSize);
            _tuftColours = Cols("tuftColours", null); _heathColours = Cols("heathColours", _heathColours);
            if (k.TryGetProperty("max", out var mx) && mx.ValueKind == JsonValueKind.Array) { _maxBlades = mx[0].GetInt32(); _maxLumps = mx[1].GetInt32(); }
        }
        _grass = p.C("grass", new Color(0.4f, 0.45f, 0.3f));
        _dry = p.C("grassDry", _grass);
        _moor = p.C("moor", _grass);
        _shade = s.F("placeGroundShade", 0.75f);

        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/clutter.gdshader") };
        _mat.SetShaderParameter("range", _range);
        _mat.SetShaderParameter("fade_over", Math.Min(_range * 0.3f, 6));
        _mat.SetShaderParameter("full", _full);
        _mat.SetShaderParameter("widest", _widest);
        _blades = Make(TuftShape(), _maxBlades, "Tufts");
        var ball = new SphereMesh { Radius = 1, Height = 1, RadialSegments = 6, Rings = 3 };
        // (A lump is a half-height ball standing on its foot: it sinks twice as far.)
        _lumps = Make(Shifted(ball), _maxLumps, "Heather");
    }

    /// <summary>Map pass 3's grass is drawn (GrassField): the tufts and rushes are its, and only the heather is left here.</summary>
    public void LeaveGrass() { _tufts = 0; _rushes = 0; _at = new Vector2(1e9f, 1e9f); }

    MultiMesh Make(Mesh shape, int max, string name)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true,
            InstanceCount = max, VisibleInstanceCount = 0, Mesh = shape,
        };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = mm, MaterialOverride = _mat, Name = name,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // (Where they are changes as you move: never culled by a box made once.)
            ExtraCullMargin = 16384,
        });
        return mm;
    }

    static Mesh Shifted(PrimitiveMesh m)
    {
        var st = new SurfaceTool();
        st.CreateFrom(m, 0);
        var arrays = st.Commit().SurfaceGetArrays(0);
        var v = (Vector3[])arrays[(int)Mesh.ArrayType.Vertex];
        for (int i = 0; i < v.Length; i++) v[i] = new Vector3(v[i].X, (v[i].Y + 0.5f) * 1, v[i].Z);
        arrays[(int)Mesh.ArrayType.Vertex] = v;
        var a = new ArrayMesh();
        a.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return a;
    }

    /// <summary>A tuft: a few thin blades leaning out from one foot (foot at the origin, a metre tall).</summary>
    Mesh TuftShape()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int blades = 9;
        for (int i = 0; i < blades; i++)
        {
            float a = i / (float)blades * Mathf.Pi * 2 + (i % 2) * 0.4f;
            bool inner = i % 3 == 0;
            float lean = inner ? 0.12f : 0.34f + 0.16f * (i % 2);
            float dx = MathF.Cos(a), dz = MathF.Sin(a);
            float half = (inner ? 0.11f : 0.15f) * _blade;
            float tall = inner ? 1.0f : 0.62f + 0.2f * (i % 2);
            // (Lit as the ground under it is, facing up: by its own tilt most would face away from the sun.)
            foreach (var v in new[] { new Vector3(-dz * half, 0, dx * half), new Vector3(dz * half, 0, -dx * half), new Vector3(dx * lean, tall, dz * lean) })
            { st.SetNormal(Vector3.Up); st.AddVertex(v); }
        }
        return st.Commit();
    }

    /// <summary>A number from 0 to 1 made from a grid square's place and a salt (the web's `chance`, in 32-bit integers).</summary>
    static double Chance(int cx, int cz, int salt)
    {
        unchecked
        {
            int h = cx * 374761393 + cz * 668265263 + salt * 2147483647;
            h = (h ^ (int)((uint)h >> 13)) * 1274126177;
            return (uint)(h ^ (int)((uint)h >> 16)) / 4294967296.0;
        }
    }

    /// <summary>Each frame: where your eyes are, for the sinking; the set made again once you have moved `step` m.</summary>
    public void Update(Vector3 eye)
    {
        if (_mat == null) return;
        _mat.SetShaderParameter("eye", eye);
        if (new Vector2(eye.X - _at.X, eye.Z - _at.Y).Length() < _step) return;
        _at = new Vector2(eye.X, eye.Z);
        var g = _p.Ground;
        int nb = 0, nl = 0;
        float reach = _range + _step;
        // (Squares on the web's own grid, so each tuft stands where it does in the web game.)
        float ox = _p.Ox, oz = _p.Oz;
        double ex = eye.X + ox, ez = eye.Z + oz;
        int c0 = (int)Math.Floor((ex - reach) / _cell), c1 = (int)Math.Ceiling((ex + reach) / _cell);
        int r0 = (int)Math.Floor((ez - reach) / _cell), r1 = (int)Math.Ceiling((ez + reach) / _cell);
        for (int cz = r0; cz <= r1; cz++)
            for (int cx = c0; cx <= c1; cx++)
            {
                double x = (cx + Chance(cx, cz, 1)) * _cell, z = (cz + Chance(cx, cz, 2)) * _cell;
                double d = Math.Sqrt((x - ex) * (x - ex) + (z - ez) * (z - ez));
                if (d > reach) continue;
                double rank = Chance(cx, cz, 8);
                double near = Math.Max(1, d - _step);
                if (rank > _full * _full / (near * near)) continue;
                // Only on open ground: not on made ground, on a cliff, or where nothing grows.
                if (g.WebSurface(x, z) != 0) continue;
                double h = g.WebHeight(x, z);
                double hx = g.WebHeight(x - 0.5, z) - g.WebHeight(x + 0.5, z), hz = g.WebHeight(x, z - 0.5) - g.WebHeight(x, z + 0.5);
                if (1 / Math.Sqrt(hx * hx + hz * hz + 1) < 0.8) continue;
                if (!g.WebPlants(x, z)) continue;
                double soft = g.WebSoftness(x, z);
                double pick = Chance(cx, cz, 3), vary = Chance(cx, cz, 4), turn = Chance(cx, cz, 5) * Math.PI * 2;
                var pos = new Vector3((float)(x - ox), (float)h, (float)(z - oz));
                var basis = new Basis(Vector3.Up, (float)turn);
                bool wet = soft > _wetFrom;
                float share = wet ? _rushes : _tufts;
                if (pick < share && nb < _maxBlades)
                {
                    var r = wet ? _rush : _tuft;
                    float tall = r[0] + (r[1] - r[0]) * (float)vary;
                    float wide = tall * (wet ? 0.55f : 1.1f);
                    _blades.SetInstanceTransform(nb, new Transform3D(basis.Scaled(new Vector3(wide, tall, wide)), pos));
                    Color own = _tuftColours != null && !wet ? _tuftColours[(int)(Chance(cx, cz, 7) * _tuftColours.Length)] : wet ? _moor : vary > 0.5 ? _grass : _dry;
                    _blades.SetInstanceColor(nb, (own * (0.72f + 0.3f * (float)vary) * _shade).SrgbToLinear() with { A = 1 });
                    _blades.SetInstanceCustomData(nb++, new Color((float)rank, 0, 0, 0));
                }
                else if (pick < share + _heath && !wet && nl < _maxLumps)
                {
                    float big = _heathSize[0] + (_heathSize[1] - _heathSize[0]) * (float)vary;
                    pos.Y -= big * 0.08f;
                    _lumps.SetInstanceTransform(nl, new Transform3D(basis.Scaled(new Vector3(big, big * 0.62f, big * (0.8f + 0.4f * (float)Chance(cx, cz, 6)))), pos));
                    _lumps.SetInstanceColor(nl, (_heathColours[(int)(Chance(cx, cz, 7) * _heathColours.Length)] * (0.8f + 0.35f * (float)vary) * _shade).SrgbToLinear() with { A = 1 });
                    _lumps.SetInstanceCustomData(nl++, new Color((float)rank, 0, 0, 0));
                }
            }
        _blades.VisibleInstanceCount = nb;
        _lumps.VisibleInstanceCount = nl;
    }
}
