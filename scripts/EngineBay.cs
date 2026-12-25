using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

// FIND AND FIX (stage 5, step 1: docs/ENGINES.md). What is worked by hand OUTSIDE her, on foot,
// as the web game's src/view/truck/liveParts.ts and the controls it uses (HingedPanel, Cap,
// HandLever, Dipstick, Tap), their grab maths ported unchanged: the bonnet's side panels, the
// battery locker's lid, the fuel, radiator and oil caps, the lift pump's priming lever, the
// injection pump's stop lever, the dipstick and the drain tap under the fuel filter's glass bowl.
// And the readouts that are the only way she tells you anything: the liquid down each neck, oil
// on the dipstick, the layers in the glass bowl, what comes out of the bleed screw and the tap.
// Nothing here says what is wrong: each part only shows the state it is in.
//
// Each control's moving part comes out of the exported model (liv<i>_<k>: tools/export/truck.cjs)
// and is one mesh, one draw call; the readouts are a few small meshes, most hidden most of the time.

/// <summary>A panel on a hinge, lifted open and dropped shut (the bonnet's side panels, the battery locker's lid): a press swings it the other way.</summary>
public sealed class HingedPanel : Control
{
    public override Kinds Kind => Kinds.Press;
    readonly Vector3 _handle;
    readonly List<Vector3> _others;
    readonly double _openAngle;
    bool _open;
    double _angle;
    ulong _last;

    public HingedPanel(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _handle = d.handle ?? Vector3.Zero;
        _others = d.otherHandles;
        _openAngle = d.openAngle;
        GripLocal = _handle;
    }

    Vector3 InLeaf(Vector3 world) => Moving.GlobalTransform.AffineInverse() * world;

    public override double DistanceTo(Vector3 world)
    {
        var p = InLeaf(world);
        double d = p.DistanceTo(_handle);
        foreach (var h in _others) d = Math.Min(d, p.DistanceTo(h));
        return d;
    }

    public override void PressStart()
    {
        _open = !_open;
        MarkPending();
        Haptic(0.5f, 0.04f);
        Emit(Channel, _open ? 1 : 0);
    }

    /// <summary>How far open it is drawn (0 shut, 1 open: eased as it swings).</summary>
    public double Amount => _angle * _angle * (3 - 2 * _angle);

    public override void Sync(TruckState t)
    {
        bool want = Id switch { "bonnetLeft" => t.bonnet[0], "bonnetRight" => t.bonnet[1], "bonnetLid" => t.bonnet[0], "gate" => t.gate, "doorLeft" => t.doors[0], "doorRight" => t.doors[1], _ => t.parts.Get(Id) };
        if (!Awaiting(want == _open)) _open = want;
        // It swings over about half a second (a heavy sheet on a stiff hinge).
        ulong now = Time.GetTicksMsec();
        double dt = _last == 0 ? 0 : Math.Min(0.1, (now - _last) / 1000.0);
        _last = now;
        _angle += Math.Clamp((_open ? 1 : 0) - _angle, -dt * 2.2, dt * 2.2);
        Moving.Transform = new Transform3D(new Basis(Vector3.Right, (float)(Amount * _openAngle)), Rest.Origin);
    }
}

/// <summary>A filler cap (fuel, radiator, oil): a press takes it off or puts it back; off, it sits lifted and to one side of its neck.</summary>
public sealed class Cap : Control
{
    public override Kinds Kind => Kinds.Press;
    readonly Vector3 _aside;
    bool _open;
    double _shift;
    ulong _last;

    public Cap(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh) => _aside = d.aside ?? new Vector3(0, 0.05f, 0.12f);

    public override Vector3 GrabPoint() => Moving.GlobalPosition;
    public override double DistanceTo(Vector3 world) => Moving.GlobalPosition.DistanceTo(world);

    public override void PressStart()
    {
        _open = !_open;
        MarkPending();
        Haptic(0.5f, 0.04f);
        Emit(Channel, _open ? 1 : 0);
    }

