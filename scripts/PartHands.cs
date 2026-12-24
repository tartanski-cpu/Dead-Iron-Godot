using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// STAGE 5 step 3: the parts that come off her by hand (the web game's app/partHands.ts and
/// app/bolting.ts, the part of them the engine bay needs; the rules are sim/Loose.cs). So far her
/// starter, radiator and bonnet top: each is drawn on its own (prt&lt;i&gt;, tools/export/truck.cjs),
/// on her at its place, in a hand, or lying on the ground; their bolts' heads are drawn while in.
///
/// The spanner turns a bolt out (or back in) held on it for `parts.boltTime` s (the toolkit's: VR
/// the trigger held with its jaws at the bolt, desktop the click held on it). A part with all its
/// bolts out is taken off by an empty hand (VR a grip on it; desktop a click on it), and goes back on
/// offered up to its place (a pale copy shows where), loose: its bolts to be put in again. Let go
/// anywhere else, it lies on the ground, where a hand picks it up again.
/// Nothing here says what is wrong with her.
/// </summary>
public sealed class PartHands
{
    sealed class Shape
    {
        public string place, label;
        public Mesh mesh;
        public MeshInstance3D onHer, ghost;
        /// <summary>Her place's grip in her body's frame; the part's box about its grip.</summary>
        public Vector3 grip;
        public Aabb box;
        /// <summary>Each bolt in her body's frame and which way its head faces.</summary>
        public Vector3[] bolts, normals;
        /// <summary>How it lies on the ground (the web game's lieOf): turned, and its grip that high.</summary>
        public Basis lie;
        public float lift;
    }

    readonly Simulation _sim;
    readonly Node3D _body;
    readonly Node _parent;
    readonly string _me;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    readonly Dictionary<string, Shape> _shapes = new();
    /// <summary>
    /// The loose parts drawn, one set for the game whichever truck you are at; and every kind's parts' shapes, as
    /// its first truck was made ready (a part off one kind lies about, or is held, beside a truck of another).
    /// </summary>
    static readonly Dictionary<string, MeshInstance3D> _loose = new();
    static readonly Dictionary<(string kind, string place), Shape> _all = new();
    static Shape Of(LoosePart o) => _all.GetValueOrDefault((o.kind, o.place));
    readonly MultiMeshInstance3D _heads;
    readonly StandardMaterial3D _ghostMat;
    readonly bool[] _gripWas = new bool[2];
    /// <summary>Desktop: the part or place under the look (for the click and the readout).</summary>
    string _deskOn, _deskLying;
    static PartsConfig PC => Data.Config.parts;

    /// <summary>The places drawn apart in her export (controls.json `parts`).</summary>
    public static IEnumerable<(string id, string mesh)> Exported(string controlsJson)
    {
        var raw = Json.ParseString(Godot.FileAccess.GetFileAsString(controlsJson)).AsGodotDictionary();
        if (!raw.ContainsKey("parts")) yield break;
        foreach (var v in raw["parts"].AsGodotArray())
        {
            var d = v.AsGodotDictionary();
            yield return (d["id"].AsString(), d["mesh"].AsString());
        }
    }

