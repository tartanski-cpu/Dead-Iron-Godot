using System;
using System.Collections.Generic;
using System.Text.Json;
using DeadIron.Sim;
using Godot;

namespace DeadIron;

/// <summary>
/// The ground of a whole place (scripts/Place.cs), drawn from the place's own points.
///
/// NEAR: the place is cut into squares the size of its fine squares (16 grid cells: 80 m on the
/// Rubicon's 5 m grid). Within `placeRing` m of the eye each square is drawn on its own, from its
/// own points: the 1 m survey where the place holds it fine, the grid elsewhere, thinned by
/// distance (`lodDistances`: 1, 2, 4, 8 m points, then 16). A skirt hangs from every square's edge
/// so the cracks between different spacings do not show. Squares are made as they come into the
/// ring (a few a frame, nearest first) and kept (up to `placeKeep`).
///
/// FAR: the whole place in blocks of 8 squares on a coarse grid (`placeFarStep` m or the nearest
/// whole number of grid cells), each one draw call, not drawn past the fog. Under the near ring
/// its points are dropped out of sight (the ground shader's `hole`).
///
/// Colour is in the vertices, from the place's own colours (the web game's CONFIG.terrain.colours
/// after its country is laid on): grass, dry grass where nothing grows, a track's earth, gravel,
/// concrete, mud by wetness, bare rock by slope, worn footpaths. Times the tiling detail picture
/// (shaders/ground.gdshader): two texture reads.
/// </summary>
public partial class PlaceTerrain : Terrain
{
    Place _p;
    PlaceGround _g;
    float[] _lod;
    int _T;           // grid cells a square (the place's fine squares)
    int _G;           // squares a side to a drawn tile (one draw call)
    float _sqM;       // metres a square
    float _tileM;     // metres a drawn tile
    int _tx, _tz;     // squares across, down
    float _x0, _z0;   // the scene position of grid point (0, 0)
    float _ring;
    int _keep;
    ShaderMaterial _farMat;
    readonly Dictionary<(int, int), MeshInstance3D> _shown = new();
    readonly Dictionary<(int, int, int), Mesh> _cache = new();
    readonly LinkedList<(int, int, int)> _age = new();
    readonly Stack<MeshInstance3D> _pool = new();
    Vector4 _holeNow = new(1e9f, 1e9f, -1e9f, -1e9f);
    // Colours (linear) and limits.
    Color _forestFloor, _forestFar;
    // How much of the ground is under trees (the web game's coverMap: trees counted on a 50 m grid).
    float[] _cover;
    int _cnx, _cnz;
    float _cc, _ground = 1;
    Color _grass, _dry, _earth, _gravel, _concrete, _bog, _rock, _worn;
    float _softHalf;
    double _sc;
    // (While a near tile is made: each point's share of photo track (x) and of the photo verge (y), from Colour.)
    List<Vector2> _uv;
    /// <summary>The last Colour()'s photo-layer shares; per thread, as the fine patch asks for colours on a worker.</summary>
    [ThreadStatic] static Vector2 _lastUv;
    float _edgeFrom, _edgeTo;
    float _rockFrom, _rockFull, _mudFrom, _mudFull, _hillFrom, _hillFull;
    // Footpaths by 64 m square (segments: x0, z0, x1, z1 in the scene's frame).
    readonly Dictionary<(int, int), List<Vector4>> _paths = new();
    const float PathCell = 64, PathHalf = 0.8f;
    /// <summary>Pass 1 (docs/MAPS.md): the land class drawn per pixel from Land()'s picture.</summary>
    bool _perPixel;