    public override void Sync(TruckState t)
    {
        bool want = t.parts.Get(Id);
        if (!Awaiting(want == _open)) _open = want;
        ulong now = Time.GetTicksMsec();
        double dt = _last == 0 ? 0 : Math.Min(0.1, (now - _last) / 1000.0);
        _last = now;
        _shift += Math.Clamp((_open ? 1 : 0) - _shift, -dt * 4, dt * 4);
        // Up off the neck first, then across.
        float up = (float)Math.Min(1, _shift * 2), across = (float)Math.Max(0, _shift * 2 - 1);
        Moving.Transform = new Transform3D(new Basis(Vector3.Back, across * 0.5f), Rest.Origin + new Vector3(_aside.X * across, _aside.Y * up, _aside.Z * across));
    }
}

/// <summary>
/// A small lever worked by hand on the engine: the lift pump's priming lever and the injection
/// pump's stop lever. The arm lies along -x at rest and swings down about z, up to `max` rad;
/// gripped, it follows the hand. Desktop: a click puts a hand on it, which then works it steadily
/// until the next click.
/// </summary>
public sealed class HandLever : Control
{
    public override Kinds Kind => Kinds.Grab;
    readonly double _len, _max, _deskRate;
    double _at, _wanted, _deskPhase, _lo, _hi = 1;

    public HandLever(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _len = d.length > 0 ? d.length : 0.14;
        _max = d.max > 0 ? d.max : 0.9;
        _deskRate = d.deskRate > 0 ? d.deskRate : Id == "primer" ? 1.1 : 0.9;
        GripLocal = new Vector3((float)-_len, 0, 0);
    }

    public override double DistanceTo(Vector3 world) => (Moving.GlobalTransform.AffineInverse() * world).DistanceTo(GripLocal);

    void Draw() => Moving.Transform = new Transform3D(new Basis(Vector3.Back, (float)(_at * _max)), Rest.Origin);

    void Move(double to)
    {
        double next = Math.Clamp(to, _lo, _hi);
        // What was asked for counts as work on a lever that won't go (pushing against the rust).
        double asked = Math.Clamp(to, 0, 1);
        double moved = Math.Abs(asked - _wanted), down = Math.Max(0, next - _at);
        _wanted = asked;
        _at = next;
        Draw();
        if (Id == "primer" && down > 0) Emit("prime", down);
        else if (Id == "stopLever" && moved > 0) Emit("stopWork", moved);
    }

    public override void GrabStart(Pointer p)
    {
        Held = true;
        _wanted = _at;
        GrabMove(p);
    }

    public override void GrabMove(Pointer p)
    {
        var l = ToLocal(p.Position) - Rest.Origin;
        Move(Math.Atan2(-l.Y, -l.X) / _max);
    }

    public override void GrabEnd(Pointer p) { Held = false; _deskPhase = 0; }

    public override void DeskWork(double dt)
    {
        _deskPhase += dt * _deskRate * Math.PI * 2;
        Move((1 - Math.Cos(_deskPhase)) / 2);
    }

    public override void Sync(TruckState t)
    {
        var s = t.systems;
        // A seized stop lever only gives a little, more as it frees.
        if (Id == "stopLever" && s.stopSeized) { _lo = 1 - 0.04 - 0.1 * s.stopFree; _hi = 1; }
        else { _lo = 0; _hi = 1; }
        if (Held) return;
        double rest = Math.Clamp(Id == "stopLever" ? s.stopLever : 0, _lo, _hi);
        _at += (rest - _at) * 0.3;
        _wanted = _at;
        Draw();
    }
}

/// <summary>
/// The oil dipstick: grip its ring and draw it up out of its tube (up to `pull` m); let go and it
/// drops back. The wet length at its foot is the oil in the sump against its LOW and FULL notches:
/// that is the only reading. Its colour is the oil's age.
/// </summary>
public sealed class Dipstick : Control
{
    public override Kinds Kind => Kinds.Grab;
    readonly double _pull;
    double _out, _level;
    readonly MeshInstance3D _oil;
    readonly StandardMaterial3D _oilMat;
    static readonly Color Fresh = new(0x9a / 255f, 0x6a / 255f, 0x1c / 255f), Old = new(0x12 / 255f, 0x0d / 255f, 0x07 / 255f);
    const float Length = 0.4f;

