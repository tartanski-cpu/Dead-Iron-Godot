using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Parts of her that turn as a whole about a pivot as the model's state says: her model's mov&lt;field&gt;_&lt;k&gt;
/// meshes, each group's rest place under `movers` in data/&lt;kind&gt;.controls.json (both from
/// tools/export/truck.cjs). So far a SPADE ANCHOR (the Brock's), turned down about the axis across
/// her tail as it is wound (the web game's TruckView: `spade.rotation.x = spade.down * t.spade.down`).
/// Each group is merged into one mesh (one draw call) on its own pivot. Which state moves a group is
/// by its name, not her kind: any kind with a `spade` and a group named spade has it turned.
/// </summary>
public sealed class Movers
{
    readonly Dictionary<string, Node3D> _groups = new();

    /// <summary>Her moving groups as exported (name, mesh prefix, rest place in her body's frame).</summary>
    static List<(string name, string mesh, Transform3D rest)> Load(string controlsJson)
    {
        var list = new List<(string, string, Transform3D)>();
        var root = Json.ParseString(Godot.FileAccess.GetFileAsString(controlsJson)).AsGodotDictionary();
        if (!root.ContainsKey("movers") || root["movers"].VariantType != Variant.Type.Dictionary) return list;
        foreach (var (k, v) in root["movers"].AsGodotDictionary())
        {
            var g = v.AsGodotDictionary();
            var e = g["root"].AsGodotArray();
            float E(int i) => (float)e[i].AsDouble();
            // (three.js's matrices are column-major: each four numbers a column.)
            var rest = new Transform3D(new Basis(new Vector3(E(0), E(1), E(2)), new Vector3(E(4), E(5), E(6)), new Vector3(E(8), E(9), E(10))), new Vector3(E(12), E(13), E(14)));
            list.Add((k.AsString(), g["mesh"].AsString(), rest));
        }
        return list;
    }

    public static bool Any(string controlsJson) => Load(controlsJson).Count > 0;

    /// <summary>Her moving groups out of her model, hung at rest on `body` (her body's frame, centred on her centre of mass).</summary>
    public Movers(PackedScene model, string controlsJson, Node3D body)
    {
        var src = model.Instantiate<Node3D>();
        foreach (var (name, mesh, rest) in Load(controlsJson))
        {
            var pivot = new Node3D { Name = "mov_" + name, Transform = rest };
            string pre = mesh + "_";
            var m = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith(pre));
            m.Name = "mesh";
            pivot.AddChild(m);
            body.AddChild(pivot);
            _groups[name] = pivot;
        }
        src.Free();
    }

    /// <summary>Turns each group as her state says.</summary>
    public void Update(TruckState t, VehicleSpec T)
    {
        if (T.spade != null && _groups.TryGetValue("spade", out var sp))
        {
            var rest = sp.GetMeta("rest", sp.Transform).AsTransform3D();
            if (!sp.HasMeta("rest")) sp.SetMeta("rest", rest);
            sp.Transform = new Transform3D(rest.Basis * new Basis(Vector3.Right, (float)(T.spade.down * (t.spade?.down ?? 0))), rest.Origin);
        }
    }

    /// <summary>A freshly loaded model's moving meshes put where they stand at rest (a truck merged whole: the parked ones).</summary>
    public static void PlaceAtRest(Node3D src, string controlsJson)
    {
        foreach (var (_, mesh, rest) in Load(controlsJson))
            foreach (var n in src.FindChildren($"{mesh}_*", "", true, false))
                if (n is Node3D m) m.Transform = rest * m.Transform;
    }
}
