using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The moving parts of a truck beyond her wheels and hand-worked controls, drawn from her state,
/// for ANY kind that has them (no kind is named here: what she has is in her export's `extras`,
/// tools/export/extras.cjs, and her numbers in her spec):
///
///  - a cab that TIPS forward off her engine (spec `cabTilt`; the web game's TruckView.cabTip):
///    everything that is the cab's (cab_&lt;k&gt;, and the controls, needles and lamps named in
///    `extras.cab.inCab`) hangs in one node on the hinge line, turned at the pump's own pace;
///  - a CRANE (spec `crane`; TruckView's jibTurn, jib, jibInner, jibCable, ram, legs): the head
///    slews, the jib luffs, its inner section runs out, the cable along it stretches, the ram is
///    drawn between its foot and its lug, the stabiliser legs slide out and their jacks go down;
///  - the WINCH'S HOOK (hok), where the model has it, and its cable from the fairlead (or the jib's head).
///
/// Each group is merged into one mesh (one draw call; the Drover: cab 1, crane 6, legs 4, hook 2
/// with its cable).
/// </summary>
public sealed class TruckParts
{
    /// <summary>
    /// The intents the Godot model takes from a control beyond the main list (sim/Simulation.cs):
    /// a control the export found that sends anything else stays drawn in her body, not worked.
    /// </summary>
    public static readonly HashSet<string> SimChannels = new()
    {
        "cabTilt", "jibLeft", "jibRight", "jibUp", "jibDown", "jibOut", "jibIn", "hoistIn", "hoistOut", "legsOut", "legsIn", "ctis", "dome",
        "cbUp", "cbDown", "cb16",
    };

    /// <summary>Whether a control in the export is worked in Godot (the main list's always; an extra one only if the model takes its channel).</summary>
    public static bool Live(string mesh, string channel) => !(mesh.StartsWith("xct") || mesh.StartsWith("xou")) || SimChannels.Contains(channel) || channel is "gpsIn" or "gpsOut";   // (the dash GPS's zoom: scripts/GpsUnit.cs)

    /// <summary>Names of the meshes moved by this class or by Dials.cs (prefix before _&lt;k&gt;).</summary>
    static readonly string[] Own = { "ndl", "inc", "cab", "crn", "jib", "jbm", "jbi", "jbc", "jbr", "lgb", "lgr", "hok" };

    /// <summary>What her export says about her moving parts (cached by file).</summary>
    public sealed class Extras
    {
        public Godot.Collections.Dictionary Raw;
        public readonly HashSet<string> InCab = new();
        /// <summary>Extra controls by mesh name: whether worked (else drawn still in her body, or her cab).</summary>
        public readonly Dictionary<string, bool> ExtraLive = new();
        /// <summary>Each extra control's moving part at rest, in her body's frame (its mesh comes out in its own frame).</summary>
        public readonly Dictionary<string, Transform3D> ExtraRest = new();
        public Vector3 DesignToBody;
    }

    static readonly Dictionary<string, Extras> _cache = new();

    public static Extras Read(string controlsJson)
    {
        if (_cache.TryGetValue(controlsJson, out var x)) return x;
        x = new Extras { Raw = new Godot.Collections.Dictionary() };
        var root = Json.ParseString(Godot.FileAccess.GetFileAsString(controlsJson)).AsGodotDictionary();
        if (root.ContainsKey("extras") && root["extras"].VariantType == Variant.Type.Dictionary) x.Raw = root["extras"].AsGodotDictionary();
        if (x.Raw.ContainsKey("cab")) foreach (var n in x.Raw["cab"].AsGodotDictionary()["inCab"].AsGodotArray()) x.InCab.Add(n.AsString());
        foreach (var list in new[] { "controls", "outside" })
            if (root.ContainsKey(list))
                foreach (var v in root[list].AsGodotArray())
                {
                    var c = v.AsGodotDictionary();
                    string mesh = c["mesh"].AsString();
                    if (!mesh.StartsWith("x")) continue;
                    x.ExtraLive[mesh] = Live(mesh, c["channel"].AsString());
                    var mv = c["moving"].AsGodotDictionary();
                    var q = mv["quaternion"].AsGodotArray();
                    x.ExtraRest[mesh] = M(c["root"].AsGodotArray()) * new Transform3D(new Basis(new Quaternion((float)q[0].AsDouble(), (float)q[1].AsDouble(), (float)q[2].AsDouble(), (float)q[3].AsDouble())), V3(mv["position"].AsGodotArray()));
                }
        if (root.ContainsKey("places") && root["places"].AsGodotDictionary().ContainsKey("designToBody")) x.DesignToBody = V3(root["places"].AsGodotDictionary()["designToBody"].AsGodotArray());
        _cache[controlsJson] = x;
        return x;
    }

