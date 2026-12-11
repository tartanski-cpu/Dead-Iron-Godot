using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Her dials (the web game's TruckView needles, inclinometer and warning lamps, truck/dials.ts),
/// for any kind: the faces are in her merged body (or cab); here each needle (ndl&lt;i&gt;) turns
/// from what the gauge reads (sim/Gauges.cs), eased so it swings rather than jumps, each
/// inclinometer silhouette (inc&lt;i&gt;) tilts as she does, and the three warning lamps (oil, water,
/// charge) light. Where each is comes from her export's `extras.dials` and `extras.lamps`.
///
/// Cost: one draw call a needle (the Ranger 4 to 6, the Drover 6) and silhouette (2), one for the
/// three lamps together.
/// </summary>
public sealed class Dials
{
    readonly List<(Node3D node, string read)> _dials = new();
    readonly double[] _now;
    double _roll, _pitch;
    readonly VehicleSpec _T;
    // The lamps: one mesh of three discs, its colours set from the state (rebuilt only when one changes).
    readonly MeshInstance3D _lamps;
    readonly List<(string id, Vector3 at, Vector3 outward, float r)> _lampAt = new();
    int _lampState = -1;
    static readonly Dictionary<string, Color> LampColour = new() { ["oil"] = new Color(0xff / 255f, 0xb0 / 255f, 0x20 / 255f), ["temp"] = new Color(1, 0x30 / 255f, 0x18 / 255f), ["charge"] = new Color(1, 0x30 / 255f, 0x18 / 255f) };

    public Dials(PackedScene model, TruckParts parts, VehicleSpec T)
    {
        _T = T;
        var R = parts.Data.Raw;
        var src = model.Instantiate<Node3D>();
        if (R.ContainsKey("dials"))
            foreach (var v in R["dials"].AsGodotArray())
            {
                var d = v.AsGodotDictionary();
                string mesh = d["mesh"].AsString();
                var m = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith(mesh + "_"));
                if (m.Mesh is ArrayMesh am && am.GetSurfaceCount() == 0) { m.Free(); continue; }
                // (The needles' paint makes its own light, as the web game's MeshBasicMaterial.)
                for (int s = 0; s < m.Mesh.GetSurfaceCount(); s++)
                    if (m.Mesh.SurfaceGetMaterial(s) is StandardMaterial3D sm) sm.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                m.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                var node = new Node3D { Name = "dial_" + mesh, Transform = parts.Into(mesh, TruckParts.M(d["root"].AsGodotArray())) };
                parts.ParentOf(mesh).AddChild(node);
                node.AddChild(m);
                _dials.Add((node, d["read"].AsString()));
            }
        src.Free();
        _now = new double[_dials.Count];
        if (R.ContainsKey("lamps"))
        {
            foreach (var v in R["lamps"].AsGodotArray())
            {
                var d = v.AsGodotDictionary();
                var a = d["at"].AsGodotArray(); var o = d["out"].AsGodotArray();
                _lampAt.Add((d["id"].AsString(), new Vector3((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble()), new Vector3((float)o[0].AsDouble(), (float)o[1].AsDouble(), (float)o[2].AsDouble()), (float)d["radius"].AsDouble()));
            }
            // (They are on her dash, so in her cab if it tips: the dials' first needle says which.)
            string any = _dials.Count > 0 ? R["dials"].AsGodotArray()[0].AsGodotDictionary()["mesh"].AsString() : "";
            _lamps = new MeshInstance3D
            {
                Name = "WarningLamps",
                Transform = parts.Into(any, Transform3D.Identity),
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            parts.ParentOf(any).AddChild(_lamps);
        }
    }

    public void Update(TruckState t, double dt)
    {
        var g = Gauges.Read(t);
        double tyres = 0;
        foreach (var w in t.wheels) tyres += w.pressure;
        tyres /= Math.Max(1, t.wheels.Count);
        var D = _T.dash;
        var inc = Gauges.Incline(t.quat);
        double k = Math.Min(1, dt * D.inclineEase);
        _roll += (inc.roll - _roll) * k;
        _pitch += (inc.pitch - _pitch) * k;
        for (int i = 0; i < _dials.Count; i++)
        {
            var (node, read) = _dials[i];
            if (read == "roll") { node.GetChild<Node3D>(0).Rotation = new Vector3(0, 0, (float)(-_roll * Math.PI / 180)); continue; }
            if (read == "pitch") { node.GetChild<Node3D>(0).Rotation = new Vector3(0, 0, (float)(_pitch * Math.PI / 180)); continue; }
            double want = read switch
            {
                "oil" => g.oil / 6,
                "temp" => (g.coolant - 40) / 80,
                "volts" => (g.volts - 16) / 16,
                "fuel" => g.fuel,
                "rpm" => g.rpm / D.revMax,
                "tyres" => tyres * D.tyreBar / 4,
                _ => 0,
            };
            _now[i] += (Math.Clamp(want, 0, 1) - _now[i]) * Math.Min(1, dt * 5);
            node.GetChild<Node3D>(0).Rotation = new Vector3(0, 0, (float)(2.1 - _now[i] * 4.2));
        }
        if (_lamps == null) return;
        int state = (g.lampOil ? 1 : 0) | (g.lampTemp ? 2 : 0) | (g.lampCharge ? 4 : 0) | (t.master ? 8 : 0);
        if (state == _lampState) return;
        _lampState = state;
        // Lit, its colour; unlit, a dim glass (truck/dials.ts: 0.16 of it).
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (id, at, outward, r) in _lampAt)
        {
            bool on = id == "oil" ? g.lampOil : id == "temp" ? g.lampTemp : g.lampCharge;
            var c = LampColour[id] * (on ? 1f : 0.16f);
            c.A = 1;
            var n = outward.Normalized();
            var u = n.Cross(Vector3.Right).LengthSquared() > 1e-4f ? n.Cross(Vector3.Right).Normalized() : n.Cross(Vector3.Up).Normalized();
            var v = n.Cross(u);
            var centre = at + n * 0.0005f;
            const int seg = 10;
            for (int s = 0; s < seg; s++)
            {
                float a0 = s * Mathf.Tau / seg, a1 = (s + 1) * Mathf.Tau / seg;
                foreach (var p in new[] { centre, centre + (u * Mathf.Cos(a1) + v * Mathf.Sin(a1)) * r, centre + (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)) * r })
                {
                    st.SetColor(c);
                    st.SetNormal(n);
                    st.AddVertex(p);
                }
            }
        }
        _lamps.Mesh = st.Commit();
    }
}
