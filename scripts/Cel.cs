using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// The cheap cel look (port goal 6; the web game's ?style=celq trial, change set 469), a menu setting
/// (`celLook`, Picture tab), off unless chosen. Two parts:
/// - BANDS: every lit material takes the sun in two flat tones (lit, shade) with a narrow soft edge in
///   place of a smooth fall-off. Godot's own materials use their toon diffuse (`DiffuseMode.Toon`, whose
///   edge width is the roughness: set to `celEdge`), our own shaders get a light() function doing the same.
///   Nothing else about a material changes: paint, rust and mud are in their colours and pictures, kept.
///   No draw call more, no triangle more: the same pixels are lit by a different rule.
/// - INK: an outline round her body and the barn only, an "ink twin": a copy of the mesh with each point's
///   normal averaged over the faces that meet there, pushed out along it and drawn back faces only, black
///   (shaders/ink.gdshader). One draw call more per twin (multiview draws both eyes in that one call) and
///   the twin's triangles.
/// Applied as each mesh enters the scene (SceneTree.NodeAdded), so whatever is built later gets it too.
/// </summary>
public static class Cel
{
    public static bool On { get; private set; }
    static float _edge = 0.08f;
    static float _width = 0.0042f, _min = 0.0015f, _max = 0.8f, _range = 60;
    static Color _ink = new(0.082f, 0.078f, 0.059f);
    static readonly Dictionary<Shader, Shader> Variants = new();
    static readonly HashSet<Material> Done = new();
    static ShaderMaterial _inkMat;
    static readonly Dictionary<Mesh, ArrayMesh> Twins = new();
    static SceneTree _tree;

    /// <summary>At a game's start: read the setting (or --cel / --nocel) and, if on, bend every mesh's light as it comes in.</summary>
    public static void Begin(SceneTree tree, Settings s)
    {
        On = s.B("celLook", false);
        foreach (var a in Args.User)
        {
            if (a == "--cel") On = true;
            if (a == "--nocel") On = false;
        }
        _edge = s.F("celEdge", _edge);
        _width = s.F("celInkWidth", _width);
        _min = s.F("celInkMin", _min);
        _max = s.F("celInkMax", _max);
        _range = s.F("celInkRange", _range);
        if (s.Has("celInk")) { var c = s.Floats("celInk"); _ink = new Color(c[0], c[1], c[2]); }
        if (!On || _tree == tree) return;
        _tree = tree;
        tree.NodeAdded += Added;
        Walk(tree.Root);
        Diag.Out("cel look on");
    }

    static void Walk(Node n)
    {
        Added(n);
        foreach (var c in n.GetChildren()) Walk(c);
    }

