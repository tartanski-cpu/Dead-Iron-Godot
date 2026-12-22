using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// How a rumoured wreck is drawn (docs/RUMOURS.md): her kind's own shape at rest in ONE surface, her glass
/// grimed over (gone from a donor), the pieces her decay says are missing left off where her model has them
/// apart (bonnet, tailgate), and shaders/wreck.gdshader for her livery, rust and moss.
/// Not the web game's whole decay: no dents, no holes rusted through, doors, wings and lamps always there.
/// </summary>
public static class WreckLook
{
    static Shader _shader;
    static readonly Dictionary<string, ArrayMesh> _made = new();

    /// <summary>What of her kind's model a decay leaves off: the names' starts (the web's panels and parts, where the port's model has them apart).</summary>
    public static List<string> Off(string kind, Decay d)
    {
        var o = new List<string>();
        if (d == null) return o;
        bool P(string id) => d.missing.parts.Contains(id);
        bool L = d.missing.panels[0], R = d.missing.panels[1];
        switch (kind)
        {
            case "ranger":
                if (L) o.Add("liv0_");
                if (R) o.Add("liv1_");
                if (P("bonnetTop")) o.Add("prt0_");
                if (P("tailgate")) o.Add("liv4_");
                break;
            case "scout":
                if (L && R || P("bonnetTop")) o.Add("liv0_");
                if (P("tailgate")) o.Add("liv3_");
                break;
            case "laird":
                if (L && R || P("bonnetTop")) o.Add("liv0_");
                if (P("tailgate")) { o.Add("liv3_"); o.Add("liv4_"); }
                break;
        }
        return o;
    }

    /// <summary>Her body for this wreck: `src` her model placed at rest (OtherTrucks). Kept by kind and what is left off.</summary>
    public static ArrayMesh Body(Node3D src, TruckState t)
    {
        var off = Off(t.spec, t.decay);
        bool glass = t.wreck != "donor";
        string key = $"{t.spec}|{glass}|{string.Join(",", off)}";
        if (_made.TryGetValue(key, out var had)) return had;
        var whole = TruckMerge.Merge(src, n => Drive.WheelIndex(n) < 0 && !off.Exists(p => n.Name.ToString().StartsWith(p)));
        var V = new List<Vector3>(); var N = new List<Vector3>(); var C = new List<Color>(); var I = new List<int>();
        var mesh = (ArrayMesh)whole.Mesh;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var mat = mesh.SurfaceGetMaterial(s) as BaseMaterial3D;
            // (Pictures, her dials and plates, are left out: nobody reads a wreck's.)
            if (mat == null || mat.AlbedoTexture != null) continue;
            bool clear = mat.Transparency != BaseMaterial3D.TransparencyEnum.Disabled;
            if (clear && !glass) continue;
            var a = mesh.SurfaceGetArrays(s);
            int b = V.Count;
            var col = a[(int)Mesh.ArrayType.Color].AsColorArray();
            V.AddRange(a[(int)Mesh.ArrayType.Vertex].AsVector3Array());
            N.AddRange(a[(int)Mesh.ArrayType.Normal].AsVector3Array());
            foreach (var c in col) C.Add(clear ? new Color(0.36f, 0.38f, 0.33f, 0) : new Color(c.R, c.G, c.B, Stuff(c)));
            foreach (var k in a[(int)Mesh.ArrayType.Index].AsInt32Array()) I.Add(b + k);
        }
        whole.Free();
        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = V.ToArray();
        arr[(int)Mesh.ArrayType.Normal] = N.ToArray();
        arr[(int)Mesh.ArrayType.Color] = C.ToArray();
        arr[(int)Mesh.ArrayType.Index] = I.ToArray();
        var o = new ArrayMesh();
        o.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        _shader ??= GD.Load<Shader>("res://shaders/wreck.gdshader");
        o.SurfaceSetMaterial(0, new ShaderMaterial { Shader = _shader });
        return _made[key] = o;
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
