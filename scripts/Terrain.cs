using System;
using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// The ground. The near square (1 km on a 1 m grid) is cut into tiles that each choose a grid
/// of 1, 2, 4 or 8 m by their distance from the eye; a skirt hangs from every tile's edge so the
/// cracks between different grids do not show. The far square (4 km on 8 m, drawn every 16 m)
/// lies under the near one, dropped where they overlap. Colour is per vertex (surface, slope,
/// wetness) times one tiling detail picture: two texture reads, cheap on the Quest.
/// </summary>
public partial class Terrain : Node3D
{
    static readonly int[] Steps = { 1, 2, 4, 8 };

    Chunk _c;
    float[] _lod;
    int _tile, _tiles;
    protected ShaderMaterial _mat;
    MeshInstance3D[] _inst;
    Mesh[,] _cache;
    int[] _level;

    /// <summary>The tiling picture of stones and tufts (the deforming patch wears it too).</summary>
    public Texture2D Detail { get; protected set; }

    public static Color Grass = new(0.30f, 0.33f, 0.19f);
    public static Color Track = new(0.47f, 0.40f, 0.30f);
    public static Color Rock = new(0.46f, 0.44f, 0.41f);

    public virtual void Build(Chunk c, Settings s)
    {
        _c = c;
        _lod = s.Floats("lodDistances");
        _tile = s.I("terrainTile", 128);
        _tiles = (int)(c.NearSize / _tile);
        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/ground.gdshader") };
        Detail = DetailTexture();
        _mat.SetShaderParameter("detail", Detail);

        _inst = new MeshInstance3D[_tiles * _tiles];
        _cache = new Mesh[_tiles * _tiles, Steps.Length];
        _level = new int[_tiles * _tiles];
        for (int i = 0; i < _inst.Length; i++)
        {
            _level[i] = -1;
            _inst[i] = new MeshInstance3D { MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_inst[i]);
        }
        var far = new MeshInstance3D { Mesh = FarMesh(2), MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "Far" };
        AddChild(far);
        Update(Vector3.Zero);
    }

    /// <summary>Each tile picks its grid by its nearest point's distance from the eye (on the level).</summary>
    public virtual void Update(Vector3 eye)
    {
        float half = _c.NearSize / 2;
        for (int r = 0; r < _tiles; r++)
            for (int col = 0; col < _tiles; col++)
            {
                int i = r * _tiles + col;
                float x0 = -half + col * _tile, z0 = -half + r * _tile;
                float dx = Math.Max(0, Math.Max(x0 - eye.X, eye.X - (x0 + _tile)));
                float dz = Math.Max(0, Math.Max(z0 - eye.Z, eye.Z - (z0 + _tile)));
                float d = MathF.Sqrt(dx * dx + dz * dz);
                int lvl = 0;
                while (lvl < _lod.Length && d > _lod[lvl]) lvl++;
                if (lvl == _level[i]) continue;
                _level[i] = lvl;
                _cache[i, lvl] ??= TileMesh(col, r, Steps[lvl]);
                _inst[i].Mesh = _cache[i, lvl];
            }
    }

    Mesh TileMesh(int tc, int tr, int step)
    {
        int cells = _tile / step;
        int side = cells + 1;
        var verts = new List<Vector3>(side * side + 4 * side);
        var norms = new List<Vector3>(verts.Capacity);
        var cols = new List<Color>(verts.Capacity);
        var idx = new List<int>(cells * cells * 6 + 4 * cells * 6);
        float half = _c.NearSize / 2;
        int c0 = tc * _tile, r0 = tr * _tile;
        for (int r = 0; r < side; r++)
            for (int c = 0; c < side; c++)
            {
                int gc = c0 + c * step, gr = r0 + r * step;
                verts.Add(new Vector3(-half + gc * _c.NearStep, _c.NearAt(gc, gr), -half + gr * _c.NearStep));
                var n = NearNormal(gc, gr, step);
                norms.Add(n);
                cols.Add(NearColour(gc, gr, n));
            }
        for (int r = 0; r < cells; r++)
            for (int c = 0; c < cells; c++)
            {
                int a = r * side + c;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + side);
                idx.Add(a + 1); idx.Add(a + side + 1); idx.Add(a + side);
            }
        // Skirts: each edge's points again, dropped, joined to the edge as a wall facing out.
        float drop = 1.0f + step * 0.6f;
        AddSkirt(verts, norms, cols, idx, side, Enumerable(side, i => i), true);                       // north edge
        AddSkirt(verts, norms, cols, idx, side, Enumerable(side, i => (side - 1) * side + i), false);  // south
        AddSkirt(verts, norms, cols, idx, side, Enumerable(side, i => i * side), false);               // west
        AddSkirt(verts, norms, cols, idx, side, Enumerable(side, i => i * side + side - 1), true);     // east
        for (int k = side * side; k < verts.Count; k++) verts[k] = verts[k] - new Vector3(0, drop, 0);

