using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The cab's controls worked by hand: the web game's src/controls (Control, Wheel, GearStick,
/// NotchLever, Toggle, Button, PullKnob), ported with their grab maths unchanged.
///
/// Each control's moving part (the wheel's spinner, a lever's arm, a switch's bat, a button's
/// cap, a knob) comes out of the exported model on its own (ctl&lt;i&gt;_&lt;k&gt; meshes, in that part's
/// own frame) and is merged here into ONE mesh with its own material, which glows while a hand
/// is on it. Where each control stands in her and how it works is data/ranger.controls.json,
/// written by tools/export/truck.cjs from the web game's own truck. What stands still (a
/// switch's plate, a knob's bezel) is in her merged body.
///
/// Data flow, as the web game's: a hand moves a control, the control says its channel's value
/// (`Emit`), the drive turns it into an intent for the model; every frame `Sync` sets the
/// control from the truck's state, except while a hand holds it.
/// </summary>
public abstract class Control
{
    public enum Kinds { Grab, Press }
    public abstract Kinds Kind { get; }
    public readonly string Id, Channel, Label;
    /// <summary>Its moving part's name in her export (ctl&lt;i&gt;, liv&lt;i&gt;, xct&lt;i&gt;...).</summary>
    public readonly string Mesh;
    /// <summary>The control's frame, in her body's (it rides her).</summary>
    public readonly Node3D Root;
    /// <summary>Its moving part, in the control's frame.</summary>
    public readonly Node3D Moving;
    protected readonly Transform3D Rest;
    public bool Held, Hovered;
    /// <summary>Can a hand work it now (not one behind a shut bonnet panel: the web game's `enabled`).</summary>
    public bool Enabled { get => _enabled && !_lost; set => _enabled = value; }
    bool _enabled = true, _lost;
    /// <summary>This wreck lacks it: not drawn, never worked.</summary>
    public void Lost() { _lost = true; Root.Visible = false; }
    public virtual bool MultiGrab => false;
    /// <summary>Desktop: how near the look must pass to take it (m), if not the usual grab or press shape (the wheel: its rim's own tube, as the web game's ray meets the rim itself).</summary>
    public virtual double? DeskShape => null;
    /// <summary>The hand's thumb button (A / X) is this control's while the hand holds it (a car handbrake's release).</summary>
    public virtual bool UsesThumb => false;
    /// <summary>Where its value goes (the drive's intents).</summary>
    public Action<string, double> Emit = (_, _) => { };
    /// <summary>A pulse in the hand working it: strength 0..1, seconds.</summary>
    public Action<float, float> Haptic = (_, _) => { };
    StandardMaterial3D _glow;
    ulong _pendingUntil;
    /// <summary>Where a hand holds it, in the moving part's frame (a lever's knob).</summary>
    protected Vector3 GripLocal;

    protected Control(ControlData d, Node3D body, MeshInstance3D mesh)
    {
        Id = d.id; Channel = d.channel; Label = d.label; Mesh = d.mesh;
        Root = new Node3D { Name = "control_" + d.id, Transform = d.Root };
        body.AddChild(Root);
        Rest = d.MovingRest;
        Moving = new Node3D { Name = "moving", Transform = Rest };
        Root.AddChild(Moving);
        if (mesh != null)
        {
            Moving.AddChild(mesh);
            // Its own material (the merge makes one), so it alone glows.
            _glow = mesh.Mesh.SurfaceGetMaterial(0) as StandardMaterial3D;
            for (int s = 1; s < mesh.Mesh.GetSurfaceCount(); s++)
                if (mesh.Mesh.SurfaceGetMaterial(s) is StandardMaterial3D m2) m2.EmissionEnabled = true;
            if (_glow != null) _glow.EmissionEnabled = true;
        }
        GripLocal = d.grip ?? Vector3.Zero;
    }

    /// <summary>Distance (m) from a world point to the part you'd grab or press.</summary>
    public abstract double DistanceTo(Vector3 world);

    /// <summary>Where a hand holds it (world).</summary>
    public virtual Vector3 GrabPoint() => Moving.GlobalTransform * GripLocal;

    /// <summary>
    /// How near a ray (world, `dir` unit) comes to the control, and how far along it: for the
    /// desktop's aim and the VR pointer (the web game's unseen grab shapes round each control).
    /// </summary>
    public virtual double RayDistance(Vector3 origin, Vector3 dir, out double along)
    {
        var p = GrabPoint();
        along = Math.Max(0, (p - origin).Dot(dir));
        return DistanceTo(origin + dir * (float)along);
    }

    /// <summary>Point (world) in the control's frame.</summary>
    protected Vector3 ToLocal(Vector3 world) => Root.GlobalTransform.AffineInverse() * world;

    public void SetHover(bool on)
    {
        if (on == Hovered) return;
        Hovered = on;
        if (_glow != null) _glow.Emission = on ? new Color(0.2f, 0.33f, 0.2f) : Colors.Black;
    }

    protected void Lit(bool on)
    {
        if (_glow != null && !Hovered) _glow.Emission = on ? new Color(0.16f, 0.29f, 0.06f) : Colors.Black;
    }

    /// <summary>We have just set it ourselves: for a moment `Sync` must not put it back to the state's older value.</summary>
    protected void MarkPending() => _pendingUntil = Time.GetTicksMsec() + 600;
    protected bool Awaiting(bool agrees)
    {
        if (agrees) _pendingUntil = 0;
        return !agrees && Time.GetTicksMsec() < _pendingUntil;
    }

    public abstract void Sync(TruckState t);
    public virtual void GrabStart(Pointer p) { }
    public virtual void GrabMove(Pointer p) { }
    public virtual void GrabEnd(Pointer p) { }
    /// <summary>Desktop drag: the mouse's movement in pixels (y down).</summary>
    public virtual void Nudge(float dx, float dy) { }
    public virtual void PressStart() { }
    public virtual void PressEnd() { }
    /// <summary>Desktop: which of the keys' axes (A / D across, W / S fore and aft) work it while the hand is on it, so they don't also drive her (the web game's keyAxes).</summary>
    public virtual (bool x, bool y) KeyAxes => (false, false);
    /// <summary>Desktop, the hand on it: the keys (and a controller's left stick) work it. `move` held (-1..1 each), `step` pressed this frame (the web game's keyWork).</summary>
    public virtual void KeyWork(Vector2 move, Vector2I step, double dt) { }
    /// <summary>Desktop: worked by itself each frame while the mouse's hand is on it (the web game's keyWork: a lever pumped, the dipstick held up).</summary>
    public virtual void DeskWork(double dt) { }

    public static Control Make(ControlData d, Node3D body, MeshInstance3D mesh) => d.type switch
    {
        "Wheel" => new SteeringWheel(d, body, mesh),
        "GearStick" => new GearStick(d, body, mesh),
        "NotchLever" => new NotchLever(d, body, mesh),
        "SteerLever" => new SteerLever(d, body, mesh),
        "CarHandbrake" => new CarHandbrake(d, body, mesh),
        "Toggle" => new Toggle(d, body, mesh),
        "Button" => new PushButton(d, body, mesh),
        "CbKey" => new CbKey(d, body, mesh),
        "PullKnob" => new PullKnob(d, body, mesh),
        "HingedPanel" => new HingedPanel(d, body, mesh),
        "Cap" => new Cap(d, body, mesh),
        "HandLever" => new HandLever(d, body, mesh),
        "Dipstick" => new Dipstick(d, body, mesh),
        "Tap" => new Tap(d, body, mesh),
        "DomeLamp" => new DomeLamp(d, body, mesh),
        _ => null,
    };
}

/// <summary>A hand (or the desktop mouse) as a control sees it. One per hand, kept: the wheel keys its memory on it.</summary>
public sealed class Pointer
{
    public Vector3 Position;
    /// <summary>The hand's thumb button (A / X) is down: a car handbrake's release, while that hand holds it.</summary>
    public bool Thumb;
}

/// <summary>One control as exported (data/ranger.controls.json).</summary>
public sealed class ControlData
{
    public string id, mesh, type, channel, label;
    public Transform3D Root, MovingRest;
    public Vector3? grip;
    public double radius, maxAngle, length, planeAngle, depthAngle, size;
    public string mode;
    public int? home;
    public List<(double angle, double value)> notches = new();
    // (What is worked outside her, on foot: the bonnet's panels, caps, levers, dipstick, tap. scripts/EngineBay.cs.)
    public Vector3? handle, aside;
    public List<Vector3> otherHandles = new();
    public double openAngle, max, pull, deskRate;
    public Dictionary<int, (double plane, double depth)> slots = new();

    public static List<ControlData> Load(string path, string list_ = "controls")
    {
        var list = new List<ControlData>();
        var root = Json.ParseString(Godot.FileAccess.GetFileAsString(path)).AsGodotDictionary();
        if (!root.ContainsKey(list_)) return list;
        foreach (var v in root[list_].AsGodotArray())
        {
            var c = v.AsGodotDictionary();
            // (A control the export took beyond the main list whose intent the model does not take stays drawn still: scripts/TruckParts.cs.)
            if (!TruckParts.Live(c["mesh"].AsString(), c["channel"].AsString())) continue;
            double N(string k) => c.ContainsKey(k) && c[k].VariantType != Variant.Type.Nil ? c[k].AsDouble() : 0;
            Vector3 V(Godot.Collections.Array a) => new((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble());
            var e = c["root"].AsGodotArray();
            float E(int i) => (float)e[i].AsDouble();
            var mv = c["moving"].AsGodotDictionary();
            var q = mv["quaternion"].AsGodotArray();
            var d = new ControlData
            {
                id = c["id"].AsString(), mesh = c["mesh"].AsString(), type = c["type"].AsString(), channel = c["channel"].AsString(), label = c["label"].AsString(),
                // (three.js's matrices are column-major: each four numbers a column.)
                Root = new Transform3D(new Basis(new Vector3(E(0), E(1), E(2)), new Vector3(E(4), E(5), E(6)), new Vector3(E(8), E(9), E(10))), new Vector3(E(12), E(13), E(14))),
                MovingRest = new Transform3D(new Basis(new Quaternion((float)q[0].AsDouble(), (float)q[1].AsDouble(), (float)q[2].AsDouble(), (float)q[3].AsDouble())), V(mv["position"].AsGodotArray())),
                grip = c.ContainsKey("grip") && c["grip"].VariantType != Variant.Type.Nil ? V(c["grip"].AsGodotArray()) : null,
                radius = N("radius"), maxAngle = N("maxAngle"), length = N("length"), planeAngle = N("planeAngle"), depthAngle = N("depthAngle"), size = N("size"),
                mode = c.ContainsKey("mode") && c["mode"].VariantType != Variant.Type.Nil ? c["mode"].AsString() : null,
                home = c.ContainsKey("home") && c["home"].VariantType != Variant.Type.Nil ? (int)c["home"].AsDouble() : null,
            };
            bool Has(string k) => c.ContainsKey(k) && c[k].VariantType != Variant.Type.Nil;
            if (Has("handle")) d.handle = V(c["handle"].AsGodotArray());
            if (Has("aside")) d.aside = V(c["aside"].AsGodotArray());
            if (Has("otherHandles")) foreach (var h in c["otherHandles"].AsGodotArray()) d.otherHandles.Add(V(h.AsGodotArray()));
            d.openAngle = N("openAngle"); d.max = N("max"); d.pull = N("pull"); d.deskRate = N("deskRate");
            if (Has("length")) d.length = N("length");
            if (c.ContainsKey("notches") && c["notches"].VariantType != Variant.Type.Nil)
                foreach (var n in c["notches"].AsGodotArray()) { var nd = n.AsGodotDictionary(); d.notches.Add((nd["angle"].AsDouble(), nd["value"].AsDouble())); }
            if (c.ContainsKey("slots") && c["slots"].VariantType != Variant.Type.Nil)
                foreach (var (k, s) in c["slots"].AsGodotDictionary()) { var sd = s.AsGodotDictionary(); d.slots[int.Parse(k.AsString())] = (sd["plane"].AsDouble(), sd["depth"].AsDouble()); }
            list.Add(d);
        }
        return list;
    }

    /// <summary>
    /// Her controls' moving parts put where they stand at rest, in a freshly loaded model (for a
    /// truck merged whole: the parked ones). They come out of the model in their own frames.
    /// </summary>
    public static void PlaceAtRest(Node3D src, List<ControlData> controls)
    {
        foreach (var d in controls)
            foreach (var n in src.FindChildren($"{d.mesh}_*", "", true, false))
                if (n is Node3D m) m.Transform = d.Root * d.MovingRest;
    }
}

/// <summary>
/// The steering wheel. It turns about its local Z (toward the driver); each holding hand's angle
/// round the hub moves it, shared between the hands, so it goes hand over hand. Hard stop at the
/// lock with a bump; a light tick every 30 degrees. Steer -1 (full left) .. +1; clockwise as the
/// driver sees it is right.
/// </summary>
public sealed class SteeringWheel : Control
{
    public override Kinds Kind => Kinds.Grab;
    public override bool MultiGrab => true;
    readonly double _radius, _max;
    double _angle, _lastSent, _click;
    readonly Dictionary<Pointer, double> _prev = new();
    int _grabs;

    public SteeringWheel(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _radius = d.radius;
        _max = d.maxAngle;
    }

    // (The rim's tube is 17 mm thick: the look passing just inside or outside it goes on to what is behind, the gear knob in a small cab.)
    public override double? DeskShape => 0.022;

    public override double DistanceTo(Vector3 world)
    {
        var l = ToLocal(world);
        return new Vector2(new Vector2(l.X, l.Y).Length() - (float)_radius, l.Z).Length();
    }

    public override double RayDistance(Vector3 origin, Vector3 dir, out double along)
    {
        // Where the ray meets the wheel's plane, then how far that is from the rim.
        var o = ToLocal(origin);
        var dl = Root.GlobalBasis.Inverse() * dir;
        along = 0;
        if (Math.Abs(dl.Z) < 1e-4) return 1e9;
        double t = -o.Z / dl.Z;
        if (t < 0) return 1e9;
        along = t;
        return DistanceTo(origin + dir * (float)t);
    }

    double HandAngle(Pointer p)
    {
        var l = ToLocal(p.Position);
        return Math.Atan2(l.Y, l.X);
    }

    public override void GrabStart(Pointer p)
    {
        Held = true;
        _grabs++;
        _prev[p] = HandAngle(p);
    }

    public override void GrabMove(Pointer p)
    {
        double phi = HandAngle(p);
        double before = _prev.TryGetValue(p, out var b) ? b : phi;
        _prev[p] = phi;
        double d = phi - before;
        d = Math.Atan2(Math.Sin(d), Math.Cos(d));
        Turn(d / Math.Max(1, _grabs));
    }

    public override void GrabEnd(Pointer p)
    {
        _prev.Remove(p);
        _grabs = Math.Max(0, _grabs - 1);
        if (_grabs == 0)
        {
            Held = false;
            _prev.Clear();
            MarkPending();
        }
    }

    // Mouse right = clockwise = right.
    public override void Nudge(float dx, float dy) => Turn(-dx * 0.012);

    /// <summary>The web game's CONFIG.desktop.sticky.wheelTurnRate: full lock a second this many times over.</summary>
    const double KeyTurnRate = 1.2;
    public override (bool x, bool y) KeyAxes => (true, false);
    // D (right) turns it clockwise, as the driver sees it.
    public override void KeyWork(Vector2 move, Vector2I step, double dt) => Turn(-move.X * KeyTurnRate * _max * dt);

    void Turn(double d)
    {
        double next = Math.Clamp(_angle + d, -_max, _max);
        double moved = next - _angle;
        if (next != _angle && Math.Abs(next) == _max) Haptic(0.8f, 0.04f);
        _angle = next;
        Draw();
        _click += Math.Abs(moved);
        if (_click > Math.PI / 6) { _click = 0; Haptic(0.15f, 0.01f); }
        double steer = -_angle / _max;
        if (Math.Abs(steer - _lastSent) > 0.003)
        {
            _lastSent = steer;
            Emit(Channel, steer);
        }
    }

    void Draw() => Moving.Transform = Rest * new Transform3D(new Basis(Vector3.Back, (float)_angle), Vector3.Zero);

    public override void Sync(TruckState t)
    {
        if (Held) return;
        if (Awaiting(Math.Abs(t.steer + _angle / _max) < 0.01)) return;
        _angle = -t.steer * _max;
        _lastSent = t.steer;
        Draw();
    }
}

/// <summary>
/// The gear stick in its H-gate: a ball joint, across `planeAngle` a plane (R left; then the
/// gears in pairs, odd forward), along `depthAngle` forward or back. Across only in the neutral
/// crossway; a gear is in past 70 % of the slot, with a click in the hand.
/// </summary>
public sealed class GearStick : Control
{
    public override Kinds Kind => Kinds.Grab;
    readonly Dictionary<int, (double plane, double depth)> _slots;
    readonly double _len, _pa, _da;
    readonly int _lastPlane;
    (double plane, double depth) _place, _grabPlace;
    Vector3 _grabLocal;
    int _gear;
    const double GateCatch = 0.42, Engage = 0.7, GearAlong = 0.13;

    public GearStick(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _slots = d.slots;
        _len = d.length; _pa = d.planeAngle; _da = d.depthAngle;
        foreach (var s in _slots.Values) _lastPlane = Math.Max(_lastPlane, (int)s.plane);
        Draw();
    }

    /// <summary>The H-gate's rules for a stick being moved (the web game's hGate).</summary>
    public static (double plane, double depth, int gear) HGate((double plane, double depth) prev, (double plane, double depth) want, Dictionary<int, (double plane, double depth)> slots)
    {
        double last = 0;
        foreach (var s in slots.Values) last = Math.Max(last, s.plane);
        var (plane, depth) = prev;
        bool inCross = Math.Abs(depth) < 0.2;
        if (inCross) plane = Math.Max(-1, Math.Min(last, want.plane));
        double nearest = Math.Round(plane, MidpointRounding.AwayFromZero);
        if (Math.Abs(plane - nearest) < GateCatch)
        {
            plane = inCross ? plane : nearest;
            bool Has(int dd) { foreach (var (g, s) in slots) if (g != 0 && s.plane == nearest && s.depth == dd) return true; return false; }
            depth = Math.Max(Has(-1) ? -1 : 0, Math.Min(Has(1) ? 1 : 0, want.depth));
            if (Math.Abs(depth) >= 0.2) plane = nearest;
        }
        else depth = 0;
        int gear = 0;
        if (Math.Abs(depth) >= Engage)
            foreach (var (g, s) in slots) if (g != 0 && s.plane == nearest && s.depth == Math.Sign(depth)) gear = g;
        return (plane, depth, gear);
    }

    Vector3 Dir(double plane, double depth)
    {
        double ax = plane * _pa, az = -depth * _da;
        return new Vector3((float)Math.Sin(ax), (float)(Math.Cos(ax) * Math.Cos(az)), (float)(Math.Cos(ax) * Math.Sin(az))).Normalized();
    }

    void Draw()
    {
        var dir = Dir(_place.plane, _place.depth);
        var q = Vector3.Up.IsEqualApprox(dir) ? Quaternion.Identity : new Quaternion(Vector3.Up, dir);
        Moving.Transform = Rest * new Transform3D(new Basis(q), Vector3.Zero);
    }

    public override double DistanceTo(Vector3 world)
    {
        // A hand anywhere along the top of the stick has it.
        var p = ToLocal(world);
        var dir = Dir(_place.plane, _place.depth);
        double t = Math.Min(_len, Math.Max(_len - GearAlong, p.Dot(dir)));
        return p.DistanceTo(dir * (float)t);
    }

    public override void GrabStart(Pointer p)
    {
        Held = true;
        _grabPlace = _place;
        _grabLocal = ToLocal(p.Position);
    }

    public override void GrabMove(Pointer p)
    {
        var d = ToLocal(p.Position) - _grabLocal;
        // Hand travel at the knob, as plane and depth units.
        Move((_grabPlace.plane + d.X / (_len * Math.Sin(_pa)), _grabPlace.depth - d.Z / (_len * Math.Sin(_da))));
    }

    public override void GrabEnd(Pointer p)
    {
        Held = false;
        // It settles in its slot (or in the crossway, in neutral).
        _place = _gear == 0 ? (Math.Round(_place.plane, MidpointRounding.AwayFromZero), 0) : (_slots.TryGetValue(_gear, out var s) ? s : _slots[0]);
        Draw();
        MarkPending();
    }

    // Mouse right = across to the right, mouse up = forward.
    public override void Nudge(float dx, float dy) => Move((_place.plane + dx * 0.01, _place.depth - dy * 0.01));

    public override (bool x, bool y) KeyAxes => (true, true);
    // A slot a press: W forward, S back (through neutral); A / D across the crossway, only in neutral, as the gate allows.
    public override void KeyWork(Vector2 move, Vector2I step, double dt)
    {
        if (step.Y != 0) Move((Math.Round(_place.plane, MidpointRounding.AwayFromZero), Math.Max(-1, Math.Min(1, Math.Round(_place.depth, MidpointRounding.AwayFromZero) + step.Y))));
        if (step.X != 0 && Math.Abs(_place.depth) < 0.2) Move((Math.Max(-1, Math.Min(_lastPlane, Math.Round(_place.plane, MidpointRounding.AwayFromZero) + step.X)), 0));
    }

    void Move((double plane, double depth) want)
    {
        var r = HGate(_place, want, _slots);
        _place = (r.plane, r.depth);
        Draw();
        if (r.gear != _gear)
        {
            _gear = r.gear;
            Haptic(r.gear != 0 ? 0.8f : 0.3f, 0.03f);
            Emit(Channel, r.gear);
        }
    }

    public override void Sync(TruckState t)
    {
        if (Held) return;
        if (Awaiting(t.gear == _gear)) return;
        if (t.gear != _gear)
        {
            _gear = t.gear;
            _place = _slots.TryGetValue(t.gear, out var s) ? s : _slots[0];
            Draw();
        }
    }
}

/// <summary>
/// A lever with notches (handbrake, range, front axle, diff lock, hand throttle, winch). It
/// pivots about its local X: 0 upright, positive leaning back toward the driver. It follows the
/// hand's fore-and-aft travel as arc length at the knob, snaps into the nearest notch with a
/// click and says that notch's value. A sprung lever (the winch) goes home when let go.
/// </summary>
public sealed class NotchLever : Control
{
    public override Kinds Kind => Kinds.Grab;
    readonly List<(double angle, double value)> _n;
    readonly int? _home;
    readonly double _len, _min, _max;
    double _theta, _grabTheta, _grabZ, _drag;
    int _notch;

    public NotchLever(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _n = d.notches;
        _home = d.home;
        _len = d.length;
        _min = _n[0].angle - 0.08;
        _max = _n[^1].angle + 0.08;
        _notch = _home ?? 0;
        _theta = _n[_notch].angle;
        // (Exported at the angle she was in: put it upright, and turn it here.)
        Draw();
    }

    void Draw() => Moving.Transform = new Transform3D(new Basis(Vector3.Right, (float)_theta), Rest.Origin);

    public override double DistanceTo(Vector3 world)
    {
        // The upper half of the handle counts.
        var p = ToLocal(world);
        var dir = new Vector3(0, (float)Math.Cos(_theta), (float)Math.Sin(_theta));
        double t = Math.Clamp(p.Dot(dir), _len * 0.45, _len);
        return p.DistanceTo(dir * (float)t);
    }

    public override void GrabStart(Pointer p)
    {
        Held = true;
        _grabTheta = _theta;
        _drag = _theta;
        _grabZ = ToLocal(p.Position).Z;
    }

    public override void GrabMove(Pointer p) => SetTheta(_grabTheta + (ToLocal(p.Position).Z - _grabZ) / _len);

    public override void GrabEnd(Pointer p)
    {
        Held = false;
        _drag = _theta;
        SetTheta(_n[_home ?? _notch].angle);
        MarkPending();
    }

    public override void Nudge(float dx, float dy)
    {
        // Mouse down (toward you) = pulled back, the higher angle. Kept unsnapped, so a slow mouse still leaves a notch.
        _drag = Math.Clamp(_drag + dy * 0.006, _min, _max);
        SetTheta(_drag);
    }

    public override (bool x, bool y) KeyAxes => (false, true);
    // The notches run from forward (the lowest angle) to back. A sprung lever (the winch) is held over while
    // the key is held and goes home when let go; the others move a notch a press.
    public override void KeyWork(Vector2 move, Vector2I step, double dt)
    {
        int last = _n.Count - 1;
        if (_home is int home)
        {
            int want = Math.Max(0, Math.Min(last, home - Math.Sign((int)Math.Round(move.Y))));
            if (want != _notch || _theta != _n[want].angle) SetTheta(_n[want].angle);
        }
        else if (step.Y != 0) SetTheta(_n[Math.Max(0, Math.Min(last, _notch - step.Y))].angle);
        _drag = _theta;
    }

    int Nearest(double theta)
    {
        int best = 0;
        for (int i = 0; i < _n.Count; i++) if (Math.Abs(_n[i].angle - theta) < Math.Abs(_n[best].angle - theta)) best = i;
        return best;
    }

    void SetTheta(double raw)
    {
        _theta = Math.Clamp(raw, _min, _max);
        // Drawn where the hand has it, but pulled into the nearest notch when close to it.
        int n = Nearest(_theta);
        if (Math.Abs(_theta - _n[n].angle) < 0.1) _theta = _n[n].angle;
        Draw();
        if (n != _notch)
        {
            _notch = n;
            Haptic(0.8f, 0.035f);
            Emit(Channel, _n[n].value);
        }
    }

    public static double Read(string id, TruckState t) => id switch
    {
        "range" => t.range,
        "fourWD" => t.fourWD ? 1 : 0,
        "diffLock" => t.diffLock ? 1 : 0,
        "handbrake" => t.handbrake ? 1 : 0,
        "handThrottle" => Math.Round(t.handThrottle * 4) / 4,
        "winch" => t.winchLever,
        "ctis" => t.ctis,
        _ => 0,
    };

    public override void Sync(TruckState t)
    {
        if (Held) return;
        double v = Read(Id, t);
        int n = _n.FindIndex(x => x.value == v);
        if (n < 0 || Awaiting(n == _notch)) return;
        _notch = n;
        _theta = _n[n].angle;
        Draw();
    }
}

/// <summary>
/// A car's handbrake (the web game's controls/CarHandbrake.ts, line for line; the Scout's): a lever along
/// the tunnel, hinged at its back end, its grip forward with the release button in its tip. Pulled UP it
/// rides over a ratchet's teeth, a click at each, and holds at the last; the value sent is the share of its
/// travel (the model's handPull). It goes down only with the button in: in the headset the thumb's face
/// button (A / X) while the grip holds it; on desktop the button is pressed for you. Pivots about its
/// local X: the arm is drawn along -z and theta lifts its front. Numbers: the model's controls.carHandbrake.
/// </summary>
public sealed class CarHandbrake : Control
{
    public override Kinds Kind => Kinds.Grab;
    /// <summary>The hand's thumb button is this lever's release, not its usual job, while it holds it.</summary>
    public override bool UsesThumb => true;
    readonly double _len, _rest, _top, _grip, _mouse;
    readonly int _teeth;
    double _theta, _grabTheta, _grabHand, _drag;
    int _tooth;

    public CarHandbrake(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        var H = Data.Config.controls.carHandbrake;
        _rest = H.rest; _top = H.top; _teeth = H.teeth; _grip = H.grip; _mouse = H.mouse;
        _len = d.length;
        _theta = _rest;
        _drag = _theta;
        Draw();
    }

    void Draw() => Moving.Transform = new Transform3D(new Basis(Vector3.Right, (float)_theta), Rest.Origin);
    double AngleOf(int n) => _rest + (_top - _rest) * n / _teeth;
    int ToothAt(double theta) => Math.Clamp((int)Math.Floor((theta - _rest) / (_top - _rest) * _teeth + 1e-6), 0, _teeth);

    public override double DistanceTo(Vector3 world)
    {
        // Along the grip, its front `grip` of the bar. (The arm's forward direction is (0, s, -c).)
        var p = ToLocal(world);
        double c = Math.Cos(_theta), s = Math.Sin(_theta);
        double along = Math.Clamp(p.Y * s - p.Z * c, _len - _grip, _len);
        double dy = p.Y - along * s, dz = p.Z + along * c;
        return Math.Sqrt(p.X * p.X + dy * dy + dz * dz);
    }

    /// <summary>The angle the hand is at, seen from the hinge (lifting its front is +).</summary>
    double HandAngle(Pointer p)
    {
        var l = ToLocal(p.Position);
        return Math.Atan2(l.Y, -l.Z);
    }

    public override void GrabStart(Pointer p)
    {
        Held = true;
        _grabTheta = _theta;
        _grabHand = HandAngle(p);
    }

    public override void GrabMove(Pointer p) => Move(_grabTheta + HandAngle(p) - _grabHand, p.Thumb);

    public override void GrabEnd(Pointer p)
    {
        Held = false;
        // Let go, it drops onto the tooth below it.
        Move(AngleOf(_tooth), false);
        _drag = _theta;
        MarkPending();
    }

    /// <summary>Without the button the pawl stops it going down past its tooth; with it, it goes where it is put.</summary>
    void Move(double want, bool button)
    {
        double lo = button ? _rest : AngleOf(_tooth);
        _theta = Math.Clamp(want, lo, _top);
        Draw();
        int n = ToothAt(_theta);
        if (n != _tooth && (button || n > _tooth))
        {
            if (n > _tooth) Haptic(0.35f, 0.012f);
            _tooth = n;
            Emit(Channel, (double)n / _teeth);
        }
    }

    public override (bool x, bool y) KeyAxes => (false, true);
    // S pulls it up a click, W lets it down a click (the button in).
    public override void KeyWork(Vector2 move, Vector2I step, double dt)
    {
        if (step.Y == 0) return;
        int n = Math.Clamp(_tooth - step.Y, 0, _teeth);
        Move(AngleOf(n), true);
        _drag = _theta;
        MarkPending();
    }

    public override void Nudge(float dx, float dy)
    {
        // Mouse up (dy < 0) pulls it up; down lets it down (the button pressed for you).
        _drag = Math.Clamp(_drag - dy * _mouse, _rest, _top);
        Move(_drag, true);
        MarkPending();
    }

    public override void Sync(TruckState t)
    {
        if (Held) return;
        int n = (int)Math.Round(Vehicle.HandPullOf(t) * _teeth);
        if (Awaiting(n == _tooth)) return;
        _tooth = n;
        _theta = AngleOf(n);
        _drag = _theta;
        Draw();
    }
}

/// <summary>A toggle switch (the master switch, the headlamps): a press flips it; the bat tilts forward on, back off.</summary>
public sealed class Toggle : Control
{
    public override Kinds Kind => Kinds.Press;
    bool _on;

    public Toggle(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        GripLocal = new Vector3(0, 0.03f, 0) - Rest.Origin;
        Show(false);
    }

    public override Vector3 GrabPoint() => Root.GlobalTransform * new Vector3(0, 0.03f, 0);
    public override double DistanceTo(Vector3 world) => ToLocal(world).DistanceTo(new Vector3(0, 0.03f, 0));

    public override void PressStart()
    {
        Show(!_on);
        MarkPending();
        Haptic(0.5f, 0.03f);
        Emit(Channel, _on ? 1 : 0);
    }

    void Show(bool on)
    {
        _on = on;
        Moving.Transform = new Transform3D(new Basis(Vector3.Right, on ? -0.45f : 0.45f), Rest.Origin);
    }

    public override void Sync(TruckState t)
    {
        bool on = Id == "lights" ? t.lights : t.master;
        if (Awaiting(on == _on)) return;
        if (on != _on) Show(on);
    }
}

/// <summary>A push button (the starter: held, it cranks; lit while she cranks).</summary>
public sealed class PushButton : Control
{
    public override Kinds Kind => Kinds.Press;
    readonly bool _momentary;
    readonly float _size;
    bool _pressed;

    public PushButton(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _momentary = d.mode != "pulse";
        _size = (float)(d.size > 0 ? d.size : 0.65);
    }

    public override Vector3 GrabPoint() => Moving.GlobalPosition;
    public override double DistanceTo(Vector3 world) => ToLocal(world).DistanceTo(Moving.Position);

    public override void PressStart()
    {
        if (_pressed) return;
        _pressed = true;
        Moving.Position = new Vector3(0, 0.017f * _size, 0);
        Haptic(0.6f, 0.04f);
        Emit(Channel, 1);
    }

    public override void PressEnd()
    {
        if (!_pressed) return;
        _pressed = false;
        Moving.Position = new Vector3(0, 0.024f * _size, 0);
        if (_momentary) Emit(Channel, 0);
    }

    public override void Sync(TruckState t)
    {
        if (Id == "starter") Lit(t.engine.cranking);
        // (Her spade anchor's button is lit while it is wound down, or going down.)
        if (Id == "spade") Lit(t.spade != null && t.spade.want > 0.5);
    }
}

/// <summary>A key of the cab radio (the web's CbKey): its cap goes in while it is pressed.</summary>
public sealed class CbKey : Control
{
    public override Kinds Kind => Kinds.Press;
    bool _pressed;
    public CbKey(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh) { }
    public override Vector3 GrabPoint() => Moving.GlobalPosition;
    public override double DistanceTo(Vector3 world) => ToLocal(world).DistanceTo(Moving.Position);
    public override void PressStart()
    {
        if (_pressed) return;
        _pressed = true;
        Moving.Position = new Vector3(0, 0, -0.004f);
        Haptic(0.5f, 0.03f);
        Emit(Channel, 1);
    }
    public override void PressEnd()
    {
        if (!_pressed) return;
        _pressed = false;
        Moving.Position = new Vector3(0, 0, 0.002f);
    }
    public override void Sync(TruckState t) { }
}

/// <summary>A pull knob on a cable (the engine stop): a press pulls it out, another pushes it in.</summary>
public sealed class PullKnob : Control
{
    public override Kinds Kind => Kinds.Press;
    bool _out;

    public PullKnob(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        GripLocal = new Vector3(0, 0.036f, 0);
        Show(false);
    }

    public override double DistanceTo(Vector3 world) => ToLocal(world).DistanceTo(new Vector3(0, 0.036f + Moving.Position.Y, 0));

    public override void PressStart()
    {
        Show(!_out);
        MarkPending();
        Haptic(0.6f, 0.04f);
        Emit(Channel, _out ? 1 : 0);
    }

    void Show(bool o)
    {
        _out = o;
        Moving.Position = new Vector3(0, o ? 0.045f : 0, 0);
    }

    public override void Sync(TruckState t)
    {
        if (Awaiting(t.stop == _out)) return;
        if (t.stop != _out) Show(t.stop);
    }
}