    public Dipstick(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _pull = d.pull > 0 ? d.pull : 0.4;
        GripLocal = new Vector3(0, 0.024f, 0);
        // The oil's film on the blade (1.75 mm proud of it), from its foot up: scaled to the level.
        _oilMat = new StandardMaterial3D { AlbedoColor = Old, Roughness = 0.3f };
        _oil = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.0155f, 1, 0.0065f), Material = _oilMat }, Name = "oil" };
        Moving.AddChild(_oil);
    }

    public override double DistanceTo(Vector3 world) => (Moving.GlobalTransform.AffineInverse() * world).DistanceTo(GripLocal);

    void Draw() => Moving.Transform = new Transform3D(Basis.Identity, Rest.Origin + new Vector3(0, (float)_out, 0));

    public override void GrabStart(Pointer p) { Held = true; GrabMove(p); }
    public override void GrabMove(Pointer p)
    {
        _out = Math.Clamp(ToLocal(p.Position).Y - 0.024, 0, _pull);
        Draw();
    }
    public override void GrabEnd(Pointer p) => Held = false;

    /// <summary>Desktop: with a hand on it, it is drawn out and held up to look at.</summary>
    public override void DeskWork(double dt)
    {
        _out += (_pull - _out) * 0.15;
        Draw();
    }

    public override void Sync(TruckState t)
    {
        // The oil only wets it while it is home in the sump.
        if (_out < 0.01)
        {
            _level = t.systems.oilLevel;
            _oilMat.AlbedoColor = Fresh.Lerp(Old, (float)Math.Sqrt(Math.Min(1, t.systems.oilAge ?? 0)));
        }
        // Full (1.0) wets it to the FULL notch, 9 cm up.
        float h = (float)Math.Max(0.002, _level * 0.09);
        _oil.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(1, h, 1)), new Vector3(0, -Length + h / 2, 0));
        if (Held) return;
        _out *= 0.7;
        Draw();
    }
}

/// <summary>The drain tap under the fuel filter's glass bowl: a press turns its T-handle a quarter turn, along the pipe (open) or across it (shut).</summary>
public sealed class Tap : Control
{
    public override Kinds Kind => Kinds.Press;
    bool _open;

    public Tap(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh) { GripLocal = Vector3.Zero; Show(false); }

    public override Vector3 GrabPoint() => Root.GlobalTransform * new Vector3(0, -0.015f, 0);
    public override double DistanceTo(Vector3 world) => ToLocal(world).DistanceTo(new Vector3(0, -0.015f, 0));

    public override void PressStart()
    {
        Show(!_open);
        MarkPending();
        Haptic(0.4f, 0.025f);
        Emit(Channel, _open ? 1 : 0);
    }

    void Show(bool open)
    {
        _open = open;
        Moving.Transform = new Transform3D(new Basis(Vector3.Up, open ? 0 : Mathf.Pi / 2), Rest.Origin);
    }

    public override void Sync(TruckState t)
    {
        if (Awaiting(t.parts.drain == _open)) return;
        if (t.parts.drain != _open) Show(t.parts.drain);
    }
}

