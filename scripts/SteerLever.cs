using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// One of a tracked kind's two STEERING LEVERS: the web game's controls/SteerLever.ts (change set
/// 220), ported. A tall lever standing up from the floor in front of the driver's knee, a grip on
/// its top; pulled back, it slows its own track (sim/Vehicle.cs), so she turns to its side; both
/// pulled together brake her.
///
/// It pivots about its local X axis, angle 0 upright, positive leaning back toward the driver. No
/// notches: it is sent as a smooth 0 (forward) .. 1 (right back), follows the hand's fore-and-aft
/// travel since the grab, and is SPRUNG: let go, it goes forward again (as a real tank's laterals
/// are). On desktop the mouse held on it pulls it (down = back), S holds it back; the keys A / D (and
/// a controller's stick) steer by moving the two levers without a hand on them (the model's `steer`).
/// Value on its channel (`leverL` / `leverR`): 0..1. Its numbers are the web game's
/// `controls.steerLever` (data/sim/config.json).
/// </summary>
public sealed class SteerLever : Control
{
    public override Kinds Kind => Kinds.Grab;
    readonly int _side;
    readonly double _len, _rest, _back, _mouse, _keyRate;
    /// <summary>How far back it is, 0..1.</summary>
    double _pull, _grabPull, _grabZ, _lastSent;
    bool _byKey;

    static Godot.Collections.Dictionary _cfg;
    static double Cfg(string group, string key, double or)
    {
        _cfg ??= Json.ParseString(Godot.FileAccess.GetFileAsString("res://data/sim/config.json")).AsGodotDictionary();
        if (!_cfg.ContainsKey(group)) return or;
        var g = _cfg[group].AsGodotDictionary();
        if (group == "controls") g = g.ContainsKey("steerLever") ? g["steerLever"].AsGodotDictionary() : null;
        return g != null && g.ContainsKey(key) ? g[key].AsDouble() : or;
    }

    public SteerLever(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _side = d.id == "leverR" ? 1 : 0;
        _len = d.length;
        _rest = Cfg("controls", "rest", -0.12);
        _back = Cfg("controls", "back", 0.42);
        _mouse = Cfg("controls", "mouse", 0.006);
        _keyRate = Cfg("desktop", "keySteerRate", 1.1);
        GripLocal = new Vector3(0, (float)_len, 0);
        Draw();
    }

    double Angle() => _rest + (_back - _rest) * _pull;
    void Draw() => Moving.Transform = new Transform3D(new Basis(Vector3.Right, (float)Angle()), Rest.Origin);

    public override double DistanceTo(Vector3 world)
    {
        // The upper part of the lever counts (as a notch lever's).
        var p = ToLocal(world);
        double a = Angle();
        var dir = new Vector3(0, (float)Math.Cos(a), (float)Math.Sin(a));
        double t = Math.Clamp(p.Dot(dir), _len * 0.5, _len);
        return p.DistanceTo(dir * (float)t);
    }

    public override void GrabStart(Pointer p)
    {
        Held = true;
        _grabPull = _pull;
        _grabZ = ToLocal(p.Position).Z;
    }

    // (Its travel at the grip, as arc length: the hand's fore-and-aft movement since it took hold.)
    public override void GrabMove(Pointer p) => Set(_grabPull + (ToLocal(p.Position).Z - _grabZ) / (_len * (_back - _rest)));

    public override void GrabEnd(Pointer p)
    {
        Held = false;
        // Sprung: let go, it goes forward.
        Set(0);
        MarkPending();
    }

    public override (bool x, bool y) KeyAxes => (false, true);

    public override void KeyWork(Vector2 move, Vector2I step, double dt)
    {
        // S (back) pulls it toward you at a steady rate while held; let go, it goes forward again.

        if (move.Y < 0)
        {
            _byKey = true;
            Set(_pull + _keyRate * dt);
        }
        else if (_byKey)
        {
            Set(_pull - _keyRate * 2 * dt);
            if (_pull == 0) _byKey = false;
        }
    }

    // Mouse down (dy > 0: the screen's y runs down) = pull it back toward you.
    public override void Nudge(float dx, float dy) => Set(_pull + dy * _mouse);

    void Set(double raw)
    {
        double next = Math.Clamp(raw, 0, 1);
        // A knock in the hand at each end of its travel.
        if (next != _pull && (next == 0 || next == 1)) Haptic(0.6f, 0.03f);
        _pull = next;
        Draw();
        if (Math.Abs(next - _lastSent) > 0.01 || (next != _lastSent && (next == 0 || next == 1)))
        {
            _lastSent = next;
            Emit(Channel, next);
        }
    }

    public override void Sync(TruckState t)
    {
        if (Held) return;
        double v = t.levers != null ? t.levers[_side] : 0;
        if (Awaiting(Math.Abs(v - _pull) < 0.02)) return;
        _pull = v;
        _lastSent = v;
        Draw();
    }
}