    static string Prefix(Node n)
    {
        var s = n.Name.ToString();
        int u = s.IndexOf('_');
        return u < 0 ? s : s.Substring(0, u);
    }

    static bool IsOwn(string pre)
    {
        foreach (var o in Own) if (pre.StartsWith(o) && (pre.Length == o.Length || char.IsDigit(pre[o.Length]))) return true;
        return false;
    }

    /// <summary>Whether a mesh of her model goes into her merged, still body: not a wheel, a worked control, nor anything moved here.</summary>
    public static bool InBody(Node n, Extras x)
    {
        var pre = Prefix(n);
        if (pre.StartsWith("wheel") || pre.StartsWith("ctl") || pre.StartsWith("liv") || pre.StartsWith("mov") || pre.StartsWith("prt") || IsOwn(pre)) return false;
        if (x.ExtraLive.TryGetValue(pre, out bool live)) return !live && !x.InCab.Contains(pre);
        return true;
    }

    /// <summary>Whether a mesh rides in her tipping cab's merged shape (the cab's own, and the extra controls there that are not worked).</summary>
    static bool InCabMesh(Node n, Extras x)
    {
        var pre = Prefix(n);
        if (pre == "cab") return true;
        return x.ExtraLive.TryGetValue(pre, out bool live) && !live && x.InCab.Contains(pre);
    }

