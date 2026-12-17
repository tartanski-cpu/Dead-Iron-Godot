using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE RECOVERY KIT OFF THE BARN'S SHELVES, so far the planks (docs/BARN.md stage B4; the model is
/// sim/Planks.cs, the web game's sim/kit.ts; worked as its app/shelves.ts and app/kitHands.ts).
///
/// The planks' rack is at the left end of the back shelves; it never runs out. A plank taken is carried,
/// and let go it lies on the ground between its two ends, as the wheels then read it: a truck driven onto
/// it rides its top (firm wood, no digging), and it settles into soft ground and cracks under too much.
/// Let go within reach of a wheel, it is wedged against that tyre in line with her (the web game's).
///
///   Desktop: look at the rack and click (or E) to take a plank. Carried, a pale plank on the ground shows
///   where it will lie, along your look; click to lay it. Look at a laid plank and click to take it up.
///   Q: back on the rack if you are by it, else down at your feet.
///   VR: grip by the rack to take one; hold the grip to carry it, let go to lay it where your hand is,
///   along your hand. Let go by the rack: back on it. Grip a laid plank to take it up.
///
/// Drawn: every plank, laid or carried, is one multimesh (one draw call); the pale plank one more while shown.
/// </summary>
public partial class Barn
{
    Action<string, double, string, double[]> _kitSay;
    /// <summary>A truck's design frame in the world as she is drawn now (null if she is not drawn).</summary>
    Func<string, Transform3D?> _designOf;
    /// <summary>VR: a hand let go this near her planks' place puts the plank back on her (m).</summary>
    const float HAND_STOW = 0.6f;
    MultiMeshInstance3D _planks;
    MeshInstance3D _ghost;
    Vector3 _rack;
    string _kitLine = "";
    readonly bool[] _kitGripWas = new bool[2];
    /// <summary>Where the carried plank was let go last (desktop and VR), so a laid one is not taken up again by the same press.</summary>
    const int MOST = 24;
    /// <summary>Desktop: how far ahead the look lays a plank (m, the web game's), how near the look's line a thing must be.</summary>
    const float LAY_REACH = 4.5f, TAKE_REACH = 3.5f, LOOK_NEAR = 0.3f, RACK_REACH = 2.6f, HAND_RACK = 0.45f, HAND_PLANK = 0.3f;

    /// <summary>Where the barn's ground anchors lie on its floor (world; their boom along the barn's depth), once the kit is set up.</summary>
    public Transform3D? AnchorFloor { get; private set; }
    /// <summary>The middle of the barn's ground anchors, where a hand or a look takes one.</summary>
    public Vector3? AnchorSpot => AnchorFloor is Transform3D t ? t * new Vector3(0, 0.1f, 0.55f) : null;

    /// <summary>The kit's line for the readout: what a click would do, or what to do with what you carry.</summary>
    public string KitLine => _kitLine;