    static void Added(Node n)
    {
        if (!On || n is not GeometryInstance3D g) return;
        if (g.MaterialOverride != null) Bend(g.MaterialOverride, v => g.MaterialOverride = v);
        if (g is MeshInstance3D mi && mi.Mesh != null)
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                int k = s;
                var o = mi.GetSurfaceOverrideMaterial(k);
                if (o != null) Bend(o, v => mi.SetSurfaceOverrideMaterial(k, v));
                var m = mi.Mesh.SurfaceGetMaterial(k);
                if (m != null) Bend(m, v => mi.Mesh.SurfaceSetMaterial(k, v));
            }
        if (g is MultiMeshInstance3D mm && mm.Multimesh?.Mesh is Mesh mesh)
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                int k = s;
                var m = mesh.SurfaceGetMaterial(k);
                if (m != null) Bend(m, v => mesh.SurfaceSetMaterial(k, v));
            }
    }

    /// <summary>One material lit in bands (each once; shared ones are changed for all that use them).</summary>
    static void Bend(Material m, System.Action<Material> set)
    {
        for (var x = m; x != null; x = x.NextPass)
        {
            if (!Done.Add(x)) continue;
            if (x is BaseMaterial3D b)
            {
                if (b.ShadingMode != BaseMaterial3D.ShadingModeEnum.PerPixel) continue;
                b.DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon;
                b.SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled;
                // (Toon's edge is as wide as the roughness; a cel look has no sky shine either.)
                b.Roughness = _edge;
                b.MetallicSpecular = 0;
                b.Metallic = 0;
            }
            else if (x is ShaderMaterial sm && sm.Shader != null)
            {
                var v = Banded(sm.Shader);
                if (v != sm.Shader) sm.Shader = v;
            }
        }
    }

    /// <summary>A shader of ours with a light() that bands the sun as the toon materials do; unlit ones as they are.</summary>
    static Shader Banded(Shader sh)
    {
        if (Variants.TryGetValue(sh, out var v)) return v;
        var code = sh.Code;
        if (!code.Contains("shader_type spatial") || code.Contains("unshaded") || code.Contains("void light("))
            return Variants[sh] = sh;
        string e = _edge.ToString(System.Globalization.CultureInfo.InvariantCulture);
        code += $@"

// Cel look (scripts/Cel.cs): the sun in two flat tones with a narrow soft edge.
void light() {{
	float cel_lit = smoothstep(-{e}, {e}, dot(NORMAL, LIGHT));
	DIFFUSE_LIGHT += cel_lit * ATTENUATION * LIGHT_COLOR / PI;
}}
";
        v = new Shader { Code = code };
        return Variants[sh] = Variants[v] = v;
    }

    /// <summary>
    /// An outline round this mesh (her body, the barn): its ink twin, hung on it so it moves and hides with it,
    /// drawn as far as the mesh is, or within `celInkRange` m for a truck (`near`).
    /// </summary>
    public static MeshInstance3D Ink(MeshInstance3D mi, bool near = true)
    {
        if (!On || mi?.Mesh == null) return null;
        if (!Twins.TryGetValue(mi.Mesh, out var mesh)) Twins[mi.Mesh] = mesh = Twin(mi.Mesh);
        if (mesh == null) return null;
        _inkMat ??= InkMaterial();
        var t = new MeshInstance3D
        {
            Name = "Ink", Mesh = mesh, MaterialOverride = _inkMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = near ? (mi.VisibilityRangeEnd > 0 ? Mathf.Min(mi.VisibilityRangeEnd, _range) : _range) : mi.VisibilityRangeEnd,
        };
        mi.AddChild(t);
        return t;
    }

    /// <summary>A shader of ours as the look in use lights it (for a material whose shader is chosen while playing).</summary>
    public static Shader Of(Shader s) => On ? Banded(s) : s;

    /// <summary>The outline's material for one truck's skin (scripts/TruckSkin.cs keeps its tables), or null with the look off.</summary>
    public static ShaderMaterial SkinInk() => On ? InkMaterial("res://shaders/ink_skin.gdshader") : null;

    /// <summary>The outline round a truck's skin: the kind's one twin, on her own material.</summary>
    public static void InkSkin(MeshInstance3D skin, Mesh whole, ShaderMaterial ink)
    {
        if (!On || ink == null) return;
        if (!Twins.TryGetValue(whole, out var mesh)) Twins[whole] = mesh = Twin(whole, 1);
        if (mesh == null) return;
        skin.AddChild(new MeshInstance3D
        {
            Name = "Ink", Mesh = mesh, MaterialOverride = ink, CustomAabb = whole.GetAabb().Grow(1.2f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = _range,
        });
    }

    static ShaderMaterial InkMaterial(string path = "res://shaders/ink.gdshader")
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>(path) };
        m.SetShaderParameter("width", _width);
        m.SetShaderParameter("min_width", _min);
        m.SetShaderParameter("max_width", _max);
        m.SetShaderParameter("ink", _ink);
        return m;
    }

    /// <summary>
    /// All the mesh's surfaces (a skin's first, her metal, with its places and hinges) as one, with each point's normal the mean of the normals of every point at its place
    /// (points within a millimetre are one place): so a hard edge's two sides push out together and the outline has
    /// no gaps at its corners.
    /// </summary>
    static ArrayMesh Twin(Mesh src, int most = 99)
    {
        var V = new List<Vector3>();
        var VN = new List<Vector3>();
        var I = new List<int>();
        var U = most == 1 ? new List<Vector2>() : null;
        for (int s = 0; s < src.GetSurfaceCount() && s < most; s++)
        {
            // (Not her glass: a see-through pane's twin would show as a dark sheet behind it.)
            if (src.SurfaceGetMaterial(s) is BaseMaterial3D bm && bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) continue;
            var arr = src.SurfaceGetArrays(s);
            var v = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var nn = arr[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var ix = arr[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Index].AsInt32Array();
            int b = V.Count;
            V.AddRange(v);
            U?.AddRange(arr[(int)Mesh.ArrayType.TexUV].AsVector2Array());
            for (int i = 0; i < v.Length; i++) VN.Add(nn != null ? nn[i] : Vector3.Zero);
            if (ix != null) foreach (var k in ix) I.Add(b + k);
            else for (int i = 0; i < v.Length; i++) I.Add(b + i);
        }
        if (I.Count < 3) return null;
        var where = new Dictionary<(long, long, long), int>();
        var group = new int[V.Count];
        for (int i = 0; i < V.Count; i++)
        {
            var p = V[i];
            var key = ((long)Mathf.Round(p.X * 1000), (long)Mathf.Round(p.Y * 1000), (long)Mathf.Round(p.Z * 1000));
            if (!where.TryGetValue(key, out int gi)) where[key] = gi = where.Count;
            group[i] = gi;
        }
        var sum = new Vector3[where.Count];
        for (int i = 0; i < V.Count; i++) sum[group[i]] += VN[i];
        var N = new Vector3[V.Count];
        for (int i = 0; i < V.Count; i++)
        {
            var n = sum[group[i]];
            N[i] = n.LengthSquared() > 1e-8f ? n.Normalized() : VN[i];
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = V.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = N;
        if (U != null) arrays[(int)Mesh.ArrayType.TexUV] = U.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = I.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }
}
