using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// How what is not in a wreck's skin (scripts/TruckSkin.cs has her panels and parts, with her rust, holes and dents) is
/// drawn: her controls and her cab's small fittings under shaders/wreck.gdshader, for her livery, rust and moss.
/// </summary>
public static class WreckLook
{
    static Shader _shader;
    /// <summary>A merged piece of her in a wreck's look: her plain steel under wreck.gdshader, her dials and plates as they are.</summary>
    public static void Rework(MeshInstance3D mi, TruckState t)
    {
        if (mi?.Mesh is not ArrayMesh mesh) return;
        var o = new ArrayMesh();
        _shader ??= GD.Load<Shader>("res://shaders/wreck.gdshader");
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var mat = mesh.SurfaceGetMaterial(s);
            var bm = mat as BaseMaterial3D;
            bool clear = bm != null && bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled && bm.AlbedoTexture == null;
            if (clear && t.wreck == "donor") continue;
            var a = mesh.SurfaceGetArrays(s);
            if (!clear && bm != null && bm.AlbedoTexture == null)
            {
                var col = a[(int)Mesh.ArrayType.Color].AsColorArray();
                for (int i = 0; i < col.Length; i++) col[i].A = Stuff(col[i]);
                a[(int)Mesh.ArrayType.Color] = col;
                var wm = new ShaderMaterial { Shader = SkinLook.Of(_shader) };
                SkinLook.Pictures(wm);
                mat = wm;
            }
            o.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
            o.SurfaceSetMaterial(o.GetSurfaceCount() - 1, mat);
        }
        mi.Mesh = o;
        Dress(mi, t);
    }

    /// <summary>What a piece is by its colour: painted sheet 1 (a colour to it, not dark), bare metal 0.5, rubber and seats 0.</summary>
    static float Stuff(Color c)
    {
        float hi = Math.Max(c.R, Math.Max(c.G, c.B)), lo = Math.Min(c.R, Math.Min(c.G, c.B));
        if (hi < 0.2f) return 0;
        return hi - lo > 0.085f && hi > 0.32f || hi - lo > 0.065f && hi > 0.5f ? 1 : hi > 0.24f ? 0.5f : 0;
    }

    /// <summary>Her own livery, rust and moss, on the instance.</summary>
    public static void Dress(MeshInstance3D body, TruckState t)
    {
        var d = t.decay;
        if (d == null) return;
        var L = Data.Config.decay.liveries[d.livery % Data.Config.decay.liveries.Count];
        body.SetInstanceShaderParameter("livery", new Color((float)L[0], (float)L[1], (float)L[2], 1));
        double moss = d.age > 0.3 ? Math.Min(1, (d.age - 0.3) / 0.7) : 0;
        body.SetInstanceShaderParameter("decay", new Vector3((float)d.age, (float)moss, (float)(d.seed % 97)));
    }
}
