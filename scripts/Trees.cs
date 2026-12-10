using System;
using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// The place's trees as instanced copies of one low pine (trunk and two cones, colours in the
/// vertices): one MultiMesh per square of `treeCell` metres, each square one draw call, and a
/// square beyond `treeRange` not drawn at all.
/// </summary>
public static class Trees
{
    public static void Build(Node3D parent, Chunk c, Settings s)
    {
        var mesh = PineMesh();
        float cell = s.F("treeCell", 256), range = s.F("treeRange", 650), height = s.F("treeHeight", 13);
        var cells = new Dictionary<(int, int), List<Transform3D>>();
        var rnd = new Random(11);
        foreach (var t in c.Trees)
        {
            var key = ((int)MathF.Floor(t[0] / cell), (int)MathF.Floor(t[2] / cell));
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<Transform3D>();
            float k = height * t[3];
            var basis = new Basis(Vector3.Up, (float)rnd.NextDouble() * Mathf.Tau).Scaled(new Vector3(k, k, k));
            list.Add(new Transform3D(basis, new Vector3(t[0], c.HeightAt(t[0], t[2]) - 0.2f, t[2])));
        }
        foreach (var (key, list) in cells)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++) mm.SetInstanceTransform(i, list[i]);
            var node = new MultiMeshInstance3D
            {
                Multimesh = mm,
                VisibilityRangeEnd = range,
                VisibilityRangeEndMargin = 40,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                Name = $"Trees_{key.Item1}_{key.Item2}",
            };
            parent.AddChild(node);
        }
    }

    /// <summary>A pine 1 m tall (scaled per tree): 6-sided trunk, two 7-sided cones.</summary>
    static ArrayMesh PineMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var bark = new Color(0.27f, 0.2f, 0.15f);
        var needles = new Color(0.13f, 0.2f, 0.12f);
        var needles2 = new Color(0.16f, 0.24f, 0.14f);
        Cone(st, 0.025f, 0.02f, 0f, 0.35f, 6, bark);
        Cone(st, 0.2f, 0f, 0.18f, 0.75f, 7, needles);
        Cone(st, 0.14f, 0f, 0.5f, 1.0f, 7, needles2);
        st.GenerateNormals();
        st.Index();
        var m = st.Commit();
        var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled };
        m.SurfaceSetMaterial(0, mat);
        return m;
    }

    static void Cone(SurfaceTool st, float r0, float r1, float y0, float y1, int sides, Color col)
    {
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * Mathf.Tau / sides, a1 = (i + 1) * Mathf.Tau / sides;
            var b0 = new Vector3(MathF.Cos(a0) * r0, y0, MathF.Sin(a0) * r0);
            var b1 = new Vector3(MathF.Cos(a1) * r0, y0, MathF.Sin(a1) * r0);
            var t0 = new Vector3(MathF.Cos(a0) * r1, y1, MathF.Sin(a0) * r1);
            var t1 = new Vector3(MathF.Cos(a1) * r1, y1, MathF.Sin(a1) * r1);
            st.SetColor(col);
            st.AddVertex(b0); st.AddVertex(t0); st.AddVertex(b1);
            if (r1 > 0) { st.AddVertex(b1); st.AddVertex(t0); st.AddVertex(t1); }
            // The underside of a cone, so it is not see-through from below.
            if (r1 == 0) { st.AddVertex(b0); st.AddVertex(b1); st.AddVertex(new Vector3(0, y0, 0)); }
        }
    }
}
