using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The trucks in the model that you are not driving, drawn as the model has them: any id, any kind
/// exported from the web game (data/&lt;kind&gt;.glb), as many as there are. Each is her body merged
/// whole as she stands at rest (her controls, panels and hook at home: one shape a kind, shared) and her
/// wheels apart, each turned and hung on its spring as the model says, so she rolls, tips and lies on
/// her side as she is. Her doors, bonnet, cable and dials are not drawn moving (the one you drive has those).
/// Draw calls: her body's surfaces plus one a wheel (the Ranger: about 12 + 4).
/// </summary>
public partial class OtherTrucks : Node3D
{
    sealed class Shape { public Mesh body, wheel; public Vector3 d2b; }
    sealed class Look
    {
        public string kind;
        public Node3D body;
        public List<Node3D> holders = new();
        public List<MeshInstance3D> tyres = new();
        public double[] spin, prevPos = new double[3], prevQuat = new double[4];
        public Kit kit;
        public VehicleSpec T;
        public Vector3 d2b;
        /// <summary>A rumoured wreck: drawn only this near (m; 0: always), her flat tyres pressed down.</summary>
        public bool wreck;
        /// <summary>Drawn whole by her rig just now.</summary>
        public bool hidden;
    }

    /// <summary>Your eyes (world), set each frame, and how near a wreck must be to be drawn (m): scripts/RumourWorld.cs.</summary>
    public Vector3 Eye;
    public double WreckRange = 450;

    readonly Dictionary<string, Shape> _shapes = new();
    readonly Dictionary<string, Look> _looks = new();
    readonly List<string> _gone = new();

    /// <summary>A truck's design frame in the world as she is drawn now, or null if she is not drawn here.</summary>
    public Transform3D? DesignOf(string id) => id != null && _looks.TryGetValue(id, out var l) ? l.body.GlobalTransform * new Transform3D(Basis.Identity, l.d2b) : null;

    /// <summary>Her body as drawn (for the hands' rings and checks), or null.</summary>
    public Node3D Body(string id) => _looks.TryGetValue(id, out var l) ? l.body : null;

    /// <summary>A look for every truck of the model but those drawn whole elsewhere (`skip`: scripts/TruckRig.cs; one made before is hidden), and none for one gone; before each tick, where each was.</summary>
    public void Sync(Simulation sim, HashSet<string> skip)
    {
        _gone.Clear();
        foreach (var id in _looks.Keys) if (!sim.trucks.TryGetValue(id, out var t) || t.spec != _looks[id].kind) _gone.Add(id);
        foreach (var id in _gone) { _looks[id].body.QueueFree(); _looks.Remove(id); }
        foreach (var t in sim.trucks.Values)
        {
            if (skip.Contains(t.id) || _looks.ContainsKey(t.id) || !Drive.Exported(t.spec)) continue;
            _looks[t.id] = Make(t);
        }
        foreach (var (id, l) in _looks)
        {
            l.hidden = skip.Contains(id);
            var t = sim.trucks[id];
            Array.Copy(t.pos, l.prevPos, 3);
            Array.Copy(t.quat, l.prevQuat, 4);
        }
    }

    Look Make(TruckState t)
    {
        var T = Data.SpecOf(t);
        var shape = ShapeOf(t.spec, T);
        var l = new Look { kind = t.spec, T = T, kit = Kit.Of(T), d2b = shape.d2b, spin = new double[t.wheels.Count] };
        l.body = new Node3D { Name = t.id };
        AddChild(l.body);
        l.wreck = t.wreck != null;
        var body = new MeshInstance3D { Mesh = l.wreck ? WreckBody(t, T) : shape.body, Name = "Body" };
        if (l.wreck) WreckLook.Dress(body, t);
        l.body.AddChild(body);
        Cel.Ink(body);
        bool tracked = T.track != null;
        for (int i = 0; i < t.wheels.Count; i++)
        {
            var holder = new Node3D { Name = $"Wheel{i}" };
            var tyre = new MeshInstance3D { Mesh = shape.wheel, Name = "Tyre", Visible = !tracked && shape.wheel != null };
            holder.AddChild(tyre);
            l.body.AddChild(holder);
            l.holders.Add(holder);
            l.tyres.Add(tyre);
            if (!l.wreck || tracked) continue;
            // (Let down, as the one you drive has hers: shaders/tyre.gdshader.)
            tyre.MaterialOverride = TyreOf(t.spec, T);
            tyre.SetInstanceShaderParameter("tyre_flat", (float)(T.tyre.flatDrop * (1 - t.wheels[i].pressure)));
            tyre.SetInstanceShaderParameter("tyre_age", WreckLook.TyreAge(t));
        }
        Array.Copy(t.pos, l.prevPos, 3);
        Array.Copy(t.quat, l.prevQuat, 4);
        return l;
    }

