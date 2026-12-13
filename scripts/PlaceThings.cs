using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace DeadIron;

/// <summary>
/// What stands on a whole place (scripts/Place.cs), each drawn cheaply for the Quest:
///
/// - TREES: the web game's own shapes for each kind of tree (its view/treeField.ts 'simple' and
///   'far' shapes, exported with the place), each tree's kind, turn and height as the web game picks
///   them (a hash of where it stands). One MultiMesh per kind per square of `placeTreeCell` m: the
///   simple shape within `placeTreeNear` m, the far one out to `treeRange`.
/// - WATER: the place's lakes (flat at their level), rivers and burns (a ribbon at their surface),
///   the sea where it has one. One mesh.
/// - BUILDINGS: the villages, huts, ruins, cairns, adits and masts from OpenStreetMap, shaped as the
///   web game's view/sceneryView.ts shapes them (flat roofs where the country builds them), and the
///   barn. Merged into one mesh per square of 512 m.
/// - ROCK GARDENS: the boulders and slabs of the web game's sim/boulders.ts (Big Sluice), the
///   place's own rocks. Drawn only: the truck does not meet them yet.
/// - FALLEN TREES: the logs a game deals across the route (the web game's sim/logs.ts, as game
///   number 1 deals them). Drawn only: not yet solid, not yet sawn.
/// </summary>
public static class PlaceThings
{
    public static void Build(Node3D parent, Place p, Settings s)
    {
        Trees(parent, p, s);
        Water(parent, p);
        Buildings(parent, p, s);
        Rocks(parent, p, s);
        Logs(parent, p, s);
    }

    static double Hash(double x, double z, double salt)
    {
        double v = Math.Sin(x * 12.9898 + z * 78.233 + salt * 37.719) * 43758.5453;
        return v - Math.Floor(v);
    }

    static StandardMaterial3D Flat(bool doubleSided = false) => new()
    {
        VertexColorUseAsAlbedo = true,
        Roughness = 0.9f,
        SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
        CullMode = doubleSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back,
    };

    // ---- trees ----

    static ArrayMesh Shape(JsonElement g, Material mat)
    {
        var pos = g.GetProperty("pos");
        int n = pos.GetArrayLength() / 3;
        var v = new Vector3[n];
        var nor = new Vector3[n];
        var col = new Color[n];
        bool hasN = g.GetProperty("nor").ValueKind == JsonValueKind.Array, hasC = g.GetProperty("col").ValueKind == JsonValueKind.Array;
        for (int i = 0; i < n; i++)
        {
            v[i] = new Vector3((float)pos[3 * i].GetDouble(), (float)pos[3 * i + 1].GetDouble(), (float)pos[3 * i + 2].GetDouble());
            if (hasN) nor[i] = new Vector3((float)g.GetProperty("nor")[3 * i].GetDouble(), (float)g.GetProperty("nor")[3 * i + 1].GetDouble(), (float)g.GetProperty("nor")[3 * i + 2].GetDouble());
            col[i] = hasC ? new Color((float)g.GetProperty("col")[3 * i].GetDouble(), (float)g.GetProperty("col")[3 * i + 1].GetDouble(), (float)g.GetProperty("col")[3 * i + 2].GetDouble()) : new Color(0.2f, 0.3f, 0.15f);
        }
        // (three.js winds the other way round from Godot: each triangle turned over.)
        for (int i = 0; i + 2 < n; i += 3) { (v[i + 1], v[i + 2]) = (v[i + 2], v[i + 1]); (nor[i + 1], nor[i + 2]) = (nor[i + 2], nor[i + 1]); (col[i + 1], col[i + 2]) = (col[i + 2], col[i + 1]); }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v;
        arrays[(int)Mesh.ArrayType.Normal] = nor;
        arrays[(int)Mesh.ArrayType.Color] = col;
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        m.SurfaceSetMaterial(0, mat);
        return m;
    }

