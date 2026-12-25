using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The RECOVERY KIT, step 1: her winch's hook taken off her bumper on foot, carried out on its
/// cable and put round a tree or a post (the web game's App.ts hook hands; the rules are
/// sim/Simulation.cs TakeHook / CarryHook / AttachHook / DropHook, the web's simulation.ts).
/// Then, back in her seat, the winch lever (or Z, a controller's X) winds her to it.
///
/// Desktop: look at the hook within reach and click (or E, a controller's A): it is carried in
/// front of you. Look at a tree or post within reach (a yellow ring shows which) and click: it
/// goes round it. Click at the ground: put down there. Q (a controller's B): put down at your feet;
/// by her bumper it goes home. Headset: the grip (or the trigger) by the hook takes it; carried
/// while that button is held; let go within reach of a tree or post (the ring shows it), it hooks
/// on; anywhere else it is put down (by her bumper, home). Carried further than her cable it is
/// pulled from your hand.
/// It goes on another truck too, at any of her tow places near you (each a small dot while you carry it), and a
/// rotator (docs/ROTATOR.md) has several hooks: you take the one you look at.
/// Drawn: the ring and the dots, two draw calls while you carry it. The hook and cable are TruckParts'.
/// </summary>
public sealed class HookHands
{
    readonly Simulation _sim;
    readonly TruckState _t;
    readonly string _me;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[], int> _sayLine;
    /// <summary>Which of her lines the hands have, or would take (0 her winch; a rotator's others: docs/ROTATOR.md).</summary>
    int _line;
    void _say(string control, double value, string @ref, double[] args) => _sayLine(control, value, @ref, args, _line);
    WinchState W => _t.Line(_line);
    readonly MultiMeshInstance3D _dots;
    readonly MeshInstance3D _ring;
    /// <summary>Anchors by an 8 m grid (there may be thousands of trees: asked by place).</summary>
    readonly Dictionary<(int, int), List<Anchor>> _grid = new();
    int _gridCount = -1;
    const float GRID = 8;

    /// <summary>Desktop: how far a thing is reached and how far off the look's middle (the web's desktop.pick).</summary>
    const float REACH = 3.2f, CONE_DEG = 22;
    /// <summary>Headset: a hand takes the hook within this of it (the web's grabRadius + 0.12).</summary>
    const float GRAB = 0.25f;

    bool _desk;
    int _hand = -1;
    bool _byTrigger;
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    bool _gripWas2, _trigWas2;
    /// <summary>What a click would do now (desktop), or what a let-go would hook onto (headset).</summary>
    string _aimed;
    /// <summary>Desktop: the snatch block looked at (its strap's id), with the hook in hand.</summary>
    string _block;
    bool _hookSeen, _groundSeen;
    double _takenAt = -1;