        return Commit(verts, norms, cols, idx);
    }

    static int[] Enumerable(int n, Func<int, int> f)
    {
        var a = new int[n];
        for (int i = 0; i < n; i++) a[i] = f(i);
        return a;
    }

    /// <summary>A wall hanging from an edge's points. Both windings are added so it shows from either side (skirts are few triangles).</summary>
    static void AddSkirt(List<Vector3> v, List<Vector3> n, List<Color> col, List<int> idx, int side, int[] edge, bool flip)
    {
        int b = v.Count;
        foreach (var e in edge) { v.Add(v[e]); n.Add(n[e]); col.Add(col[e] * 0.85f); }
        for (int i = 0; i < edge.Length - 1; i++)
        {
            int a0 = edge[i], a1 = edge[i + 1], s0 = b + i, s1 = b + i + 1;
            idx.Add(a0); idx.Add(s0); idx.Add(a1);
            idx.Add(a1); idx.Add(s0); idx.Add(s1);
            idx.Add(a0); idx.Add(a1); idx.Add(s0);
            idx.Add(a1); idx.Add(s1); idx.Add(s0);
        }
    }

    Vector3 NearNormal(int c, int r, int step)
    {
        float hx = _c.NearAt(c + step, r) - _c.NearAt(c - step, r);
        float hz = _c.NearAt(c, r + step) - _c.NearAt(c, r - step);
        return new Vector3(-hx, 2 * step * _c.NearStep, -hz).Normalized();
    }

    /// <summary>
    /// Where the finely drawn ground round the truck lies (scripts/DeformPatch.cs): the ground's own
    /// points strictly inside this square (x0, z0, x1, z1, world m) are dropped out of sight under it.
    /// </summary>
    /// <summary>The barn's pit's mouth cut out of the ground's drawing (shaders: pit_at, pit_rect).</summary>
    public virtual void SetPit(Vector4 at, Vector4 rect) { _mat?.SetShaderParameter("pit_at", at); _mat?.SetShaderParameter("pit_rect", rect); }

    public void SetHole(float x0, float z0, float x1, float z1) => _mat.SetShaderParameter("hole", new Vector4(x0, z0, x1, z1));

    /// <summary>The ground's colour at a point of its 1 m grid (linear), as its vertices carry it.</summary>
    public virtual Color ColourAt(int c, int r) => NearColour(c, r, NearNormal(c, r, 1));

    /// <summary>A whole place's photo layers at the near square's 1 m point (c, r): its share of track, of the hill's own cover, and tree cover (scripts/PlaceTerrain.cs). None here.</summary>
    public virtual Vector3 CoverAt(int c, int r) => Vector3.Zero;

    /// <summary>Hands the ground's photo layers to another material that includes shaders/place_layers.gdshaderinc (the fine patch). None here.</summary>
    public virtual void ShareLayers(ShaderMaterial m) { }

    Color NearColour(int c, int r, Vector3 n)
    {
        // The map's surface is on the web game's 5 m grid; averaged over 5 m here so a track's
        // edge is a blend, not a staircase of squares.
        float track = 0, gravel = 0, soft = 0;
        for (int dr = -2; dr <= 2; dr++)
            for (int dc = -2; dc <= 2; dc++)
            {
                int cc = Math.Clamp(c + dc, 0, _c.NearN - 1), rr = Math.Clamp(r + dr, 0, _c.NearN - 1);
                int i = (rr * _c.NearN + cc) * 2;
                soft += _c.Ground[i];
                int surface = _c.Ground[i + 1];
                if (surface == 1) track++;
                else if (surface == 2) gravel++;
            }
        track /= 25f; gravel /= 25f; soft /= 25f * 255f;
        Color baseC = Grass.Lerp(Track, track).Lerp(Rock, gravel);
        // Steep ground is bare rock whatever the map says (granite on the Rubicon).
        float rock = Mathf.Clamp((0.86f - n.Y) / 0.12f, 0, 1);
        baseC = baseC.Lerp(Rock, rock);
        // Soft ground reads darker (wet). (Colours here are written as on screen, sRGB; the shader wants them linear.)
        return baseC.Darkened(soft * 0.35f).SrgbToLinear();
    }

    Mesh FarMesh(int stride)
    {
        int n = (_c.FarN - 1) / stride + 1;
        float half = _c.FarSize / 2, nh = _c.NearSize / 2;
        float step = _c.FarStep * stride;
        var verts = new List<Vector3>(n * n);
        var norms = new List<Vector3>(n * n);
        var cols = new List<Color>(n * n);
        var idx = new List<int>((n - 1) * (n - 1) * 6);
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int gc = c * stride, gr = r * stride;
                float x = -half + gc * _c.FarStep, z = -half + gr * _c.FarStep;
                float y = _c.FarAt(gc, gr);
                // Under the near square it lies a few metres down, out of sight.
                if (Math.Abs(x) < nh - step && Math.Abs(z) < nh - step) y -= 4;
                float hx = _c.FarAt(gc + stride, gr) - _c.FarAt(gc - stride, gr);
                float hz = _c.FarAt(gc, gr + stride) - _c.FarAt(gc, gr - stride);
                var nn = new Vector3(-hx, 2 * step, -hz).Normalized();
                verts.Add(new Vector3(x, y, z));
                norms.Add(nn);
                cols.Add(Grass.Lerp(Rock, Mathf.Clamp((0.86f - nn.Y) / 0.12f, 0, 1)).SrgbToLinear());
            }
        for (int r = 0; r < n - 1; r++)
            for (int c = 0; c < n - 1; c++)
            {
                int a = r * n + c;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + n);
                idx.Add(a + 1); idx.Add(a + n + 1); idx.Add(a + n);
            }
        return Commit(verts, norms, cols, idx);
    }

    protected static ArrayMesh Commit(List<Vector3> v, List<Vector3> n, List<Color> c, List<int> idx)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = n.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = c.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }

    /// <summary>A grey picture of small stones and tufts, made once (seamless), tiled over the ground.</summary>
    protected static Texture2D DetailTexture() => new NoiseTexture2D
    {
        Width = 256,
        Height = 256,
        Seamless = true,
        GenerateMipmaps = true,
        Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular, Frequency = 0.05f, Seed = 7, FractalOctaves = 3 },
    };
}
