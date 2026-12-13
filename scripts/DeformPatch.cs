using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The ground that gives, drawn: a square of fine grid (`patch.span` m at `patch.cell`, from
/// data/deform.json) kept round the driven truck, whose points the vertex shader lifts to the
/// survey plus the soil map's mud (shaders/soil.gdshader). The ground's own points under it drop
/// out of sight (Terrain.SetHole), and within `fade` of its edge the mud is eased to nothing, so the
/// two meet without a crack. One draw call, `span/cell` squared times two triangles.
///
/// Three pictures feed it: the survey's heights and the ground's colour (made again only when it
/// moves), and the mud (uploaded at most `hz` times a second, only when the soil map has changed).
/// Mud flung by spinning tyres flies as clods (one MultiMesh, worked out here: drawing only; the
/// soil map lays the mud where they land at once).
/// </summary>
public partial class DeformPatch : Node3D
{
    IDig _dig;
    Ground _ground;
    Terrain _terrain;
    Chunk _c;
    JsonElement P;
    int _n;
    float _cell, _span, _recentre, _fade, _hz;
    float _x0 = float.NaN, _z0, _baseY;
    long _version = -1;
    double _since;
    float[] _h, _churn, _dir;
    ushort[] _mudRaw;
    byte[] _mudBytes;
    Image _mudImg, _surveyImg, _colImg, _landImg, _coverImg;
    ImageTexture _mudTex, _surveyTex, _colTex, _landTex, _coverTex;
    ShaderMaterial _mat;
    MeshInstance3D _mesh;
    /// <summary>Milliseconds the patch's last move took (its survey and colour made again), for the readout.</summary>
    public double PlaceMs { get; private set; }
    /// <summary>Milliseconds the last mud picture took to make and upload (for the readout).</summary>
    public double UploadMs;

    // clods
    MultiMeshInstance3D _clodNode;
    MultiMesh _clods;
    readonly List<(Vector3 p, Vector3 v, float age, float life, float size)> _flying = new();
    int _clodMost;
    readonly Random _rng = new(5);

    // dust
    MultiMeshInstance3D _dustNode;
    MultiMesh _dust;
    readonly List<(Vector3 p, Vector3 v, float age, float life, float size)> _puffs = new();
    int _dustMost;
    double[] _dustBy;
    float _dustFrom, _dustFull, _dryUpTo, _dustRate, _dustSpin;
    Color _dustCol;

    public static JsonElement LoadJson() => JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://data/deform.json")).RootElement;

    public void Setup(IDig dig, Ground ground, Terrain terrain, Chunk c, JsonElement patch, Texture2D detail)
    {
        _dig = dig; _ground = ground; _terrain = terrain; _c = c; P = patch;
        _span = F("span"); _cell = F("cell"); _recentre = F("recentre"); _fade = F("fade"); _hz = F("hz");
        _n = (int)MathF.Round(_span / _cell) + 1;
        _h = new float[_n * _n];
        _churn = new float[_n * _n];
        _dir = new float[_n * _n];
        _mudRaw = new ushort[_n * _n * 4];
        _mudBytes = new byte[_mudRaw.Length * 2];
        _mudImg = Image.CreateEmpty(_n, _n, false, Image.Format.Rgbah);
        _landImg = Image.CreateEmpty(_n, _n, false, Image.Format.R8);
        _landTex = ImageTexture.CreateFromImage(_landImg);
        _surveyImg = Image.CreateEmpty(_n, _n, false, Image.Format.Rf);
        _colImg = Image.CreateEmpty(_n, _n, false, Image.Format.Rgba8);
        _mudTex = ImageTexture.CreateFromImage(_mudImg);
        _surveyTex = ImageTexture.CreateFromImage(_surveyImg);
        _colTex = ImageTexture.CreateFromImage(_colImg);
        _coverImg = Image.CreateEmpty(_n, _n, false, Image.Format.Rgba8);
        _coverTex = ImageTexture.CreateFromImage(_coverImg);
        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/soil.gdshader") };
        _mat.SetShaderParameter("survey", _surveyTex);
        _mat.SetShaderParameter("mud", _mudTex);
        _mat.SetShaderParameter("ground_col", _colTex);
        _mat.SetShaderParameter("land", _landTex);
        _mat.SetShaderParameter("layer_share", _coverTex);
        terrain.ShareLayers(_mat);
        var L = P.GetProperty("land");
        _mat.SetShaderParameter("crushed_col", Col(L, "crushed"));
        _mat.SetShaderParameter("soil_col", Col(L, "soil"));
        _mat.SetShaderParameter("packed", (float)L.GetProperty("packed").GetDouble());
        _mat.SetShaderParameter("tear", (float)L.GetProperty("tear").GetDouble());
        _mat.SetShaderParameter("mud_from", (float)L.GetProperty("mudFrom").GetDouble());
        _mat.SetShaderParameter("tread", (float)L.GetProperty("tread").GetDouble());
        _mat.SetShaderParameter("detail", detail);
        _mat.SetShaderParameter("n", (float)_n);
        _mat.SetShaderParameter("cell", _cell);
        _mat.SetShaderParameter("rut_col", Col("rut"));
        _mat.SetShaderParameter("spoil_col", Col("spoil"));
        _mat.SetShaderParameter("water_col", Col("water"));
        _mat.SetShaderParameter("puddle", F("puddle"));
        _mat.SetShaderParameter("puddle_soft", F("puddleSoft"));
        _mesh = new MeshInstance3D { Mesh = Grid(), MaterialOverride = _mat, Name = "SoilPatch", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mesh);

        var D = P.GetProperty("dust");
        _dustMost = D.GetProperty("most").GetInt32();
        _dustBy = Array.ConvertAll(D.GetProperty("by").EnumerateArray().ToArray(), e => e.GetDouble());
        _dustFrom = (float)D.GetProperty("from").GetDouble();
        _dustFull = (float)D.GetProperty("full").GetDouble();
        _dryUpTo = (float)D.GetProperty("dryUpTo").GetDouble();
        _dustRate = (float)D.GetProperty("rate").GetDouble();
        _dustSpin = (float)D.GetProperty("spin").GetDouble();
        _dustCol = Col(D, "colour");
        if (_dustMost > 0)
        {
            // Soft round puffs, always facing the eye, fading as they spread: one draw call.
            var puff = new GradientTexture2D
            {
                Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f), Width = 64, Height = 64,
                Gradient = new Gradient { Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 0) }, Offsets = new[] { 0f, 1f } },
            };
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, VertexColorUseAsAlbedo = true, AlbedoTexture = puff,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
            };
            _dust = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = _dustMost, VisibleInstanceCount = 0 };
            _dustNode = new MultiMeshInstance3D { Multimesh = _dust, Name = "Dust", MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-1e4f, -1e4f, -1e4f), new Vector3(2e4f, 2e4f, 2e4f)) };
            AddChild(_dustNode);
        }

        _clodMost = P.TryGetProperty("clods", out var cl) ? cl.GetInt32() : 0;
        if (_clodMost > 0)
        {
            _clods = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new SphereMesh { Radius = 0.5f, Height = 0.8f, RadialSegments = 6, Rings = 3 }, InstanceCount = _clodMost, VisibleInstanceCount = 0 };
            _clodNode = new MultiMeshInstance3D { Multimesh = _clods, Name = "Clods", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Col("spoil") * 0.9f, Roughness = 0.7f } };
            _clodNode.CustomAabb = new Aabb(new Vector3(-1e4f, -1e4f, -1e4f), new Vector3(2e4f, 2e4f, 2e4f));
            AddChild(_clodNode);
        }
    }

    float F(string k) => (float)P.GetProperty(k).GetDouble();
    Color Col(string k) => Col(P, k);
    static Color Col(JsonElement o, string k)
    {
        var a = o.GetProperty(k);
        return new Color((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble()).SrgbToLinear();
    }

    Mesh Grid()
    {
        // The grid, then a skirt hung from its edge (its points' colour alpha 0: dropped in the
        // shader), so no gap opens where the ground round it is triangulated a little differently.
        var v = new List<Vector3>(_n * _n + 4 * _n);
        var uv = new List<Vector2>(v.Capacity);
        var nr = new List<Vector3>(v.Capacity);
        var cl = new List<Color>(v.Capacity);
        for (int r = 0; r < _n; r++)
            for (int c = 0; c < _n; c++)
            {
                v.Add(new Vector3(c * _cell, 0, r * _cell));
                uv.Add(new Vector2(c / (float)(_n - 1), r / (float)(_n - 1)));
                nr.Add(Vector3.Up);
                cl.Add(Colors.White);
            }
        var idx = new List<int>((_n - 1) * (_n - 1) * 6 + 4 * _n * 12);
        // Split as the ground's own cells are (from the +x,-z corner to the -x,+z corner).
        for (int r = 0; r < _n - 1; r++)
            for (int c = 0; c < _n - 1; c++)
            {
                int a = r * _n + c;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + _n);
                idx.Add(a + 1); idx.Add(a + _n + 1); idx.Add(a + _n);
            }
        void Skirt(Func<int, int> at)
        {
            int b = v.Count;
            for (int i = 0; i < _n; i++)
            {
                int k = at(i);
                v.Add(v[k]); uv.Add(uv[k]); nr.Add(Vector3.Up); cl.Add(new Color(1, 1, 1, 0));
            }
            for (int i = 0; i < _n - 1; i++)
            {
                int t0 = at(i), t1 = at(i + 1), s0 = b + i, s1 = b + i + 1;
                // Both ways round: it is seen from outside or in, as the ground beside it lies.
                idx.Add(t0); idx.Add(s0); idx.Add(t1); idx.Add(t1); idx.Add(s0); idx.Add(s1);
                idx.Add(t0); idx.Add(t1); idx.Add(s0); idx.Add(t1); idx.Add(s1); idx.Add(s0);
            }
        }
        Skirt(i => i);
        Skirt(i => (_n - 1) * _n + i);
        Skirt(i => i * _n);
        Skirt(i => i * _n + _n - 1);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = nr.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = cl.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }

    /// <summary>Keep the patch round `at` (the driven truck); redraw the mud when it has moved; fly the clods.</summary>
    public void Follow(Vector3 at, double dt)
    {
        float half = _span / 2;
        bool moved = false;
        if (float.IsNaN(_x0)) { Apply(Make(MathF.Round(at.X - half), MathF.Round(at.Z - half))); moved = true; }
        else if (_making != null)
        {
            // (Its survey and colour for the new place are made on a worker thread, as they read only the
            // ground, which never changes: the frame never waits for them. Until then it stays where it was.)
            if (_making.IsCompleted) { Apply(_making.Result); _making = null; moved = true; }
        }
        else if (MathF.Abs(at.X - (_x0 + half)) > _recentre || MathF.Abs(at.Z - (_z0 + half)) > _recentre)
        {
            float nx = MathF.Round(at.X - half), nz = MathF.Round(at.Z - half);
            _making = System.Threading.Tasks.Task.Run(() => Make(nx, nz));
        }
        _since += dt;
        long ver = _dig is SoilMap s ? s.Version : -2;
        if (moved || (ver != _version && _since >= 1 / _hz) || ver == -2 && _since >= 1 / _hz)
        {
            _version = ver;
            _since = 0;
            UploadMud();
        }
        Clods((float)dt);
        Dust((float)dt);
    }

    /// <summary>
    /// A tyre on the ground at `at`, the truck going at `vel`, its tread slipping at `spin` m/s: on
    /// dry ground it raises dust by its land class (`dust.by`: a track's earth and gravel most, grass
    /// hardly, mud none), more the faster and the more it spins. Drawing only.
    /// </summary>
    public void Wheel(Vector3 at, Vector3 vel, float spin, float dt)
    {
        if (_dust == null) return;
        int surf = _ground.Surface(at.X, at.Z);
        float dry = 1 - Math.Clamp((float)_ground.Softness(at.X, at.Z) / _dryUpTo, 0, 1);
        float by = surf < _dustBy.Length ? (float)_dustBy[surf] : 0;
        float speed = new Vector2(vel.X, vel.Z).Length();
        float how = by * dry * (Math.Clamp((speed - _dustFrom) / (_dustFull - _dustFrom), 0, 1) + _dustSpin * Math.Clamp(spin / 4, 0, 1));
        float want = how * _dustRate * dt;
        while (want > 0 && _puffs.Count < _dustMost)
        {
            if (want < 1 && _rng.NextDouble() > want) break;
            want -= 1;
            var p = at + new Vector3((float)(_rng.NextDouble() - 0.5) * 0.4f, 0.15f, (float)(_rng.NextDouble() - 0.5) * 0.4f);
            // Lifted, and dragged a little after her; it hangs in the air behind.
            var v = vel * 0.25f + new Vector3((float)(_rng.NextDouble() - 0.5) * 0.6f, 0.35f + (float)_rng.NextDouble() * 0.4f, (float)(_rng.NextDouble() - 0.5) * 0.6f);
            _puffs.Add((p, v, 0, 1.6f + (float)_rng.NextDouble() * 1.4f, 0.5f + (float)_rng.NextDouble() * 0.5f));
        }
    }

    void Dust(float dt)
    {
        if (_dust == null) return;
        for (int i = _puffs.Count - 1; i >= 0; i--)
        {
            var f = _puffs[i];
            f.age += dt;
            if (f.age >= f.life) { _puffs.RemoveAt(i); continue; }
            f.p += f.v * dt;
            f.v *= MathF.Exp(-1.2f * dt);
            _puffs[i] = f;
        }
        int n = 0;
        foreach (var f in _puffs)
        {
            float k = f.age / f.life;
            float size = f.size * (1 + 2.5f * k);
            _dust.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(Vector3.One * size), f.p));
            _dust.SetInstanceColor(n, new Color(_dustCol.R, _dustCol.G, _dustCol.B, _dustCol.A * MathF.Min(1, k * 6) * (1 - k)));
            n++;
        }
        _dust.VisibleInstanceCount = n;
    }

    /// <summary>The patch's survey and colour for a place, made apart from the scene (on a worker thread but the first time).</summary>
    sealed class Made { public float x0, z0, baseY; public byte[] surv, col, land, cov; public double ms; }
    System.Threading.Tasks.Task<Made> _making;
    float _shiftX, _shiftZ;

    /// <summary>The barn's pit's mouth cut out of the patch's drawing (as Terrain.SetPit).</summary>
    public void SetPit(Vector4 at, Vector4 rect) { _mat.SetShaderParameter("pit_at", at); _mat.SetShaderParameter("pit_rect", rect); }

    /// <summary>How far the patch's drawing is let down under a floor laid over the ground (the barn's slab: scripts/Barn.cs), by place; null: nowhere. Drawing only: the wheels read the model.</summary>
    public static Func<double, double, float> Sunk;

    /// <summary>The patch's survey heights and ground colour with its corner at (x0, z0) (whole metres, on the ground's own points). Reads only the ground.</summary>
    Made Make(float x0, float z0)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        float baseY = (float)_ground.SurveyHeight(x0 + _span / 2, z0 + _span / 2);
        float half = _c.NearSize / 2;
        var surv = new float[_n * _n];
        var col = new byte[_n * _n * 4];
        var land = new byte[_n * _n];
        var cov = new byte[_n * _n * 4];
        // The ground's colour and photo-layer shares at its own 1 m points under the patch, once each.
        int pc0 = (int)MathF.Floor((x0 + half) / _c.NearStep), pr0 = (int)MathF.Floor((z0 + half) / _c.NearStep);
        int pn = (int)MathF.Ceiling(_span / _c.NearStep) + 2;
        var pk = new Color[pn * pn];
        var pv = new Vector3[pn * pn];
        for (int r = 0; r < pn; r++)
            for (int c = 0; c < pn; c++)
            {
                pk[r * pn + c] = _terrain.ColourAt(pc0 + c, pr0 + r);
                pv[r * pn + c] = _terrain.CoverAt(pc0 + c, pr0 + r);
            }
        for (int r = 0; r < _n; r++)
            for (int c = 0; c < _n; c++)
            {
                double x = x0 + c * _cell, z = z0 + r * _cell;
                surv[r * _n + c] = (float)(_ground.SurveyHeight(x, z) - baseY) - (Sunk?.Invoke(x, z) ?? 0);
                // The ground's colour between its own 1 m points, as its vertices blend it.
                float gx = (float)(x + half) / _c.NearStep - pc0, gz = (float)(z + half) / _c.NearStep - pr0;
                int ic = Math.Clamp((int)MathF.Floor(gx), 0, pn - 2), ir = Math.Clamp((int)MathF.Floor(gz), 0, pn - 2);
                float u = gx - ic, w = gz - ir;
                int a = ir * pn + ic;
                var k = pk[a].Lerp(pk[a + 1], u).Lerp(pk[a + pn].Lerp(pk[a + pn + 1], u), w);
                var q = pv[a].Lerp(pv[a + 1], u).Lerp(pv[a + pn].Lerp(pv[a + pn + 1], u), w);
                int o = (r * _n + c) * 4;
                col[o] = (byte)Math.Clamp(k.R * 255, 0, 255);
                col[o + 1] = (byte)Math.Clamp(k.G * 255, 0, 255);
                col[o + 2] = (byte)Math.Clamp(k.B * 255, 0, 255);
                col[o + 3] = (byte)Math.Clamp(_ground.Softness(x, z) * 255, 0, 255);
                cov[o] = (byte)Math.Clamp(q.X * 255, 0, 255);
                cov[o + 1] = (byte)Math.Clamp(q.Y * 255, 0, 255);
                cov[o + 2] = (byte)Math.Clamp(q.Z * 255, 0, 255);
                land[r * _n + c] = (byte)(_ground.Surface(x, z) * 64);
            }
        var sb = new byte[surv.Length * 4];
        Buffer.BlockCopy(surv, 0, sb, 0, sb.Length);
        return new Made { x0 = x0, z0 = z0, baseY = baseY, surv = sb, col = col, land = land, cov = cov, ms = clock.Elapsed.TotalMilliseconds };
    }

    /// <summary>Moves the patch to what `Make` made: its corner, its pictures, the hole in the ground under it.</summary>
    void Apply(Made m)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // (How far it moved, in whole points: the mud already worked out is moved with it, only the new edge made.)
        _shiftX = float.IsNaN(_x0) ? float.NaN : m.x0 - _x0;
        _shiftZ = float.IsNaN(_x0) ? float.NaN : m.z0 - _z0;
        _x0 = m.x0; _z0 = m.z0; _baseY = m.baseY;
        Position = new Vector3(_x0, 0, _z0);
        _surveyImg.SetData(_n, _n, false, Image.Format.Rf, m.surv);
        _surveyTex.Update(_surveyImg);
        _colImg.SetData(_n, _n, false, Image.Format.Rgba8, m.col);
        _colTex.Update(_colImg);
        _landImg.SetData(_n, _n, false, Image.Format.R8, m.land);
        _landTex.Update(_landImg);
        _coverImg.SetData(_n, _n, false, Image.Format.Rgba8, m.cov);
        _coverTex.Update(_coverImg);
        _mat.SetShaderParameter("base_y", _baseY);
        // The points are lifted in the shader: tell the culling where they may be.
        _mesh.CustomAabb = new Aabb(new Vector3(0, _baseY - 60, 0), new Vector3(_span, 120, _span));
        _terrain.SetHole(_x0, _z0, _x0 + _span, _z0 + _span);
        PlaceMs = m.ms + clock.Elapsed.TotalMilliseconds;
    }

    long _mark = -1, _rebuilt = -1;
    static readonly bool _check = System.Environment.GetEnvironmentVariable("DI_MUDCHECK") == "1";

    /// <summary>
    /// The mud's picture: made again only where the soil has changed since last time (by tile), and on a
    /// move only along the new edge (the rest moved across); the edge's fade and the upload are done whole.
    /// </summary>
    void UploadMud()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // (The points whose picture must be made again: all of them, unless only a changed patch of soil is.)
        int pc0 = 0, pr0 = 0, pc1 = _n, pr1 = _n;
        if (_dig is SoilMap soil)
        {
            bool all = soil.Rebuilt != _rebuilt || _mark < 0;
            _rebuilt = soil.Rebuilt;
            if (!all && _shiftX is float sx && !float.IsNaN(sx))
            {
                int dc = (int)MathF.Round(sx / _cell), dr = (int)MathF.Round(_shiftZ / _cell);
                if (Math.Abs(dc) >= _n || Math.Abs(dr) >= _n) all = true;
                else
                {
                    Shift(_h, dc, dr); Shift(_churn, dc, dr); Shift(_dir, dc, dr);
                    // The new edge: columns or rows that came in.
                    if (dc > 0) soil.Fill(_x0, _z0, _n, _cell, _h, _churn, _dir, _n - dc, 0, _n, _n);
                    else if (dc < 0) soil.Fill(_x0, _z0, _n, _cell, _h, _churn, _dir, 0, 0, -dc, _n);
                    if (dr > 0) soil.Fill(_x0, _z0, _n, _cell, _h, _churn, _dir, 0, _n - dr, _n, _n);
                    else if (dr < 0) soil.Fill(_x0, _z0, _n, _cell, _h, _churn, _dir, 0, 0, _n, -dr);
                }
            }
            bool shifted = !float.IsNaN(_shiftX);
            _shiftX = float.NaN;
            if (all) soil.Fill(_x0, _z0, _n, _cell, _h, _churn, _dir);
            else if (!shifted) { pc0 = pr0 = 0; pc1 = pr1 = 0; }
            if (!all && soil.Changed(_mark, out int i0, out int j0, out int i1, out int j1))
            {
                // Patch points whose four soil points (and tread direction) touch a changed tile.
                double cs = soil.Cell;
                int c0 = Math.Max(0, (int)Math.Floor(((i0 - 0.5) * cs - _x0) / _cell));
                int c1 = Math.Min(_n, (int)Math.Ceiling(((i1 + 1.5) * cs - _x0) / _cell) + 1);
                int r0 = Math.Max(0, (int)Math.Floor(((j0 - 0.5) * cs - _z0) / _cell));
                int r1 = Math.Min(_n, (int)Math.Ceiling(((j1 + 1.5) * cs - _z0) / _cell) + 1);
                if (c1 > c0 && r1 > r0)
                {
                    soil.Fill(_x0, _z0, _n, _cell, _h, _churn, _dir, c0, r0, c1, r1);
                    if (!shifted) { pc0 = c0; pr0 = r0; pc1 = c1; pr1 = r1; }
                }
            }
            _mark = soil.Edits;
        }
        else
            for (int r = 0; r < _n; r++)
                for (int c = 0; c < _n; c++)
                {
                    double hh = _dig.HeightAt(_x0 + c * _cell, _z0 + r * _cell);
                    _h[r * _n + c] = (float)hh;
                    _churn[r * _n + c] = (float)Math.Clamp(Math.Abs(hh) / 0.02, 0, 1);
                }
        float fadeCells = Math.Max(1, _fade / _cell);
        for (int r = pr0; r < pr1; r++)
            for (int c = pc0; c < pc1; c++)
            {
                int i = r * _n + c;
                float edge = Math.Min(Math.Min(r, c), Math.Min(_n - 1 - r, _n - 1 - c));
                float keep = Math.Clamp(edge / fadeCells, 0, 1);
                _mudRaw[4 * i] = BitConverter.HalfToUInt16Bits((Half)(_h[i] * keep));
                _mudRaw[4 * i + 1] = BitConverter.HalfToUInt16Bits((Half)_churn[i]);
                _mudRaw[4 * i + 2] = BitConverter.HalfToUInt16Bits((Half)_dir[i]);
            }
        if (_check && _dig is SoilMap sm)
        {
            var h = new float[_h.Length]; var ch = new float[_h.Length]; var d = new float[_h.Length];
            sm.Fill(_x0, _z0, _n, _cell, h, ch, d);
            int bad = 0;
            for (int r = 0; r < _n; r++)
                for (int c = 0; c < _n; c++)
                {
                    int i = r * _n + c;
                    float keep = Math.Clamp(Math.Min(Math.Min(r, c), Math.Min(_n - 1 - r, _n - 1 - c)) / fadeCells, 0, 1);
                    if (_mudRaw[4 * i] != BitConverter.HalfToUInt16Bits((Half)(h[i] * keep)) || _mudRaw[4 * i + 1] != BitConverter.HalfToUInt16Bits((Half)ch[i]) || _mudRaw[4 * i + 2] != BitConverter.HalfToUInt16Bits((Half)d[i])) bad++;
                }
            GD.Print($"[mudcheck] {bad} points differ from a whole redraw");
        }
        Buffer.BlockCopy(_mudRaw, 0, _mudBytes, 0, _mudBytes.Length);
        _mudImg.SetData(_n, _n, false, Image.Format.Rgbah, _mudBytes);
        _mudTex.Update(_mudImg);
        UploadMs = UploadMs * 0.8 + clock.Elapsed.TotalMilliseconds * 0.2;
    }

    /// <summary>Moves an n by n picture's values by (dc, dr) points toward its origin (the patch moved by that much): new[r, c] = old[r + dr, c + dc].</summary>
    void Shift(float[] a, int dc, int dr)
    {
        if (_scratch == null) _scratch = new float[a.Length];
        Array.Copy(a, _scratch, a.Length);
        for (int r = 0; r < _n; r++)
        {
            int or = r + dr;
            if (or < 0 || or >= _n) continue;
            int c0 = Math.Max(0, -dc), c1 = Math.Min(_n, _n - dc);
            if (c1 > c0) Array.Copy(_scratch, or * _n + c0 + dc, a, r * _n + c0, c1 - c0);
        }
    }
    float[] _scratch;

    void Clods(float dt)
    {
        if (_clods == null) return;
        if (_dig is SoilMap soil && soil.Thrown.Count > 0)
        {
            var t = soil.Thrown;
            for (int k = 0; k + 4 < t.Count; k += 5)
            {
                // A clod or two for each fling, sized by the mud in it (drawing only).
                int count = Math.Clamp((int)(t[k + 4] / 0.0006), 1, 4);
                for (int j = 0; j < count && _flying.Count < _clodMost; j++)
                {
                    var from = new Vector3((float)t[k], 0, (float)t[k + 1]);
                    from.Y = (float)_ground.Height(from.X, from.Z) + 0.15f;
                    var to = new Vector3((float)t[k + 2] + (float)(_rng.NextDouble() - 0.5) * 0.3f, 0, (float)t[k + 3] + (float)(_rng.NextDouble() - 0.5) * 0.3f);
                    to.Y = (float)_ground.Height(to.X, to.Z);
                    float life = 0.45f + (float)_rng.NextDouble() * 0.35f;
                    var v = new Vector3((to.X - from.X) / life, (to.Y - from.Y + 4.9f * life * life) / life, (to.Z - from.Z) / life);
                    _flying.Add((from, v, 0, life, 0.07f + (float)_rng.NextDouble() * 0.08f));
                }
            }
            t.Clear();
        }
        int n = 0;
        for (int i = _flying.Count - 1; i >= 0; i--)
        {
            var f = _flying[i];
            f.age += dt;
            if (f.age >= f.life) { _flying.RemoveAt(i); continue; }
            _flying[i] = f;
        }
        foreach (var f in _flying)
        {
            var p = f.p + f.v * f.age + new Vector3(0, -4.9f * f.age * f.age, 0);
            var b = Basis.FromEuler(new Vector3(f.age * 9, f.age * 7, 0)).Scaled(Vector3.One * f.size);
            _clods.SetInstanceTransform(n++, new Transform3D(b, p));
        }
        _clods.VisibleInstanceCount = n;
    }

    // ---- test bogs ----

    /// <summary>
    /// Lays the test bogs ("wallows" in data/deform.json) on the place's ground before anything reads
    /// it: wet hollows beside the route, measured along it from the first truck's start (the ground's
    /// colour and the model both read the same bytes). Returns the middles of those marked 'drive',
    /// for the hands-off drive to go through.
    /// </summary>
    public static List<Vector3> LayWallows(Chunk c, JsonElement wallows)
    {
        var via = new List<Vector3>();
        if (wallows.ValueKind != JsonValueKind.Array || c.Route.Count < 2) return via;
        // The route measured from the point nearest the start.
        int s0 = 0;
        float best = float.MaxValue;
        for (int i = 0; i < c.Route.Count; i++)
        {
            float d = new Vector2(c.Route[i].X - c.Start.X, c.Route[i].Z - c.Start.Z).Length();
            if (d < best) { best = d; s0 = i; }
        }
        float half = c.NearSize / 2;
        foreach (var w in wallows.EnumerateArray())
        {
            float along = (float)w.GetProperty("along").GetDouble(), len = (float)w.GetProperty("length").GetDouble();
            float width = (float)w.GetProperty("width").GetDouble(), soft = (float)w.GetProperty("softness").GetDouble(), edge = (float)w.GetProperty("edge").GetDouble();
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
            // Beside the trail ('side' m to its right, negative left): a wet hollow in the grass, not the trail itself.
            float sideOff = w.TryGetProperty("side", out var so) ? (float)so.GetDouble() : 0;
            var mid = new Vector2(a.X, a.Z) + dir * (along - acc) + new Vector2(-dir.Y, dir.X) * sideOff;
            if (w.TryGetProperty("drive", out var dv) && dv.GetBoolean()) via.Add(new Vector3(mid.X, 0, mid.Y));
            float reach = len / 2 + width / 2 + edge;
            int c0 = (int)((mid.X - reach + half) / c.NearStep), c1 = (int)((mid.X + reach + half) / c.NearStep) + 1;
            int r0 = (int)((mid.Y - reach + half) / c.NearStep), r1 = (int)((mid.Y + reach + half) / c.NearStep) + 1;
            for (int r = Math.Max(0, r0); r <= Math.Min(c.NearN - 1, r1); r++)
                for (int col = Math.Max(0, c0); col <= Math.Min(c.NearN - 1, c1); col++)
                {
                    var p = new Vector2(-half + col * c.NearStep, -half + r * c.NearStep) - mid;
                    float u = MathF.Abs(p.Dot(dir)) - len / 2, v = MathF.Abs(p.X * -dir.Y + p.Y * dir.X) - width / 2;
                    // Distance outside the bog's rectangle, with a little wobble so its edge is not a ruler's.
                    float outside = new Vector2(Math.Max(0, u), Math.Max(0, v)).Length() + MathF.Sin(col * 0.7f) * MathF.Cos(r * 0.6f) * 0.8f;
                    float t = Math.Clamp(1 - outside / edge, 0, 1);
                    t = t * t * (3 - 2 * t);
                    int i = (r * c.NearN + col) * 2;
                    c.Ground[i] = (byte)Math.Max(c.Ground[i], (int)(soft * 255 * t));
                    // A bog is a bog: where it is wet, whatever was mapped there is grass and earth (surface 0).
                    if (t > 0.3f) c.Ground[i + 1] = 0;
                }
        }
        return via;
    }
}