    public HookHands(Simulation sim, TruckState t, Node parent, string me, Func<float, float, float> ground, Action<string, double, string, double[], int> say)
    {
        _sim = sim;
        _t = t;
        _me = me;
        _ground = ground;
        _sayLine = say;
        _ring = new MeshInstance3D
        {
            Name = "HookRing",
            Mesh = new TorusMesh { InnerRadius = 0.2f, OuterRadius = 0.25f, Rings = 16, RingSegments = 6 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.85f, 0.2f), NoDepthTest = true },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(_ring);
        // With the hook in hand, a small dot at every place near you that it could go on another truck.
        _dots = new MultiMeshInstance3D
        {
            Name = "HookPlaces", TopLevel = true, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new SphereMesh { Radius = 0.045f, Height = 0.09f, RadialSegments = 8, Rings = 4 }, InstanceCount = 40, VisibleInstanceCount = 0 },
            MaterialOverride = _ring.MaterialOverride, CustomAabb = new Aabb(new Vector3(-1e4f, -1e4f, -1e4f), new Vector3(2e4f, 2e4f, 2e4f)),
        };
        parent.AddChild(_dots);
    }

    bool NoWinch => Data.SpecOf(_t).noWinch;
    /// <summary>The hook is in my hand (as the model has it).</summary>
    public bool Carrying => W.hook == "held" && W.holder == _me;
    /// <summary>Carried, or just taken (the model hears of it at its next tick).</summary>
    public bool Busy => _desk || _hand >= 0;
    public int Hand => _hand;

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>Where a line's hook is now (world).</summary>
    Vector3 HookAt(int k) => _t.Line(k) is var w && (w.hook == "home" || w.hookPos == null) ? V(_sim.HookHome(_t, k)) : V(w.hookPos);
    Vector3 HookAt() => HookAt(_line);
    string Name => _t.lines == null ? "the winch hook" : $"the {(_line == 0 ? "left boom line" : Winch.SpecOf(_t, _line).label)}'s hook";

    void Index()
    {
        var all = _sim.ground.Anchors;
        if (all.Count == _gridCount) return;
        _gridCount = all.Count;
        _grid.Clear();
        foreach (var a in all.Values)
        {
            if (a.kind == "ground") continue; // (the kit's ground anchors move: asked apart, in TargetsNear)
            var k = ((int)Math.Floor(a.x / GRID), (int)Math.Floor(a.z / GRID));
            if (!_grid.TryGetValue(k, out var l)) _grid[k] = l = new List<Anchor>();
            l.Add(a);
        }
    }

    readonly List<Anchor> _near = new();
    List<Anchor> AnchorsNear(Vector3 p, float r)
    {
        Index();
        _near.Clear();
        for (int gz = (int)Math.Floor((p.Z - r) / GRID); gz <= (int)Math.Floor((p.Z + r) / GRID); gz++)
            for (int gx = (int)Math.Floor((p.X - r) / GRID); gx <= (int)Math.Floor((p.X + r) / GRID); gx++)
                if (_grid.TryGetValue((gx, gz), out var l)) _near.AddRange(l);
        return _near;
    }

    Vector3 PointOf(Anchor a) => V(_sim.ground.AnchorPoint(a));

    /// <summary>
    /// What the hook can go on near `p`: trees and posts; and once its cable runs through a snatch block,
    /// her own tow hooks (the double line), but never the tree the block is on. Each by its id and point.
    /// </summary>
    readonly List<(string id, Vector3 at)> _targets = new();
    List<(string id, Vector3 at)> TargetsNear(Vector3 p, float r)
    {
        _targets.Clear();
        string blockTree = W.via != null && _sim.kit.TryGetValue(W.via.strap, out var s) ? s.anchor : null;
        foreach (var a in AnchorsNear(p, r)) if (a.id != blockTree) _targets.Add((a.id, PointOf(a)));
        // (The kit's ground anchors lying on the ground: a few at most.)
        foreach (var id in _sim.ground.KitAnchors)
        {
            var a = _sim.ground.AnchorById(id);
            if (a == null || a.id == blockTree) continue;
            var at = PointOf(a);
            if (at.DistanceTo(p) < r) _targets.Add((a.id, at));
        }
        if (W.via != null && Data.SpecOf(_t).towPoints != null)
            foreach (var name in Data.SpecOf(_t).towPoints.Keys)
            {
                var at = V(_sim.TowPoint(_t, $"{_t.id}/{name}"));
                if (at.DistanceTo(p) < r) _targets.Add(($"{_t.id}/{name}", at));
            }
        // (Any other truck near: her tow hooks, sills and roof edges, her frame's corners, and lifting slings round one that stands up.)
        foreach (var o in _sim.trucks.Values)
        {
            if (o == _t || V(o.pos).DistanceTo(p) > r + 7) continue;
            foreach (var (name, place) in Kit.Of(Data.SpecOf(o)).TOWS)
            {
                string id = $"{o.id}/{name}";
                if (!_sim.Slingable(id)) continue;
                var at = V(Kit.HandPlace(_sim.trucks, id, Vehicle.DesignToWorld(o, place), new double[] { p.X, p.Y, p.Z }));
                if (at.DistanceTo(p) < r) _targets.Add((id, at));
            }
        }
        return _targets;
    }

    void ShowDots(Vector3 p)
    {
        int n = 0;
        foreach (var (id, at) in TargetsNear(p, 6))
            if (id.Contains('/') && n < _dots.Multimesh.InstanceCount) _dots.Multimesh.SetInstanceTransform(n++, new Transform3D(Basis.Identity, at));
        _dots.Multimesh.VisibleInstanceCount = n;
        _dots.Visible = n > 0;
    }

    /// <summary>The target nearest a hand within `reach` of its point (headset), or null.</summary>
    string AnchorNear(Vector3 at, float reach)
    {
        string best = null;
        float bd = reach;
        foreach (var (id, p) in TargetsNear(at, reach + 1))
        {
            float d = p.DistanceTo(at);
            if (d < bd) { bd = d; best = id; }
        }
        return best;
    }

    /// <summary>A rigged strap's snatch block near `p` (within `reach`): its strap's id and where it is.</summary>
    (string id, Vector3 at)? BlockNear(Vector3 p, float reach)
    {
        (string, Vector3)? best = null;
        float bd = reach;
        foreach (var k in _sim.kit.Values)
        {
            if (Planks.BlockAt(k, _sim.ground) is not double[] b) continue;
            float d = V(b).DistanceTo(p);
            if (d < bd) { bd = d; best = (k.id, V(b)); }
        }
        return best;
    }

    /// <summary>Where a target named by the hook's rules is (world), or null.</summary>
    Vector3? TargetAt(string id)
    {
        var a = _sim.ground.AnchorById(id);
        if (a != null) return PointOf(a);
        var tp = _sim.TowPoint(_t, id) ?? Vehicle.TowPointWorld(_sim.trucks, id)?.at;
        return tp != null ? V(Kit.HandPlace(_sim.trucks, id, tp, _from)) : null;
    }

    /// <summary>Where you reach from: a sling is taken by the part of it nearest this.</summary>
    double[] _from = new double[3];

    void ShowRing(string id)
    {
        var at = id != null ? TargetAt(id) : null;
        _ring.Visible = at != null;
        if (at != null) _ring.GlobalPosition = at.Value;
    }

    // ---- desktop ----

    /// <summary>Each frame on foot (desktop): what the look is on, and the hook carried in front of you. `free`: nothing else in hand.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 look, bool on, bool free, Vector3? rival = null)
    {
        _aimed = null;
        _hookSeen = _groundSeen = false;
        _dots.Visible = false;
        _from = new double[] { eye.X, eye.Y, eye.Z };
        // (Pulled from my hand at the cable's end, or put down: the model's word is the last.)
        if (_desk && !Carrying && _sim.time > _takenAt + 0.2) _desk = false;
        if (NoWinch) { _ring.Visible = false; return; }
        bool InView(Vector3 p, float reach) => (p - eye).Length() < reach && Mathf.RadToDeg(look.AngleTo(p - eye)) < CONE_DEG;
        if (_desk)
        {
            var flat = new Vector3(look.X, 0, look.Z).Normalized();
            var carry = eye + flat * 0.55f + Vector3.Down * 0.55f;
            _say("hookAt", 1, null, new double[] { carry.X, carry.Y, carry.Z });
            _block = null;
            ShowDots(eye);
            if (on)
            {
                // The anchor in view looked at most squarely (with the cable through a block: her own tow hooks too).
                float off = float.MaxValue;
                foreach (var (id, p) in TargetsNear(eye, REACH + 1))
                {
                    if (!InView(p, REACH)) continue;
                    float ang = look.AngleTo(p - eye);
                    if (ang < off) { off = ang; _aimed = id; }
                }
                // A strap's snatch block looked at as squarely as any anchor: a click passes the cable through it (or takes it out).
                foreach (var k in _sim.kit.Values)
                {
                    if (Planks.BlockAt(k, _sim.ground) is not double[] b) continue;
                    var p = V(b);
                    if (!InView(p, REACH)) continue;
                    float ang = look.AngleTo(p - eye);
                    if (ang <= off + 1e-6f) { off = ang; _block = k.id; _aimed = null; }
                }
                if (_aimed == null)
                    for (float d = 0.4f; d <= 4; d += 0.08f)
                    {
                        var p = eye + look * d;
                        if (p.Y <= _ground(p.X, p.Z)) { _groundSeen = true; break; }
                    }
            }
            ShowRing(_aimed);
            if (_block != null && Planks.BlockAt(_sim.kit[_block], _sim.ground) is double[] bb) { _ring.Visible = true; _ring.GlobalPosition = V(bb); }
            return;
        }
        _ring.Visible = false;
        // (Of a rotator's hooks, the one looked at most squarely.)
        // (`rival`: one of her handles is under the look too, as the bonnet's of a truck whose hook hangs just below it: the one looked at more squarely has the click.)
        float least = rival is Vector3 r ? look.AngleTo(r - eye) : float.MaxValue;
        if (on && free)
            for (int k = 0; k < _t.LineCount(); k++)
            {
                var h = HookAt(k);
                if (_t.Line(k).hook == "held" || !InView(h, REACH) || look.AngleTo(h - eye) >= least) continue;
                least = look.AngleTo(h - eye);
                _line = k;
                _hookSeen = true;
            }
    }

    /// <summary>Desktop: the left click (E, a controller's A). True if it was the hook's.</summary>
    public bool DeskClick()
    {
        if (_desk)
        {
            if (_block != null && Planks.BlockAt(_sim.kit[_block], _sim.ground) is double[] b)
            {
                _say("hookAt", 1, null, b);
                _say("reeve", 1, _block, null);
                return true;
            }
            if (_aimed != null && TargetAt(_aimed) is Vector3 p)
            {
                _say("hookAt", 1, null, new double[] { p.X, p.Y, p.Z });
                _say("hookAttach", 1, _aimed, null);
                _desk = false;
            }
            else if (_groundSeen) { _say("hookDrop", 1, null, null); _desk = false; }
            return true;
        }
        if (!_hookSeen) return false;
        var h = HookAt();
        _say("hookTake", 1, null, new double[] { h.X, h.Y, h.Z });
        _desk = true;
        _takenAt = _sim.time;
        return true;
    }

    /// <summary>Desktop: Q (a controller's B). True if it was the hook's: put down at your feet (by her bumper, home).</summary>
    public bool DeskPutDown()
    {
        if (!_desk) return false;
        _say("hookDrop", 1, null, null);
        _desk = false;
        _ring.Visible = _dots.Visible = false;
        return true;
    }

    /// <summary>Getting into her with the hook in hand: it is put down where you stand (by her bumper, home).</summary>
    public void LetGo()
    {
        if (!Busy) return;
        if (Carrying) _say("hookDrop", 1, null, null);
        _desk = false;
        _hand = -1;
        _ring.Visible = _dots.Visible = false;
    }

    /// <summary>You are at another truck now: nothing of this one's is looked at.</summary>
    public void Leave()
    {
        _aimed = _block = null;
        _hookSeen = _groundSeen = false;
        _ring.Visible = false;
    }

    // ---- headset ----

    /// <summary>Each frame on foot in the headset. Returns which hands the hook has (their buttons are its).</summary>
    public bool[] UpdateXR(CabHands.Frame[] f)
    {
        var mine = new bool[2];
        if (NoWinch) { _ring.Visible = false; return mine; }
        for (int h = 0; h < 2; h++)
        {
            bool gp = f[h].GripDown && !_gripWas[h], tp = f[h].TriggerDown && !_trigWas[h];
            _gripWas[h] = f[h].GripDown;
            _trigWas[h] = f[h].TriggerDown;
            if (_hand >= 0) continue;
            if (!f[h].Tracked || !(gp || tp)) continue;
            float near = GRAB;
            int which = -1;
            for (int k = 0; k < _t.LineCount(); k++)
                if (_t.Line(k).hook != "held" && f[h].Grip.DistanceTo(HookAt(k)) is float d && d < near) { near = d; which = k; }
            if (which < 0) continue;
            _line = which;
            var g = f[h].Grip;
            _say("hookTake", 1, null, new double[] { g.X, g.Y, g.Z });
            _hand = h;
            _byTrigger = !gp;
            _gripWas2 = f[h].GripDown;
            _trigWas2 = f[h].TriggerDown;
            _takenAt = _sim.time;
        }
        _dots.Visible = false;
        if (_hand < 0) { _ring.Visible = false; return mine; }
        var fr = f[_hand];
        // (Pulled from the hand at the cable's end: the model has put it down.)
        if (!Carrying && _sim.time > _takenAt + 0.2) { _hand = -1; _ring.Visible = false; return mine; }
        mine[_hand] = true;
        if (!fr.Tracked) return mine;
        var at = fr.Grip;
        _from = new double[] { at.X, at.Y, at.Z };
        _say("hookAt", 1, null, _from);
        ShowDots(at);
        // The other button with the hook at a strap's snatch block: the cable goes through it (again: out of it).
        if ((_byTrigger ? f[_hand].GripDown && !_gripWas2 : f[_hand].TriggerDown && !_trigWas2) && BlockNear(at, (float)Data.Config.kit.strap.reeveReach * 0.8f) is var blk && blk != null)
            _say("reeve", 1, blk.Value.id, null);
        _gripWas2 = f[_hand].GripDown;
        _trigWas2 = f[_hand].TriggerDown;
        _aimed = AnchorNear(at, (float)Winch.SpecOf(_t, _line).hookReach);
        ShowRing(_aimed);
        bool held = _byTrigger ? fr.TriggerDown : fr.GripDown;
        if (!held)
        {
            // Let go by an anchor: it hooks on. Anywhere else: put down (by the bumper, it goes home).
            if (_aimed != null) _say("hookAttach", 1, _aimed, null);
            else _say("hookDrop", 1, null, null);
            _hand = -1;
            _ring.Visible = false;
        }
        return mine;
    }

    /// <summary>In words, where the hook would go: "on the Ranger's roof, left".</summary>
    string PlaceName(string id)
    {
        int cut = id.IndexOf('/');
        if (cut < 0) return "round this";
        if (id[..cut] == _t.id) return "on her own tow hook (a double line)";
        string who = _sim.trucks.TryGetValue(id[..cut], out var o) ? Data.SpecOf(o).name ?? o.spec : "truck";
        string what = id[(cut + 1)..] switch
        {
            "front" or "frontRight" => "front tow hook", "frontLeft" => "front tow hook, left", "rear" or "rearRight" => "rear tow hook", "rearLeft" => "rear tow hook, left",
            "left" => "left sill", "right" => "right sill", "roofLeft" => "roof edge, left", "roofRight" => "roof edge, right",
            "lugFrontLeft" => "frame, front left", "lugFrontRight" => "frame, front right", "lugRearLeft" => "frame, rear left", "lugRearRight" => "frame, rear right",
            "slingFront" => "lifting slings round her front", "slingMid" => "lifting slings round her middle", "slingRear" => "lifting slings round her tail",
            var other => other,
        };
        return $"on the {who}: {what}";
    }

    /// <summary>The readout's line for the hook.</summary>
    public string Line(bool xr, bool pad)
    {
        if (NoWinch) return "";
        string click = pad ? "A" : "click", put = pad ? "B" : "Q";
        if (xr)
        {
            if (_hand >= 0) return _aimed != null ? $"\n{Name}: let go to put it {PlaceName(_aimed)}" : $"\n{Name}: carry it to a tree, a post or another truck and let go there";
            return "";
        }
        if (_desk)
            return _block != null ? $"\n{Name}: {click} to run the cable {(W.via?.strap == _block ? "out of" : "through")} the snatch block"
                : _aimed != null ? $"\n{Name}: {click} to put it {(PlaceName(_aimed))} · {put}: put it down"
                : _groundSeen ? $"\n{Name}: {click} to put it down here · {put}: at your feet"
                : $"\n{Name}: carry it to a tree, a post or another truck, look at it and {click} · {put}: put it down";
        if (_hookSeen) return $"\n{Name}: {click} to take it{(W.hook == "anchored" ? " off" : "")}";
        if (W.hook == "anchored") return _t.lines == null ? "\nhooked on: in her seat, the winch lever (Z) winds her in" : "\nhooked on: her remote control winds it in";
        return "";
    }
}