    readonly Dictionary<string, ShaderMaterial> _tyreMats = new();
    ShaderMaterial TyreOf(string kind, VehicleSpec T)
    {
        if (_tyreMats.TryGetValue(kind, out var m)) return m;
        m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/tyre.gdshader") };
        m.SetShaderParameter("tyre_r", (float)T.wheel.radius);
        m.SetShaderParameter("tyre_rim", (float)(Data.Pack(kind).works?.wheel?.rim ?? 0.3));
        return _tyreMats[kind] = m;
    }

    ArrayMesh WreckBody(TruckState t, VehicleSpec T)
    {
        var src = AtRest(t.spec, T, false);
        var m = WreckLook.Body(src, t);
        src.Free();
        return m;
    }

    /// <summary>A kind's model with everything on her in its place at rest.</summary>
    static Node3D AtRest(string kind, VehicleSpec T, bool tracked)
    {
        string path = Drive.ControlsPathOf(kind);
        var src = GD.Load<PackedScene>(Drive.ModelPath(kind)).Instantiate<Node3D>();
        ControlData.PlaceAtRest(src, Drive.ControlsData(kind));
        EngineBay.PlaceAtRest(src, path);
        PartHands.PlaceAtRest(src, path, kind);
        // (A tracked kind's road wheels and tracks stand in her shape at rest: they do not turn here.)
        if (tracked) { Drive.RestWheels(src, T); src.AddChild(TrackGear.AtRest(kind, T)); }
        TruckParts.PlaceAtRest(src, path, kind);
        Movers.PlaceAtRest(src, path);
        return src;
    }

    /// <summary>A kind's shapes, made once: everything on her at rest but her wheels, merged; one wheel.</summary>
    Shape ShapeOf(string kind, VehicleSpec T)
    {
        if (_shapes.TryGetValue(kind, out var s)) return s;
        bool tracked = T.track != null && TrackGear.Exported(kind);
        var src = AtRest(kind, T, tracked);
        var body = TruckMerge.Merge(src, n => tracked || Drive.WheelIndex(n) < 0);
        var wheel = tracked ? null : TruckMerge.Merge(src, n => Drive.WheelIndex(n) == 0);
        src.Free();
        s = new Shape { body = body.Mesh, wheel = wheel?.Mesh, d2b = PartHands.D2B(Drive.ControlsPathOf(kind)) };
        body.Free();
        wheel?.Free();
        _shapes[kind] = s;
        return s;
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>Each drawn between the last two ticks (`alpha` of the way), her wheels turned by `dt`.</summary>
    public void Draw(Simulation sim, double alpha, double dt)
    {
        float a = (float)Math.Clamp(alpha, 0, 1);
        foreach (var (id, l) in _looks)
        {
            if (!sim.trucks.TryGetValue(id, out var t)) continue;
            l.body.Visible = !l.hidden;
            if (l.hidden) continue;
            if (l.wreck)
            {
                bool near = V(t.pos).DistanceTo(Eye) < WreckRange;
                l.body.Visible = near;
                if (!near) continue;
            }
            var q0 = new Quaternion((float)l.prevQuat[0], (float)l.prevQuat[1], (float)l.prevQuat[2], (float)l.prevQuat[3]);
            var q1 = new Quaternion((float)t.quat[0], (float)t.quat[1], (float)t.quat[2], (float)t.quat[3]);
            l.body.GlobalTransform = new Transform3D(new Basis(q0.Slerp(q1, a).Normalized()), V(l.prevPos).Lerp(V(t.pos), a));
            for (int i = 0; i < l.holders.Count && i < t.wheels.Count; i++)
            {
                var w = t.wheels[i];
                var m = l.kit.MOUNTS[i].p;
                bool left = i % 2 == 0;
                l.spin[i] += Math.Clamp(w.omega * dt, -1.2, 1.2);
                l.holders[i].Position = new Vector3((float)m.x, (float)(m.y - w.length), (float)m.z);
                l.holders[i].Rotation = new Vector3(0, (float)(-w.steer + (left ? Math.PI : 0)), 0);
                l.tyres[i].Rotation = new Vector3((float)(left ? l.spin[i] : -l.spin[i]), 0, 0);
                if (l.wreck) l.tyres[i].SetInstanceShaderParameter("tyre_spin", l.tyres[i].Rotation.X);
            }
        }
    }
}