    static void Trees(Node3D parent, Place p, Settings s)
    {
        var holder = new Node3D { Name = "Trees" };
        parent.AddChild(holder);
        var kinds = JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://data/places/{p.Id}/trees.json")).RootElement.GetProperty("kinds");
        // Trees are drawn from both sides (the web game's are: thin crowns and fronds).
        var mat = Flat(true);
        var simple = new Dictionary<int, ArrayMesh>();
        var far = new Dictionary<int, ArrayMesh>();
        int k = 0;
        foreach (var kind in kinds.EnumerateArray())
        {
            if (kind.TryGetProperty("simple", out var sg)) { simple[k] = Shape(sg, mat); far[k] = Shape(kind.GetProperty("far"), mat); }
            k++;
        }
        float cell = s.F("placeTreeCell", 384), range = s.F("treeRange", 650), near = s.F("placeTreeNear", 220);
        var cells = new Dictionary<(int, int, int), List<Transform3D>>();
        var t = p.Trees;
        for (int i = 0; i < t.Length; i += 5)
        {
            float x = t[i], z = t[i + 1], size = t[i + 2];
            int kind = (int)t[i + 4];
            double wx = x + p.Ox, wz = z + p.Oz;
            float tall = 0.9f + 0.2f * (float)Hash(wx, wz, 2);
            var basis = new Basis(Vector3.Up, (float)(Hash(wx, wz, 1) * Math.PI * 2)).Scaled(new Vector3(size, size * tall, size));
            var key = ((int)MathF.Floor(x / cell), (int)MathF.Floor(z / cell), kind);
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Transform3D>();
            list.Add(new Transform3D(basis, new Vector3(x, p.HeightAt(x, z) - 0.15f, z)));
        }
        foreach (var (key, list) in cells)
        {
            if (!simple.ContainsKey(key.Item3)) continue;
            // The squares' own distance is to their middle: the bands are widened by half a square.
            float half = cell * 0.7f;
            for (int band = 0; band < 2; band++)
            {
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = band == 0 ? simple[key.Item3] : far[key.Item3], InstanceCount = list.Count };
                for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
                holder.AddChild(new MultiMeshInstance3D
                {
                    Multimesh = mm,
                    Name = $"Trees_{key.Item3}_{key.Item1}_{key.Item2}_{band}",
                    CastShadow = band == 0 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                    VisibilityRangeBegin = band == 0 ? 0 : near + half,
                    VisibilityRangeEnd = band == 0 ? near + half : range + half,
                    VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                });
            }
        }
    }

    // ---- water ----

    static void Water(Node3D parent, Place p)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int tris = 0;
        // (A place with its water exported, data/places/<id>/water.json, has its rivers and lakes drawn
        // by scripts/Water.cs, the web game's PC look on the model's own water: only its sea here.)
        bool own = FileAccess.FileExists($"res://data/places/{p.Id}/water.json");
        if (!own)
        foreach (var lake in p.Meta.GetProperty("lakes").EnumerateArray())
        {
            float y = (float)lake.GetProperty("y").GetDouble();
            // The shore only: an island's ground stands above the water anyway.
            var ring = lake.GetProperty("rings")[0];
            var pts = new Vector2[ring.GetArrayLength()];
            int i = 0;
            foreach (var q in ring.EnumerateArray()) pts[i++] = new Vector2((float)q[0].GetDouble() - p.Ox, (float)q[1].GetDouble() - p.Oz);
            var idx = Geometry2D.TriangulatePolygon(pts);
            // (An outline that crosses itself will not triangulate: a fan from its middle instead.)
            if (idx.Length == 0 && pts.Length > 2)
            {
                var mid = Vector2.Zero;
                foreach (var q in pts) mid += q;
                mid /= pts.Length;
                var all = new Vector2[pts.Length + 1];
                Array.Copy(pts, all, pts.Length);
                all[pts.Length] = mid;
                var fan = new List<int>();
                for (int f = 0; f < pts.Length; f++) { fan.Add(pts.Length); fan.Add(f); fan.Add((f + 1) % pts.Length); }
                pts = all;
                idx = fan.ToArray();
            }
            for (int k = 0; k + 2 < idx.Length; k += 3)
            {
                var a = pts[idx[k]]; var b = pts[idx[k + 1]]; var c = pts[idx[k + 2]];
                // Face up whichever way the outline goes round.
                bool up = (b - a).Cross(c - a) > 0;
                st.SetNormal(Vector3.Up);
                st.AddVertex(new Vector3(a.X, y, a.Y));
                st.AddVertex(up ? new Vector3(b.X, y, b.Y) : new Vector3(c.X, y, c.Y));
                st.AddVertex(up ? new Vector3(c.X, y, c.Y) : new Vector3(b.X, y, b.Y));
                tris++;
            }
        }
        if (!own)
        foreach (var burn in p.Meta.GetProperty("streams").EnumerateArray())
        {
            var line = burn.GetProperty("pts");
            float hw = (float)burn.GetProperty("width").GetDouble() / 2;
            bool has = burn.TryGetProperty("surface", out var surf) && surf.ValueKind == JsonValueKind.Array;
            int n = line.GetArrayLength();
            Vector3? pl = null, pr = null;
            for (int i = 0; i < n; i++)
            {
                var a = new Vector2((float)line[i][0].GetDouble() - p.Ox, (float)line[i][1].GetDouble() - p.Oz);
                var b = new Vector2((float)line[Math.Min(n - 1, i + 1)][0].GetDouble() - p.Ox, (float)line[Math.Min(n - 1, i + 1)][1].GetDouble() - p.Oz);
                var o = new Vector2((float)line[Math.Max(0, i - 1)][0].GetDouble() - p.Ox, (float)line[Math.Max(0, i - 1)][1].GetDouble() - p.Oz);
                var dir = (b - o).Normalized();
                var side = new Vector2(-dir.Y, dir.X) * hw;
                float y = has && i < surf.GetArrayLength() ? (float)surf[i].GetDouble() : p.HeightAt(a.X, a.Y) + 0.22f;
                var l = new Vector3(a.X + side.X, y, a.Y + side.Y);
                var r = new Vector3(a.X - side.X, y, a.Y - side.Y);
                if (pl is Vector3 L && pr is Vector3 R)
                {
                    foreach (var v in new[] { L, R, l, R, r, l }) { st.SetNormal(Vector3.Up); st.AddVertex(v); }
                    // (Both ways up: a ribbon's winding depends on which way the burn runs.)
                    foreach (var v in new[] { L, l, R, R, l, r }) { st.SetNormal(Vector3.Up); st.AddVertex(v); }
                    tris += 4;
                }
                pl = l; pr = r;
            }
        }
        if (p.Meta.GetProperty("seaLevel").ValueKind == JsonValueKind.Number)
        {
            float y = (float)p.Meta.GetProperty("seaLevel").GetDouble();
            float hx = (float)p.Ground.HalfX + 3000, hz = (float)p.Ground.HalfZ + 3000;
            float cx = -(float)p.Ground.ox, cz = -(float)p.Ground.oz;
            foreach (var v in new[] { new Vector3(cx - hx, y, cz - hz), new Vector3(cx + hx, y, cz - hz), new Vector3(cx - hx, y, cz + hz), new Vector3(cx + hx, y, cz - hz), new Vector3(cx + hx, y, cz + hz), new Vector3(cx - hx, y, cz + hz) })
            { st.SetNormal(Vector3.Up); st.AddVertex(v); }
            tris += 2;
        }
        if (tris == 0) return;
        var sea = p.C("sea", new Color(0.2f, 0.33f, 0.4f));
        var mat = new StandardMaterial3D { AlbedoColor = sea.Darkened(0.1f), Roughness = 0.2f, MetallicSpecular = 0.6f };
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, mat);
        parent.AddChild(new MeshInstance3D { Mesh = mesh, Name = "Water", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    // ---- buildings ----

    sealed class Builder
    {
        public readonly SurfaceTool St = new();
        public int Count;
        public Builder() { St.Begin(Mesh.PrimitiveType.Triangles); }

        public void Tri(Transform3D t, Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            a = t * a; b = t * b; c = t * c;
            var n = (c - a).Cross(b - a).Normalized();
            St.SetColor(col); St.SetNormal(n); St.AddVertex(a);
            St.SetColor(col); St.SetNormal(n); St.AddVertex(b);
            St.SetColor(col); St.SetNormal(n); St.AddVertex(c);
            Count++;
        }

        public void Quad(Transform3D t, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col) { Tri(t, a, b, c, col); Tri(t, a, c, d, col); }

        /// <summary>A box `size` with its middle at `at` in the frame `t`.</summary>
        public void Box(Transform3D t, Vector3 at, Vector3 size, Color col)
        {
            var h = size / 2;
            Vector3 P(float x, float y, float z) => at + new Vector3(x * h.X, y * h.Y, z * h.Z);
            Quad(t, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col);      // top
            Quad(t, P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1), col);  // bottom
            Quad(t, P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), col);  // north
            Quad(t, P(1, -1, 1), P(-1, -1, 1), P(-1, 1, 1), P(1, 1, 1), col);      // south
            Quad(t, P(-1, -1, 1), P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), col);  // west
            Quad(t, P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), col);      // east
        }

        /// <summary>A pitched roof over w by d, its ridge along the width, `rise` high from `y`.</summary>
        public void Roof(Transform3D t, float w, float d, float y, float rise, Color col, float over = 0.3f)
        {
            float hw = w / 2 + over, hd = d / 2 + over;
            var a = new Vector3(-hw, y, -hd); var b = new Vector3(hw, y, -hd); var r0 = new Vector3(-hw, y + rise, 0); var r1 = new Vector3(hw, y + rise, 0);
            var c = new Vector3(-hw, y, hd); var dd = new Vector3(hw, y, hd);
            Quad(t, a, r0, r1, b, col);
            Quad(t, dd, r1, r0, c, col);
            Tri(t, a, c, r0, col);
            Tri(t, b, r1, dd, col);
        }

        /// <summary>A rough stone (a flattened eight-sided lump) of radius r at `at`.</summary>
        public void Lump(Transform3D t, Vector3 at, Vector3 r, Color col)
        {
            var top = at + new Vector3(0, r.Y, 0); var bot = at - new Vector3(0, r.Y, 0);
            for (int i = 0; i < 6; i++)
            {
                float a0 = i * Mathf.Tau / 6, a1 = (i + 1) * Mathf.Tau / 6;
                var p0 = at + new Vector3(MathF.Cos(a0) * r.X, 0, MathF.Sin(a0) * r.Z);
                var p1 = at + new Vector3(MathF.Cos(a1) * r.X, 0, MathF.Sin(a1) * r.Z);
                Tri(t, top, p0, p1, col);
                Tri(t, bot, p1, p0, col);
            }
        }
    }

    static void Buildings(Node3D parent, Place p, Settings s)
    {
        var sc = p.Meta.GetProperty("scenery");
        Color C(string k, Color f) => sc.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.Number ? Place.Hex(e.GetInt32()).SrgbToLinear() : f;
        var stone = C("stone", new Color(0.5f, 0.5f, 0.48f));
        var slate = C("slate", new Color(0.2f, 0.2f, 0.22f));
        var wood = C("wood", new Color(0.35f, 0.25f, 0.15f));
        var tin = C("tin", new Color(0.4f, 0.4f, 0.4f));
        var steel = C("steel", new Color(0.5f, 0.5f, 0.5f));
        var door = C("door", new Color(0.15f, 0.18f, 0.15f));
        var slab = C("slab", new Color(0.55f, 0.55f, 0.55f));
        var spoil = C("spoil", new Color(0.45f, 0.42f, 0.38f));
        var dark = new Color(0.125f, 0.15f, 0.17f).SrgbToLinear();
        float plinth = sc.TryGetProperty("plinth", out var pe) && pe.ValueKind == JsonValueKind.Number ? (float)pe.GetDouble() : 1.2f;
        var walls = new List<Color>();
        if (sc.GetProperty("walls").ValueKind == JsonValueKind.Array) foreach (var w in sc.GetProperty("walls").EnumerateArray()) walls.Add(Place.Hex(w.GetInt32()).SrgbToLinear());
        bool flatRoofs = p.FlatRoofs;
        float cell = 512;
        var groups = new Dictionary<(int, int), Builder>();
        Builder At(float x, float z)
        {
            var k = ((int)MathF.Floor(x / cell), (int)MathF.Floor(z / cell));
            if (!groups.TryGetValue(k, out var b)) groups[k] = b = new Builder();
            return b;
        }

        foreach (var bd in p.Meta.GetProperty("buildings").EnumerateArray())
        {
            string kind = bd.GetProperty("kind").GetString();
            float x = (float)bd.GetProperty("x").GetDouble() - p.Ox, z = (float)bd.GetProperty("z").GetDouble() - p.Oz, yaw = (float)bd.GetProperty("yaw").GetDouble();
            float w = bd.TryGetProperty("w", out var we) ? (float)we.GetDouble() : kind == "barn" ? 9 : kind == "hut" ? 3.2f : kind == "bothy" ? 5 : kind == "ruin" ? 6 : kind == "tower" ? 7 : kind == "byre" ? 7 : 8;
            float d = bd.TryGetProperty("d", out var de) ? (float)de.GetDouble() : kind == "barn" ? 6 : kind == "hut" ? 2.6f : kind == "bothy" ? 4 : kind == "ruin" ? 4.5f : kind == "tower" ? 6 : kind == "byre" ? 5 : 6;
            // Its floor: the highest ground under it less `plinth` at most (a stone base fills the rest), as the web game's.
            float lo = 1e9f, hi = -1e9f;
            float cs = MathF.Cos(yaw), sn = MathF.Sin(yaw);
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    float lx = i * w / 2, lz = j * d / 2;
                    float y = p.HeightAt(x + lx * cs + lz * sn, z - lx * sn + lz * cs);
                    lo = MathF.Min(lo, y); hi = MathF.Max(hi, y);
                }
            bool sits = kind == "cairn" || kind == "adit" || kind == "mast";
            float floor = sits ? p.HeightAt(x, z) : MathF.Max(lo, hi - plinth);
            var t = new Transform3D(new Basis(Vector3.Up, yaw), new Vector3(x, floor, z));
            var b = At(x, z);
            if (!sits && floor - lo > 0.05f) b.Box(t, new Vector3(0, -(floor - lo + 0.4f) / 2 + 0.05f, 0), new Vector3(w + 0.3f, floor - lo + 0.4f, d + 0.3f), stone);
            bool flat = flatRoofs && (kind == "house" || kind == "barn" || kind == "hut");
            if (flat)
            {
                float tall = kind == "barn" ? 3.4f : kind == "hut" ? 2.3f : 2.8f;
                int pick = walls.Count > 0 ? (int)(Math.Abs(Math.Floor((x + p.Ox) * 12.9898 + (z + p.Oz) * 78.233)) % walls.Count) : 0;
                var wall = walls.Count > 0 ? walls[pick] : stone;
                b.Box(t, new Vector3(0, tall / 2, 0), new Vector3(w, tall, d), wall);
                b.Box(t, new Vector3(0, tall + 0.1f, 0), new Vector3(w + 0.2f, 0.2f, d + 0.2f), slab);
                b.Box(t, new Vector3(-0.2f * w, 0.95f, -d / 2 - 0.04f), new Vector3(0.85f, 1.9f, 0.08f), door);
                if (kind != "hut") b.Box(t, new Vector3(0.22f * w, 1.6f, -d / 2 - 0.04f), new Vector3(0.7f, 0.8f, 0.08f), dark);
            }
            else if (kind == "house")
            {
                b.Box(t, new Vector3(0, 1.3f, 0), new Vector3(w, 2.6f, d), stone);
                float rise = MathF.Min(d * 0.34f, 3.5f);
                b.Roof(t, w, d, 2.6f, rise, slate);
                b.Box(t, new Vector3(w / 2 - 0.7f, 2.6f + rise / 2 + 0.6f, 0), new Vector3(0.6f, rise - 0.2f, 0.6f), stone);
                b.Box(t, new Vector3(-0.4f, 0.95f, -d / 2 - 0.04f), new Vector3(0.9f, 1.9f, 0.08f), door);
                foreach (var wx in new[] { -0.32f * w, 0.24f * w }) b.Box(t, new Vector3(wx, 1.6f, -d / 2 - 0.04f), new Vector3(0.8f, 0.8f, 0.08f), dark);
            }
            else if (kind == "barn")
            {
                b.Box(t, new Vector3(0, 1.7f, 0), new Vector3(w, 3.4f, d), wood);
                b.Roof(t, w, d, 3.4f, MathF.Min(d * 0.25f, 4), tin);
            }
            else if (kind == "byre")
            {
                b.Box(t, new Vector3(0, 1.65f, d / 2), new Vector3(w, 3.3f, 0.18f), wood);
                foreach (var sx in new[] { -1, 1 }) b.Box(t, new Vector3(sx * w / 2, 1.65f, 0), new Vector3(0.18f, 3.3f, d), wood);
                b.Roof(t, w, d, 3.35f, 1.1f, tin, 0.45f);
            }
            else if (kind == "bothy")
            {
                b.Box(t, new Vector3(0, 1.05f, 0), new Vector3(w, 2.1f, d), stone);
                b.Roof(t, w, d, 2.1f, 1.3f, tin);
                b.Box(t, new Vector3(0, 0.85f, -d / 2 - 0.04f), new Vector3(0.8f, 1.7f, 0.08f), door);
            }
            else if (kind == "hut")
            {
                b.Box(t, new Vector3(0, 1.1f, 0), new Vector3(w, 2.2f, d), wood);
                b.Roof(t, w, d, 2.2f, 0.7f, tin, 0.2f);
            }
            else if (kind == "ruin")
            {
                b.Box(t, new Vector3(0, 0.75f, d / 2), new Vector3(w, 1.5f, 0.5f), stone);
                b.Box(t, new Vector3(-w / 2, 1.15f, 0), new Vector3(0.5f, 2.3f, d), stone);
                b.Box(t, new Vector3(w / 2, 0.5f, d * 0.2f), new Vector3(0.5f, 1.0f, d * 0.6f), stone);
                b.Box(t, new Vector3(-w * 0.27f, 0.4f, -d / 2), new Vector3(w * 0.45f, 0.8f, 0.5f), stone);
            }
            else if (kind == "cairn")
            {
                b.Lump(t, new Vector3(0, 0.45f, 0), new Vector3(1.05f, 0.58f, 1.05f), stone);
                b.Lump(t, new Vector3(0.08f, 1.05f, -0.05f), new Vector3(0.72f, 0.5f, 0.72f), stone);
                b.Lump(t, new Vector3(-0.05f, 1.55f, 0.06f), new Vector3(0.42f, 0.42f, 0.42f), stone);
            }
            else if (kind == "adit")
            {
                b.Lump(t, new Vector3(0, 0.6f, 1.9f), new Vector3(3.4f, 1.95f, 2.6f), stone);
                b.Box(t, new Vector3(0, 0.95f, -0.12f), new Vector3(1.5f, 1.9f, 0.12f), new Color(0.01f, 0.01f, 0.008f));
                foreach (var sx in new[] { -1, 1 }) b.Box(t, new Vector3(sx * 0.86f, 1.1f, -0.25f), new Vector3(0.22f, 2.2f, 0.22f), wood);
                b.Box(t, new Vector3(0, 2.25f, -0.25f), new Vector3(2.2f, 0.26f, 0.28f), wood);
                b.Lump(t, new Vector3(0, p.HeightAt(x - 5.2f * sn, z - 5.2f * cs) - floor - 0.2f, -5.2f), new Vector3(5, 1.3f, 4.2f), spoil);
            }
            else if (kind == "tower")
            {
                b.Box(t, new Vector3(0, 5.5f, 0), new Vector3(w, 11, d), stone);
                b.Box(t, new Vector3(0, 1, -d / 2 - 0.04f), new Vector3(1, 2, 0.08f), door);
            }
            else
            {
                b.Box(t, new Vector3(0, 16, 0), new Vector3(0.45f, 32, 0.45f), steel);
                b.Box(t, new Vector3(0, 32.2f, 0), new Vector3(0.5f, 0.5f, 0.5f), new Color(0.48f, 0.05f, 0.02f));
            }
        }

        // The barn (the web game's home base: world/barnPlan.ts), as a plain open-fronted shed for now.
        // (Where the web game's whole barn is exported, scripts/Barn.cs draws it instead.)
        if (p.Meta.GetProperty("barn").ValueKind == JsonValueKind.Object && !Barn.Exported)
        {
            var bn = p.Meta.GetProperty("barn");
            var size = p.Meta.GetProperty("barnSize");
            float w = (float)size.GetProperty("width").GetDouble(), d = (float)size.GetProperty("depth").GetDouble();
            float eaves = (float)size.GetProperty("eaves").GetDouble(), ridge = (float)size.GetProperty("ridge").GetDouble();
            float x = (float)bn.GetProperty("x").GetDouble() - p.Ox, z = (float)bn.GetProperty("z").GetDouble() - p.Oz, yaw = (float)bn.GetProperty("yaw").GetDouble();
            var t = new Transform3D(new Basis(Vector3.Up, yaw), new Vector3(x, p.HeightAt(x, z), z));
            var b = At(x, z);
            // Its front, the way `yaw` faces (-z in its frame), is open; block walls to 2.4 m, grey sheeting above.
            var sheet = new Color(0.42f, 0.45f, 0.44f).SrgbToLinear();
            b.Box(t, new Vector3(0, eaves / 2, d / 2), new Vector3(w, eaves, 0.25f), sheet);
            foreach (var sx in new[] { -1, 1 }) b.Box(t, new Vector3(sx * w / 2, eaves / 2, 0), new Vector3(0.25f, eaves, d), sheet);
            b.Box(t, new Vector3(0, 1.2f, d / 2 - 0.15f), new Vector3(w, 2.4f, 0.1f), stone);
            foreach (var sx in new[] { -1, 1 }) b.Box(t, new Vector3(sx * (w / 2 - 0.15f), 1.2f, 0), new Vector3(0.1f, 2.4f, d), stone);
            for (int i = 0; i <= 4; i++) b.Box(t, new Vector3(-w / 2 + i * w / 4, eaves / 2, -d / 2), new Vector3(0.3f, eaves, 0.3f), steel);
            var tr = new Transform3D(new Basis(Vector3.Up, yaw + Mathf.Pi / 2), t.Origin);
            b.Roof(tr, d, w, eaves, ridge - eaves, sheet, 0.4f);
            b.Box(t, new Vector3(0, 0.05f, 0), new Vector3(w, 0.1f, d), slab);
        }

        var mat = Flat(true);
        foreach (var (key, b) in groups)
        {
            if (b.Count == 0) continue;
            var mesh = b.St.Commit();
            mesh.SurfaceSetMaterial(0, mat);
            parent.AddChild(new MeshInstance3D { Mesh = mesh, Name = $"Buildings_{key.Item1}_{key.Item2}", VisibilityRangeEnd = s.F("placeBuildingRange", 1400), VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled });
        }
    }

    // ---- rock gardens and rocks ----

    static void Rocks(Node3D parent, Place p, Settings s)
    {
        var rock = p.C("rock", new Color(0.6f, 0.6f, 0.58f)).SrgbToLinear();
        var cell = 256f;
        var groups = new Dictionary<(int, int), Builder>();
        Builder At(float x, float z)
        {
            var k = ((int)MathF.Floor(x / cell), (int)MathF.Floor(z / cell));
            if (!groups.TryGetValue(k, out var b)) groups[k] = b = new Builder();
            return b;
        }
        var id = Transform3D.Identity;
        // Boulders: spheres of granite with their centres below the ground, only their caps showing (sim/boulders.ts).
        foreach (var bo in p.Meta.GetProperty("boulders").EnumerateArray())
        {
            float x = (float)bo[0].GetDouble() - p.Ox, y = (float)bo[1].GetDouble(), z = (float)bo[2].GetDouble() - p.Oz, r = (float)bo[3].GetDouble();
            var shade = rock * (0.85f + 0.3f * (float)Hash(x + p.Ox, z + p.Oz, 3));
            Sphere(At(x, z), new Vector3(x, y, z), r, shade, (int)(Hash(x, z, 4) * 100));
        }
        // Slabs: an upright box, its top a plane falling gx along its length and gz across.
        foreach (var sl in p.Meta.GetProperty("slabs").EnumerateArray())
        {
            float x = (float)sl.GetProperty("x").GetDouble() - p.Ox, z = (float)sl.GetProperty("z").GetDouble() - p.Oz;
            float c = (float)sl.GetProperty("c").GetDouble(), sn = (float)sl.GetProperty("s").GetDouble();
            float e = (float)sl.GetProperty("e").GetDouble();
            float a = (float)sl.GetProperty("a").GetDouble() + e, bb = (float)sl.GetProperty("b").GetDouble() + e;
            float top = (float)sl.GetProperty("t").GetDouble(), gx = (float)sl.GetProperty("gx").GetDouble(), gz = (float)sl.GetProperty("gz").GetDouble();
            float bot = sl.TryGetProperty("bot", out var be) && be.ValueKind == JsonValueKind.Number ? (float)be.GetDouble() : top - 1.5f;
            var ax = new Vector3(c, 0, sn); var az = new Vector3(-sn, 0, c);
            var mid = new Vector3(x, 0, z);
            Vector3 P(float u, float v, bool up) => mid + ax * (u * a) + az * (v * bb) + Vector3.Up * (up ? top - gx * u * a - gz * v * bb : bot);
            var b = At(x, z);
            var shade = rock * 0.92f;
            b.Quad(id, P(-1, -1, true), P(-1, 1, true), P(1, 1, true), P(1, -1, true), shade);
            b.Quad(id, P(-1, -1, false), P(1, -1, false), P(1, -1, true), P(-1, -1, true), shade * 0.85f);
            b.Quad(id, P(1, 1, false), P(-1, 1, false), P(-1, 1, true), P(1, 1, true), shade * 0.85f);
            b.Quad(id, P(-1, 1, false), P(-1, -1, false), P(-1, -1, true), P(-1, 1, true), shade * 0.8f);
            b.Quad(id, P(1, -1, false), P(1, 1, false), P(1, 1, true), P(1, -1, true), shade * 0.8f);
        }
        // The place's rocks: x, z, radius, height.
        foreach (var rk in p.Meta.GetProperty("rocks").EnumerateArray())
        {
            float x = (float)rk[0].GetDouble() - p.Ox, z = (float)rk[1].GetDouble() - p.Oz, r = (float)rk[2].GetDouble(), h = (float)rk[3].GetDouble();
            At(x, z).Lump(id, new Vector3(x, p.HeightAt(x, z) + h * 0.35f, z), new Vector3(r, h * 0.65f, r), rock);
        }
        var mat = Flat();
        foreach (var (key, b) in groups)
        {
            if (b.Count == 0) continue;
            var mesh = b.St.Commit();
            mesh.SurfaceSetMaterial(0, mat);
            parent.AddChild(new MeshInstance3D { Mesh = mesh, Name = $"Rocks_{key.Item1}_{key.Item2}", VisibilityRangeEnd = s.F("placeRockRange", 500), VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled });
        }
    }

    /// <summary>A low sphere (an icosahedron cut once), turned by `turn`, only its upper part (what is above its middle less a third).</summary>
    static void Sphere(Builder b, Vector3 at, float r, Color col, int turn)
    {
        const int seg = 8, rings = 5;
        var id = Transform3D.Identity;
        float t0 = turn * 0.37f;
        Vector3 P(int i, int j)
        {
            float th = Mathf.Pi * j / rings, ph = Mathf.Tau * i / seg + t0;
            // A little lumpy, so a field of them is not a field of balls.
            float k = 1 + 0.08f * MathF.Sin(i * 2.3f + j * 1.7f + turn);
            return at + new Vector3(MathF.Sin(th) * MathF.Cos(ph), MathF.Cos(th), MathF.Sin(th) * MathF.Sin(ph)) * r * k;
        }
        for (int j = 0; j < rings - 1; j++)
            for (int i = 0; i < seg; i++)
            {
                if (j == 0) { b.Tri(id, P(i, 0), P(i + 1, 1), P(i, 1), col); continue; }
                b.Quad(id, P(i, j), P(i + 1, j), P(i + 1, j + 1), P(i, j + 1), col);
            }
    }

    // ---- fallen trees ----

    static void Logs(Node3D parent, Place p, Settings s)
    {
        var bark = new Color(0.35f, 0.25f, 0.17f).SrgbToLinear();
        var cut = new Color(0.75f, 0.6f, 0.42f).SrgbToLinear();
        var id = Transform3D.Identity;
        var mat = Flat(true);
        // One mesh a log: the logs lie kilometres apart, and a mesh is shown by the distance to its middle.
        foreach (var lg in p.Meta.GetProperty("logs").EnumerateArray())
        {
            var b = new Builder();
            float x = (float)lg.GetProperty("x").GetDouble() - p.Ox, z = (float)lg.GetProperty("z").GetDouble() - p.Oz;
            float yaw = (float)lg.GetProperty("yaw").GetDouble(), len = (float)lg.GetProperty("len").GetDouble();
            float r0 = (float)lg.GetProperty("r0").GetDouble(), r1 = (float)lg.GetProperty("r1").GetDouble();
            // Its axis: (cos yaw, sin yaw) in x, z (sim/logs.ts), its butt at the -end.
            var dir = new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw));
            var a = new Vector3(x, 0, z) - dir * len / 2; var e = new Vector3(x, 0, z) + dir * len / 2;
            // Lying as the model has it (sim/Logs.cs: on its ends' ground, lifted over any rise between).
            var fl = p.Ground.Fallen?.All.Find(q => Math.Abs(q.x - x) < 0.01 && Math.Abs(q.z - z) < 0.01);
            a.Y = fl != null ? (float)fl.h0 : p.HeightAt(a.X, a.Z) + r0 * 0.9f;
            e.Y = fl != null ? (float)fl.h1 : p.HeightAt(e.X, e.Z) + r1 * 0.9f;
            var ax = (e - a).Normalized();
            var u = ax.Cross(Vector3.Up).Normalized(); var v = u.Cross(ax);
            const int seg = 7;
            for (int i = 0; i < seg; i++)
            {
                float t0 = Mathf.Tau * i / seg, t1 = Mathf.Tau * (i + 1) / seg;
                Vector3 R(float t, float r) => (u * MathF.Cos(t) + v * MathF.Sin(t)) * r;
                b.Quad(id, a + R(t0, r0), e + R(t0, r1), e + R(t1, r1), a + R(t1, r0), bark);
                b.Tri(id, a, a + R(t1, r0), a + R(t0, r0), cut);
                b.Tri(id, e, e + R(t0, r1), e + R(t1, r1), cut);
            }
            var mesh = b.St.Commit();
            mesh.SurfaceSetMaterial(0, mat);
            parent.AddChild(new MeshInstance3D { Mesh = mesh, Name = "Log", VisibilityRangeEnd = s.F("placeRockRange", 500) + 300 });
        }
    }
}
