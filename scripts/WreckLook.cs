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

    /// <summary>How perished her tyres look (shaders/tyre.gdshader `tyre_age`).</summary>
    public static float TyreAge(TruckState t) => (float)Math.Min(0.95, 0.35 + 0.65 * (t.decay?.age ?? 0));

    /// <summary>
    /// A wreck as she is put down: what her decay says is missing is off her in the model too, where the port has it
    /// apart, so her engine is open to the hand where her bonnet is gone.
    /// </summary>
    public static void Lose(TruckState t)
    {
        var d = t.decay;
        if (d == null) return;
        var open = Open(t);
        for (int i = 0; i < 2; i++) if (open[i]) t.bonnet[i] = true;
        if (d.missing.parts.Contains("bonnetTop") && t.spec == "ranger" && !t.gone.Contains("bonnetTop")) t.gone.Add("bonnetTop");
    }

    /// <summary>Which sides of her bonnet are gone altogether.</summary>
    public static bool[] Open(TruckState t)
    {
        var m = t.decay?.missing;
        if (m == null || Data.SpecOf(t).cabTilt != null) return new bool[2]; // (a cab that tips is her bonnet: it stands on her)
        bool lid = t.spec != "ranger" && (m.panels[0] && m.panels[1] || m.parts.Contains("bonnetTop"));
        return t.spec == "ranger" ? new[] { m.panels[0], m.panels[1] } : new[] { lid, lid };
    }

    // ---- a wreck drawn whole, to be worked on and driven (scripts/TruckRig.cs) ----

    const float GRIMED = 0.97f, WIPED = 0.22f;

    /// <summary>Her grimed glass: as good as solid from outside, as her still shape has it.</summary>
    public static StandardMaterial3D Grime() => new()
    {
        AlbedoColor = new Color(0.36f, 0.38f, 0.33f, GRIMED), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        Roughness = 0.9f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>Wiped enough to drive by while you look out of her cab; grimed again from outside.</summary>
    public static void SeeThrough(StandardMaterial3D grime, bool inside, float dt)
    {
        var c = grime.AlbedoColor;
        float want = inside ? WIPED : GRIMED;
        if (Math.Abs(c.A - want) < 1e-3f) return;
        c.A = Mathf.MoveToward(c.A, want, dt * 1.5f);
        grime.AlbedoColor = c;
    }

    /// <summary>A merged piece of her in a wreck's look: her plain steel under wreck.gdshader, her glass grimed (gone from a donor), her dials and plates as they are.</summary>
    public static void Rework(MeshInstance3D mi, TruckState t, StandardMaterial3D grime)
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
                mat = new ShaderMaterial { Shader = _shader };
            }
            else if (clear) mat = grime;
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