/// <summary>
/// Her engine bay as worked on foot: the outside controls (built from the model and
/// data/ranger.controls.json `outside`), a second set of hands for them (headset and desktop), and
/// the readouts. Run by the drive each frame while you are on foot.
/// </summary>
public sealed class EngineBay
{
    public readonly List<Control> Controls = new();
    public readonly CabHands Hands;
    readonly Node3D _body;
    Control _primer, _stop, _dip, _tap, _oilCap, _radCap;
    // The readouts: a neck's dark hole and the liquid in it; the glass bowl's two layers; the spurt at the bleed screw; the tap's run.
    readonly (MeshInstance3D hole, MeshInstance3D surface, StandardMaterial3D mat)[] _necks = new (MeshInstance3D, MeshInstance3D, StandardMaterial3D)[3];
    MeshInstance3D _fuelLayer, _waterLayer, _spurt, _run;
    StandardMaterial3D _spurtMat, _runMat;
    Vector3 _bowl, _bleed;
    int _strokes = -1;
    double _spurtFor;
    static readonly Color FuelC = new(0xb8 / 255f, 0x86 / 255f, 0x2a / 255f), WaterC = new(0x6f / 255f, 0x9a / 255f, 0x8a / 255f), DarkC = new(0x0c / 255f, 0x0c / 255f, 0x0a / 255f);
    const float BowlR = 0.036f, BowlH = 0.07f;