    /// <summary>The kit put to work (Main, once the drive is set up): the planks are the simulation's, worked by intents.</summary>
    public void AddKit(Simulation sim, Action<string, double, string, double[]> say, Func<string, Transform3D?> designOf)
    {
        _sim = sim;
        _kitSay = say;
        _designOf = designOf;
        var P = Data.Config.kit.plank;
        // (The rack's place: the web game's SHELF_STOCK plank, at the back shelves' front edge; the hand reaches its middle.)
        float depth = (float)_plan.GetProperty("barn").GetProperty("depth").GetDouble();
        _rack = _toWorld * new Vector3(-11.15f, 0.62f + 0.15f, depth / 2 - 0.5f);
        // (The ground anchors: a pair on the floor in front of the planks' rack, beyond the ramps: the web's SHELF_STOCK anchor.)
        AnchorFloor = new Transform3D(_toWorld.Basis, _toWorld * new Vector3(-11.45f, 0, depth / 2 - 1.15f));
        var box = new BoxMesh { Size = new Vector3((float)P.width, (float)P.thick, (float)P.length) };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.42f, 0.27f), Roughness = 0.9f };
        box.Material = wood;
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = box, InstanceCount = MOST, VisibleInstanceCount = 0 };
        _planks = new MultiMeshInstance3D { Multimesh = mm, TopLevel = true, Name = "Planks" };
        AddChild(_planks);
        _planks.GlobalTransform = Transform3D.Identity;
        var pale = new StandardMaterial3D { AlbedoColor = new Color(1, 1, 0.85f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = false };
        _ghost = new MeshInstance3D { Mesh = new BoxMesh { Size = box.Size, Material = pale }, TopLevel = true, Visible = false, Name = "PlankGhost", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_ghost);
    }

    /// <summary>The ground's surface as the planks lie on it: the survey with its ruts and heaps.</summary>
    double Surface(double x, double z) => _sim.ground.Height(x, z) + (_sim.dig != null ? _sim.dig.HeightAt(x, z) : 0);

    /// <summary>Where a plank with its middle at (x, z) along `yaw` lies: on the ground at its two ends (kitHands.ts `lie`).</summary>
    Transform3D Lie(double x, double z, double yaw, double sink)
    {
        var P = Data.Config.kit.plank;
        double ux = -Math.Sin(yaw), uz = -Math.Cos(yaw), h = P.length / 2;
        double e0 = Surface(x - ux * h, z - uz * h), e1 = Surface(x + ux * h, z + uz * h);
        double y = Math.Max((e0 + e1) / 2, Surface(x, z) - 0.02) + P.thick / 2 - sink;
        double pitch = Math.Atan2(e1 - e0, P.length);
        return new Transform3D(new Basis(Vector3.Up, (float)yaw) * new Basis(Vector3.Right, (float)pitch), new Vector3((float)x, (float)y, (float)z));
    }

    /// <summary>
    /// Where a plank let go with its middle at (x, z) along `yaw` will lie: there; or within `snap` of a wheel,
    /// wedged against that tyre in line with the truck, on the side of the wheel it is on (kitHands.ts `placement`).
    /// </summary>
    (double x, double z, double yaw, bool wedged) Placement(double x, double z, double yaw)
    {
        var P = Data.Config.kit.plank;
        double best = P.snap;
        var out_ = (x, z, yaw, false);
        foreach (var t in _sim.trucks.Values)
        {
            if (M.len2(t.pos[0] - x, t.pos[2] - z) > 12) continue;
            var o = Vehicle.DesignToWorld(t, new double[] { 0, 0, 0 });
            var f = Vehicle.DesignToWorld(t, new double[] { 0, 0, -1 });
            double fx = f[0] - o[0], fz = f[2] - o[2], fl = M.len2(fx, fz);
            if (fl < 0.2) continue;
            fx /= fl; fz /= fl;
            double head = Math.Atan2(-fx, -fz);
            var K = Kit.Of(Data.SpecOf(t));
            foreach (var m in K.MOUNTS)
            {
                var w = Vehicle.DesignToWorld(t, new[] { m.p.x + K.COM.x, 0, m.p.z + K.COM.z });
                double d = M.len2(w[0] - x, w[2] - z);
                if (d >= best) continue;
                best = d;
                double side = (x - w[0]) * fx + (z - w[2]) * fz >= 0 ? 1 : -1;
                double off = side * (P.length / 2 - P.tuck);
                out_ = (w[0] + fx * off, w[2] + fz * off, head, true);
            }
        }
        return out_;
    }

    KitPiece Carried(int hand = -1)
    {
        foreach (var k in _sim.kit.Values) if (k.kind == "plank" && k.place == "held" && k.holder == ME && (hand < 0 || k.hand == hand)) return k;
        return null;
    }

    /// <summary>The yaw a heading (a look or a hand's) gives a plank: along it.</summary>
    static double YawOf(Vector3 along) => Math.Atan2(-along.X, -along.Z);

    /// <summary>Desktop: where the look meets the ground within `reach` (m), or null.</summary>
    Vector3? LookGround(Transform3D eye, float reach)
    {
        var look = -eye.Basis.Z;
        for (float s = 0.3f; s <= reach; s += 0.05f)
        {
            var p = eye.Origin + look * s;
            if (p.Y <= Surface(p.X, p.Z)) return p;
        }
        return null;
    }

    /// <summary>How near the look's line passes a point within `reach`, or infinity.</summary>
    static float OffLook(Transform3D eye, Vector3 at, float reach)
    {
        var to = at - eye.Origin;
        var look = -eye.Basis.Z;
        float along = to.Dot(look);
        if (along <= 0 || along > reach) return float.PositiveInfinity;
        return (to - look * along).Length();
    }

    /// <summary>A laid plank's nearest point to `p` (world, on its middle line).</summary>
    Vector3 NearestOn(KitPiece k, Vector3 p)
    {
        var L = Lie(k.at[0], k.at[1], k.yaw, k.sink);
        var u = L.Basis.Z.Normalized();
        float h = (float)Data.Config.kit.plank.length / 2;
        float a = Mathf.Clamp((p - L.Origin).Dot(u), -h, h);
        return L.Origin + u * a;
    }

    /// <summary>The nearest point to `p` on a plank's middle line, the plank placed at `L`.</summary>
    static Vector3 NearestOnLine(Transform3D L, Vector3 p)
    {
        var u = L.Basis.Z.Normalized();
        float h = (float)Data.Config.kit.plank.length / 2;
        return L.Origin + u * Mathf.Clamp((p - L.Origin).Dot(u), -h, h);
    }

    /// <summary>Desktop: the plank looked at (laid, within reach), or null.</summary>
    KitPiece LookedPlank(Transform3D eye)
    {
        KitPiece best = null;
        float bestD = LOOK_NEAR;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "plank" || k.place != "laid") continue;
            // (The nearest point of its line to the look's: sampled along it.)
            var L = Lie(k.at[0], k.at[1], k.yaw, k.sink);
            var u = L.Basis.Z.Normalized();
            for (float a = -1.2f; a <= 1.2f; a += 0.1f)
            {
                float d = OffLook(eye, L.Origin + u * a, TAKE_REACH);
                if (d < bestD) { bestD = d; best = k; }
            }
        }
        return best;
    }

    /// <summary>A stowed plank's place on her (the web game's kitHands `stowAt`): on edge two deep outward and then a row above, or flat side by side on a roof rack. Null if she is not drawn.</summary>
    Transform3D? StowAt(KitPiece k)
    {
        if (!_sim.trucks.TryGetValue(k.on ?? "", out var t)) return null;
        var D = _designOf?.Invoke(t.id);
        var s = Data.SpecOf(t).kitStow != null && Data.SpecOf(t).kitStow.TryGetValue(k.kind, out var a) ? a : null;
        if (D == null || s == null) return null;
        int slot = 0;
        foreach (var o in _sim.kit.Values) if (o != k && o.kind == k.kind && o.place == "stowed" && o.on == k.on && string.CompareOrdinal(o.id, k.id) < 0) slot++;
        var P = Data.Config.kit.plank;
        float x = (float)s[0], y = (float)s[1], z = (float)s[2];
        float out_ = Math.Sign(x) == 0 ? -1 : Math.Sign(x);
        if (Data.SpecOf(t).kitFlat) return D.Value * new Transform3D(Basis.Identity, new Vector3(x + slot * (float)(P.width + 0.012), y, z));
        return D.Value * new Transform3D(new Basis(Vector3.Forward, Mathf.Pi / 2), new Vector3(x + out_ * (slot % 2) * (float)(P.thick + 0.006), y + slot / 2 * (float)(P.width + 0.012), z));
    }

    /// <summary>Where her planks go (world, the first slot's middle), the truck nearest `p` that carries planks within `reach`: for putting one back.</summary>
    (string truck, Vector3 at)? StowPlace(Vector3 p, float reach)
    {
        (string, Vector3)? best = null;
        float bd = reach;
        foreach (var t in _sim.trucks.Values)
        {
            var D = _designOf?.Invoke(t.id);
            var st = Data.SpecOf(t).kitStow;
            if (D == null || st == null || !st.TryGetValue("plank", out var s)) continue;
            var at = D.Value * new Vector3((float)s[0], (float)s[1], (float)s[2]);
            float d = at.DistanceTo(p);
            if (d < bd) { bd = d; best = (t.id, at); }
        }
        return best;
    }

    /// <summary>For the checks: where the first plank stowed on her lies (world), or null.</summary>
    public Vector3? StowedPlankAt()
    {
        if (_sim == null) return null;
        foreach (var k in _sim.kit.Values) if (k.kind == "plank" && k.place == "stowed" && StowAt(k) is Transform3D L) return L.Origin;
        return null;
    }

    /// <summary>Desktop: the plank on her looked at (within reach), or null.</summary>
    KitPiece LookedStowed(Transform3D eye)
    {
        KitPiece best = null;
        float bestD = LOOK_NEAR;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "plank" || k.place != "stowed") continue;
            var L = StowAt(k);
            if (L == null) continue;
            var u = L.Value.Basis.Z.Normalized();
            for (float a = -1.2f; a <= 1.2f; a += 0.1f)
            {
                float d = OffLook(eye, L.Value.Origin + u * a, TAKE_REACH);
                if (d < bestD) { bestD = d; best = k; }
            }
        }
        return best;
    }

    /// <summary>Desktop: a click on foot. True if the kit took it (a plank laid, taken off the rack, or taken up).</summary>
    public bool KitClick()
    {
        if (_sim == null || _kitSay == null || _p == null || _p.Xr || _p.Seated) return false;
        var eye = _p.Eye.GlobalTransform;
        var held = Carried();
        if (held != null)
        {
            var aim = LookGround(eye, LAY_REACH) ?? Feet();
            var at = Placement(aim.X, aim.Z, YawOf(-eye.Basis.Z));
            _kitSay("kitLay", 1, held.id, new[] { at.x, at.z, at.yaw });
            return true;
        }
        if (OffLook(eye, _rack, RACK_REACH) < LOOK_NEAR + 0.15f) { _kitSay("kitNew", 1, "plank", null); return true; }
        var k = LookedPlank(eye) ?? LookedStowed(eye);
        if (k != null) { _kitSay("kitTake", 1, k.id, null); return true; }
        return false;
    }

    /// <summary>Desktop Q: the plank carried back on the rack if you are by it, else down at your feet along your look. True if it did.</summary>
    public bool KitLetGo()
    {
        if (_sim == null || _kitSay == null || _p == null) return false;
        var held = Carried();
        if (held == null) return false;
        var her = StowPlace(_p.Eye.GlobalPosition, (float)Data.Config.kit.stowReach + 1.2f);
        if (_p.Eye.GlobalPosition.DistanceTo(_rack) < RACK_REACH) _kitSay("kitShelf", 1, held.id, null);
        else if (her != null) _kitSay("kitStow", 1, held.id, null);
        else
        {
            var f = Feet();
            _kitSay("kitLay", 1, held.id, new double[] { f.X, f.Z, YawOf(-_p.Eye.GlobalBasis.Z) });
        }
        return true;
    }

    /// <summary>You carry a plank (desktop: the tools and her engine bay wait meanwhile).</summary>
    public bool Carrying => _sim != null && Carried() != null;

    Vector3 Feet() => new(_p.Eye.GlobalPosition.X, 0, _p.Eye.GlobalPosition.Z);

    /// <summary>
    /// VR, on foot: each hand's grip by the rack or on a laid plank takes one; let go, the plank in it is laid
    /// (or put back on the rack). Returns the hands the kit used this frame (so nothing else works them).
    /// </summary>
    public bool[] UpdateKitXR(CabHands.Frame[] frames, Basis[] hands)
    {
        var used = new bool[2];
        if (_sim == null || _kitSay == null) return used;
        for (int h = 0; h < 2; h++)
        {
            var f = frames[h];
            var held = Carried(h);
            bool pressed = f.Tracked && f.GripDown && !_kitGripWas[h];
            bool released = _kitGripWas[h] && (!f.Tracked || !f.GripDown);
            _kitGripWas[h] = f.Tracked && f.GripDown;
            if (held != null)
            {
                used[h] = true;
                if (!released) continue;
                var her = StowPlace(f.Grip, HAND_STOW);
                if (f.Grip.DistanceTo(_rack) < HAND_RACK * 2) _kitSay("kitShelf", h, held.id, null);
                else if (her != null) _kitSay("kitStow", h, held.id, null);
                else
                {
                    var along = -hands[h].Z;
                    var at = Placement(f.Grip.X, f.Grip.Z, YawOf(new Vector3(along.X, 0, along.Z)));
                    _kitSay("kitLay", h, held.id, new[] { at.x, at.z, at.yaw });
                }
                continue;
            }
            if (!pressed) continue;
            if (f.Grip.DistanceTo(_rack) < HAND_RACK) { _kitSay("kitNew", h, "plank", null); used[h] = true; continue; }
            foreach (var k in _sim.kit.Values)
            {
                if (k.kind != "plank" || (k.place != "laid" && k.place != "stowed")) continue;
                if (k.place == "laid" && NearestOn(k, f.Grip).DistanceTo(f.Grip) > HAND_PLANK) continue;
                if (k.place == "stowed" && (StowAt(k) is not Transform3D L || NearestOnLine(L, f.Grip).DistanceTo(f.Grip) > HAND_PLANK)) continue;
                var feet = Feet();
                _kitSay("kitTake", h, k.id, new double[] { feet.X, feet.Z });
                used[h] = true;
                break;
            }
        }
        return used;
    }

    /// <summary>Each frame: every plank drawn where it is, the pale plank where a carried one would lie, the readout's line.</summary>
    void UpdateKit()
    {
        if (_sim == null || _planks == null) return;
        if (KitDemo != null) RunKitDemo();
        _kitLine = "";
        var mm = _planks.Multimesh;
        int n = 0;
        bool ghost = false;
        var eye = _p.Eye.GlobalTransform;
        var grips = _p.Xr && _p.LeftGrip != null ? new[] { _p.LeftGrip.GlobalTransform, _p.RightGrip.GlobalTransform } : null;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "plank" || n >= MOST) continue;
            if (k.place == "laid")
            {
                if (k.health <= 0) continue;   // (a broken plank is gone: the web game draws it in halves; here it goes)
                mm.SetInstanceTransform(n++, Lie(k.at[0], k.at[1], k.yaw, k.sink));
            }
            else if (k.place == "stowed")
            {
                if (StowAt(k) is Transform3D at) mm.SetInstanceTransform(n++, at);
            }
            else if (k.place == "held" && k.holder == ME)
            {
                Transform3D at;
                if (grips != null) at = new Transform3D(grips[k.hand].Basis.Orthonormalized(), grips[k.hand].Origin);
                else
                {
                    // Desktop: carried under the arm, out in front, along the look.
                    var flat = new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized();
                    var yaw = (float)YawOf(flat);
                    var side = new Vector3(-flat.Z, 0, flat.X);
                    at = new Transform3D(new Basis(Vector3.Up, yaw), eye.Origin + flat * 1.0f + side * 0.35f + Vector3.Down * 0.55f);
                    var aim = LookGround(eye, LAY_REACH) ?? Feet();
                    var p = Placement(aim.X, aim.Z, YawOf(flat));
                    _ghost.GlobalTransform = Lie(p.x, p.z, p.yaw, 0).Translated(Vector3.Up * 0.005f);
                    ghost = !_p.Seated;
                    _kitLine = $"\n{(p.wedged ? "Click: wedge the plank against this wheel" : "Click: lay the plank here")}    {Keys.Names("putDown")}: {(_p.Eye.GlobalPosition.DistanceTo(_rack) < RACK_REACH ? "back on the rack" : StowPlace(_p.Eye.GlobalPosition, (float)Data.Config.kit.stowReach + 1.2f) != null ? "back on her" : "put it down")}";
                }
                mm.SetInstanceTransform(n++, at);
            }
        }
        mm.VisibleInstanceCount = n;
        _ghost.Visible = ghost;
        // Desktop, empty-handed, on foot: what a click would take.
        if (!_p.Xr && !_p.Seated && Carried() == null)
        {
            if (OffLook(eye, _rack, RACK_REACH) < LOOK_NEAR + 0.15f) _kitLine = "\nClick: take a plank off the rack";
            else if (LookedPlank(eye) != null) _kitLine = "\nClick: take up the plank";
            else if (LookedStowed(eye) != null) _kitLine = "\nClick: take a plank off her";
        }
    }

    /// <summary>For pictures (--plankdemo=carry|drive): a plank taken off the rack and carried; or two wedged before her front wheels and her driven up onto them.</summary>
    public string KitDemo;
    int _kitStep;
    double _kitT, _kitT0, _kitY0;

    void RunKitDemo()
    {
        TruckState t = null;
        foreach (var o in _sim.trucks.Values) { t = o; break; }
        if (t == null) return;
        _kitT = _sim.time - _kitT0;
        if (_kitStep == 0) { _kitSay("kitNew", 1, "plank", null); _kitStep = 1; return; }
        if (KitDemo == "carry" || _kitStep > 20) { if (KitDemo != "carry") DriveDemo(t); return; }
        var held = Carried();
        if (held == null) return;
        // A plank wedged before each front wheel (a point a metre ahead of it: Placement wedges it).
        int wheel = _kitStep == 1 ? 0 : 1;
        var K = Kit.Of(Data.SpecOf(t));
        var m = K.MOUNTS[wheel];
        var w = Vehicle.DesignToWorld(t, new[] { m.p.x + K.COM.x, 0, m.p.z + K.COM.z - 1.0 });
        var at = Placement(w[0], w[2], 0);
        _kitSay("kitLay", 1, held.id, new[] { at.x, at.z, at.yaw });
        GD.Print($"plank demo: laid {held.id} wedged {at.wedged} at {at.x:0.00}, {at.z:0.00}");
        if (_kitStep == 1) { _kitStep = 2; _kitSay("kitNew", 1, "plank", null); }
        else { _kitStep = 21; _kitT0 = _sim.time; _kitT = 0; _kitY0 = t.pos[1]; var l = _toBarn * new Vector3((float)t.pos[0], (float)t.pos[1], (float)t.pos[2]); GD.Print($"plank demo: she stands at barn {l.X:0.0}, {l.Z:0.0}"); }
    }

    /// <summary>Her engine started, first gear, a little throttle until her front wheels are up on the planks, then the brakes.</summary>
    void DriveDemo(TruckState t)
    {
        switch (_kitStep)
        {
            case 21: _say("master", 1, null); _say("starter", 1, null); _kitStep = 22; break;
            case 22: if (_kitT > 3) { _say("starter", 0, null); _say("handbrake", 0, null); _say("gear", 1, null); _kitStep = 23; } break;
            case 23: if (_kitT > 4) { _say("throttle", 0.35, null); _kitStep = 24; } break;
            case 24:
                double up = t.pos[1] - _kitY0;
                if (_kitT > 12 || t.wheels[0].contact && up > 0.025 && _kitT > 6)
                {
                    _say("throttle", 0, null); _say("brake", 1, null); _say("gear", 0, null);
                    _kitStep = 25;
                }
                break;
            case 25:
                if (_kitT > 16) { _kitStep = 26; GD.Print($"plank demo: she is up {t.pos[1] - _kitY0:0.000} m; front wheels sink {t.wheels[0].sink:0.000} {t.wheels[1].sink:0.000}"); }
                break;
        }
    }
}