    static Vector3 V3(Godot.Collections.Array a) => new((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble());
    /// <summary>A three.js matrix (column-major, 16 numbers) as a transform.</summary>
    public static Transform3D M(Godot.Collections.Array e)
    {
        float E(int i) => (float)e[i].AsDouble();
        return new Transform3D(new Basis(new Vector3(E(0), E(1), E(2)), new Vector3(E(4), E(5), E(6)), new Vector3(E(8), E(9), E(10))), new Vector3(E(12), E(13), E(14)));
    }

    // ---- built for the driven truck ----

    readonly Node3D _body;
    readonly Extras _x;
    readonly VehicleSpec _T;
    /// <summary>Her cab's node on its hinge (null: a cab that does not tip).</summary>
    public Node3D Cab { get; private set; }
    Transform3D _hinge;
    double _tipped;
    Node3D _turn, _jib, _inner, _cable, _ram;
    Vector3 _innerRest, _ramFoot;
    Transform3D _turnRest;
    double _rampAlong, _rampDrop, _cableLen;
    readonly List<(Node3D beam, Node3D ram)> _legs = new();
    // A rotator's (scripts/RotatorRig.cs): her boom's middle section, her four legs (two draw calls, not eight), her lines.
    Node3D _middle;
    readonly List<Transform3D> _legRoots = new();
    MultiMeshInstance3D _beams, _jacks;
    RotatorLines _lines;
    Node3D _hook;
    MeshInstance3D _hookCable, _hookCable2;

    public TruckParts(PackedScene model, Node3D body, string controlsJson, VehicleSpec T)
    {
        _body = body;
        _T = T;
        _x = Read(controlsJson);
        var R = _x.Raw;
        var src = model.Instantiate<Node3D>();
        PlaceStill(src, _x, true);
        bool rotator = RotatorRig.For(T);
        RotatorRig.Dress(src, T, _x.DesignToBody);
        MeshInstance3D Group(Func<Node, bool> keep, string name)
        {
            var m = TruckMerge.Merge(src, keep);
            if (m.Mesh is ArrayMesh am && am.GetSurfaceCount() == 0) { m.Free(); return null; }
            m.Name = name;
            return m;
        }
        Node3D Holder(string name, Node3D parent, Transform3D at, Func<Node, bool> keep)
        {
            var h = new Node3D { Name = name, Transform = at };
            parent.AddChild(h);
            var m = keep != null ? Group(keep, "mesh") : null;
            if (m != null) h.AddChild(m);
            return h;
        }
        bool Is(Node n, string pre) => Prefix(n) == pre;

        if (R.ContainsKey("cab") && T.cabTilt != null)
        {
            _hinge = M(R["cab"].AsGodotDictionary()["hinge"].AsGodotArray());
            Cab = Holder("Cab", body, _hinge, n => InCabMesh(n, _x));
        }
        if (R.ContainsKey("crane") && T.crane != null)
        {
            var C = R["crane"].AsGodotDictionary();
            _turnRest = M(C["turn"].AsGodotArray());
            _turn = Holder("Crane", body, _turnRest, n => Is(n, "crn"));
            _jib = Holder("Jib", _turn, new Transform3D(Basis.Identity, V3(C["jib"].AsGodotArray())), n => Is(n, "jib"));
            if (C["inner"].VariantType != Variant.Type.Nil) { _innerRest = V3(C["inner"].AsGodotArray()); _inner = Holder("Inner", _jib, new Transform3D(Basis.Identity, _innerRest), n => Is(n, "jbi")); }
            if (rotator) _middle = Holder("Middle", _jib, new Transform3D(Basis.Identity, _innerRest), n => Is(n, "jbm"));
            if (!rotator && C["cable"].VariantType != Variant.Type.Nil) _cable = Holder("JibCable", _jib, new Transform3D(Basis.Identity, V3(C["cable"].AsGodotArray())), n => Is(n, "jbc"));
            _cableLen = C["cableLength"].AsDouble();
            if (C["ramFoot"].VariantType != Variant.Type.Nil)
            {
                _ramFoot = V3(C["ramFoot"].AsGodotArray());
                _ram = Holder("Ram", _turn, new Transform3D(Basis.Identity, _ramFoot), n => Is(n, "jbr"));
                var ra = C["ramAt"].AsGodotDictionary();
                _rampAlong = rotator ? RotatorRig.RAM_ALONG : ra["along"].AsDouble(); _rampDrop = rotator ? RotatorRig.RAM_DROP : ra["drop"].AsDouble();
            }
            int s = 0;
            if (rotator)
            {
                _legRoots.AddRange(LegRoots(C, T));
                MultiMeshInstance3D Legs(string pre)
                {
                    var m = Group(n => Is(n, pre), "leg");
                    var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = m.Mesh, InstanceCount = _legRoots.Count };
                    m.Free();
                    var i = new MultiMeshInstance3D { Name = pre, Multimesh = mm, CustomAabb = new Aabb(new Vector3(-6, -4, -6), new Vector3(12, 8, 12)) };
                    body.AddChild(i);
                    return i;
                }
                _beams = Legs("lgb1");
                _jacks = Legs("lgr1");
            }
            else foreach (var l in C["legs"].AsGodotArray())
            {
                var root = Holder($"Leg{s}", body, M(l.AsGodotDictionary()["root"].AsGodotArray()), null);
                int side = s;
                var beam = Holder("Beam", root, Transform3D.Identity, n => Is(n, $"lgb{side}"));
                var ram = Holder("Jack", root, Transform3D.Identity, n => Is(n, $"lgr{side}"));
                _legs.Add((beam, ram));
                s++;
            }
        }
        // (A kind exported before the hook was (the Scout's and the Laird's models): a plain forged hook drawn here
        // in its place, so her winch's hook can be seen and taken on foot. One draw call, as the exported one.)
        if (R.ContainsKey("hook") || (T.winch != null && !T.noWinch))
        {
            // (The hook and its cable hang in the world, not on her: put under her parent.)
            _hook = new Node3D { Name = "Hook" };
            body.GetParent().AddChild(_hook);
            if (rotator)
            {
                var own = R.ContainsKey("hook") ? Group(n => Is(n, "hok"), "mesh") : PlainHook();
                if (own.MaterialOverride != null) own.Mesh.SurfaceSetMaterial(0, own.MaterialOverride);
                _lines = new RotatorLines(body.GetParent(), T, own.Mesh);
                own.Free();
                src.Free();
                return;
            }
            var m = R.ContainsKey("hook") ? Group(n => Is(n, "hok"), "mesh") : PlainHook();
            if (m != null) _hook.AddChild(m);
            _hookCable = new MeshInstance3D
            {
                Name = "HookCable",
                Mesh = new CylinderMesh { TopRadius = 0.011f, BottomRadius = 0.011f, Height = 1, RadialSegments = 5, Rings = 1, CapTop = false, CapBottom = false },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0x55 / 255f, 0x58 / 255f, 0x5c / 255f), Roughness = 0.6f },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            body.GetParent().AddChild(_hookCable);
            // (Through a snatch block the cable runs in two lines: fairlead to block, block to hook.)
            _hookCable2 = new MeshInstance3D { Name = "HookCable2", Mesh = _hookCable.Mesh, MaterialOverride = _hookCable.MaterialOverride, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            body.GetParent().AddChild(_hookCable2);
        }
        src.Free();
    }

