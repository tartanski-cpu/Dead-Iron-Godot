using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE BARN'S OVERHEAD CRANE, drawn and worked (docs/BARN.md stage B3; the model is sim/Gantry.cs, the
/// web game's sim/gantry.ts; drawn as its view/gantryView.ts; worked as its app/pendantHands.ts).
///
/// Drawn: the bridge, the trolley, the hook block and the pendant are the web game's own meshes
/// (exported where they stood at the start: moved here by how far the crane has gone since), and the
/// wires (the hoist rope, and with a truck on the hook her lifting beam and its four slings) are one
/// multimesh of six cylinders. Five draw calls in all, as the web game's.
///
/// Worked: its pendant (remote control) hangs on the back wall's middle column.
///   VR: grip it to take it, hold the grip to keep it. That hand's stick runs the crane the way you
///   push it, as you look; its top face button (B or Y) winds the hook up, the lower one (A or X) lets
///   it down; its trigger is the hook's latch. Let go of the grip: it goes back on its hook.
///   Desktop: look at it and click (or E) to take it. Then the arrow keys run the crane as you look
///   (you still walk with W A S D), Page Up / = winds the hook up, Page Down / - lets it down, the
///   left click is the latch, and Q hangs it back on the wall.
/// </summary>
public partial class Barn
{
    Gantry _crane;
    Simulation _sim;
    Action<string, double, double[]> _say;
    readonly Dictionary<string, MeshInstance3D> _moving = new();
    MultiMeshInstance3D _wires;
    /// <summary>Who holds the pendant here: -1 nobody (it is on the wall), 0 the left hand, 1 the right, 2 the desktop's.</summary>
    public int PendantHand { get; private set; } = -1;
    readonly double[] _sent = new double[3];
    double _sentAt;
    readonly bool[] _gripWas = new bool[2], _latchWas = new bool[2];
    string _craneLine = "";
    /// <summary>A scripted lift for pictures (--gantrydemo): the crane over her, the hook down, on her beam, wound up.</summary>
    public bool Demo;
    int _demoStep;

    /// <summary>The player id the pendant is sent for (Drive's own).</summary>
    const string ME = "me";
    const int WIRES = 6;
    static readonly Color YELLOW = new(0xd9 / 255f, 0xa5 / 255f, 0x14 / 255f), BLUE = new(0x2f / 255f, 0x6f / 255f, 0xb0 / 255f), ROPE = new(0x4a / 255f, 0x4d / 255f, 0x50 / 255f);
    /// <summary>The hook block's mouth is its origin; the wire meets it this far above (gantryView.ts HOOK_TOP).</summary>
    const float HOOK_TOP = 0.62f;

    /// <summary>The crane's line for the readout while you hold it, or what a click would do looking at it.</summary>
    public string CraneLine => _craneLine;

