using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --hookcheck (the recovery kit, step 1): her winch hook worked on foot by made-up hands, logged
/// (best with --start=trail on a place with trees). On desktop the eye looks at her hook and
/// clicks, walks it to the nearest tree within her cable, looks at the trunk and clicks: hooked on.
/// Then a made-up headset hand grips it off the tree, carries it round and lets go by the trunk:
/// hooked on again. Then you get in, start her, and the winch lever winds her toward the tree.
/// </summary>
public partial class Drive
{
    public bool HookCheck;
    int _hookStep;
    double _hookLog;
    Anchor _hookTree;
    Vector3 _hookGrip;
    bool _hookGripDown;
    double _hookStartRun = -1;

    void RunHookCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var fair = new Vector3((float)_sim.Fairlead(_t)[0], (float)_sim.Fairlead(_t)[1], (float)_sim.Fairlead(_t)[2]);
        Vector3 TreeAt() { var p = _sim.ground.AnchorPoint(_hookTree); return new Vector3((float)p[0], (float)p[1], (float)p[2]); }
        Vector3 HookNow() { var p = _t.winch.hook == "home" || _t.winch.hookPos == null ? _sim.HookHome(_t) : _t.winch.hookPos; return new Vector3((float)p[0], (float)p[1], (float)p[2]); }
        // The eye `back` m from a point (on the side toward `from`), looking at it.
        void LookAt(Vector3 at, Vector3 from, float back)
        {
            var away = new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized();
            var eye = at + away * back;
            eye.Y = _c.HeightAt(eye.X, eye.Z) + 1.65f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, 1.65f, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        void Hands()
        {
            var f = new CabHands.Frame[2];
            f[0] = new CabHands.Frame { Tracked = false };
            f[1] = new CabHands.Frame { Tracked = true, Grip = _hookGrip, RayOrigin = _hookGrip, RayDir = Vector3.Down, GripDown = _hookGripDown };
            _hook.UpdateXR(f);
        }
        (double at, Action act)[] steps =
        {
            (0.2, () =>
            {
                // The nearest tree her cable reaches, a few metres off at least.
                double best = Data.SpecOf(_t).winch.maxCable - 3;
                foreach (var a in _sim.ground.Anchors.Values)
                {
                    double d = new Vector2((float)a.x - fair.X, (float)a.z - fair.Z).Length();
                    if (d > 4 && d < best) { best = d; _hookTree = a; }
                }
                GD.Print(_hookTree == null ? "[hookcheck] FAIL: no tree within her cable" : $"[hookcheck] tree {_hookTree.id} {best:0.0} m from her fairlead");
            }),
            (0.4, () => { var h = HookNow(); LookAt(h, h + (h - _body.GlobalPosition), 1.4f); }),
            (0.6, Click),
            (0.9, () => GD.Print($"[hookcheck] {(_t.winch.hook == "held" ? "PASS" : "FAIL")}: desktop took the hook ({_t.winch.hook})")),
            // Walked out to the tree, the hook carried in front.
            (1.0, () => LookAt(fair.Lerp(TreeAt(), 0.5f), fair, 0)),
            (1.5, () => LookAt(TreeAt(), fair, 1.3f)),
            (2.0, Click),
            (2.3, () => GD.Print($"[hookcheck] {(_t.winch.hook == "anchored" && _t.winch.anchor == _hookTree?.id ? "PASS" : "FAIL")}: desktop hooked it round the tree ({_t.winch.hook} {_t.winch.anchor} cable {_t.winch.cable:0.0} m)")),
            // (For a picture: from beside the run, the cable out to the tree.)
            (2.35, () => { var m = fair.Lerp(TreeAt(), 0.5f); var side = (TreeAt() - fair).Cross(Vector3.Up).Normalized(); var eye = m - side * 17 + Vector3.Up * 5; var d = (m - eye).Normalized(); _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y)); }),
            // A headset hand: grip it off the tree, round and back, let go by the trunk.
            (2.5, () => { _p.Look(new Vector3(TreeAt().X + 3, 1.65f, TreeAt().Z + 3), 0, 0); _hookGrip = HookNow() + new Vector3(0.05f, 0.05f, 0); _hookGripDown = false; }),
            (2.6, () => _hookGripDown = true),
            (2.9, () => GD.Print($"[hookcheck] {(_t.winch.hook == "held" ? "PASS" : "FAIL")}: headset grip took it off the tree ({_t.winch.hook})")),
            (3.0, () => _hookGrip = TreeAt() + new Vector3(1.5f, 0.4f, 0)),
            (3.3, () => _hookGrip = TreeAt() + new Vector3(0.3f, 0.3f, 0.2f)),
            (3.5, () => _hookGripDown = false),
            (3.8, () => GD.Print($"[hookcheck] {(_t.winch.hook == "anchored" && _t.winch.anchor == _hookTree?.id ? "PASS" : "FAIL")}: headset let go by the trunk: hooked on ({_t.winch.hook} {_t.winch.anchor})")),
            // In, started, and wound in.
            (4.0, () => { Board(); Say("master", 1); Say("stop", 0); Say("starter", 1); }),
            (12.0, () => { Say("starter", 0); Say("handbrake", 0); Say("gear", 0); GD.Print($"[hookcheck] engine {(_t.engine.running ? "running" : "NOT running")} (stop {_t.stop}, tank {_t.systems.tank:0.0} l, charge {_t.systems.charge:0.00})"); }),
            (12.5, () => { _hookStartRun = Run(); Say("winch", 1); }),
            (27.0, () =>
            {
                Say("winch", 0);
                double run = Run();
                GD.Print($"[hookcheck] {(_hookStartRun - run > 1 ? "PASS" : "FAIL")}: the winch drew her {_hookStartRun - run:0.00} m toward the tree (engine {(_t.engine.running ? "running" : "stopped")}, tension {_t.winch.tension / 1000:0.0} kN)");
            }),
            (27.5, () => GetTree().Quit()),
        };
        double Run() => _hookTree == null ? 0 : fair.DistanceTo(TreeAt());
        while (_hookStep < steps.Length && s >= steps[_hookStep].at) steps[_hookStep++].act();
        if (s >= 2.5 && s < 3.9) Hands();
        if (_t.starter && _t.engine.running && s > 4.5) Say("starter", 0);
        if (s >= _hookLog)
        {
            _hookLog = Math.Floor(s * 2 + 1) / 2;
            GD.Print($"[hookcheck] {s:0.0} s: hook {_t.winch.hook} cable {_t.winch.cable:0.00} tension {_t.winch.tension / 1000:0.0} kN run {Run():0.00} m lever {_t.winchLever} rpm {_t.engine.rpm:0}");
        }
    }
}