    public int Tiles => _shown.Count;
    /// <summary>The far blocks' hole under the ring of near squares (scripts/Diag.cs writes it).</summary>
    public Vector4 Hole => _holeNow;
    /// <summary>--plainground (scripts/Diag.cs): the ground drawn with a plain material in place of its shader.</summary>
    Material _plain;
    Material Near => Diag.PlainGround ? (_plain ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true }) : _mat;
    Material FarM => Diag.PlainGround ? (_plain ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true }) : _farMat;

    public override void Build(Chunk c, Settings s)
    {
        _p = c.Place;
        _g = _p.Ground;
        _lod = s.Floats("lodDistances");
        _ring = s.F("placeRing", 720);
        _keep = s.I("placeKeep", 700);
        // A square is a fine square where the place has them, else about 64 m of grid; a drawn tile
        // is as many squares as make it about `placeTile` m (one draw call each).
        if (HasFine()) _T = _g.FineCells;
        else { _T = 1; while (_T * 2 * _g.Cell <= 64) _T *= 2; }
        _sqM = (float)(_T * _g.Cell);
        _G = 1;
        while (_G * 2 * _sqM <= s.F("placeTile", 160)) _G *= 2;
        _tileM = _G * _sqM;
        _tx = (int)Math.Ceiling((_g.Nx - 1) / (double)(_T * _G));
        _tz = (int)Math.Ceiling((_g.Nz - 1) / (double)(_T * _G));
        _x0 = (float)(-_g.HalfX - _g.ox);
        _z0 = (float)(-_g.HalfZ - _g.oz);

        _ground = s.F("placeGroundShade", 0.85f);
        Colours(s);
        Cover();
        IndexPaths();
        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/place_ground.gdshader") };
        Detail = DetailTexture();
        _mat.SetShaderParameter("detail", Detail);
        var layers = Layers(_p.Id);
        if (layers != null)
        {
            _mat.SetShaderParameter("layers", layers);
            _mat.SetShaderParameter("has_layers", 1.0f);
            _mat.SetShaderParameter("tex_shade", s.F("placeTexShade", 0.8f));
        }
        _perPixel = s.B("groundPerPixel", true);
        if (_perPixel) Land(s);
        Light(s);
        _mat.SetShaderParameter("forest_colour", _forestFar);
        float trees = TreeField.Wanted(_p.Id, s) ? TreeField.Far(s) : s.F("treeRange", 650);
        _mat.SetShaderParameter("forest_from", trees * 0.55f);
        _mat.SetShaderParameter("forest_full", trees * 0.95f);
        _farMat = (ShaderMaterial)_mat.Duplicate();

        // Far blocks: 8 squares a side on a coarse grid.
        int k = 1;
        float want = s.F("placeFarStep", 16);
        while (k * 2 <= _T * _G && _g.Cell * k < want) k *= 2;
        int blockSq = Math.Max(1, (int)MathF.Round(s.F("placeFarBlock", 1280) / _tileM));
        float fog = s.F("placeFogEnd", 3400);
        for (int bz = 0; bz < _tz; bz += blockSq)
            for (int bx = 0; bx < _tx; bx += blockSq)
            {
                int tc = _T * _G;
                var m = Block(bx * tc, bz * tc, Math.Min(_tx, bx + blockSq) * tc, Math.Min(_tz, bz + blockSq) * tc, k);
                AddChild(new MeshInstance3D
                {
                    Mesh = m, MaterialOverride = FarM, Name = $"Far_{bx}_{bz}", Visible = !Diag.NoFar,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeEnd = fog + blockSq * _tileM, VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                });
            }
        AddChild(new MeshInstance3D { Mesh = Apron(s.F("placeApron", 2500), want), MaterialOverride = FarM, Name = "Apron", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = !Diag.NoFar });
        Update(c.Start, 10000);
    }

    /// <summary>The ground carried out level from the field's edge into the haze (the web game's apron):
    /// a band `reach` m wide round the field, its inner edge on the edge's own heights. One draw call.</summary>
    ArrayMesh Apron(float reach, float step)
    {
        float x0 = _x0, z0 = _z0, x1 = (float)(_g.HalfX - _g.ox), z1 = (float)(_g.HalfZ - _g.oz);
        // The edge walked round once (corners included), each point with its way out.
        var pts = new List<(Vector2 at, Vector2 o)>();
        void Side(Vector2 a, Vector2 b, Vector2 o)
        {
            int n = Math.Max(1, (int)MathF.Ceiling((b - a).Length() / step));
            for (int i = 0; i < n; i++) pts.Add((a.Lerp(b, i / (float)n), o));
        }
        Side(new(x0, z0), new(x1, z0), new(0, -1));
        Side(new(x1, z0), new(x1, z1), new(1, 0));
        Side(new(x1, z1), new(x0, z1), new(0, 1));
        Side(new(x0, z1), new(x0, z0), new(-1, 0));
        var v = new List<Vector3>(); var col = new List<Color>(); var nor = new List<Vector3>(); var idx = new List<int>();
        for (int i = 0; i < pts.Count; i++)
        {
            var (a, o) = pts[i];
            // (At a corner, out along both sides' ways.)
            var prev = pts[(i + pts.Count - 1) % pts.Count].o;
            var way = (o + prev).Normalized() * (prev != o ? MathF.Sqrt(2) : 1);
            float h = (float)_g.SurveyHeight(a.X, a.Y) - 0.3f;
            var cl = Colour(a.X, a.Y, Vector3.Up, null);
            cl.A = 0;
            v.Add(new Vector3(a.X, h, a.Y)); v.Add(new Vector3(a.X + way.X * reach, h, a.Y + way.Y * reach));
            col.Add(cl); col.Add(cl); nor.Add(Vector3.Up); nor.Add(Vector3.Up);
            int j = (i + 1) % pts.Count;
            int a0 = 2 * i, a1 = 2 * i + 1, b0 = 2 * j, b1 = 2 * j + 1;
            idx.AddRange(new[] { a0, a1, b0, a1, b1, b0 });
        }
        return Commit(v, nor, col, idx);
    }

    /// <summary>The place's photo layers as one texture array, null if it has none: 0..5 its six pictures
    /// (data/places/id/tex: track-0..2, verge-0..2, the web game's public/tracks and public/verges), each
    /// with its height picture (-h) in alpha, and 6 the shared rock picture (data/textures/rock-face, a
    /// grey detail of mean 128 multiplying the ground's own rock colour).</summary>
    static Texture2DArray Layers(string id)
    {
        var images = new Godot.Collections.Array<Image>();
        Image Read(string path)
        {
            if (!ResourceLoader.Exists(path)) return null;
            var img = GD.Load<Texture2D>(path).GetImage();
            if (img.IsCompressed()) img.Decompress();
            return img;
        }
        var names = new[] { $"places/{id}/tex/track-0", $"places/{id}/tex/track-1", $"places/{id}/tex/track-2",
            $"places/{id}/tex/verge-0", $"places/{id}/tex/verge-1", $"places/{id}/tex/verge-2", "textures/rock-face" };
        foreach (var name in names)
        {
            var img = Read($"res://data/{name}.jpg");
            if (img == null) return null;
            img.Convert(Image.Format.Rgba8);
            int w = images.Count > 0 ? images[0].GetWidth() : img.GetWidth(), h = images.Count > 0 ? images[0].GetHeight() : img.GetHeight();
            if (img.GetSize() != new Vector2I(w, h)) img.Resize(w, h);
            // Its heights in alpha (mid grey where it has none).
            var hi = Read($"res://data/{name}-h.jpg");
            if (hi != null) { hi.Convert(Image.Format.L8); if (hi.GetSize() != img.GetSize()) hi.Resize(w, h); }
            var px = img.GetData();
            var hp = hi?.GetData();
            for (int i = 0; i < w * h; i++) px[i * 4 + 3] = hp != null ? hp[i] : (byte)128;
            img = Image.CreateFromData(w, h, false, Image.Format.Rgba8, px);
            img.GenerateMipmaps();
            images.Add(img);
        }
        var t = new Texture2DArray();
        t.CreateFromImages(images);
        return t;
    }

    /// <summary>Pass 1: the land class picture, one texel per point of the web game's softness grid (R
    /// gravel, G a track's earth, B concrete, A softness), and the numbers the ground's shader draws it by
    /// (data/stage1.json, laid over by the device's detail level, data/detail.json).</summary>
    void Land(Settings s)
    {
        int nx = _g.SoftNx, nz = _g.SoftNz;
        var surf = _g.SurfaceGrid; var soft = _g.SoftGrid;
        var px = new byte[nx * nz * 4];
        for (int i = 0; i < nx * nz; i++)
        {
            int k = surf[i];
            px[i * 4] = k == 1 ? (byte)255 : (byte)0;
            px[i * 4 + 1] = k == 3 ? (byte)255 : (byte)0;
            px[i * 4 + 2] = k == 2 ? (byte)255 : (byte)0;
            px[i * 4 + 3] = soft[i];
        }
        var tex = ImageTexture.CreateFromImage(Image.CreateFromData(nx, nz, false, Image.Format.Rgba8, px));
        float cell = (float)_g.SoftCell;
        void P(string k, Variant v) { _mat.SetShaderParameter(k, v); }
        P("per_pixel", 1.0f);
        P("land_class", tex);
        P("land_at", new Vector4((float)(-_g.HalfX - _g.ox), (float)(-_g.HalfZ - _g.oz), cell, cell));
        P("land_size", new Vector2(nx, nz));
        P("gravel_colour", new Vector3(_gravel.R, _gravel.G, _gravel.B) * _ground);
        P("earth_colour", new Vector3(_earth.R, _earth.G, _earth.B) * _ground);
        P("bog_colour", new Vector3(_bog.R, _bog.G, _bog.B) * _ground);
        P("concrete_colour", new Vector3(_concrete.R, _concrete.G, _concrete.B) * _ground);
        P("mud_soft", new Vector2(_mudFrom, _mudFull));
        P("hill_soft", new Vector2(_hillFrom, _hillFull));
        P("rock_slope", new Vector2(_rockFrom, _rockFull));
        P("edge_rag", s.F("groundEdgeRag", 0.6f));
        P("edge_height", s.F("groundEdgeHeight", 0.6f));
        P("bump", s.F("groundBump", 1));
        P("bump_far", s.F("groundBumpFar", 40));
        P("rock_detail", s.F("groundRock", 1));
        P("rock_far", s.F("groundRockFar", 200));
        P("verge_far", s.F("groundVergeFar", 110));
    }

    /// <summary>Pass 2: the place's baked sky light (tools/bake/light.py) as a picture over its height
    /// grid, with each tree's shade laid in (a dark foot, deepening where trees stand close), for the
    /// ground's shader (place_light).</summary>
    void Light(Settings s)
    {
        if (_p.Light == null || _p.Light.Length != _g.Nx * _g.Nz) return;
        int nx = _g.Nx, nz = _g.Nz;
        var px = (byte[])_p.Light.Clone();
        float cell = (float)_g.Cell, foot = TreeField.Wanted(_p.Id, s) ? s.F("treeGroundShade", 0.12f) : s.F("groundTreeShade", 0.12f), deepest = s.F("groundTreeShadeMost", 0.45f);
        if (foot > 0)
        {
            var shade = new float[nx * nz];
            var t = _p.Trees;
            for (int i = 0; i < t.Length; i += 5)
            {
                // (The trees are in the scene's frame; the grid's point (0, 0) is at -half - o.)
                float fc = (float)((t[i] + _g.ox + _g.HalfX) / cell), fr = (float)((t[i + 1] + _g.oz + _g.HalfZ) / cell);
                int c = (int)MathF.Floor(fc), r = (int)MathF.Floor(fr);
                float u = fc - c, v = fr - r;
                for (int k = 0; k < 4; k++)
                {
                    int cc = c + (k & 1), rr = r + (k >> 1);
                    if (cc < 0 || rr < 0 || cc >= nx || rr >= nz) continue;
                    shade[rr * nx + cc] += foot * ((k & 1) == 1 ? u : 1 - u) * ((k >> 1) == 1 ? v : 1 - v) * MathF.Min(1, 25 / (cell * cell));
                }
            }
            for (int i = 0; i < px.Length; i++) px[i] = (byte)(px[i] * (1 - MathF.Min(deepest, shade[i])));
        }
        var img = Image.CreateFromData(nx, nz, false, Image.Format.L8, px);
        img.GenerateMipmaps();
        void P(string k, Variant val) { _mat.SetShaderParameter(k, val); }
        P("light_map", ImageTexture.CreateFromImage(img));
        P("has_light", 1.0f);
        P("light_at", new Vector4((float)(-_g.HalfX - _g.ox), (float)(-_g.HalfZ - _g.oz), cell, cell));
        P("light_size", new Vector2(nx, nz));
        P("light_amount", s.F("groundLight", 1));
        P("light_open", s.F("groundLightOpen", 0.92f));
    }

    bool HasFine() => _p.Meta.GetProperty("fine").ValueKind == JsonValueKind.Object;

    public override void Update(Vector3 eye) => Update(eye, 6);

    /// <summary>Squares in the ring shown at their spacing for their distance; at most `budget` made this frame (nearest first).</summary>
    void Update(Vector3 eye, int budget)
    {
        int c0 = Math.Max(0, (int)MathF.Floor((eye.X - _ring - _x0) / _tileM)), c1 = Math.Min(_tx - 1, (int)MathF.Floor((eye.X + _ring - _x0) / _tileM));
        int r0 = Math.Max(0, (int)MathF.Floor((eye.Z - _ring - _z0) / _tileM)), r1 = Math.Min(_tz - 1, (int)MathF.Floor((eye.Z + _ring - _z0) / _tileM));
        var want = new List<(float d, int c, int r, int lvl)>();
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                float x = _x0 + c * _tileM, z = _z0 + r * _tileM;
                float dx = Math.Max(0, Math.Max(x - eye.X, eye.X - (x + _tileM)));
                float dz = Math.Max(0, Math.Max(z - eye.Z, eye.Z - (z + _tileM)));
                want.Add((MathF.Sqrt(dx * dx + dz * dz), c, r, 0));
            }
        want.Sort((a, b) => a.d.CompareTo(b.d));
        var keepNow = new HashSet<(int, int)>();
        bool complete = true;
        foreach (var (d, c, r, _) in want)
        {
            keepNow.Add((c, r));
            int lvl = Level(c, r, d);
            var key = (c, r, lvl);
            if (!_cache.TryGetValue(key, out var mesh))
            {
                if (budget-- <= 0) { complete = complete && _shown.ContainsKey((c, r)); continue; }
                mesh = TileMesh(c, r, lvl);
                _cache[key] = mesh;
                _age.AddLast(key);
            }
            if (!_shown.TryGetValue((c, r), out var inst))
            {
                inst = _pool.Count > 0 ? _pool.Pop() : NewInstance();
                inst.Visible = true;
                _shown[(c, r)] = inst;
            }
            if (inst.Mesh != mesh) inst.Mesh = mesh;
        }
        var gone = new List<(int, int)>();
        foreach (var k in _shown.Keys) if (!keepNow.Contains(k)) gone.Add(k);
        foreach (var k in gone) { var i = _shown[k]; i.Visible = false; i.Mesh = null; _pool.Push(i); _shown.Remove(k); }
        // The far blocks drop their points under the ring once all its squares are there.
        if (complete)
        {
            var hole = new Vector4(_x0 + c0 * _tileM, _z0 + r0 * _tileM, _x0 + (c1 + 1) * _tileM, _z0 + (r1 + 1) * _tileM);
            if (hole != _holeNow) { _holeNow = hole; _farMat.SetShaderParameter("hole", hole); }
        }
        // Forget the squares not shown for longest past `placeKeep`.
        for (int tries = _age.Count; _cache.Count > _keep && tries > 0; tries--)
        {
            var old = _age.First.Value;
            _age.RemoveFirst();
            if (_shown.TryGetValue((old.Item1, old.Item2), out var i) && i.Mesh == _cache[old]) { _age.AddLast(old); continue; }
            _cache.Remove(old);
        }
    }

    MeshInstance3D NewInstance()
    {
        var i = new MeshInstance3D { MaterialOverride = Near, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        // (--nonear, scripts/Diag.cs: the near squares made but drawn by no camera.)
        if (Diag.NoNear) i.Layers = 0;
        AddChild(i);
        return i;
    }

    /// <summary>The finest spacing a square (in squares, not tiles) holds: its fine points, else the grid's.</summary>
    float BaseStep(int sc, int sr) => _g.FineTile(sc * _T, sr * _T) != null ? (float)_g.FineCell : (float)_g.Cell;

    static ArrayMesh Commit(List<Vector3> v, List<Vector3> n, List<Color> c, List<int> idx, List<Vector2> uv)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = n.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = c.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }

    /// <summary>The level for a tile at distance d: an index into the spacings the distance wants (1, 2, 4, 8, 16 m...).</summary>
    int Level(int c, int r, float d)
    {
        int idx = 0;
        while (idx < _lod.Length && d > _lod[idx]) idx++;
        return idx;
    }

    /// <summary>A drawn tile: its squares, each on its own points thinned to the spacing its level wants (in whole doublings of its own finest), each with its skirt.</summary>
    Mesh TileMesh(int tc, int tr, int lvl)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var col = new List<Color>();
        var idx = new List<int>();
        _uv = new List<Vector2>();
        float want = 1 << lvl;
        for (int j = 0; j < _G; j++)
            for (int i = 0; i < _G; i++)
            {
                int sc = tc * _G + i, sr = tr * _G + j;
                if (sc * _T >= _g.Nx - 1 || sr * _T >= _g.Nz - 1) continue;
                float b = BaseStep(sc, sr);
                int pts = (int)Math.Round(_sqM / b);
                int k = 0;
                while (b * (1 << (k + 1)) <= want + 0.01f && pts % (1 << (k + 1)) == 0) k++;
                Square(v, n, col, idx, _x0 + sc * _sqM, _z0 + sr * _sqM, b * (1 << k));
            }
        var m = Commit(v, n, col, idx, _uv);
        _uv = null;
        return m;
    }

    void Square(List<Vector3> v, List<Vector3> n, List<Color> col, List<int> idx, float x0, float z0, float step)
    {
        int cells = (int)Math.Round(_sqM / step);
        int side = cells + 1;
        int b0 = v.Count;
        var segs = step <= 2 ? PathsNear(x0, z0, _sqM) : null;
        var hs = new float[(side + 2) * (side + 2)];
        for (int r = -1; r <= side; r++)
            for (int c = -1; c <= side; c++)
                hs[(r + 1) * (side + 2) + c + 1] = (float)_g.SurveyHeight(x0 + c * step, z0 + r * step);
        float H(int c, int r) => hs[(r + 1) * (side + 2) + c + 1];
        for (int r = 0; r < side; r++)
            for (int c = 0; c < side; c++)
            {
                float x = x0 + c * step, z = z0 + r * step;
                var nn = new Vector3(H(c - 1, r) - H(c + 1, r), 2 * step, H(c, r - 1) - H(c, r + 1)).Normalized();
                v.Add(new Vector3(x, H(c, r), z));
                n.Add(nn);
                col.Add(Colour(x, z, nn, segs));
                _uv.Add(_lastUv);
            }
        Grid(idx, side, b0);
        float drop = 1.0f + step * 0.6f;
        int b = v.Count;
        Skirt(v, n, col, idx, Edge(side, i => b0 + i));
        Skirt(v, n, col, idx, Edge(side, i => b0 + (side - 1) * side + i));
        Skirt(v, n, col, idx, Edge(side, i => b0 + i * side));
        Skirt(v, n, col, idx, Edge(side, i => b0 + i * side + side - 1));
        for (int k = b; k < v.Count; k++) v[k] -= new Vector3(0, drop, 0);
    }

    /// <summary>A far block: grid points (c0, r0) to (c1, r1), every k-th.</summary>
    Mesh Block(int c0, int r0, int c1, int r1, int k)
    {
        c1 = Math.Min(c1, _g.Nx - 1); r1 = Math.Min(r1, _g.Nz - 1);
        int w = (c1 - c0 + k - 1) / k + 1, h = (r1 - r0 + k - 1) / k + 1;
        var v = new List<Vector3>(w * h);
        var n = new List<Vector3>(w * h);
        var col = new List<Color>(w * h);
        var idx = new List<int>((w - 1) * (h - 1) * 6);
        float step = (float)(_g.Cell * k);
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                int gc = Math.Min(c0 + c * k, c1), gr = Math.Min(r0 + r * k, r1);
                float x = _x0 + gc * (float)_g.Cell, z = _z0 + gr * (float)_g.Cell;
                float hx = _g.GridHeight(gc - k, gr) - _g.GridHeight(gc + k, gr);
                float hz = _g.GridHeight(gc, gr - k) - _g.GridHeight(gc, gr + k);
                var nn = new Vector3(hx, 2 * step, hz).Normalized();
                v.Add(new Vector3(x, _g.GridHeight(gc, gr), z));
                n.Add(nn);
                col.Add(Colour(x, z, nn, null));
            }
        for (int r = 0; r < h - 1; r++)
            for (int c = 0; c < w - 1; c++)
            {
                int a = r * w + c;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + w);
                idx.Add(a + 1); idx.Add(a + w + 1); idx.Add(a + w);
            }
        return Commit(v, n, col, idx);
    }

    static void Grid(List<int> idx, int side, int b)
    {
        int cells = side - 1;
        for (int r = 0; r < cells; r++)
            for (int c = 0; c < cells; c++)
            {
                // Split on the diagonal from (+x, -z) to (-x, +z), as the place's own triangles.
                int a = b + r * side + c;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + side);
                idx.Add(a + 1); idx.Add(a + side + 1); idx.Add(a + side);
            }
    }

    static int[] Edge(int n, Func<int, int> f)
    {
        var a = new int[n];
        for (int i = 0; i < n; i++) a[i] = f(i);
        return a;
    }

    void Skirt(List<Vector3> v, List<Vector3> n, List<Color> col, List<int> idx, int[] edge)
    {
        int b = v.Count;
        foreach (var e in edge) { v.Add(v[e]); n.Add(n[e]); col.Add(col[e] * 0.85f); _uv?.Add(_uv[e]); }
        for (int i = 0; i < edge.Length - 1; i++)
        {
            int a0 = edge[i], a1 = edge[i + 1], s0 = b + i, s1 = b + i + 1;
            idx.Add(a0); idx.Add(s0); idx.Add(a1);
            idx.Add(a1); idx.Add(s0); idx.Add(s1);
            idx.Add(a0); idx.Add(a1); idx.Add(s0);
            idx.Add(a1); idx.Add(s1); idx.Add(s0);
        }
    }

    // ---- colour ----

    void Colours(Settings s)
    {
        Color L(string name, Color f) => _p.C(name, f).SrgbToLinear();
        _grass = L("grass", new Color(0.4f, 0.45f, 0.3f));
        _dry = L("grassDry", _grass);
        _earth = L("soft", new Color(0.42f, 0.35f, 0.27f));
        _gravel = L("gravel", new Color(0.6f, 0.58f, 0.52f));
        _concrete = L("concrete", _gravel);
        _bog = L("bog", new Color(0.25f, 0.22f, 0.18f));
        _rock = L("rock", new Color(0.6f, 0.6f, 0.58f));
        // (Pale made ground and bare rock read too bright under this lighting: toned down.)
        float pale = s.F("placePaleShade", 0.72f);
        _gravel *= pale; _concrete *= pale; _rock *= pale;
        _worn = _earth.Lerp(_gravel, 0.35f);
        _forestFloor = L("forestFloor", new Color(0.2f, 0.2f, 0.12f));
        _forestFar = L("forestFar", new Color(0.1f, 0.14f, 0.08f));
        var col = _p.Meta.GetProperty("colours");
        float F(string k, float f) => col.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.Number ? (float)e.GetDouble() : f;
        _rockFrom = F("rockFrom", 0.2f); _rockFull = F("rockFull", 0.4f);
        _mudFrom = F("mudFrom", 0.14f); _mudFull = F("mudFull", 0.5f);
        _softHalf = (float)_p.Meta.GetProperty("softCell").GetDouble() * 0.5f;
        _sc = _p.Meta.GetProperty("softCell").GetDouble();
        _edgeFrom = s.F("placeEdgeFrom", 0.3f); _edgeTo = s.F("placeEdgeTo", 0.6f);
        _hillFrom = F("hillMudFrom", 0.56f); _hillFull = F("hillMudFull", 0.9f);
    }

    void Cover()
    {
        var cv = _p.Meta.GetProperty("cover");
        _cc = (float)cv.GetProperty("cell").GetDouble();
        float full = (float)cv.GetProperty("full").GetDouble();
        float sx = (float)(_g.HalfX * 2), sz = (float)(_g.HalfZ * 2);
        _cnx = (int)Math.Ceiling(sx / _cc) + 1; _cnz = (int)Math.Ceiling(sz / _cc) + 1;
        _cover = new float[_cnx * _cnz];
        var t = _p.Trees;
        for (int i = 0; i < t.Length; i += 5)
        {
            int c = (int)MathF.Floor((float)(t[i] + _g.ox + sx / 2) / _cc), r = (int)MathF.Floor((float)(t[i + 1] + _g.oz + sz / 2) / _cc);
            if (c >= 0 && r >= 0 && c < _cnx && r < _cnz) _cover[r * _cnx + c]++;
        }
        for (int i = 0; i < _cover.Length; i++) _cover[i] = Math.Min(1, _cover[i] / full);
    }

    /// <summary>The share of the ground under trees at a point of the scene (web: coverAt).</summary>
    float CoverAt(float x, float z)
    {
        float fc = Math.Clamp((float)(x + _g.ox + _g.HalfX) / _cc - 0.5f, 0, _cnx - 1.0001f);
        float fr = Math.Clamp((float)(z + _g.oz + _g.HalfZ) / _cc - 0.5f, 0, _cnz - 1.0001f);
        int c = (int)fc, r = (int)fr;
        float u = fc - c, v = fr - r;
        int i = r * _cnx + c, c1 = Math.Min(c + 1, _cnx - 1) - c, r1 = (Math.Min(r + 1, _cnz - 1) - r) * _cnx;
        return (_cover[i] * (1 - u) + _cover[i + c1] * u) * (1 - v) + (_cover[i + r1] * (1 - u) + _cover[i + r1 + c1] * u) * v;
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>The ground's colour (linear) at a point of the scene, its up being `n`.</summary>
    Color Colour(float x, float z, Vector3 n, List<Vector4> segs, bool ways = false)
    {
        ways |= !_perPixel;
        double wx = x + _g.ox, wz = z + _g.oz;
        // The surface on the softness grid: each kind's share blended between its four nearest points,
        // then sharpened, so a track one grid square wide is a band with a clean edge, not a row of blobs.
        float gravel = 0, concrete = 0, earth = 0;
        double fc = (wx + _g.HalfX) / _sc, fr = (wz + _g.HalfZ) / _sc;
        int c0 = (int)Math.Floor(fc), r0 = (int)Math.Floor(fr);
        float u = (float)(fc - c0), v = (float)(fr - r0);
        for (int k = 0; k < 4; k++)
        {
            int dc = k & 1, dr = k >> 1;
            float w = (dc == 0 ? 1 - u : u) * (dr == 0 ? 1 - v : v);
            int s = _g.WebSurface((c0 + dc) * _sc - _g.HalfX, (r0 + dr) * _sc - _g.HalfZ);
            if (s == 1) gravel += w; else if (s == 2) concrete += w; else if (s == 3) earth += w;
        }
        gravel = Smooth(_edgeFrom, _edgeTo, gravel); concrete = Smooth(_edgeFrom, _edgeTo, concrete); earth = Smooth(_edgeFrom, _edgeTo, earth);
        // (Drawn per pixel, the made ground is the shader's, from the land class picture: the mesh holds the hill.)
        if (!ways) gravel = concrete = earth = 0;
        float soft = (float)_g.WebSoftness(wx, wz);
        Color c = _g.WebPlants(wx, wz) ? _grass : _dry;
        // Wet ground: a track's earth goes to mud early, the open hill only when truly wet (the web's bareSoft off).
        c = c.Lerp(_bog, Smooth(_hillFrom, _hillFull, soft) * 0.8f);
        var mud = _earth.Lerp(_bog, Smooth(_mudFrom, _mudFull, soft));
        c = c.Lerp(mud, earth).Lerp(_gravel, gravel).Lerp(_concrete, concrete);
        // Steep ground is bare rock.
        c = c.Lerp(_rock, Smooth(_rockFrom, _rockFull, 1 - n.Y));
        if (segs != null)
        {
            float d = PathDistance(x, z, segs);
            if (d < PathHalf * 1.6f) c = c.Lerp(_worn, 0.75f * Smooth(PathHalf * 1.6f, PathHalf * 0.6f, d));
        }
        // Under trees, the forest's litter (a made track keeps its own colour); the share under trees goes in alpha for the shader's far forest.
        float cover = CoverAt(x, z);
        c = c.Lerp(_forestFloor, cover * 0.75f * (1 - Math.Max(gravel, Math.Max(concrete, earth))));
        // For the photo layers (shaders/place_ground.gdshader): how much here is made track (gravel or a
        // track's earth, not concrete), and how much is the hill's own cover (not track, rock or mud).
        float rockShare = Smooth(_rockFrom, _rockFull, 1 - n.Y);
        float way = Math.Max(gravel, earth) * (1 - rockShare);
        _lastUv = new Vector2(way, (1 - Math.Max(way, concrete)) * (1 - rockShare) * (1 - Smooth(_hillFrom, _hillFull, soft) * 0.8f));
        c *= _ground;
        c.A = cover;
        return c;
    }

    public override Vector3 CoverAt(int c, int r)
    {
        var k = ColourAt(c, r);
        return new Vector3(_lastUv.X, _lastUv.Y, k.A);
    }

    public override void SetPit(Vector4 at, Vector4 rect)
    {
        base.SetPit(at, rect);
        _farMat?.SetShaderParameter("pit_at", at);
        _farMat?.SetShaderParameter("pit_rect", rect);
    }

    public override void ShareLayers(ShaderMaterial m)
    {
        foreach (var k in new[] { "layers", "has_layers", "tex_shade", "light_map", "has_light", "light_at", "light_size", "light_amount", "light_open" }) m.SetShaderParameter(k, _mat.GetShaderParameter(k));
        m.SetShaderParameter("dry_specular", 0.0f);
    }

    /// <summary>The near square's colour at its 1 m point (c, r) (scripts/DeformPatch.cs reads it).</summary>
    public override Color ColourAt(int c, int r)
    {
        float x = -512 + c, z = -512 + r;
        float hx = (float)(_g.SurveyHeight(x - 1, z) - _g.SurveyHeight(x + 1, z)), hz = (float)(_g.SurveyHeight(x, z - 1) - _g.SurveyHeight(x, z + 1));
        return Colour(x, z, new Vector3(hx, 2, hz).Normalized(), PathsNear(x - 2, z - 2, 4), true);
    }

    // ---- footpaths ----

    void IndexPaths()
    {
        foreach (var line in _p.Meta.GetProperty("footpaths").EnumerateArray())
        {
            Vector2? prev = null;
            foreach (var q in line.EnumerateArray())
            {
                var pt = new Vector2((float)q[0].GetDouble() - _p.Ox, (float)q[1].GetDouble() - _p.Oz);
                if (prev is Vector2 a)
                {
                    var seg = new Vector4(a.X, a.Y, pt.X, pt.Y);
                    int cx0 = (int)MathF.Floor((MathF.Min(a.X, pt.X) - 2) / PathCell), cx1 = (int)MathF.Floor((MathF.Max(a.X, pt.X) + 2) / PathCell);
                    int cz0 = (int)MathF.Floor((MathF.Min(a.Y, pt.Y) - 2) / PathCell), cz1 = (int)MathF.Floor((MathF.Max(a.Y, pt.Y) + 2) / PathCell);
                    for (int cz = cz0; cz <= cz1; cz++)
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            if (!_paths.TryGetValue((cx, cz), out var l)) _paths[(cx, cz)] = l = new List<Vector4>();
                            l.Add(seg);
                        }
                }
                prev = pt;
            }
        }
    }

    List<Vector4> PathsNear(float x0, float z0, float size)
    {
        List<Vector4> o = null;
        for (int cz = (int)MathF.Floor(z0 / PathCell); cz <= (int)MathF.Floor((z0 + size) / PathCell); cz++)
            for (int cx = (int)MathF.Floor(x0 / PathCell); cx <= (int)MathF.Floor((x0 + size) / PathCell); cx++)
                if (_paths.TryGetValue((cx, cz), out var l)) (o ??= new List<Vector4>()).AddRange(l);
        return o;
    }

    static float PathDistance(float x, float z, List<Vector4> segs)
    {
        float best = 1e9f;
        var p = new Vector2(x, z);
        foreach (var s in segs)
        {
            var a = new Vector2(s.X, s.Y);
            var ab = new Vector2(s.Z, s.W) - a;
            float t = ab.LengthSquared() > 1e-6f ? Math.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0, 1) : 0;
            best = MathF.Min(best, (a + ab * t - p).Length());
        }
        return best;
    }
}