    /// <summary>The crane put into the world's model (Main, once the drive is set up): it is the simulation's, worked by intents.</summary>
    public void AddCrane(Simulation sim, Action<string, double, double[]> say)
    {
        if (!Data.Config.gantry.on || _moving.Count == 0) return;
        _sim = sim;
        _say = say;
        _crane = new Gantry(_toWorld.Origin.X, _toWorld.Origin.Z, _toWorld.Basis.GetEuler().Y, _toWorld.Origin.Y);
        sim.gantry = _crane;
        // The wires: six cylinders, one draw call.
        var unit = new CylinderMesh { TopRadius = 1, BottomRadius = 1, Height = 1, RadialSegments = 6, Rings = 1, CapTop = false, CapBottom = false };
        unit.Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.7f };
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = unit, InstanceCount = WIRES, VisibleInstanceCount = 0 };
        _wires = new MultiMeshInstance3D { Name = "GantryWires", Multimesh = mm, VisibilityRangeEnd = _moving["gantryBridge"].VisibilityRangeEnd };
        AddChild(_wires);
    }

    /// <summary>Where the exported meshes stood: the crane's start (CONFIG.gantry.start) and its hook's mouth then, the pendant on its hook (barn frame).</summary>
    static Vector3 HookStart() { var G = Data.Config.gantry; return new Vector3((float)G.start.x, (float)(G.runway.y - G.drum - G.start.cable), (float)G.start.z); }
    static Vector3 PendantStart() { var P = Data.Config.gantry.pendant; return new Vector3((float)P.x, (float)P.y, (float)P.z); }

    Vector3 Local(double[] w) => _toBarn * new Vector3((float)w[0], (float)w[1], (float)w[2]);

    int _n;
    /// <summary>One wire (a cylinder) from a to b (barn frame), `r` m thick, in a colour.</summary>
    void Wire(Vector3 a, Vector3 b, float r, Color c)
    {
        if (_n >= WIRES) return;
        var d = b - a;
        float len = d.Length();
        if (len < 1e-4f) return;
        var basis = new Basis(new Quaternion(Vector3.Up, d / len)) * Basis.FromScale(new Vector3(r, len, r));
        _wires.Multimesh.SetInstanceTransform(_n, new Transform3D(basis, (a + b) / 2));
        _wires.Multimesh.SetInstanceColor(_n, c);
        _n++;
    }

    /// <summary>Each frame: the crane drawn where the model has it, and the pendant on its hook or in your hand.</summary>
    void DrawCrane()
    {
        var g = _crane;
        var S = Data.Config.gantry.start;
        _moving["gantryBridge"].Position = new Vector3((float)(g.x - S.x), 0, 0);
        _moving["gantryTrolley"].Position = new Vector3((float)(g.x - S.x), 0, (float)(g.z - S.z));
        var top = Local(g.DrumAt());
        var mouth = Local(g.HookAt(_sim));
        _n = 0;
        var t = g.hook != null && _sim.trucks.TryGetValue(g.hook.truck, out var h) ? h : null;
        if (t != null && g.hook.place == null)
        {
            var (beam, feet) = Gantry.SlingPoints(t);
            var e0 = Local(Vehicle.DesignToWorld(t, beam[0]));
            var e1 = Local(Vehicle.DesignToWorld(t, beam[1]));
            Wire(e0, e1, 0.07f, YELLOW);
            for (int i = 0; i < 4; i++) Wire(i < 2 ? e0 : e1, Local(Vehicle.DesignToWorld(t, feet[i])), 0.018f, BLUE);
        }
        var hookTop = mouth + new Vector3(0, HOOK_TOP, 0);
        Wire(hookTop, top, 0.011f, ROPE);
        _wires.Multimesh.VisibleInstanceCount = _n;
        // The hook block: turned to hang along its wire, about its mouth.
        var dir = (top - hookTop).Normalized();
        var q = dir.LengthSquared() > 0.5f ? new Quaternion(Vector3.Up, dir) : Quaternion.Identity;
        var h0 = HookStart();
        _moving["gantryHook"].Transform = new Transform3D(new Basis(q), mouth) * new Transform3D(Basis.Identity, -h0);
        // The pendant: on its hook, or in a hand (VR the grip; desktop held low in front of you).
        var pend = _moving["gantryPendant"];
        var p0 = PendantStart();
        if (PendantHand < 0) pend.Transform = Transform3D.Identity;
        else
        {
            Transform3D held;
            if (PendantHand == 2) held = _p.Eye.GlobalTransform * new Transform3D(Basis.Identity, new Vector3(0.26f, -0.3f, -0.55f));
            else
            {
                var hand = PendantHand == 0 ? _p.Left : _p.Right;
                held = hand.GlobalTransform * new Transform3D(Basis.Identity, new Vector3(0, 0.02f, -0.05f));
            }
            pend.Transform = _toBarn * held * new Transform3D(Basis.Identity, -p0);
        }
    }

    /// <summary>Let go of the pendant (it goes back on its hook), as when you sit down.</summary>
    public void ReleasePendant()
    {
        if (PendantHand >= 0) _say("pendant", 0, null);
        PendantHand = -1;
    }

    /// <summary>Desktop: the click (or E). Holding the pendant it is the hook's latch; else, looking at the pendant within reach, take it. True if it took the click.</summary>
    bool CraneClick()
    {
        if (_crane == null || _p == null || _p.Xr) return false;
        if (PendantHand == 2) { _say("gantryHook", 1, null); return true; }
        if (PendantHand >= 0 || !LookingAtPendant()) return false;
        PendantHand = 2;
        Array.Clear(_sent);
        _say("pendant", 1, new double[] { 1 });
        return true;
    }

    bool LookingAtPendant()
    {
        var eye = _p.Eye.GlobalTransform;
        var at = _toWorld * PendantStart();
        var to = at - eye.Origin;
        var look = -eye.Basis.Z;
        float along = to.Dot(look);
        return along > 0 && along <= Data.Config.gantry.pendant.reach && (to - look * along).Length() <= 0.15f;
    }

    /// <summary>Desktop: Q while holding the pendant hangs it back on the wall. True if it took the key.</summary>
    public bool CraneLetGo()
    {
        if (PendantHand != 2) return false;
        ReleasePendant();
        return true;
    }

    /// <summary>Each frame on foot: the pendant's buttons sent to the crane, then the crane drawn.</summary>
    void UpdateCrane(double dt)
    {
        if (_crane == null) return;
        var g = _crane;
        // (Someone else's, or put back by the model: not yours.)
        if (PendantHand >= 0 && g.pendant.holder != ME && g.pendant.holder != null) PendantHand = -1;
        if (_p.Seated && PendantHand >= 0) ReleasePendant();
        if (Demo) RunDemo();
        double fwd = 0, right = 0, hoist = 0;
        bool latch = false;
        _craneLine = "";
        if (PendantHand == 2)
        {
            if (_p.Xr) { ReleasePendant(); return; }
            fwd = (Keys.Down("craneFwd") ? 1 : 0) - (Keys.Down("craneBack") ? 1 : 0);
            right = (Keys.Down("craneRight") ? 1 : 0) - (Keys.Down("craneLeft") ? 1 : 0);
            hoist = (Keys.Down("craneUp") ? 1 : 0) - (Keys.Down("craneDown") ? 1 : 0);
        }
        else if (PendantHand >= 0)
        {
            var hand = PendantHand == 0 ? _p.Left : _p.Right;
            if (!_p.Xr || hand == null || !hand.GetIsActive() || hand.GetFloat("grip") < 0.4f) { ReleasePendant(); }
            else
            {
                var stick = hand.GetVector2("primary");
                if (stick.Length() > 0.2f) { right = stick.X; fwd = stick.Y; }
                hoist = (hand.IsButtonPressed("by_button") ? 1 : 0) - (hand.IsButtonPressed("ax_button") ? 1 : 0);
                bool trig = hand.GetFloat("trigger") > 0.6f;
                latch = trig && !_latchWas[PendantHand];
                _latchWas[PendantHand] = trig;
            }
        }
        else if (_p.Xr && !_p.Seated)
        {
            // VR: a grip closed on the pendant takes it.
            var home = _toWorld * PendantStart();
            for (int i = 0; i < 2; i++)
            {
                var hand = i == 0 ? _p.Left : _p.Right;
                if (hand == null) continue;
                bool grip = hand.GetFloat("grip") > 0.6f;
                if (grip && !_gripWas[i] && hand.GlobalPosition.DistanceTo(home) < Data.Config.gantry.pendant.grab + 0.05f && PendantHand < 0)
                {
                    PendantHand = i;
                    Array.Clear(_sent);
                    _latchWas[i] = true;
                    _say("pendant", 1, new double[] { i });
                }
                _gripWas[i] = grip;
            }
        }
        if (PendantHand >= 0 && !Demo)
        {
            // The way you push, as you look, into the barn's two ways (each its own motor).
            var look = -_p.Eye.GlobalBasis.Z;
            float yaw = Mathf.Atan2(-look.X, -look.Z);
            double dx = -Math.Sin(yaw) * fwd + Math.Cos(yaw) * right;
            double dz = -Math.Cos(yaw) * fwd - Math.Sin(yaw) * right;
            // (The barn's along and across ways in the world: its x and z axes.)
            var along = _toWorld.Basis.X;
            var across = _toWorld.Basis.Z;
            static double Round(double v) => Math.Abs(v) < 0.15 ? 0 : Math.Clamp(v, -1, 1);
            var drive = new[] { Round(along.X * dx + along.Z * dz), Round(across.X * dx + across.Z * dz), hoist };
            bool moving = drive[0] != 0 || drive[1] != 0 || drive[2] != 0;
            bool changed = drive[0] != _sent[0] || drive[1] != _sent[1] || drive[2] != _sent[2];
            // (Said when it changes, and again often enough to hold the motors on: gantry.hold.)
            if (changed || (moving && _sim.time - _sentAt > Data.Config.gantry.hold / 3))
            {
                _say("gantry", 1, drive);
                Array.Copy(drive, _sent, 3);
                _sentAt = _sim.time;
            }
            if (latch) _say("gantryHook", 1, null);
            if (!_p.Xr)
            {
                string what = g.load != null ? $"Click: unhook the {Loose.LabelOf(_sim.parts[g.load.part]).ToLower()} (once it stands on something)"
                    : g.hook != null ? $"Click: unhook her (once she stands on her wheels)"
                    : g.Latchable(_sim) is not { } to ? "Lower the hook onto a lifting beam or an engine's lifting eye to hook on"
                    : to.part != null ? $"Click: hook on the {Loose.LabelOf(_sim.parts[to.part]).ToLower()}"
                    : $"Click: hook on the {Data.SpecOf(_sim.trucks[to.on.truck]).name ?? "truck"} ({(to.on.place == null ? "her lifting beam" : "her " + to.on.place + ", by its lifting eye")})";
                _craneLine = $"\nCrane remote · ↑ ← ↓ →: move the crane as you look · Page Up / =: raise the hook · Page Down / -: lower it · {what} · Q: hang the remote back{(g.overload ? " · OVERLOAD: too heavy to lift" : "")}";
            }
        }
        else if (!_p.Xr && !_p.Seated && LookingAtPendant()) _craneLine = "\nClick: take the crane's remote";
        DrawCrane();
    }

    /// <summary>--gantrydemo: the crane put over her lifting beam (as the web game's test hook `app.gantry` does), the hook let down until it reaches it, latched, wound in for eight seconds.</summary>
    void RunDemo()
    {
        var g = _crane;
        TruckState t = null;
        foreach (var o in _sim.trucks.Values) { t = o; break; }
        if (t == null) return;
        switch (_demoStep)
        {
            case 0:
                PendantHand = 2;
                _say("pendant", 1, new double[] { 1 });
                var lp = Vehicle.DesignToWorld(t, Gantry.LiftPoint(t, null));
                var l = Local(lp);
                g.x = l.X; g.z = l.Z;
                _demoStep = 1;
                break;
            case 1:
                if (g.Latchable(_sim) != null) { _say("gantry", 1, new double[] { 0, 0, 0 }); _say("gantryHook", 1, null); _demoStep = 2; _sentAt = _sim.time; }
                else if (_sim.time - _sentAt > 0.1) { _say("gantry", 1, new double[] { 0, 0, -1 }); _sentAt = _sim.time; }
                break;
            case 2:
                if (_sim.time - _sentAt > 0.1 && g.hook != null) { _say("gantry", 1, new double[] { 0, 0, 1 }); _sentAt = _sim.time; _demoT += 0.1; }
                if (_demoT > 8) { _say("gantry", 1, new double[] { 0, 0, 0 }); _demoStep = 3; GD.Print($"gantry demo: lifted, her middle {t.pos[1] - _toWorld.Origin.Y:0.00} m over the floor, wire pulling {g.tension:0} N"); }
                break;
        }
    }
    double _demoT;
}