    public static Vector3 D2B(string controlsJson)
    {
        var raw = Json.ParseString(Godot.FileAccess.GetFileAsString(controlsJson)).AsGodotDictionary();
        var a = raw["places"].AsGodotDictionary()["designToBody"].AsGodotArray();
        return new Vector3((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble());
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>The parts apart put on her at their places, in a freshly loaded model (a truck merged whole: the parked ones, the menu's).</summary>
    public static void PlaceAtRest(Node3D src, string controlsJson, string kind)
    {
        if (!Godot.FileAccess.FileExists(controlsJson)) return;
        var d2b = D2B(controlsJson);
        foreach (var (id, mesh) in Exported(controlsJson))
        {
            var p = Loose.PlaceOf(kind, id);
            if (p == null) continue;
            foreach (var n in src.FindChildren($"{mesh}_*", "", true, false))
                if (n is Node3D m) m.Position = V(p.grip) + d2b;
        }
    }

    public PartHands(Simulation sim, TruckState t, PackedScene model, Node3D body, string controlsJson, Node parent, string me, Func<float, float, float> ground, Action<string, double, string, double[]> say)
    {
        _sim = sim;
        _body = body;
        _parent = parent;
        _me = me;
        _ground = ground;
        _say = say;
        // (A new game's first truck: the last game's loose parts went with its scene.)
        foreach (var id in _loose.Keys.Where(id => !GodotObject.IsInstanceValid(_loose[id]) || !_loose[id].IsInsideTree()).ToList()) _loose.Remove(id);
        _ghostMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.75f, 0.9f, 0.85f, 0.35f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        var d2b = D2B(controlsJson);
        var src = model.Instantiate<Node3D>();
        int bolts = 0;
        foreach (var (id, mesh) in Exported(controlsJson))
        {
            var p = Loose.PlaceOf(t.spec, id);
            if (p == null) continue;
            string pre = $"{mesh}_";
            var mi = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith(pre));
            if (mi.Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) { mi.Free(); continue; }
            var s = new Shape { place = id, label = p.label ?? id, mesh = mi.Mesh, grip = V(p.grip) + d2b, box = mi.Mesh.GetAabb() };
            mi.Free();
            s.onHer = new MeshInstance3D { Mesh = s.mesh, Position = s.grip, Name = $"part_{id}" };
            body.AddChild(s.onHer);
            s.ghost = new MeshInstance3D { Mesh = s.mesh, Position = s.grip, MaterialOverride = _ghostMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            body.AddChild(s.ghost);
            // Each bolt's head faces out of the part's nearest face.
            var faces = Faces(am);
            s.bolts = p.bolts.Select(b => V(b) + d2b).ToArray();
            s.normals = p.bolts.Select(b => Facing(faces, V(b) - V(p.grip))).ToArray();
            bolts += s.bolts.Length;
            (s.lie, s.lift) = Lie(s.box);
            _shapes[id] = s;
            _all.TryAdd((t.spec, id), new Shape { place = s.place, label = s.label, mesh = s.mesh, box = s.box, lie = s.lie, lift = s.lift });
        }
        src.Free();
        GD.Print($"[parts] drawn apart: {string.Join(", ", _shapes.Keys)} ({bolts} bolts)");
        // Every bolt's head: one draw call (a short hexagon; hidden ones are scaled to nothing).
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = bolts,
            Mesh = new CylinderMesh { TopRadius = 0.011f, BottomRadius = 0.011f, Height = 0.012f, RadialSegments = 6, Rings = 1 },
        };
        _heads = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.33f, 0.31f), Metallic = 0.6f, Roughness = 0.5f }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        body.AddChild(_heads);
    }