    /// <summary>
    /// A plain forged hook in the exported hook's frame (its eye up at the origin along +y when hung, the hook's bow
    /// below): a shank, the bow and the eye in one mesh, for a kind whose model has none of its own.
    /// </summary>
    static MeshInstance3D PlainHook()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Add(Mesh mesh, Transform3D at) => st.AppendFrom(mesh, 0, at);
        Add(new TorusMesh { InnerRadius = 0.022f, OuterRadius = 0.04f, Rings = 10, RingSegments = 6 }, new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), new Vector3(0, -0.02f, 0)));
        Add(new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.018f, Height = 0.1f, RadialSegments = 8, Rings = 1 }, new Transform3D(Basis.Identity, new Vector3(0, -0.1f, 0)));
        Add(new TorusMesh { InnerRadius = 0.035f, OuterRadius = 0.065f, Rings = 12, RingSegments = 6 }, new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), new Vector3(0.03f, -0.19f, 0)));
        return new MeshInstance3D
        {
            Name = "mesh",
            Mesh = st.Commit(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.3f, 0.3f), Metallic = 0.6f, Roughness = 0.5f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <summary>The node a part of hers named `mesh` (a control's, a needle's) hangs in: her tipping cab if it rides it, else her body.</summary>
    public Node3D ParentOf(string mesh) => Cab != null && _x.InCab.Contains(mesh) ? Cab : _body;

    /// <summary>A place in her body's frame, in the frame of the node `ParentOf(mesh)` gives.</summary>
    /// <summary>A place of her body's frame in her tipping cab's frame (or her body's, with no such cab).</summary>
    public Transform3D InCabFrame(Transform3D bodyFrame) => Cab != null ? _hinge.AffineInverse() * bodyFrame : bodyFrame;
    public Transform3D Into(string mesh, Transform3D bodyFrame) => ParentOf(mesh) == Cab && Cab != null ? _hinge.AffineInverse() * bodyFrame : bodyFrame;

    public Extras Data => _x;

    /// <summary>Puts each control that rides her tipping cab into the cab's node (keeping where it is).</summary>
    public void TakeIntoCab(IEnumerable<Control> controls)
    {
        if (Cab == null) return;
        foreach (var c in controls)
            if (_x.InCab.Contains(c.Mesh))
            {
                var tr = c.Root.Transform;
                c.Root.GetParent().RemoveChild(c.Root);
                Cab.AddChild(c.Root);
                c.Root.Transform = _hinge.AffineInverse() * tr;
            }
    }

    /// <summary>Each leg's root (body's frame): the exported pair, and a rotator's front pair as those further forward.</summary>
    static List<Transform3D> LegRoots(Godot.Collections.Dictionary C, VehicleSpec T)
    {
        var roots = new List<Transform3D>();
        foreach (var l in C["legs"].AsGodotArray()) roots.Add(M(l.AsGodotDictionary()["root"].AsGodotArray()));
        if (RotatorRig.For(T) && T.crane.legs?.frontZ is double z)
            for (int k = 0; k < 2; k++) roots.Add(roots[k].TranslatedLocal(new Vector3(0, 0, (float)(z - T.crane.legs.at[2]))));
        return roots;
    }

    /// <summary>A length of cable drawn straight from `a` to `b`.</summary>
    static void Line(MeshInstance3D m, Vector3 a, Vector3 b)
    {
        var run = a - b;
        float len = run.Length();
        m.Visible = len > 0.05f;
        if (!m.Visible) return;
        var dir = run / len;
        var axis = Vector3.Up.Cross(dir);
        var q = axis.LengthSquared() < 1e-10f ? Quaternion.Identity : new Quaternion(axis.Normalized(), Vector3.Up.AngleTo(dir));
        m.GlobalTransform = new Transform3D(new Basis(q) * Basis.FromScale(new Vector3(1, len, 1)), (a + b) / 2);
    }

    /// <summary>Each frame, after her body is placed: cab, crane, legs, hook. `fairlead` and `hook`: world places from the model.</summary>
    public void Update(TruckState t, double dt, double[] fairlead, double[] hookAt, Simulation sim = null)
    {
        var tilt = _T.cabTilt;
        if (Cab != null && tilt != null)
        {
            // A cab that tips: forward about its hinge, at the pump's own pace (TruckView: cabTip.rotation.x = -tipped).
            double want = t.bonnet[0] ? tilt.deg * Math.PI / 180 : 0;
            double step = tilt.rate * Math.PI / 180 * dt;
            _tipped += Math.Clamp(want - _tipped, -step, step);
            Cab.Transform = _hinge * new Transform3D(new Basis(Vector3.Right, (float)-_tipped), Vector3.Zero);
        }
        if (_turn != null && t.jib != null)
        {
            _turn.Transform = _turnRest * new Transform3D(new Basis(Vector3.Up, (float)t.jib.slew), Vector3.Zero);
            _jib.Basis = new Basis(Vector3.Right, (float)-t.jib.luff);
            double ext = t.jib.ext;
            if (_middle != null) _middle.Position = _innerRest + new Vector3(0, 0, (float)ext / 2);
            if (_inner != null) _inner.Position = _innerRest + new Vector3(0, 0, (float)ext);
            if (_cable != null) _cable.Scale = new Vector3(1, 1, (float)((_cableLen + ext) / _cableLen));
            if (_ram != null)
            {
                // The ram: from its foot on the head to its lug under the jib, wherever the jib has got to.
                _ram.Transform = RamAt(_ramFoot, _rampAlong, _rampDrop, t.jib.luff);
            }
            var L = _T.crane.legs;
            if (_beams != null)
                for (int s = 0; s < _legRoots.Count && s < t.jib.legs.Length; s++)
                {
                    double e = t.jib.legs[s];
                    // (Drawn as her right one, turned round for her left.)
                    var root = _legRoots[s] * new Transform3D(s % 2 == 0 ? new Basis(Vector3.Up, Mathf.Pi) : Basis.Identity, Vector3.Zero);
                    var o = new Vector3((float)Math.Min(e, L.reach), 0, 0);
                    _beams.Multimesh.SetInstanceTransform(s, root.TranslatedLocal(o));
                    _jacks.Multimesh.SetInstanceTransform(s, root.TranslatedLocal(o + Vector3.Down * (float)Math.Max(0, e - L.reach)));
                }
            else if (L != null)
                for (int s = 0; s < _legs.Count && s < 2; s++)
                {
                    // Out on the beam, then the jack down (vehicle.ts legFoot).
                    double e = t.jib.legs[s];
                    float o = (float)(Math.Min(e, L.reach) * (s == 0 ? -1 : 1));
                    _legs[s].beam.Position = new Vector3(o, 0, 0);
                    _legs[s].ram.Position = new Vector3(o, (float)-Math.Max(0, e - L.reach), 0);
                }
        }
        if (_lines != null && sim != null) { _lines.Update(sim, t, _turn, _inner); return; }
        if (_hook != null)
        {
            var h = new Vector3((float)hookAt[0], (float)hookAt[1], (float)hookAt[2]);
            var f = new Vector3((float)fairlead[0], (float)fairlead[1], (float)fairlead[2]);
            if (t.winch.hook == "home" && t.jib == null)
                _hook.GlobalTransform = new Transform3D(_body.GlobalBasis * new Basis(Vector3.Right, -Mathf.Pi / 2), h);
            else
            {
                // Away from her (or hanging from a jib): its eye toward where the cable comes from.
                var up = f - h;
                var dir = up.LengthSquared() > 1e-8f ? up.Normalized() : Vector3.Up;
                var axis = Vector3.Up.Cross(dir);
                var q = axis.LengthSquared() < 1e-10f ? (dir.Y > 0 ? Quaternion.Identity : new Quaternion(Vector3.Right, Mathf.Pi)) : new Quaternion(axis.Normalized(), Vector3.Up.AngleTo(dir));
                _hook.GlobalTransform = new Transform3D(new Basis(q), h);
            }
            // Its cable, straight from the fairlead (the jib's head) to the hook; or by way of a snatch block.
            var via = t.winch.via?.at;
            if (via != null)
            {
                var b = new Vector3((float)via[0], (float)via[1], (float)via[2]);
                Line(_hookCable, f, b);
                Line(_hookCable2, b, h);
            }
            else
            {
                Line(_hookCable, f, h);
                _hookCable2.Visible = false;
            }
        }
    }

    /// <summary>
    /// The extra controls that are not worked here, put where they stand in a freshly loaded model
    /// (their meshes come out in their own frames): in her body's frame, or (`cabFrame`) in her tipping cab's.
    /// </summary>
    public static void PlaceStill(Node3D src, Extras x, bool cabFrame)
    {
        Transform3D hinge = x.Raw.ContainsKey("cab") ? M(x.Raw["cab"].AsGodotDictionary()["hinge"].AsGodotArray()) : Transform3D.Identity;
        foreach (var (mesh, live) in x.ExtraLive)
        {
            if (live) continue;
            var at = cabFrame && x.InCab.Contains(mesh) ? hinge.AffineInverse() * x.ExtraRest[mesh] : x.ExtraRest[mesh];
            foreach (var n in src.FindChildren($"{mesh}_*", "", true, false))
                if (n is Node3D m && Prefix(m) == mesh) m.Transform = at;
        }
    }

    // ---- a truck merged whole (the parked ones) ----

    /// <summary>
    /// Her moving parts put where they stand at rest in a freshly loaded model, for a truck merged
    /// whole: the cab down, the crane stowed as exported, the needles at rest, the legs in. The
    /// hook (which hangs in the world) is left out.
    /// </summary>
    /// <summary>The ram, in the turntable's frame: from its foot on the head to its lug under the jib at this luff.</summary>
    static Transform3D RamAt(Vector3 foot, double along, double drop, double l)
    {
        var to = new Vector3(0, (float)(along * Math.Sin(l) - drop * Math.Cos(l)), (float)(along * Math.Cos(l) + drop * Math.Sin(l))) - foot;
        float len = to.Length();
        var dir = to / len;
        var axis = Vector3.Up.Cross(dir);
        var q = axis.LengthSquared() < 1e-10f ? Quaternion.Identity : new Quaternion(axis.Normalized(), Vector3.Up.AngleTo(dir));
        return new Transform3D(new Basis(q) * Basis.FromScale(new Vector3(1, len, 1)), foot);
    }

    public static void PlaceAtRest(Node3D src, string controlsJson, string kind = null)
    {
        var x = Read(controlsJson);
        var T = Sim.Data.Pack(kind ?? Drive.Kind).spec;
        RotatorRig.Dress(src, T, x.DesignToBody);
        var R = x.Raw;
        void Place(string pre, Transform3D at)
        {
            foreach (var n in src.FindChildren($"{pre}_*", "", true, false))
                if (n is Node3D m && Prefix(m) == pre) m.Transform = at;
        }
        Transform3D cab = Transform3D.Identity;
        if (R.ContainsKey("cab")) { cab = M(R["cab"].AsGodotDictionary()["hinge"].AsGodotArray()); Place("cab", cab); }
        if (R.ContainsKey("dials"))
            foreach (var d in R["dials"].AsGodotArray()) { var dd = d.AsGodotDictionary(); Place(dd["mesh"].AsString(), M(dd["root"].AsGodotArray())); }
        if (R.ContainsKey("crane"))
        {
            var C = R["crane"].AsGodotDictionary();
            // Stowed as the live one starts (vehicle.ts newTruck: slew stowDeg, luff startDeg).
            var cr = T.crane;
            float slew = (float)((cr?.stowDeg ?? 0) * Math.PI / 180), luff = (float)((cr?.startDeg ?? 0) * Math.PI / 180);
            var turn = M(C["turn"].AsGodotArray()) * new Transform3D(new Basis(Vector3.Up, slew), Vector3.Zero);
            var jib = turn * new Transform3D(new Basis(Vector3.Right, -luff), V3(C["jib"].AsGodotArray()));
            Place("crn", turn);
            Place("jib", jib);
            if (C["inner"].VariantType != Variant.Type.Nil) Place("jbi", jib * new Transform3D(Basis.Identity, V3(C["inner"].AsGodotArray())));
            if (C["inner"].VariantType != Variant.Type.Nil) Place("jbm", jib * new Transform3D(Basis.Identity, V3(C["inner"].AsGodotArray())));
            if (C["cable"].VariantType != Variant.Type.Nil) Place("jbc", jib * new Transform3D(Basis.Identity, V3(C["cable"].AsGodotArray())));
            if (C["ramFoot"].VariantType != Variant.Type.Nil)
            {
                var ra = C["ramAt"].AsGodotDictionary();
                Place("jbr", turn * RamAt(V3(C["ramFoot"].AsGodotArray()), RotatorRig.For(T) ? RotatorRig.RAM_ALONG : ra["along"].AsDouble(), RotatorRig.For(T) ? RotatorRig.RAM_DROP : ra["drop"].AsDouble(), luff));
            }
            int s = 0;
            foreach (var r in LegRoots(C, T)) { Place($"lgb{s}", r); Place($"lgr{s}", r); s++; }
        }
        foreach (var n in src.FindChildren("hok_*", "", true, false)) n.Free();
        PlaceStill(src, x, false);
    }
}
