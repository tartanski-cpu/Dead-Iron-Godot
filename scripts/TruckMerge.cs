using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// A truck as few draw calls as possible, as the web game merges a truck nobody is working on
/// (change set 274): every opaque, untextured piece has its material's colour baked into its
/// vertices and goes into ONE surface under one plain material; textured or see-through pieces
/// are grouped by material. One MeshInstance3D, a handful of surfaces.
/// </summary>
public static class TruckMerge
{
    sealed class Part
    {
        public Material Material;
        public readonly List<Vector3> V = new();
        public readonly List<Vector3> N = new();
        public readonly List<Vector2> UV = new();
        public readonly List<Color> C = new();
        public readonly List<int> I = new();
    }

    /// <summary>`keep`: which meshes go in, by node (all if null): her body without her wheels, or one wheel.</summary>
    public static MeshInstance3D Merge(Node root, System.Func<Node, bool> keep = null)
    {
        var plain = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.75f };
        var parts = new Dictionary<Material, Part>();
        Walk(root, root, parts, plain, keep);
        var mesh = new ArrayMesh();
        foreach (var p in parts.Values)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = p.V.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = p.N.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = p.UV.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = p.C.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = p.I.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, p.Material);
        }
        return new MeshInstance3D { Mesh = mesh, Name = "MergedTruck" };
    }

    public static Transform3D LocalTo(Node3D n, Node root)
    {
        var t = Transform3D.Identity;
        for (Node p = n; p != null && p != root; p = p.GetParent())
            if (p is Node3D p3) t = p3.Transform * t;
        return t;
    }

    static void Walk(Node n, Node root, Dictionary<Material, Part> parts, StandardMaterial3D plain, System.Func<Node, bool> keep)
    {
        if (n is MeshInstance3D mi && mi.Visible && mi.Mesh != null && (keep == null || keep(mi)) && !CabCompass.IsDrum(mi) && !GpsUnit.IsScreen(mi))   // (her compass's drum is drawn turning, her GPS's screen live: scripts/CabCompass.cs, GpsUnit.cs)
        {
            var xf = LocalTo(mi, root);
            var nb = xf.Basis.Inverse().Transposed();
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                var mat = mi.GetActiveMaterial(s);
                var arr = mi.Mesh.SurfaceGetArrays(s);
                var v = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var nn = arr[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var uv = arr[(int)Mesh.ArrayType.TexUV].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                var col = arr[(int)Mesh.ArrayType.Color].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Color].AsColorArray();
                var idx = arr[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Index].AsInt32Array();

                // Plain pieces: opaque, no picture. Their colour goes into the vertices.
                var std = mat as BaseMaterial3D;
                bool isPlain = std != null && std.AlbedoTexture == null && std.Transparency == BaseMaterial3D.TransparencyEnum.Disabled;
                var key = isPlain ? plain : (mat ?? plain);
                if (!parts.TryGetValue(key, out var p)) parts[key] = p = new Part { Material = key };
                var tint = isPlain ? std.AlbedoColor : Colors.White;
                int b = p.V.Count;
                for (int i = 0; i < v.Length; i++)
                {
                    p.V.Add(xf * v[i]);
                    p.N.Add(nn != null ? (nb * nn[i]).Normalized() : Vector3.Up);
                    p.UV.Add(uv != null ? uv[i] : Vector2.Zero);
                    // glTF colours are linear; the merged material reads them as sRGB, as an albedo colour is.
                    var c = col != null ? (isPlain ? col[i].LinearToSrgb() : col[i]) : Colors.White;
                    p.C.Add(new Color(c.R * tint.R, c.G * tint.G, c.B * tint.B, c.A));
                }
                if (idx != null) foreach (var k in idx) p.I.Add(b + k);
                else for (int i = 0; i < v.Length; i++) p.I.Add(b + i);
            }
        }
        foreach (var ch in n.GetChildren()) Walk(ch, root, parts, plain, keep);
    }
}