    static List<(Vector3 c, Vector3 n)> Faces(ArrayMesh am)
    {
        var list = new List<(Vector3, Vector3)>();
        for (int s = 0; s < am.GetSurfaceCount(); s++)
        {
            var a = am.SurfaceGetArrays(s);
            var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var ix = a[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Enumerable.Range(0, v.Length).ToArray() : a[(int)Mesh.ArrayType.Index].AsInt32Array();
            for (int i = 0; i + 2 < ix.Length; i += 3)
            {
                var (p0, p1, p2) = (v[ix[i]], v[ix[i + 1]], v[ix[i + 2]]);
                var n = (p2 - p0).Cross(p1 - p0);
                if (n.LengthSquared() < 1e-12f) continue;
                list.Add(((p0 + p1 + p2) / 3, n.Normalized()));
            }
        }
        return list;
    }

    static Vector3 Facing(List<(Vector3 c, Vector3 n)> faces, Vector3 at)
    {
        Vector3 best = Vector3.Up;
        float bd = float.MaxValue;
        foreach (var (c, n) in faces)
        {
            float d = c.DistanceSquaredTo(at);
            if (d < bd) { bd = d; best = n; }
        }
        return best;
    }

    /// <summary>The web game's lieOf: turned so that its thinnest way is upright, and how high its grip then stands.</summary>
    static (Basis, float) Lie(Aabb b)
    {
        var size = b.Size;
        var q = Basis.Identity;
        if (size.X < size.Y && size.X <= size.Z) q = new Basis(Vector3.Back, Mathf.Pi / 2);
        else if (size.Z < size.Y && size.Z < size.X) q = new Basis(Vector3.Right, Mathf.Pi / 2);
        float minY = float.MaxValue;
        for (int i = 0; i < 8; i++) minY = Math.Min(minY, (q * b.GetEndpoint(i)).Y);
        return (q, -minY + 0.01f);
    }

    /// <summary>The part this player holds in a hand (desktop: hand 1), or null.</summary>
    LoosePart HeldIn(int hand) => _sim.parts.Values.FirstOrDefault(o => o.where == "held" && o.holder == _me && o.hand == hand);
    public bool Holding => HeldIn(0) != null || HeldIn(1) != null;
    public bool HoldingIn(int hand) => HeldIn(hand) != null;

    // ---- the spanner on her bolts (worked by the toolkit, which has the spanner) ----

    /// <summary>A bolt the spanner can turn now: on a part that is on her and got at.</summary>
    public readonly record struct Bolt(string place, int i, Vector3 at, bool @out);

    IEnumerable<Bolt> Bolts(TruckState t)
    {
        foreach (var s in _shapes.Values)
        {
            var p = Loose.PlaceOf(t.spec, s.place);
            if (p == null || Loose.IsGone(t, s.place) || Loose.ToolFor(p) != "spanner" || !Loose.Reachable(t, p)) continue;
            int outs = Parts.BoltsOut(t, s.place);
            for (int i = 0; i < s.bolts.Length; i++)
                yield return new Bolt(s.place, i, _body.GlobalTransform * (s.bolts[i] + s.normals[i] * 0.006f), (outs & (1 << i)) != 0);
        }
    }

    /// <summary>VR: the bolt nearest a point (the spanner's jaws) within `reach`.</summary>
    public Bolt? NearestBolt(Vector3 p, double reach, TruckState t)
    {
        Bolt? best = null;
        double bd = reach;
        foreach (var b in Bolts(t))
        {
            double d = b.at.DistanceTo(p);
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    /// <summary>Desktop: the bolt under the look, within an arm and a half.</summary>
    public Bolt? AimedBolt(Vector3 eye, Vector3 dir, TruckState t)
    {
        Bolt? best = null;
        double bd = 0.06;
        foreach (var b in Bolts(t))
        {
            var to = b.at - eye;
            float along = to.Dot(dir);
            if (along < 0.2f || along > 2.2f) continue;
            double d = (eye + dir * along).DistanceTo(b.at);
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    /// <summary>A bolt's place in the world (the checks).</summary>
    public Vector3 BoltWorld(string place, int i) => _body.GlobalTransform * (_shapes[place].bolts[i] + _shapes[place].normals[i] * 0.006f);
    /// <summary>A place's grip on her in the world.</summary>
    public Vector3 GripWorld(string place) => _body.GlobalTransform * _shapes[place].grip;
    /// <summary>Where a loose part lies (its grip, world).</summary>
    public Vector3 LyingWorld(string id) => LyingAt(_sim.parts[id], Of(_sim.parts[id])).Origin;

    /// <summary>A bolt turned out, or in if it is out.</summary>
    public void Turn(Bolt b) => _say("bolt", b.i, b.place, new double[] { b.@out ? 0 : 1 });

    /// <summary>How many of a part's bolts are out, of how many (the readout).</summary>
    public string BoltsLine(TruckState t, string place)
    {
        var p = Loose.PlaceOf(t.spec, place);
        int outs = Parts.BoltsOut(t, place), n = p.bolts.Count;
        int k = 0;
        for (int i = 0; i < n; i++) if ((outs & (1 << i)) != 0) k++;
        return $"{p.label ?? place}: {k} of {n} bolts out";
    }

    // ---- the hands on the parts ----

    /// <summary>Her part at a place, as a box in the world: whether a point is within `pad` of it.</summary>
    bool Near(Shape s, Vector3 world, float pad)
    {
        var local = (_body.GlobalTransform * new Transform3D(Basis.Identity, s.grip)).AffineInverse() * world;
        return s.box.Grow(pad).HasPoint(local);
    }

    /// <summary>A loose part lying on the ground, in the world.</summary>
    Transform3D LyingAt(LoosePart o, Shape s)
    {
        float x = (float)o.at[0], z = (float)o.at[1];
        return new Transform3D(new Basis(Vector3.Up, (float)o.yaw) * s.lie, new Vector3(x, _ground(x, z) + s.lift, z));
    }

    /// <summary>Where a held part would go on her: near enough its place, and it fits there now.</summary>
    bool Offered(LoosePart o, Vector3 gripWorld, TruckState t)
    {
        if (!_shapes.TryGetValue(o.place, out var s) || !Loose.FitsOn(o, t)) return false;
        return (_body.GlobalTransform * s.grip).DistanceTo(gripWorld) < 0.3f;
    }

    /// <summary>
    /// VR, each frame on foot, for the hands the toolkit has not got: a grip on a loose part on her
    /// takes it off; on one lying, picks it up; let go, it goes on at its place or lies where it is.
    /// Returns, per hand, whether this has it.
    /// </summary>
    public bool[] UpdateXR(CabHands.Frame[] frames, Basis[] hands, TruckState t)
    {
        var mine = new bool[2];
        for (int h = 0; h < 2; h++)
        {
            var f = frames[h];
            bool pressed = f.GripDown && !_gripWas[h], let = !f.GripDown && _gripWas[h];
            _gripWas[h] = f.GripDown;
            if (!f.Tracked) continue;
            var held = HeldIn(h);
            if (held != null)
            {
                mine[h] = true;
                if (let) LetGo(held, f.Grip, hands[h], t);
                continue;
            }
            if (!pressed) continue;
            var lying = Lying(f.Grip, 0.12f);
            if (lying != null) { _say("partTake", h, lying.id, null); mine[h] = true; continue; }
            var on = OnHer(f.Grip, 0.06f, t);
            if (on != null) { _say("partOff", h, on, null); mine[h] = true; }
        }
        return mine;
    }

    void LetGo(LoosePart o, Vector3 grip, Basis hand, TruckState t)
    {
        if (Offered(o, grip, t)) { _say("partFit", 0, o.id, null); return; }
        var fw = -hand.Z;
        _say("partLay", 0, o.id, new double[] { grip.X, grip.Z, Math.Atan2(-fw.X, -fw.Z) });
    }

    /// <summary>A loose part on her (all its bolts out) at a point, or null.</summary>
    string OnHer(Vector3 p, float pad, TruckState t)
    {
        foreach (var s in _shapes.Values)
            if (Loose.CanTakeOff(t, s.place) && Loose.MassAt(t, s.place) <= PC.handMost && Near(s, p, pad)) return s.place;
        return null;
    }

    LoosePart Lying(Vector3 p, float pad)
    {
        foreach (var o in _sim.parts.Values)
        {
            if (o.where != "lying" || Of(o) is not Shape s) continue;
            var local = LyingAt(o, s).AffineInverse() * p;
            if (s.box.Grow(pad).HasPoint(local)) return o;
        }
        return null;
    }

    /// <summary>Desktop: the first loose part on her or lying along the look, within an arm and a half.</summary>
    void Aim(Vector3 eye, Vector3 dir, TruckState t)
    {
        _deskOn = null;
        _deskLying = null;
        for (float d = 0.3f; d < 2.2f; d += 0.04f)
        {
            var p = eye + dir * d;
            var l = Lying(p, 0.02f);
            if (l != null) { _deskLying = l.id; return; }
            var on = OnHer(p, 0.01f, t);
            if (on != null) { _deskOn = on; return; }
        }
    }

    /// <summary>Desktop, each frame on foot (with no tool in hand): what the look is on.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 dir, TruckState t, bool free)
    {
        if (free && !Holding) Aim(eye, dir, t);
        else { _deskOn = null; _deskLying = null; }
    }

    /// <summary>Desktop: what the look is on is a part (the engine bay's ring then leaves it).</summary>
    public bool DeskAimed => _deskOn != null || _deskLying != null;

    /// <summary>Desktop: the click (down). True if a part took it.</summary>
    public bool DeskClick(Vector3 eye, Basis look, TruckState t)
    {
        var held = HeldIn(1);
        if (held != null) { DeskPut(held, eye, look, t); return true; }
        if (_deskLying != null) { _say("partTake", 1, _deskLying, null); return true; }
        if (_deskOn != null) { _say("partOff", 1, _deskOn, null); return true; }
        return false;
    }

    /// <summary>Desktop: Q or a controller's B with a part in hand: it is set down before you. True if it held one.</summary>
    public bool DeskPutDown(Vector3 eye, Basis look)
    {
        var held = HeldIn(1);
        if (held == null) return false;
        Lay(held, eye, look);
        return true;
    }

    void DeskPut(LoosePart o, Vector3 eye, Basis look, TruckState t)
    {
        // At her place (looked at within reach): on. Else on the ground before you.
        if (_shapes.TryGetValue(o.place, out var s) && Loose.FitsOn(o, t))
        {
            var at = _body.GlobalTransform * s.grip;
            var dir = -look.Z;
            float along = (at - eye).Dot(dir);
            if (along > 0.2f && along < 2.4f && (eye + dir * along).DistanceTo(at) < 0.35f) { _say("partFit", 0, o.id, null); return; }
        }
        Lay(o, eye, look);
    }

    void Lay(LoosePart o, Vector3 eye, Basis look)
    {
        var fw = -look.Z;
        fw.Y = 0;
        fw = fw.LengthSquared() > 1e-6f ? fw.Normalized() : Vector3.Forward;
        var at = eye + fw * 0.9f;
        _say("partLay", 0, o.id, new double[] { at.X, at.Z, Math.Atan2(-fw.X, -fw.Z) });
    }

    /// <summary>Every hand off its part (getting in): it lies where you stand.</summary>
    public void LetGoAll(Vector3 eye, Basis look)
    {
        for (int h = 0; h < 2; h++) if (HeldIn(h) is LoosePart o) Lay(o, eye, look);
    }

    /// <summary>You are at another truck now: no ghost of a held part on this one, nothing looked at.</summary>
    public void Leave()
    {
        _deskOn = _deskLying = null;
        foreach (var s in _shapes.Values) s.ghost.Visible = false;
    }

    /// <summary>Each part on her given a wreck's look (scripts/WreckLook.cs).</summary>
    public void Dress(Action<MeshInstance3D> dress) { foreach (var s in _shapes.Values) dress(s.onHer); }

    // ---- drawing ----

    /// <summary>Each frame: her parts on her or not, their bolts' heads, the loose ones in hands or lying, and the pale copy where a held one would go.</summary>
    public void Draw(TruckState t, Camera3D eye, bool xr, Basis[] hands, Vector3[] grips)
    {
        DrawOnHer(t);
        var seen = new HashSet<string>();
        foreach (var o in _sim.parts.Values)
        {
            if (Of(o) is not Shape s) continue;
            seen.Add(o.id);
            if (!_loose.TryGetValue(o.id, out var m))
            {
                m = new MeshInstance3D { Mesh = s.mesh, Name = o.id };
                _parent.AddChild(m);
                _loose[o.id] = m;
            }
            if (o.where == "held" && o.holder == _me)
            {
                Vector3 g;
                if (xr) { m.GlobalTransform = new Transform3D(hands[o.hand], grips[o.hand]); g = grips[o.hand]; }
                else
                {
                    // Desktop: low before the eyes, as she sits on her.
                    var b = eye.GlobalBasis;
                    g = eye.GlobalPosition + b * new Vector3(0.15f, -0.45f, -0.75f);
                    m.GlobalTransform = new Transform3D(_body.GlobalBasis, g);
                }
                if (_shapes.TryGetValue(o.place, out var here) && (xr ? Offered(o, g, t) : Loose.FitsOn(o, t))) here.ghost.Visible = true;
            }
            else m.GlobalTransform = LyingAt(o, s);
        }
        foreach (var id in _loose.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            _loose[id].QueueFree();
            _loose.Remove(id);
        }
    }

    /// <summary>Her parts on her or not and their bolts' heads (all there is of her when you are at another truck).</summary>
    public void DrawOnHer(TruckState t)
    {
        int k = 0;
        var mm = _heads.Multimesh;
        foreach (var s in _shapes.Values)
        {
            bool on = !Loose.IsGone(t, s.place);
            s.onHer.Visible = on;
            s.ghost.Visible = false;
            int outs = Parts.BoltsOut(t, s.place);
            for (int i = 0; i < s.bolts.Length; i++, k++)
            {
                bool shown = on && (outs & (1 << i)) == 0;
                var n = s.normals[i];
                var side = Math.Abs(n.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up;
                var x = side.Cross(n).Normalized();
                var basis = new Basis(x, n, x.Cross(n)).Scaled(Vector3.One * (shown ? 1 : 0));
                mm.SetInstanceTransform(k, new Transform3D(basis, s.bolts[i] + n * 0.006f));
            }
        }
    }

    /// <summary>The readout's line: the part in hand, or the one looked at.</summary>
    public string Line(bool xr, TruckState t)
    {
        bool pad = !xr && Pad.I?.InUse == true;
        var held = HeldIn(1) ?? HeldIn(0);
        if (held != null && Of(held) is Shape s)
        {
            string where = Loose.FitsOn(held, t) ? (xr ? "offer it up to the pale one: let go to put it on" : $"{(pad ? "A" : "click")} at the pale one: put it on") : "";
            string down = xr ? "let go: set it down" : $"{(pad ? "B" : "Q")}: set it down";
            return $"\n{s.label} ({Loose.PlaceOf(held.kind, held.place)?.mass ?? 0:0} kg) · {where}{(where != "" ? " · " : "")}{down}";
        }
        if (xr) return "";
        if (_deskOn != null) return $"\n{_shapes[_deskOn].label}, loose: {(pad ? "A" : "click")}: take it off";
        if (_deskLying != null && _sim.parts.TryGetValue(_deskLying, out var l)) return $"\n{Of(l)?.label}: {(pad ? "A" : "click")}: pick it up";
        return "";
    }
}