    /// <summary>`body`: her body's node (her model's frame, origin at her centre of mass).</summary>
    public EngineBay(PackedScene model, Node3D body, string controlsJson, Node parent, Settings s, Action<string, double> say)
    {
        _body = body;
        var src = model.Instantiate<Node3D>();
        foreach (var d in ControlData.Load(controlsJson, "outside"))
        {
            string pre = $"{d.mesh}_";
            var mesh = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith(pre));
            mesh.Name = "mesh";
            if (mesh.Mesh is ArrayMesh am && am.GetSurfaceCount() == 0) { mesh.Free(); mesh = null; }
            var c = Control.Make(d, body, mesh);
            if (c == null) continue;
            c.Emit = say;
            Controls.Add(c);
            switch (c.Id) { case "primer": _primer = c; break; case "stopLever": _stop = c; break; case "dipstick": _dip = c; break; case "drainTap": _tap = c; break; case "oilCap": _oilCap = c; break; case "radCap": _radCap = c; break; }
        }
        src.Free();
        Hands = new CabHands(Controls, parent, s);
        BuildReadouts(controlsJson);
    }

    /// <summary>A part's moving meshes (liv&lt;i&gt;_&lt;k&gt;) put where they stand at rest, in a freshly loaded model (a truck merged whole).</summary>
    public static void PlaceAtRest(Node3D src, string controlsJson)
    {
        // (Shut: panels down, caps on, levers and dipstick home, the tap across its pipe.)
        foreach (var d in ControlData.Load(controlsJson, "outside"))
            foreach (var n in src.FindChildren($"{d.mesh}_*", "", true, false))
                if (n is Node3D m) m.Transform = d.Root * new Transform3D(d.type == "Tap" ? new Basis(Vector3.Up, Mathf.Pi / 2) : Basis.Identity, d.MovingRest.Origin);
    }

    static StandardMaterial3D Flat(Color c, float alpha = 1) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(c, alpha),
        Transparency = alpha < 1 ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
    };

    MeshInstance3D Add(Mesh m, Vector3 at, Material mat = null)
    {
        var mi = new MeshInstance3D { Mesh = m, Position = at, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        _body.AddChild(mi);
        return mi;
    }

    /// <summary>Her places in her body's frame (filler, radiatorCap, oilFiller, bleedScrew, bowl...), from the export.</summary>
    readonly Dictionary<string, Vector3> _places = new();
    /// <summary>A place of hers in the world now (null if the export has none).</summary>
    public Vector3? Place(string k) => _places.TryGetValue(k, out var v) ? _body.GlobalTransform * v : null;
    /// <summary>Her body's node (her model's frame).</summary>
    public Node3D Body => _body;
    public Control Find(string id) => Controls.Find(c => c.Id == id);

    void BuildReadouts(string controlsJson)
    {
        var root = Json.ParseString(Godot.FileAccess.GetFileAsString(controlsJson)).AsGodotDictionary();
        if (!root.ContainsKey("places")) return;
        var P = root["places"].AsGodotDictionary();
        Vector3 V(string k) { var a = P[k].AsGodotArray(); return new Vector3((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble()); }
        foreach (var k in P.Keys) if (k.AsString() != "designToBody") _places[k.AsString()] = V(k.AsString());
        // A neck seen from above: a dark hole, and the liquid's surface in it when there is any near the top.
        (MeshInstance3D, MeshInstance3D, StandardMaterial3D) Neck(Vector3 at, float r)
        {
            var hole = Add(new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.002f, RadialSegments = 12, Rings = 1 }, at, Flat(new Color(0.02f, 0.02f, 0.02f)));
            var mat = Flat(DarkC);
            var surface = Add(new CylinderMesh { TopRadius = r * 0.92f, BottomRadius = r * 0.92f, Height = 0.002f, RadialSegments = 12, Rings = 1 }, at + new Vector3(0, 0.002f, 0), mat);
            return (hole, surface, mat);
        }
        _necks[0] = Neck(V("filler") + new Vector3(0, 0.003f, 0), 0.042f);
        _necks[1] = Neck(V("radiatorCap") - new Vector3(0, 0.012f, 0), 0.036f);
        _necks[2] = Neck(V("oilFiller") - new Vector3(0, 0.004f, 0), 0.032f);
        // The fuel filter's glass bowl: water lies at its bottom as a clear layer under the amber.
        _bowl = V("bowl");
        var glass = Add(new CylinderMesh { TopRadius = BowlR, BottomRadius = BowlR * 0.85f, Height = BowlH, RadialSegments = 12, Rings = 1 }, _bowl - new Vector3(0, BowlH / 2, 0),
            new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.9f, 0.88f, 0.28f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.1f });
        glass.Visible = true;
        _fuelLayer = Add(new CylinderMesh { TopRadius = BowlR * 0.92f, BottomRadius = BowlR * 0.92f, Height = 1, RadialSegments = 10, Rings = 1 }, _bowl, new StandardMaterial3D { AlbedoColor = FuelC });
        _waterLayer = Add(new CylinderMesh { TopRadius = BowlR * 0.88f, BottomRadius = BowlR * 0.88f, Height = 1, RadialSegments = 10, Rings = 1 }, _bowl, new StandardMaterial3D { AlbedoColor = new Color(0.61f, 0.77f, 0.85f) });
        var rim = Add(new CylinderMesh { TopRadius = BowlR + 0.006f, BottomRadius = BowlR + 0.006f, Height = 0.012f, RadialSegments = 12, Rings = 1 }, _bowl, new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.54f, 0.47f) });
        rim.Visible = true;
        // What comes out of the open bleed screw, and what runs out of the open tap.
        _bleed = V("bleedScrew");
        _spurtMat = Flat(FuelC);
        _spurt = Add(new CylinderMesh { TopRadius = 0.006f, BottomRadius = 0.009f, Height = 1, RadialSegments = 5, Rings = 1 }, _bleed + new Vector3(-0.03f, 0.01f, 0), _spurtMat);
        _runMat = Flat(FuelC);
        _run = Add(new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.006f, Height = 1, RadialSegments = 5, Rings = 1 }, _bowl - new Vector3(0, BowlH + 0.03f, 0), _runMat);
    }

    /// <summary>Each frame: what can be reached (behind which panel), each control from her state, the readouts.</summary>
    public void Sync(TruckState t, double dt)
    {
        var s = t.systems;
        var F = Data.SpecOf(t).fuelSystem;
        bool fuelSide = t.bonnet[0];
        if (_primer != null) _primer.Enabled = fuelSide;
        if (_stop != null) _stop.Enabled = fuelSide;
        if (_dip != null) _dip.Enabled = fuelSide;
        bool filter = Parts.PartIn(t, "fuelFilter") != null;
        if (_tap != null) { _tap.Enabled = fuelSide && filter; _tap.Root.Visible = filter; }
        if (_oilCap != null) _oilCap.Enabled = t.bonnet[0] || t.bonnet[1];
        bool rad = !t.gone.Contains("radiator");
        if (_radCap != null) { _radCap.Root.Visible = rad; _radCap.Enabled = rad; }
        // (What has been taken off her takes its handle with it; and what was on the engine goes with the engine.)
        bool tipped = Data.SpecOf(t).cabTilt != null && t.bonnet[0];
        foreach (var c in Controls)
        {
            string on = c.Id switch
            {
                "bonnetLeft" => "bonnetL", "bonnetRight" => "bonnetR", "bonnetLid" => "lid", "doorLeft" => "doorL", "doorRight" => "doorR", "gate" => t.gone.Contains("tailgate") ? "tailgate" : "tailWindow",
                "primer" or "stopLever" or "dipstick" or "drainTap" or "oilCap" => "engine", _ => null,
            };
            if (on == null) continue;
            bool there = !t.gone.Contains(on);
            if (on == "engine") { c.Root.Visible = there && (c != _tap || filter); if (!there) c.Enabled = false; }
            else c.Enabled = there && !(tipped && (c.Id is "doorLeft" or "doorRight"));
        }
        foreach (var c in Controls) c.Sync(t);

        void Show(int k, bool open, double fullness, Color bright)
        {
            var (hole, surface, mat) = _necks[k];
            if (hole == null) return;
            hole.Visible = open;
            // Down a neck you see the liquid only when it is near the top; lower, it is a glint in the dark.
            surface.Visible = open && fullness > 0.02;
            mat.AlbedoColor = DarkC.Lerp(bright, (float)Math.Pow(Math.Min(1, Math.Max(0, fullness)), 2));
        }
        Show(0, t.parts.fuelCap, s.tank / 25, FuelC);
        Show(1, t.parts.radCap && rad, (s.coolant - 0.6) / 0.4, WaterC);
        if (_necks[2].hole != null) { _necks[2].hole.Visible = t.parts.oilCap; _necks[2].surface.Visible = false; }
        if (_fuelLayer == null) return;
        // The bowl: draining, it empties from the bottom as air comes in at the top.
        double water = filter ? Parts.FaultIn(t, "fuelFilter", "water") : 0;
        float full = BowlH * (float)(s.primed >= F.fireAt ? 0.96 : 0.35 + 0.6 * s.primed);
        float wh = BowlH * (float)Math.Min(1, water);
        _waterLayer.Visible = filter && water > 0.01;
        _waterLayer.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(1, Math.Max(0.001f, wh), 1)), _bowl - new Vector3(0, BowlH - wh / 2, 0));
        float fh = Math.Max(0.001f, full - wh);
        _fuelLayer.Visible = filter && fh > 0.002f;
        _fuelLayer.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(1, fh, 1)), _bowl - new Vector3(0, BowlH - wh - fh / 2, 0));
        float runLen = 0.25f;
        _run.Visible = filter && t.parts.drain && (water > 0 || s.tank > 0);
        _run.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(1, runLen, 1)), _bowl - new Vector3(0, BowlH + 0.03f + runLen / 2, 0));
        _runMat.AlbedoColor = water > 0 ? new Color(0.87f, 0.9f, 0.9f) : FuelC;
        // A spurt at the open screw for each stroke of the primer: nothing with the tank dry, a pale
        // spit of froth while there is air in the line, a steady amber run when it is solid fuel.
        if (_strokes < 0) _strokes = s.bleedStrokes;
        if (s.bleedStrokes != _strokes) { _strokes = s.bleedStrokes; _spurtFor = 0.55; }
        _spurtFor = Math.Max(0, _spurtFor - dt);
        double flow = s.bleedFlow;
        bool solid = flow >= F.solidAt;
        _spurt.Visible = s.bleedOpen && _spurtFor > 0 && flow > 0.02 && (solid || GD.Randf() < 0.3 + 0.6 * flow);
        float sl = solid ? 0.2f : (float)(0.04 + 0.1 * flow * GD.Randf());
        _spurt.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(1, sl, 1)), _bleed + new Vector3(-0.03f, 0.01f - sl / 2, 0));
        _spurtMat.AlbedoColor = solid ? FuelC : new Color(0.9f, 0.86f, 0.75f);
    }
}
