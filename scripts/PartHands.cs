using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Parts in your hands (the web game's app/partHands.ts and app/bolting.ts; the rules are sim/Loose.cs, the drawing
/// scripts/TruckSkin.cs): every panel, door, wheel and machine that comes off the truck you are at, one set of hands for
/// the game whichever truck that is.
///
/// A part whose bolts are all out (scripts/Toolkit.cs has the spanner, the screwdriver and the impact wrench) is taken off
/// by an empty hand: VR a grip on it, desktop a click. Heavy ones (over `parts.oneHand` kg) drag low in one VR hand and
/// lift with two. Offered up where it belongs a pale copy shows, and it goes on loose; at a work stand it is clamped; over
/// a truck's load floor it is loaded; anywhere else it lies down. With a bolt tool in hand the part looked at glows, its
/// fixings are ringed, and what must come off first glows blue. Nothing here says what is wrong with her.
///
/// Drawn: each loose part one or two draw calls, every bolt head of the truck you are at one, the rings one.
/// </summary>
public sealed class PartHands
{
    readonly Simulation _sim;
    readonly Node3D _parent;
    readonly string _me;
    readonly Func<float, float, float> _ground;
    readonly Func<string, Transform3D?> _design;
    readonly Action<string, double, string, double[]> _say;
    TruckState _t;
    readonly Dictionary<string, PartSkin> _drawn = new();
    readonly MultiMeshInstance3D _heads, _rings;
    readonly MeshInstance3D _glow, _blue;
    readonly StandardMaterial3D _pale;
    readonly Dictionary<string, MeshInstance3D> _ghosts = new();
    static PartsConfig PC => Data.Config.parts;
    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    public static Vector3 D2B(string controlsJson)
    {
        var raw = Json.ParseString(Godot.FileAccess.GetFileAsString(controlsJson)).AsGodotDictionary();
        var a = raw["places"].AsGodotDictionary()["designToBody"].AsGodotArray();
        return new Vector3((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble());
    }

    public PartHands(Simulation sim, Node3D parent, string me, Func<float, float, float> ground, Func<string, Transform3D?> design, Action<string, double, string, double[]> say)
    {
        (_sim, _parent, _me, _ground, _design, _say) = (sim, parent, me, ground, design, say);
        _heads = new MultiMeshInstance3D
        {
            Name = "BoltHeads",
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new CylinderMesh { TopRadius = 0.011f, BottomRadius = 0.011f, Height = 0.012f, RadialSegments = 6, Rings = 1, CapBottom = false } },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.33f, 0.31f), Metallic = 0.6f, Roughness = 0.5f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-6, -4, -8), new Vector3(12, 9, 16)),
        };
        parent.AddChild(_heads);
        _rings = new MultiMeshInstance3D
        {
            Name = "BoltRings",
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new TorusMesh { InnerRadius = 0.017f, OuterRadius = 0.021f, Rings = 14, RingSegments = 5 } },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true, RenderPriority = 11, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = _heads.CustomAabb,
            Visible = false,
        };
        parent.AddChild(_rings);
        _pale = Ghost(new Color(0.75f, 0.9f, 0.85f, 0.35f), false);
        MeshInstance3D Lit(string name, Color c)
        {
            var m = new MeshInstance3D { Name = name, MaterialOverride = Ghost(c, true), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            parent.AddChild(m);
            return m;
        }
        _glow = Lit("PartGlow", new Color(0.95f, 0.9f, 0.6f, 0.16f));
        _blue = Lit("InTheWay", new Color(0.3f, 0.55f, 1f, 0.3f));
    }

    static StandardMaterial3D Ghost(Color c, bool through) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = through, RenderPriority = through ? 9 : 0,
    };

    /// <summary>The truck you are at.</summary>
    public void At(TruckState t)
    {
        if (t == _t) return;
        _t = t;
        _deskPart = _deskPlace = null;
        _headSign = 0;
        FocusPlace = null;
    }
    TruckSkin Skin => _t == null ? null : TruckSkin.Of(_t);
    Transform3D Design => _design(_t.id) ?? Transform3D.Identity;

    /// <summary>The part this player holds in a hand (desktop: hand 1), or null.</summary>
    public LoosePart HeldIn(int hand) => _sim.parts.Values.FirstOrDefault(o => o.where == "held" && o.holder == _me && o.hand == hand);
    public LoosePart Held => HeldIn(1) ?? HeldIn(0);
    public bool Holding => Held != null;
    public bool HoldingIn(int hand) => HeldIn(hand) != null || _help == hand || _turning[hand] != null || _guiding[hand] != null;

    // ---- where a loose part is ----

    /// <summary>A loose part's box, about its grip.</summary>
    static Aabb BoxOf(LoosePart o)
    {
        var m = SkinMesh.Of(o.kind);
        return m == null ? new Aabb(-Vector3.One * 0.1f, Vector3.One * 0.2f) : m.BoxOf(o.place, GripOf(o.kind, o.place));
    }
    /// <summary>The grip a part's own shape is drawn about: its place's (any wheel's: the one wheel in the export).</summary>
    public static Vector3 GripOf(string kind, string place)
    {
        var m = SkinMesh.Of(kind);
        var p = m != null ? Loose.PlaceOf(kind, m.S.IdOf(m.NumberOf(place))) ?? Loose.PlaceOf(kind, place) : Loose.PlaceOf(kind, place);
        return V(p.grip);
    }

    /// <summary>
    /// How a part lies (the web's lieOf): turned so that its thinnest way is upright, and how high its grip then stands.
    /// A machine with a lifting eye stands on its foot.
    /// </summary>
    static (Basis turn, float up) Lie(LoosePart o)
    {
        var b = BoxOf(o);
        var p = Loose.PlaceOf(o.kind, o.place);
        var q = Basis.Identity;
        if (p.eye != null) return (q, (float)(p.grip[1] - (p.foot ?? p.grip[1] - 0.3)));
        var size = b.Size;
        if (size.X < size.Y && size.X <= size.Z) q = new Basis(Vector3.Back, Mathf.Pi / 2);
        else if (size.Z < size.Y && size.Z < size.X) q = new Basis(Vector3.Right, Mathf.Pi / 2);
        float minY = float.MaxValue;
        for (int i = 0; i < 8; i++) minY = Math.Min(minY, (q * b.GetEndpoint(i)).Y);
        return (q, -minY + 0.01f);
    }

    /// <summary>Where a part's grip is, and its turn (world); held ones are where the hands last had them.</summary>
    public Transform3D PoseOf(LoosePart o)
    {
        var (lie, up) = Lie(o);
        switch (o.where)
        {
            case "held": return _heldAt.TryGetValue(o.id, out var h) ? h : Transform3D.Identity;
            case "carried" when _design(o.on) is Transform3D d && _sim.trucks.TryGetValue(o.on, out var t) && Data.SpecOf(t).loadFloor is { } F:
                return d * new Transform3D(new Basis(Vector3.Up, (float)o.yaw) * lie, new Vector3((float)o.at[0], (float)(F.y + o.lift) + up, (float)o.at[1]));
            case "stand" when _sim.workshop?.StandAt(o.on) is { } s:
            {
                var b = new Basis(Vector3.Up, (float)(_sim.workshop.yaw + o.yaw)) * new Basis(Vector3.Right, (float)o.roll);
                return new Transform3D(b, V(s) - b * BoxOf(o).GetCenter());
            }
            case "hook" when Hoist.LoadOf(_sim, o) is { } L:
            {
                var p = Loose.PlaceOf(o.kind, o.place);
                var b = new Basis(Vector3.Up, (float)o.yaw);
                return new Transform3D(b, V(L.pos) - b * (V(p.eye) - V(p.grip)));
            }
        }
        float x = (float)o.at[0], z = (float)o.at[1];
        return new Transform3D(new Basis(Vector3.Up, (float)o.yaw) * lie, new Vector3(x, _ground(x, z) + up, z));
    }

    // ---- what a look or a hand meets ----

    /// <summary>What is met: a place on the truck you are at (or null: her frame), or a loose part; where on it in its own shape's frame (as the restoration tools want), in the world, and which way it faces.</summary>
    public struct Met { public float d; public string place; public LoosePart part; public Vector3 own, at, n; public bool glass; public readonly bool Any => at != default || own != default; }

    /// <summary>The first of her and the loose parts along a look (world).</summary>
    public bool Look(Vector3 eye, Vector3 dir, float most, out Met m)
    {
        m = default;
        float best = most;
        bool any = false;
        if (Skin is { } s)
        {
            var d = Design;
            var back = d.AffineInverse();
            if (s.Look(_t, back * eye, back.Basis * dir, best, out var h)) { any = true; best = h.d; m = new Met { d = h.d, place = h.place, own = h.own, at = d * h.at, n = d.Basis * h.n, glass = h.glass }; }
        }
        foreach (var (o, skin) in Near(eye, most + 2))
        {
            if (o.where == "held") continue;
            var f = PoseOf(o);
            var back = f.AffineInverse();
            if (!skin.Ray(back * eye, back.Basis * dir, best, out var h)) continue;
            any = true;
            best = h.d;
            m = new Met { d = h.d, place = o.place, part = o, own = h.at, at = f * (h.at - skin.Grip), n = f.Basis * h.n, glass = h.glass };
        }
        return any;
    }

    /// <summary>The nearest of her and the loose parts to a hand or a tool's end (world).</summary>
    public bool Touch(Vector3 p, float most, out Met m, bool onHer = true, Func<LoosePart, bool> of = null)
    {
        m = default;
        float best = most;
        bool any = false;
        if (onHer && Skin is { } s)
        {
            var d = Design;
            if (s.Touch(_t, d.AffineInverse() * p, best, _ => true, out var h)) { any = true; best = h.d; m = new Met { d = h.d, place = h.place, own = h.own, at = d * h.at, n = d.Basis * h.n, glass = h.glass }; }
        }
        foreach (var (o, skin) in Near(p, most + 2))
        {
            if (of != null ? !of(o) : o.where == "held") continue;
            var f = PoseOf(o);
            if (!skin.Near(f.AffineInverse() * p, best, out var h)) continue;
            any = true;
            best = h.d;
            m = new Met { d = h.d, place = o.place, part = o, own = h.at, at = f * (h.at - skin.Grip), n = f.Basis * h.n, glass = h.glass };
        }
        return any;
    }

    /// <summary>The frame a met thing's `own` places are in, in the world.</summary>
    public Transform3D OwnFrame(in Met m) => m.part != null
        ? PoseOf(m.part) * new Transform3D(Basis.Identity, -GripOf(m.part.kind, m.part.place))
        : Design * (m.place != null && m.place != Restore.SHELL ? Skin.FrameOf(_t, m.place) : Transform3D.Identity);

    IEnumerable<(LoosePart, PartSkin)> Near(Vector3 p, float r)
    {
        foreach (var o in _sim.parts.Values)
            if (_drawn.TryGetValue(o.id, out var k) && k.Root.GlobalPosition.DistanceTo(p) < r) yield return (o, k);
    }

    // ---- the bolt tools (worked by the toolkit) ----

    /// <summary>A bolt a tool can turn now: on a part that is on her and got at.</summary>
    public readonly record struct Bolt(string place, int i, Vector3 at, bool @out);

    /// <summary>The part a bolt tool is at (for its glow and rings), and what the tool is.</summary>
    public string FocusPlace;
    string _tool;

    (Vector3 at, Vector3 n)[] BoltsOn(Sim.Place p)
    {
        var s = Skin;
        var list = new (Vector3, Vector3)[p.bolts.Count];
        var f = p.wheel != null ? Transform3D.Identity : s.FrameOf(_t, p.id);
        for (int i = 0; i < list.Length; i++)
        {
            var at = V(p.bolts[i]);
            Vector3 n;
            if (p.wheel is int w)
            {
                // (Its nuts turn with the axle's steering and ride its spring.)
                var turn = new Basis(Vector3.Up, w < _t.wheels.Count ? (float)-_t.wheels[w].steer : 0);
                at = V(p.grip) + turn * (at - V(p.grip)) + Vector3.Up * (float)Loose.LiveOffset(_t, p);
                n = turn * new Vector3(MathF.Sign((float)p.grip[0]), 0, 0);
            }
            else
            {
                n = f.Basis * Facing(p, i);
                at = f * at + Vector3.Up * (float)Loose.BoltLift(_t, p, i);
            }
            list[i] = (at, n);
        }
        return list;
    }

    static readonly Dictionary<(string, string, int), Vector3> _facing = new();
    Vector3 Facing(Sim.Place p, int i) => _facing.TryGetValue((_t.spec, p.id, i), out var n) ? n : _facing[(_t.spec, p.id, i)] = Skin.Skin.Facing(p.id, V(p.bolts[i]));

    static bool Turns(string tool, Sim.Place p) => tool == "impact" ? Loose.ToolFor(p) == "spanner" : Loose.ToolFor(p) == tool;

    /// <summary>
    /// The bolt a tool is at. VR: its jaws within `boltReach` of it. Desktop: nearest the middle of the look, not hidden
    /// behind what is looked at. Sets the part in focus: its glow, and what is said of it.
    /// </summary>
    public Bolt? BoltFor(string tool, Vector3 from, Vector3? dir)
    {
        _tool = tool;
        FocusPlace = null;
        if (Skin == null) return null;
        var D = Design;
        Bolt? best = null;
        double bd = double.MaxValue;
        float seen = dir is Vector3 look && Look(from, look, (float)PC.boltLook, out var hit) ? hit.d : dir != null ? (float)PC.boltLook : 0;
        Met here = default;
        if (dir is Vector3 l0) Look(from, l0, (float)PC.look, out here); else Touch(from, (float)PC.focusReach, out here);
        foreach (var p in Data.Pack(_t.spec).places)
        {
            if (Loose.IsGone(_t, p.id) || !Turns(tool, p) || !Loose.Reachable(_t, p)) continue;
            int outs = Parts.BoltsOut(_t, p.id);
            var bolts = BoltsOn(p);
            for (int i = 0; i < bolts.Length; i++)
            {
                var at = D * (bolts[i].at + bolts[i].n * 0.006f);
                double d;
                if (dir is Vector3 v)
                {
                    var to = at - from;
                    float along = to.Dot(v), off = Mathf.RadToDeg(to.AngleTo(v));
                    if (along < 0.15f || along > PC.boltLook || off > PC.boltAngle || along > seen + 0.25f) continue;
                    // (The part looked at first: a neighbour's bolt is not taken for its.)
                    d = off + (here.part == null && here.place == p.id ? 0 : 1.5);
                }
                else if ((d = at.DistanceTo(from)) > PC.boltReach) continue;
                if (d < bd) { bd = d; best = new Bolt(p.id, i, at, (outs & (1 << i)) != 0); }
            }
        }
        FocusPlace = best?.place ?? (here.part == null && here.place != Restore.SHELL ? here.place : null);
        if (FocusPlace != null && Loose.PlaceOf(_t.spec, FocusPlace)?.fixing == "hand") FocusPlace = null;
        return best;
    }

    /// <summary>A bolt turned out, or in if it is out.</summary>
    public void Turn(Bolt b) => _say("bolt", b.i, b.place, new double[] { b.@out ? 0 : 1 });

    /// <summary>A bolt's place in the world (the checks).</summary>
    public Vector3 BoltWorld(string place, int i) { var b = BoltsOn(Loose.PlaceOf(_t.spec, place))[i]; return Design * (b.at + b.n * 0.006f); }
    /// <summary>A place's grip on her in the world.</summary>
    public Vector3 GripWorld(string place) => Design * SeatOf(_t, place).Origin;
    /// <summary>Where a loose part is (its grip, world).</summary>
    public Vector3 LyingWorld(string id) => PoseOf(_sim.parts[id]).Origin;

    /// <summary>What holds a part on her, or what must be done first, in words.</summary>
    public string Holds(string place)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        if (p == null || Loose.IsGone(_t, place)) return "";
        string the = $"{p.label ?? place}: ";
        var (parts, shut) = Loose.InTheWay(_t, p);
        bool tips = Data.SpecOf(_t).cabTilt != null;
        if (p.cab && _t.bonnet[0] && tips) return the + "lower her cab first";
        if (shut) return the + (tips ? "tip her cab first" : "open her bonnet first");
        if (parts.Count > 0) return the + "first take off " + string.Join(", ", parts.Take(3).Select(q => (q.label ?? q.id).ToLowerInvariant())) + (parts.Count > 3 ? "..." : "");
        int n = p.bolts.Count, k = 0, outs = Parts.BoltsOut(_t, place);
        for (int i = 0; i < n; i++) if ((outs & (1 << i)) != 0) k++;
        string tool = Loose.ToolFor(p), what = tool == "screwdriver" ? "screws" : p.wheel != null ? "nuts" : "bolts";
        if (tool != null && k < n) return $"{the}{k} of {n} {what} out ({(tool == "screwdriver" ? "screwdriver" : "spanner or impact wrench")})";
        if (!Loose.WheelFree(_t, p)) return the + "loose; jack that corner up to take it off";
        if (Loose.MassAt(_t, place) > PC.handMost) return $"{the}loose; {Loose.MassAt(_t, place):0} kg, a crane's hook on its eye lifts it out";
        return the + "loose";
    }

    // ---- where a part goes on her ----

    /// <summary>Where a part's grip and turn are when it is in a place on a truck (her design frame).</summary>
    static Transform3D SeatOf(TruckState t, string place)
    {
        var f = TruckSkin.Of(t).FrameOf(t, place);
        return new Transform3D(f.Basis, f * GripOf(t.spec, place));
    }

    /// <summary>The places on the truck you are at this part would go into, whether or not what they hang on is there.</summary>
    IEnumerable<string> PlacesFor(LoosePart o)
    {
        if (_t == null || Skin == null) yield break;
        bool wheel = Loose.PlaceOf(o.kind, o.place)?.wheel != null;
        foreach (var p in Data.Pack(_t.spec).places)
            if (wheel ? p.wheel != null : p.id == o.place) yield return p.id;
    }

    /// <summary>Why a part does not go where it is offered, or null.</summary>
    string WontFit(LoosePart o, string place)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        if (!Loose.IsGone(_t, place)) return p.wheel != null ? null : $"She has her own {(p.label ?? place).ToLowerInvariant()} on";
        var miss = Loose.MountsMissing(o, _t, place);
        if (miss != null) return miss.Count == 0 ? null : $"It hangs on {string.Join(" and ", miss.Select(q => (q.label ?? q.id).ToLowerInvariant()))}: put {(miss.Count == 1 ? "that" : "those")} back first";
        if (o.fit == null && o.kind != _t.spec) return $"It is off {A(Data.Pack(o.kind).spec.name ?? o.kind)}: it does not fit her";
        if (o.fit != null && Catalogue.SlotOf(_t.spec, place) is { } slot && !Catalogue.Fits(o.fit.part, slot)) return "It is not her size";
        if (!Loose.Reachable(_t, p)) return Holds2(p);
        return Loose.WheelFree(_t, p) ? "It does not fit her" : "Jack that corner up first";
    }
    static string A(string s) => (s.Length > 0 && "AEIOU".Contains(s[0]) ? "an " : "a ") + s;
    string Holds2(Sim.Place p)
    {
        var (parts, shut) = Loose.InTheWay(_t, p);
        return shut ? (Data.SpecOf(_t).cabTilt != null ? "Tip her cab first" : "Open her bonnet first") : parts.Count > 0 ? $"The {(parts[0].label ?? parts[0].id).ToLowerInvariant()} is in the way" : "Lower her cab first";
    }

    /// <summary>What a held part would do if let go now: the one rule for the pale copy, the line that says it and the act.</summary>
    struct Drop { public string to, id, no; public Transform3D at; public double x, z, yaw, lift; }

    /// <summary>VR: `eye` null, the part's own place decides. Desktop: the look does.</summary>
    Drop DropOf(LoosePart o, Transform3D held, Vector3? eye, Vector3 dir)
    {
        // Where it belongs on her.
        string best = null;
        float bd = float.MaxValue;
        var D = _t != null ? Design : Transform3D.Identity;
        foreach (var id in PlacesFor(o))
        {
            if (!Loose.IsGone(_t, id) && Loose.PlaceOf(_t.spec, id).wheel != null) continue;
            var at = D * SeatOf(_t, id).Origin;
            float d;
            if (eye is Vector3 e)
            {
                var to = at - e;
                d = to.AngleTo(dir);
                if (d > 0.3f || to.Length() > PC.look) continue;
            }
            else if ((d = at.DistanceTo(held.Origin)) > PC.fitReach) continue;
            if (d < bd) { bd = d; best = id; }
        }
        string no = best == null ? null : WontFit(o, best);
        if (best != null && no == null) return new Drop { to = "fit", id = best, at = D * SeatOf(_t, best) };
        // A work stand.
        if (_sim.workshop is { } w)
            for (int k = 0; k < Data.Config.restore.stand.barn.Length; k++)
            {
                string id = $"stand-{k}";
                var at = V(w.StandAt(id));
                bool there = eye is Vector3 e ? (at - e).AngleTo(dir) < 0.2f && at.DistanceTo(e) < PC.look : at.DistanceTo(held * BoxOf(o).GetCenter()) < Data.Config.restore.stand.grab;
                if (!there) continue;
                string why = w.StandRefusal(_sim.parts, o, id);
                if (why != null) { no = why == "heavy" ? "Too heavy for the stand" : "There is a part in that stand"; continue; }
                var b = new Basis(Vector3.Up, (float)w.yaw);
                return new Drop { to = "stand", id = id, at = new Transform3D(b, at - b * BoxOf(o).GetCenter()) };
            }
        // A truck's load floor.
        foreach (var t in _sim.trucks.Values)
        {
            if (Data.SpecOf(t).loadFloor is not { } F || _design(t.id) is not Transform3D d) continue;
            var back = d.AffineInverse();
            Vector3 p;
            if (eye is Vector3 e)
            {
                var (a, v) = (back * e, back.Basis * dir);
                if (v.Y > -0.05f || a.Y < F.y) continue;
                float far = (float)(F.y - a.Y) / v.Y;
                if (far > PC.look + 0.6) continue;
                p = a + v * far;
            }
            else { p = back * held.Origin; if (p.Y < F.y - 0.3 || p.Y > F.y + 1.4) continue; }
            if (Math.Abs(p.X) > F.x || p.Z < F.z[0] || p.Z > F.z[1]) continue;
            var fw = back.Basis * -held.Basis.Z;
            double yaw = Math.Round(Math.Atan2(-fw.X, -fw.Z) / (Math.PI / 2)) * Math.PI / 2;
            if (Room(o, t, ref p, yaw) is not double lift) { no = "No room for it there"; continue; }
            var (lie, up) = Lie(o);
            return new Drop { to = "stow", id = t.id, x = p.X, z = p.Z, yaw = yaw, lift = lift, at = d * new Transform3D(new Basis(Vector3.Up, (float)yaw) * lie, new Vector3(p.X, (float)(F.y + lift) + up, p.Z)) };
        }
        // The ground.
        var g = eye is Vector3 e2 ? OnGround(e2, dir) : held.Origin;
        var ahead = eye != null ? dir : -held.Basis.Z;
        return new Drop { to = "lay", x = g.X, z = g.Z, yaw = Math.Atan2(-ahead.X, -ahead.Z) + (eye != null ? _deskYaw : 0), no = no };
    }

    /// <summary>Desktop: the ground looked at, from 0.7 to 2.2 m ahead.</summary>
    Vector3 OnGround(Vector3 eye, Vector3 dir)
    {
        var fw = new Vector3(dir.X, 0, dir.Z);
        fw = fw.LengthSquared() > 1e-6f ? fw.Normalized() : Vector3.Forward;
        float down = eye.Y - _ground(eye.X, eye.Z), far = dir.Y < -0.05f ? down * MathF.Sqrt(1 - dir.Y * dir.Y) / -dir.Y : 9;
        return eye + fw * Math.Clamp(far, 0.7f, 2.2f);
    }

    /// <summary>How high a part must lie at a place on a load floor to clear what is there already (0: on the floor), sliding it in over the edges; null: it would stand over `parts.cargo.high`.</summary>
    double? Room(LoosePart o, TruckState t, ref Vector3 p, double yaw)
    {
        var F = Data.SpecOf(t).loadFloor;
        Aabb Foot(LoosePart q, double x, double z, double turn, double lift)
        {
            var (lie, up) = Lie(q);
            return new Transform3D(new Basis(Vector3.Up, (float)turn) * lie, new Vector3((float)x, (float)lift + up, (float)z)) * BoxOf(q);
        }
        var b = Foot(o, 0, 0, yaw, 0);
        // (Kept within her sides where it can be: a long panel hangs over evenly.)
        float Slide(float at, float lo, float hi, float a, float c) => hi - lo <= c - a ? (lo + hi - a - c) / 2 : Math.Clamp(at, lo - a, hi - c);
        p.X = Math.Clamp(Slide(p.X, (float)-F.x, (float)F.x, b.Position.X, b.End.X), (float)-F.x, (float)F.x);
        p.Z = Math.Clamp(Slide(p.Z, (float)F.z[0], (float)F.z[1], b.Position.Z, b.End.Z), (float)F.z[0], (float)F.z[1]);
        double lift = 0;
        var mine = Foot(o, p.X, p.Z, yaw, 0);
        foreach (var q in _sim.parts.Values)
        {
            if (q.where != "carried" || q.on != t.id || q == o) continue;
            var f = Foot(q, q.at[0], q.at[1], q.yaw, q.lift);
            if (f.Position.X + 0.03f < mine.End.X && mine.Position.X + 0.03f < f.End.X && f.Position.Z + 0.03f < mine.End.Z && mine.Position.Z + 0.03f < f.End.Z) lift = Math.Max(lift, f.End.Y);
        }
        return lift + mine.Size.Y > Math.Max(PC.cargo.high, mine.Size.Y + 0.01) ? null : lift;
    }

    void Act(LoosePart o, Drop d)
    {
        switch (d.to)
        {
            case "fit": _say("partFit", 0, o.id, Loose.PlaceOf(_t.spec, d.id).wheel is int w ? new double[] { w } : null); break;
            case "stand": _say("partStand", 0, $"{o.id}|{d.id}", null); break;
            case "stow": _say("partStow", 0, $"{o.id}@{d.id}", new[] { d.x, d.z, d.yaw, d.lift }); break;
            default: _say("partLay", 0, o.id, new[] { d.x, d.z, d.yaw }); break;
        }
        _heldAt.Remove(o.id);
    }

    // ---- VR ----

    readonly bool[] _gripWas = new bool[2];
    readonly Dictionary<string, Transform3D> _heldAt = new();
    /// <summary>Each hand's part as it was gripped, in the hand's frame; the other hand helping with a heavy one.</summary>
    readonly Transform3D[] _grab = new Transform3D[2];
    int _help = -1;
    Transform3D _pair;
    /// <summary>A part in a stand turned by a hand, and one on a hook guided by it.</summary>
    readonly string[] _turning = new string[2], _guiding = new string[2];
    readonly Basis[] _turnFrom = new Basis[2];
    readonly Vector3[] _from = new Vector3[2];
    /// <summary>A place on her wanted by a hand already: a lever or the dipstick there is the bay's.</summary>
    public Func<Vector3, bool> Leave = _ => false;

    static Basis Upright(Basis b) { var f = -b.Z; return new Basis(Vector3.Up, MathF.Atan2(-f.X, -f.Z)); }

    /// <summary>The frame of two hands on one part: across from hand to hand, up as they are.</summary>
    static Transform3D Between(Vector3 a, Vector3 b, Basis ha, Basis hb)
    {
        var x = (b - a).Normalized();
        var up = (ha.Y + hb.Y).Normalized();
        if (!x.IsNormalized() || Math.Abs(x.Dot(up)) > 0.95f) { x = Vector3.Right; up = Vector3.Up; }
        var z = x.Cross(up).Normalized();
        return new Transform3D(new Basis(x, z.Cross(x), z), (a + b) / 2);
    }

    /// <summary>VR, each frame on foot, for the hands the toolkit has not got. Returns, per hand, whether this has it.</summary>
    public bool[] UpdateXR(CabHands.Frame[] frames, Basis[] hands)
    {
        var mine = new bool[2];
        for (int h = 0; h < 2; h++)
        {
            var f = frames[h];
            bool pressed = f.GripDown && !_gripWas[h];
            _gripWas[h] = f.GripDown;
            if (!f.Tracked) { if (_help == h) _help = -1; _turning[h] = _guiding[h] = null; continue; }
            var hand = new Transform3D(hands[h].Orthonormalized(), f.Grip);
            if (_help == h)
            {
                mine[h] = true;
                if (!f.GripDown || HeldIn(1 - h) == null) { _help = -1; if (HeldIn(1 - h) is { } left && _heldAt.TryGetValue(left.id, out var at)) _grab[1 - h] = new Transform3D(hands[1 - h].Orthonormalized(), frames[1 - h].Grip).AffineInverse() * at; }
                continue;
            }
            if (_turning[h] is string id)
            {
                mine[h] = true;
                if (!f.GripDown || !_sim.parts.TryGetValue(id, out var o) || o.where != "stand") { _turning[h] = null; continue; }
                if (f.Grip.DistanceTo(_from[h]) > 0.5f) { _turning[h] = null; Take(o, h, hand); continue; }
                var b = hand.Basis * _turnFrom[h];
                var inYaw = new Basis(Vector3.Up, -(float)_sim.workshop.yaw) * b;
                double yaw = MathF.Atan2(-inYaw.X.Z, inYaw.X.X);
                var up = new Basis(Vector3.Up, (float)-yaw) * inYaw.Y;
                _say("standTurn", 0, id, new double[] { yaw, MathF.Atan2(up.Z, up.Y) });
                continue;
            }
            if (_guiding[h] is string load)
            {
                mine[h] = true;
                if (!f.GripDown || !_sim.parts.TryGetValue(load, out var o) || o.where != "hook") { _guiding[h] = null; continue; }
                var to = f.Grip + _from[h];
                _say("guide", 0, load, new double[] { to.X, to.Y, to.Z });
                continue;
            }
            var held = HeldIn(h);
            if (held != null)
            {
                mine[h] = true;
                bool heavy = Loose.MassOf(held) > PC.oneHand;
                int other = 1 - h;
                Transform3D at;
                if (_help == other)
                {
                    var two = Between(frames[h].Grip, frames[other].Grip, hands[h], hands[other]);
                    at = two * _pair;
                }
                else if (heavy)
                {
                    // One hand drags it: upright as it stands, its foot no higher than a shin.
                    at = new Transform3D(Upright(hand.Basis) * _grab[h].Basis, hand.Origin);
                    at.Origin = hand.Origin - at.Basis * _hold[h];
                    var box = BoxOf(held);
                    float low = float.MaxValue;
                    for (int i = 0; i < 8; i++) low = Math.Min(low, (at * box.GetEndpoint(i)).Y);
                    float over = low - _ground(at.Origin.X, at.Origin.Z) - 0.12f;
                    if (over > 0) at.Origin.Y -= over;
                }
                else at = hand * _grab[h];
                _heldAt[held.id] = at;
                if (!f.GripDown) { Act(held, DropOf(held, at, null, default)); _help = -1; }
                continue;
            }
            if (!pressed) continue;
            // The other hand on a part held: it helps.
            if (HeldIn(1 - h) is { } shared && Loose.MassOf(shared) > 5 && _drawn.TryGetValue(shared.id, out var sk) && sk.Near(_heldAt.GetValueOrDefault(shared.id, Transform3D.Identity).AffineInverse() * f.Grip, 0.2f, out _))
            {
                _help = h;
                mine[h] = true;
                _pair = Between(frames[1 - h].Grip, f.Grip, hands[1 - h], hands[h]).AffineInverse() * _heldAt[shared.id];
                continue;
            }
            if (Leave(f.Grip)) continue;
            if (Reached(f.Grip) is not { } m) continue;
            mine[h] = true;
            if (m.part is { } p)
            {
                if (p.where == "stand") { _turning[h] = p.id; _turnFrom[h] = hand.Basis.Inverse() * PoseOf(p).Basis; _from[h] = f.Grip; }
                else if (p.where == "hook") { _guiding[h] = p.id; _from[h] = V(Hoist.LoadOf(_sim, p).pos) - f.Grip; }
                else Take(p, h, hand);
            }
            else
            {
                Grabbed(h, hand, Design * SeatOf(_t, m.place), Loose.MassAt(_t, m.place) > PC.oneHand);
                _say("partOff", h, m.place, null);
            }
        }
        return mine;
    }

    readonly Vector3[] _hold = new Vector3[2];
    void Grabbed(int h, Transform3D hand, Transform3D part, bool heavy)
    {
        _grab[h] = heavy ? new Transform3D(Upright(hand.Basis).Inverse() * part.Basis, Vector3.Zero) : hand.AffineInverse() * part;
        _hold[h] = part.AffineInverse() * hand.Origin;
    }
    void Take(LoosePart o, int h, Transform3D hand)
    {
        if (Loose.MassOf(o) > PC.handMost) { Say($"{Loose.LabelOf(o)}: {Loose.MassOf(o):0} kg, a job for a crane"); return; }
        Grabbed(h, hand, PoseOf(o), Loose.MassOf(o) > PC.oneHand);
        _say("partTake", h, o.id, null);
    }

    /// <summary>VR: what a grip here takes: the nearest loose part, or part of hers that comes off now.</summary>
    Met? Reached(Vector3 grip)
    {
        const float reach = 0.13f;
        bool any = Touch(grip, reach, out var m, false);
        float best = any ? m.d : reach;
        if (Skin is { } s)
        {
            var d = Design;
            if (s.Touch(_t, d.AffineInverse() * grip, best, id => id != null && id != Restore.SHELL && Loose.CanTakeOff(_t, id) && Loose.MassAt(_t, id) <= PC.handMost, out var h)) return new Met { d = h.d, place = h.place, own = h.own, at = d * h.at };
        }
        return any ? m : null;
    }

    // ---- desktop ----

    /// <summary>What the look is on: a loose part, or a place that comes off now; how far it was turned with R.</summary>
    string _deskPart, _deskPlace;
    float _deskYaw;
    string _deskGuide;
    float _guideFar;
    string _note;
    double _noteTill;
    public void Say(string s) { _note = s; _noteTill = Time.GetTicksMsec() / 1000.0 + 4; }

    /// <summary>Desktop, each frame on foot (with no tool in hand): what the look is on.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 dir, bool free)
    {
        _deskPart = _deskPlace = null;
        _washer = Held is { } w0 && WasherSeen(eye, dir) ? w0 : null;
        if (_washer == null) _washHeld = false;
        if (_washHeld) Wash(_washer, V(_sim.workshop.WasherAt()));
        if (_deskGuide != null)
        {
            var to = eye + dir * _guideFar;
            _say("guide", 0, _deskGuide, new double[] { to.X, to.Y, to.Z });
            return;
        }
        if (!free || Holding || !Look(eye, dir, (float)PC.look, out var m)) return;
        if (m.part != null) _deskPart = m.part.id;
        else if (m.place != null && m.place != Restore.SHELL && Loose.CanTakeOff(_t, m.place) && Loose.MassAt(_t, m.place) <= PC.handMost && m.d < 2.6f) _deskPlace = m.place;
    }

    /// <summary>Desktop: what the look is on is a part (the engine bay's ring then leaves it).</summary>
    public bool DeskAimed => _deskPart != null || _deskPlace != null || _deskGuide != null;

    /// <summary>Desktop: the click (down). True if a part took it.</summary>
    public bool DeskClick(Vector3 eye, Basis look)
    {
        var held = Held;
        if (_washer != null) { _washHeld = true; return true; }
        if (held != null)
        {
            var d = DropOf(held, _heldAt.GetValueOrDefault(held.id, Transform3D.Identity), eye, -look.Z);
            // (Offered where it will not go: said, not dropped.)
            if (d.to == "lay" && d.no != null) { Say(d.no); return true; }
            Act(held, d);
            return true;
        }
        if (_deskPart != null && _sim.parts.TryGetValue(_deskPart, out var o))
        {
            if (o.where == "hook") { _deskGuide = o.id; _guideFar = V(Hoist.LoadOf(_sim, o).pos).DistanceTo(eye); }
            else if (Loose.MassOf(o) > PC.handMost) Say($"{Loose.LabelOf(o)}: {Loose.MassOf(o):0} kg, a job for a crane");
            else { _deskYaw = 0; _say("partTake", 1, o.id, null); }
            return true;
        }
        if (_deskPlace != null) { _deskYaw = 0; _say("partOff", 1, _deskPlace, null); return true; }
        return false;
    }
    public void DeskUp() { _deskGuide = null; _washHeld = false; }

    // ---- the parts washer ----

    LoosePart _washer;
    bool _washHeld;
    double _washAt;
    /// <summary>Where a part is being washed this frame (its splashing and scrubbing), or null.</summary>
    public Vector3? Washing { get; private set; }
    /// <summary>Whether a held part is machinery with dirt on it, and the washer is looked at within reach.</summary>
    bool WasherSeen(Vector3 eye, Vector3 dir) => Held?.fit != null && _sim.workshop is { } w && V(w.WasherAt()) is var at && at.DistanceTo(eye) < 2.6f && (at - eye).AngleTo(dir) < 0.3f;
    void Wash(LoosePart o, Vector3 at)
    {
        if (Workshop.GrimeOf(o.fit) <= 0) return;
        double now = _sim.time;
        if (now - _washAt is > 0 and < 0.5) _say("wash", now - _washAt, o.id, new double[] { at.X, at.Y, at.Z });
        _washAt = now;
        Washing = at;
    }

    /// <summary>Desktop: R: a part in hand turned a quarter; one in a stand turned an eighth, or (with Shift) rolled over. True if it did something.</summary>
    public bool DeskTurn(bool over)
    {
        if (Holding) { _deskYaw += Mathf.Pi / 2; return true; }
        if (_deskPart == null || !_sim.parts.TryGetValue(_deskPart, out var o) || o.where != "stand") return false;
        _say("standTurn", 0, o.id, new[] { o.yaw + (over ? 0 : Math.PI / 4), o.roll + (over ? Math.PI / 4 : 0) });
        return true;
    }

    /// <summary>Desktop: Q or a controller's B with a part in hand: it is set down before you. True if it held one.</summary>
    public bool DeskPutDown(Vector3 eye, Basis look)
    {
        if (Held is not { } held) return false;
        Lay(held, eye, look);
        return true;
    }

    void Lay(LoosePart o, Vector3 eye, Basis look)
    {
        var dir = -look.Z;
        var at = OnGround(eye, dir);
        Act(o, new Drop { to = "lay", x = at.X, z = at.Z, yaw = Math.Atan2(-dir.X, -dir.Z) + _deskYaw });
    }

    /// <summary>Every hand off its part (getting in): it lies where you stand.</summary>
    public void LetGoAll(Vector3 eye, Basis look)
    {
        for (int h = 0; h < 2; h++) { if (HeldIn(h) is LoosePart o) Lay(o, eye, look); _turning[h] = _guiding[h] = null; }
        _help = -1;
        _deskGuide = null;
    }

    // ---- drawing ----

    readonly HashSet<string> _seenIds = new();
    readonly HashSet<string> _ghosted = new();

    /// <summary>Each frame: the loose parts where they are, her bolts' heads, the pale copy where a held part would go, and the glow and rings of a bolt tool's part.</summary>
    public void Draw(Camera3D eye, bool xr, bool tool)
    {
        _seenIds.Clear();
        _ghosted.Clear();
        // (VR: a part held in the washer's tray is washed; and the mark of it goes when it stops.)
        if (xr && _sim.workshop is { } shop)
            for (int h = 0; h < 2; h++) if (HeldIn(h) is { fit: not null } q && _heldAt.TryGetValue(q.id, out var qa) && qa.Origin.DistanceTo(V(shop.WasherAt())) < 0.6f) Wash(q, qa.Origin);
        if (Washing != null && _sim.time - _washAt > 0.15) Washing = null;
        foreach (var o in _sim.parts.Values)
        {
            if (!_drawn.TryGetValue(o.id, out var m))
            {
                m = PartSkin.Make(o.kind, o.place);
                if (m == null) continue;
                m.Root.Name = "Loose";
                m.Mesh.VisibilityRangeEnd = 160;
                _parent.AddChild(m.Root);
                _drawn[o.id] = m;
            }
            _seenIds.Add(o.id);
            m.Update(o, _sim.time);
            if (o.where == "held" && o.holder == _me)
            {
                if (!xr)
                {
                    // Desktop: low before the eyes, turned with you (and by R); far enough out that a door is not in your face.
                    var fw = -eye.GlobalBasis.Z;
                    var yaw = new Basis(Vector3.Up, MathF.Atan2(-fw.X, -fw.Z) + _deskYaw);
                    var box = new Transform3D(yaw, Vector3.Zero) * BoxOf(o);
                    float back = Math.Max(0.95f, 0.45f + 0.5f * new Vector2(box.Size.X, box.Size.Z).Length());
                    var mid = eye.GlobalTransform * new Vector3(0.12f, -0.38f, -Math.Min(back, 1.5f));
                    _heldAt[o.id] = new Transform3D(yaw, mid - box.GetCenter());
                }
                if (_heldAt.TryGetValue(o.id, out var at))
                {
                    var d = DropOf(o, at, xr ? null : eye.GlobalPosition, -eye.GlobalBasis.Z);
                    if (d.to != "lay") GhostAt(o, m, d.at);
                }
            }
            m.Root.GlobalTransform = PoseOf(o);
        }
        foreach (var id in _drawn.Keys.Where(id => !_seenIds.Contains(id)).ToList())
        {
            _drawn[id].Root.QueueFree();
            _drawn.Remove(id);
            _heldAt.Remove(id);
        }
        foreach (var (id, g) in _ghosts) g.Visible = _ghosted.Contains(id);
        if (_t == null || Skin == null) return;
        Heads();
        Marks(eye, tool);
    }

    void GhostAt(LoosePart o, PartSkin m, Transform3D at)
    {
        if (!_ghosts.TryGetValue(o.id, out var g))
        {
            foreach (var old in _ghosts.Values) old.QueueFree();
            _ghosts.Clear();
            _ghosts[o.id] = g = new MeshInstance3D { Name = "Ghost", Mesh = m.Skin.LoosePart(o.place), MaterialOverride = _pale, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _parent.AddChild(g);
        }
        g.GlobalTransform = at * new Transform3D(Basis.Identity, -m.Grip);
        _ghosted.Add(o.id);
    }

    long _headSign;
    /// <summary>Every bolt head in on the truck you are at: one draw call, set again only when one has moved.</summary>
    void Heads()
    {
        _heads.GlobalTransform = Design;
        long sign = 17;
        unchecked
        {
            void Add(long v) => sign = sign * 1000003 + v;
            Add(_t.id.GetHashCode());
            Add(_t.gone.Count);
            foreach (var g in _t.gone) Add(g.GetHashCode());
            foreach (var (k, b) in _t.unbolted) { Add(k.GetHashCode()); Add(b); }
            foreach (var w in _t.wheels) { Add((long)(w.length * 200)); Add((long)(w.steer * 100)); }
            foreach (var h in Skin.Turn) { Add((long)(h.Basis.Y.Y * 1000)); Add((long)(h.Basis.X.X * 1000)); }
        }
        if (sign == _headSign) return;
        _headSign = sign;
        var at = new List<Transform3D>();
        foreach (var p in Data.Pack(_t.spec).places)
        {
            if (Loose.IsGone(_t, p.id) || p.bolts.Count == 0) continue;
            int outs = Parts.BoltsOut(_t, p.id);
            if (outs == Loose.AllOut(p)) continue;
            var bolts = BoltsOn(p);
            for (int i = 0; i < bolts.Length; i++) if ((outs & (1 << i)) == 0) at.Add(new Transform3D(Facing(bolts[i].n), bolts[i].at + bolts[i].n * 0.006f));
        }
        var mm = _heads.Multimesh;
        if (mm.InstanceCount < at.Count) mm.InstanceCount = at.Count + 40;
        mm.VisibleInstanceCount = at.Count;
        for (int i = 0; i < at.Count; i++) mm.SetInstanceTransform(i, at[i]);
    }

    static Basis Facing(Vector3 n)
    {
        var side = Math.Abs(n.Dot(Vector3.Up)) > 0.9f ? Vector3.Right : Vector3.Up;
        var x = side.Cross(n).Normalized();
        return new Basis(x, n, x.Cross(n));
    }

    void Marks(Camera3D eye, bool tool)
    {
        _glow.Visible = _blue.Visible = _rings.Visible = false;
        if (!tool) FocusPlace = null;
        if (FocusPlace == null || Loose.PlaceOf(_t.spec, FocusPlace) is not { } p || Loose.IsGone(_t, p.id)) return;
        var D = Design;
        void Show(MeshInstance3D m, string place)
        {
            m.Mesh = Skin.Skin.LoosePart(place);
            m.GlobalTransform = D * Skin.FrameOf(_t, place);
            m.Visible = m.Mesh != null;
        }
        Show(_glow, p.id);
        var (parts, shut) = Loose.InTheWay(_t, p);
        if (parts.Count > 0) { Show(_blue, parts[0].id); return; }
        if (shut || !Turns(_tool, p)) return;
        var bolts = BoltsOn(p);
        int outs = Parts.BoltsOut(_t, p.id);
        var mm = _rings.Multimesh;
        if (mm.InstanceCount < bolts.Length) mm.InstanceCount = Math.Max(8, bolts.Length);
        mm.VisibleInstanceCount = bolts.Length;
        for (int i = 0; i < bolts.Length; i++)
        {
            float far = Math.Clamp(eye.GlobalPosition.DistanceTo(D * bolts[i].at), 0.4f, 3);
            mm.SetInstanceTransform(i, new Transform3D(Facing(bolts[i].n).Scaled(Vector3.One * Math.Max(1, far)), bolts[i].at + bolts[i].n * 0.01f));
            mm.SetInstanceColor(i, (outs & (1 << i)) != 0 ? new Color(0.5f, 0.55f, 0.55f, 0.6f) : new Color(0.44f, 0.88f, 0.78f));
        }
        _rings.GlobalTransform = D;
        _rings.Visible = true;
    }

    /// <summary>The readout's line: the part in hand, or the one looked at.</summary>
    public string Line(bool xr, Camera3D eye)
    {
        bool pad = !xr && Pad.I?.InUse == true;
        if (!xr && _washer != null) return $"\n{Loose.LabelOf(_washer)}: {(Workshop.GrimeOf(_washer.fit) > 0 ? $"{Workshop.GrimeOf(_washer.fit) * 100:0} % dirty · hold the {(pad ? "A" : "click")}: wash it" : "clean")}";
        string click = pad ? "A" : "click", note = _note != null && Time.GetTicksMsec() / 1000.0 < _noteTill ? "\n" + _note : "";
        if (Held is { } held)
        {
            string where = "";
            if (_heldAt.TryGetValue(held.id, out var at))
            {
                var d = DropOf(held, at, xr ? null : eye.GlobalPosition, -eye.GlobalBasis.Z);
                string what = d.to switch { "fit" => "put it on", "stand" => "clamp it in the stand", "stow" => "load it", _ => "" };
                where = what != "" ? $"{(xr ? "let go" : click)}: {what} · " : d.no != null ? d.no + " · " : "";
            }
            string heavy = xr && _help < 0 && Loose.MassOf(held) > PC.oneHand ? " · both hands lift it" : "";
            return $"\n{Loose.LabelOf(held)} ({Loose.MassOf(held):0} kg) · {where}{(xr ? "let go: set it down" : $"{(pad ? "B" : "Q")}: set it down · R: turn it")}{heavy}{note}";
        }
        if (_tool != null && FocusPlace != null) return "\n" + Holds(FocusPlace) + note;
        if (xr) return note;
        if (_deskPlace != null) return $"\n{Holds(_deskPlace)} · {click}: take it off{note}";
        if (_deskPart != null && _sim.parts.TryGetValue(_deskPart, out var l))
            return $"\n{Loose.LabelOf(l)}{(l.note != null ? $" (\"{l.note}\")" : "")} · {click}: {(l.where == "hook" ? "hold it to guide the load" : "pick it up")}{(l.where == "stand" ? " · R: turn it · Shift + R: roll it over" : "")}{note}";
        return note;
    }
}
