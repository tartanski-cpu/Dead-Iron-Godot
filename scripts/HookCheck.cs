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
            (4.0, () => { Board(); Say("master", 1); Say("stop", Ignition.IsPetrol(Data.SpecOf(_t)) ? 1 : 0); Say("starter", 1); }), // a cold petrol engine (the Laird) wants her choke out: her stop knob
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

/// <summary>
/// --kitcheck (the recovery kit, step 2): her planks ride on her and are worked from her, logged. On
/// desktop the eye looks at her plank stack and clicks (one in hand), looks at the ground beside her and
/// clicks (laid), looks at it and clicks (taken up), and Q by her puts it back on her.
/// </summary>
public partial class Drive
{
    public bool KitCheck;
    int _kitCheckStep;

    void RunKitCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        int Count(string place) { int n = 0; foreach (var k in _sim.kit.Values) if (k.kind == "plank" && k.place == place) n++; return n; }
        void LookAt(Vector3 at, Vector3 eye)
        {
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        void Q() => Input.ParseInputEvent(new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = true });
        var side = -_body.GlobalBasis.X;
        Vector3 Beside(float out_) { var p = _body.GlobalPosition + side * out_ + _body.GlobalBasis.Z * 1.2f; p.Y = _c.HeightAt(p.X, p.Z) + 1.65f; return p; }
        (double at, Action act)[] steps =
        {
            (0.3, () => GD.Print($"[kitcheck] {(Count("stowed") > 0 ? "PASS" : "FAIL")}: {Count("stowed")} planks stowed on her")),
            (0.4, () => { var at = Barn.I?.StowedPlankAt(); if (at == null) { GD.Print("[kitcheck] FAIL: no stowed plank drawn"); return; } LookAt(at.Value, Beside(2.2f)); }),
            (0.6, Click),
            (0.9, () => GD.Print($"[kitcheck] {(Count("held") == 1 ? "PASS" : "FAIL")}: took a plank off her ({Count("stowed")} left)")),
            (1.0, () => { var e = Beside(2.2f); LookAt(e + side * 2.5f + Vector3.Down * 1.65f, e); }),
            (1.2, Click),
            (1.5, () => GD.Print($"[kitcheck] {(Count("laid") == 1 ? "PASS" : "FAIL")}: laid it on the ground")),
            (1.6, () => { var e = Beside(2.2f); LookAt(e + side * 2.5f + Vector3.Down * 1.6f, e); }),
            (1.8, Click),
            (2.1, () => GD.Print($"[kitcheck] {(Count("held") == 1 ? "PASS" : "FAIL")}: took it up again")),
            (2.2, () => { var e = Beside(1.4f); LookAt(e + side * 3, e); }),
            (2.4, Q),
            (2.7, () => GD.Print($"[kitcheck] {(Count("held") == 0 && Count("laid") == 0 && Count("stowed") == 4 ? "PASS" : "FAIL")}: Q by her put it back on her ({Count("stowed")} stowed)")),
            (2.8, () => { var e = Beside(5f) + Vector3.Up * 1.5f + _body.GlobalBasis.Z * 2; LookAt(_body.GlobalPosition + Vector3.Up * 1.2f + _body.GlobalBasis.Z * 1.5f, e); }),
            (6.0, () => GetTree().Quit()),
        };
        while (_kitCheckStep < steps.Length && s >= steps[_kitCheckStep].at) steps[_kitCheckStep++].act();
    }
}

/// <summary>
/// --strapcheck (the recovery kit, step 3): her tree strap and snatch block worked on foot by a made-up
/// desktop hand, logged. Her strap off her and round the nearest tree within half her cable; her hook
/// carried to it and the cable run through its block; the hook back on her own front tow hook (a double
/// line). Then in, started, wound in: two lines pull her toward the tree.
/// </summary>
public partial class Drive
{
    public bool StrapCheck;
    int _strapStep;
    double _strapLog, _strapRun0 = -1;
    Anchor _strapTree;

    void RunStrapCheck()
    {
        // (Three seconds first for her to settle where she was put down.)
        double s = _sim.time - 3;
        if (s < 0) return;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var fd = _sim.Fairlead(_t);
        var fair = new Vector3((float)fd[0], (float)fd[1], (float)fd[2]);
        Vector3 TreeAt() { var p = _sim.ground.AnchorPoint(_strapTree); return new Vector3((float)p[0], (float)p[1], (float)p[2]); }
        Vector3 HookNow() { var p = _t.winch.hook == "home" || _t.winch.hookPos == null ? _sim.HookHome(_t) : _t.winch.hookPos; return new Vector3((float)p[0], (float)p[1], (float)p[2]); }
        Vector3 Design(double[] p) => DesignOf(ID).Value * new Vector3((float)p[0], (float)p[1], (float)p[2]);
        KitPiece Strap() { foreach (var k in _sim.kit.Values) if (k.kind == "strap") return k; return null; }
        void LookAt(Vector3 at, Vector3 from, float back)
        {
            var away = new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized();
            var eye = at + away * back;
            eye.Y = _c.HeightAt(eye.X, eye.Z) + 1.65f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, 1.65f, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        double Run() => _strapTree == null ? 0 : fair.DistanceTo(TreeAt());
        (double at, Action act)[] steps =
        {
            (0.2, () =>
            {
                double best = Data.SpecOf(_t).winch.maxCable / 2 - 3;
                foreach (var a in _sim.ground.Anchors.Values)
                {
                    double d = new Vector2((float)a.x - fair.X, (float)a.z - fair.Z).Length();
                    if (d > 6 && d < best) { best = d; _strapTree = a; }
                }
                if (_strapTree == null) { GetTree().Quit(); }
                GD.Print(_strapTree == null ? "[strapcheck] FAIL: no tree within half her cable" : $"[strapcheck] tree {_strapTree.id} {best:0.0} m from her fairlead; strap {Strap()?.id} {Strap()?.place}");
            }),
            (0.4, () => { var c = Design(Data.SpecOf(_t).kitStow["strap"]); LookAt(c, c + _body.GlobalBasis.X * 3, 1.6f); }),
            (0.6, Click),
            (0.55, () => GD.Print($"[strapcheck] aimed: '{_strap.Line.Trim()}' hook '{_hook.Line(false, false).Trim()}' bay {_bay.Hands.DeskHover?.Id} tools {_tools.Holding} parts {_partHands.Holding}/{_partHands.DeskAimed}")),
            (0.9, () => GD.Print($"[strapcheck] {(Strap()?.place == "held" ? "PASS" : "FAIL")}: took the strap off her ({Strap()?.place})")),
            (1.0, () => LookAt(TreeAt(), fair, 1.4f)),
            (1.2, Click),
            (1.5, () => GD.Print($"[strapcheck] {(Strap()?.place == "rigged" && Strap()?.anchor == _strapTree?.id ? "PASS" : "FAIL")}: strap round the tree ({Strap()?.place} {Strap()?.anchor})")),
            (1.6, () => { var h = HookNow(); LookAt(h, h + (h - _body.GlobalPosition), 1.4f); }),
            (1.8, Click),
            (2.0, () => LookAt(TreeAt(), fair, 1.4f)),
            (2.3, Click),
            (2.6, () => GD.Print($"[strapcheck] {(_t.winch.via?.strap == Strap()?.id ? "PASS" : "FAIL")}: cable run through the snatch block (via {_t.winch.via?.strap})")),
            (2.7, () => { var p = Design(Data.SpecOf(_t).towPoints["front"]); LookAt(p, p - _body.GlobalBasis.Z * 3, 1.3f); }),
            (3.0, Click),
            (3.3, () => GD.Print($"[strapcheck] {(_t.winch.hook == "anchored" && _t.winch.anchor == $"{ID}/front" && _t.winch.via != null ? "PASS" : "FAIL")}: hook back on her own front tow hook ({_t.winch.hook} {_t.winch.anchor}, cable {_t.winch.cable:0.0} m)")),
            (3.4, () => { var m = fair.Lerp(TreeAt(), 0.5f); var side = (TreeAt() - fair).Cross(Vector3.Up).Normalized(); var eye = m - side * 12 + Vector3.Up * 4; var d = (m - eye).Normalized(); _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y)); }),
            (4.0, () => { Board(); Say("master", 1); Say("stop", Ignition.IsPetrol(Data.SpecOf(_t)) ? 1 : 0); Say("starter", 1); }), // a cold petrol engine (the Laird) wants her choke out: her stop knob
            (12.0, () => { Say("starter", 0); Say("handbrake", 0); Say("gear", 0); }),
            (12.5, () => { _strapRun0 = Run(); Say("winch", 1); }),
            (32.0, () =>
            {
                Say("winch", 0);
                GD.Print($"[strapcheck] {(_strapRun0 - Run() > 0.5 ? "PASS" : "FAIL")}: two lines drew her {_strapRun0 - Run():0.00} m toward the tree (tension {_t.winch.tension / 1000:0.0} kN, block load {(_t.winch.via?.load ?? 0) / 1000:0.0} kN, strap {Strap()?.health:0.00})");
            }),
            (32.5, () => GetTree().Quit()),
        };
        while (_strapStep < steps.Length && s >= steps[_strapStep].at) steps[_strapStep++].act();
        if (_t.starter && _t.engine.running && s > 4.5) Say("starter", 0);
        if (s >= _strapLog && s > 3.5)
        {
            _strapLog = Math.Floor(s + 1);
            GD.Print($"[strapcheck] {s:0.0} s: hook {_t.winch.hook} {_t.winch.anchor} via {_t.winch.via?.strap ?? "-"} cable {_t.winch.cable:0.00} tension {_t.winch.tension / 1000:0.0} kN run {Run():0.00} m rpm {_t.engine.rpm:0} up {_body.GlobalBasis.Y.Y:0.00}");
        }
    }

    /// <summary>
    /// --anchorcheck (flat ground: --along=120): a ground anchor off the shelf into hand, Q by her puts it on her
    /// floor, a click takes it again; laid by a click at the ground 15 m ahead of her; her hook taken and put on
    /// its shackle; then she winches against it: it drags, sets, and holds. Each by the desktop's own clicks.
    /// </summary>
    public bool AnchorCheck;
    int _anchorStep;
    double _anchorLog, _anchorRun0 = -1;
    Vector3 _anchorAim;
    double[] _anchorAt0, _anchorAt1;

    void RunAnchorCheck()
    {
        double s = _sim.time - 3;
        if (s < 0) return;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var fd = _sim.Fairlead(_t);
        var fair = new Vector3((float)fd[0], (float)fd[1], (float)fd[2]);
        Vector3 HookNow() { var p = _t.winch.hook == "home" || _t.winch.hookPos == null ? _sim.HookHome(_t) : _t.winch.hookPos; return new Vector3((float)p[0], (float)p[1], (float)p[2]); }
        Vector3 Design(double[] p) => DesignOf(ID).Value * new Vector3((float)p[0], (float)p[1], (float)p[2]);
        KitPiece Anc() { foreach (var k in _sim.kit.Values) if (k.kind == "anchor") return k; return null; }
        Vector3 AncAt() { var k = Anc(); return new Vector3((float)k.at[0], _c.HeightAt((float)k.at[0], (float)k.at[1]) + 0.1f, (float)k.at[1]); }
        void LookAt(Vector3 at, Vector3 from, float back)
        {
            var away = new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized();
            var eye = at + away * back;
            eye.Y = _c.HeightAt(eye.X, eye.Z) + 1.65f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, 1.65f, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        double Run() => Anc() == null ? 0 : fair.DistanceTo(AncAt());
        var fwd = -_body.GlobalBasis.Z;
        (double at, Action act)[] steps =
        {
            (0.2, () =>
            {
                var fl = Data.SpecOf(_sim.trucks[ID]).loadFloor;
                var c = Design(new[] { fl.x * 0.45, fl.y, (fl.z[0] + fl.z[1]) / 2 - 0.55 });
                LookAt(c, c + _body.GlobalBasis.X * 3, 1.6f);
                SayKit("kitNew", 1, "anchor", null);
            }),
            (0.5, () => GD.Print($"[anchorcheck] {(Anc()?.place == "held" ? "PASS" : "FAIL")}: a ground anchor off the shelf into hand ({Anc()?.id} {Anc()?.place})")),
            (0.6, () => _anchor.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z)),
            (0.9, () => GD.Print($"[anchorcheck] {(Anc()?.place == "stowed" && Anc()?.on == ID ? "PASS" : "FAIL")}: Q by her puts it on her load floor ({Anc()?.place} on {Anc()?.on})")),
            (1.0, () =>
            {
                var t = _sim.trucks[ID];
                var fl = Data.SpecOf(t).loadFloor;
                var c = Design(new[] { fl.x * 0.45, fl.y, (fl.z[0] + fl.z[1]) / 2 - 0.55 });
                LookAt(c, c + _body.GlobalBasis.X * 3, 1.8f);
            }),
            (1.2, Click),
            (1.5, () => GD.Print($"[anchorcheck] {(Anc()?.place == "held" ? "PASS" : "FAIL")}: clicked off her floor ({Anc()?.place})")),
            (1.6, () =>
            {
                _anchorAim = fair + new Vector3(fwd.X, 0, fwd.Z).Normalized() * 15;
                _anchorAim.Y = _c.HeightAt(_anchorAim.X, _anchorAim.Z);
                LookAt(_anchorAim, fair, 2.6f);
            }),
            (1.8, Click),
            (2.1, () =>
            {
                var k = Anc();
                double off = k == null ? 99 : new Vector2((float)k.at[0] - _anchorAim.X, (float)k.at[1] - _anchorAim.Z).Length();
                GD.Print($"[anchorcheck] {(k?.place == "laid" && off < 1.0 && _sim.ground.AnchorById("ground:" + k.id) != null ? "PASS" : "FAIL")}: laid where looked ({k?.place}, {off:0.00} m off, an anchor: {_sim.ground.AnchorById("ground:" + k?.id) != null})");
                _anchorAt0 = (double[])k?.at.Clone();
            }),
            (2.2, () => { var h = HookNow(); LookAt(h, h + (h - _body.GlobalPosition), 1.4f); }),
            (2.4, Click),
            (2.6, () => LookAt(AncAt(), fair, 1.4f)),
            (2.8, Click),
            (3.1, () => GD.Print($"[anchorcheck] {(_t.winch.hook == "anchored" && _t.winch.anchor == "ground:" + Anc()?.id ? "PASS" : "FAIL")}: hook on its shackle ({_t.winch.hook} {_t.winch.anchor})")),
            (3.2, () => SayKit("kitTake", 1, Anc()?.id, null)),
            (3.4, () => GD.Print($"[anchorcheck] {(Anc()?.place == "laid" ? "PASS" : "FAIL")}: not taken up with the hook on it ({Anc()?.place})")),
            (3.5, () => { var m = fair.Lerp(AncAt(), 0.85f); var side = (AncAt() - fair).Cross(Vector3.Up).Normalized(); var eye = m - side * 4 + Vector3.Up * 1.6f; var d = (m - eye).Normalized(); _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y)); }),
            (4.0, () => { Board(); Say("master", 1); Say("stop", Ignition.IsPetrol(Data.SpecOf(_t)) ? 1 : 0); Say("starter", 1); }), // a cold petrol engine (the Laird) wants her choke out: her stop knob
            (12.0, () => { Say("starter", 0); Say("gear", 0); }),
            (12.5, () => { _anchorRun0 = Run(); Say("winch", 1); }),
            (22.0, () => _anchorAt1 = (double[])Anc().at.Clone()),
            (32.0, () =>
            {
                Say("winch", 0);
                var k = Anc();
                double late = new Vector2((float)(k.at[0] - _anchorAt1[0]), (float)(k.at[1] - _anchorAt1[1])).Length();
                double dragged = new Vector2((float)(k.at[0] - _anchorAt0[0]), (float)(k.at[1] - _anchorAt0[1])).Length();
                GD.Print($"[anchorcheck] {(k.sink > 0.5 && late < 0.1 ? "PASS" : "FAIL")}: the anchor dragged {dragged:0.00} m and set {k.sink * 100:0} %, then held ({late:0.00} m in the last 10 s): holds {Planks.AnchorHold(k, _sim.ground) / 1000:0.0} kN (pull {k.load / 1000:0.0} kN); she, handbrake on, was drawn {_anchorRun0 - Run():0.00} m toward it");
            }),
            (32.5, () => GetTree().Quit()),
        };
        while (_anchorStep < steps.Length && s >= steps[_anchorStep].at) steps[_anchorStep++].act();
        if (_t.starter && _t.engine.running && s > 4.5) Say("starter", 0);
        if (s >= _anchorLog && s > 3.5)
        {
            _anchorLog = Math.Floor(s + 1);
            var k = Anc();
            GD.Print($"[anchorcheck] {s:0.0} s: hook {_t.winch.hook} {_t.winch.anchor} cable {_t.winch.cable:0.00} tension {_t.winch.tension / 1000:0.0} kN anchor at {k?.at[0]:0.00},{k?.at[1]:0.00} set {k?.sink:0.00} pull {k?.load / 1000:0.0} kN hold {(k != null ? Planks.AnchorHold(k, _sim.ground) / 1000 : 0):0.0} kN run {Run():0.00} m");
        }
    }

    /// <summary>
    /// --shovelcheck: her shovel taken off her side by a click; a click at the ground by her front wheel takes a
    /// spadeful out (the ground there lower), a click at the ground 3 m off throws it (higher there); Q by her
    /// puts the shovel back on her. Each by the desktop's own clicks.
    /// </summary>
    public bool ShovelCheck;
    int _shovelStep;
    Vector3 _digAt, _throwAt;

    void RunShovelCheck()
    {
        double s = _sim.time - 3;
        if (s < 0) return;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Vector3 Design(double[] p) => DesignOf(ID).Value * new Vector3((float)p[0], (float)p[1], (float)p[2]);
        KitPiece Sh() { foreach (var k in _sim.kit.Values) if (k.kind == "shovel") return k; return null; }
        void LookAt(Vector3 at, Vector3 from, float back)
        {
            var away = new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized();
            var eye = at + away * back;
            eye.Y = _c.HeightAt(eye.X, eye.Z) + 1.65f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, 1.65f, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        double H(Vector3 p) => _sim.dig.HeightAt(p.X, p.Z);
        var side = _body.GlobalBasis.X * Math.Sign((float)Data.SpecOf(_t).kitStow["shovel"][0]);
        (double at, Action act)[] steps =
        {
            (0.2, () => { var st = Data.SpecOf(_t).kitStow["shovel"]; var c = Design(st); LookAt(c, c + side * 3, 1.5f); }),
            (0.4, Click),
            (0.7, () => GD.Print($"[shovelcheck] {(Sh()?.place == "held" ? "PASS" : "FAIL")}: took her shovel off her side ({Sh()?.id} {Sh()?.place})")),
            (0.8, () =>
            {
                // By her front wheel on her shovel's side, a little out from it.
                var wheel = Design(new double[] { 0, 0, Data.SpecOf(_t).axles.front.z }) + side * (float)(Data.SpecOf(_t).axles.front.halfTrack + 0.6);
                _digAt = new Vector3(wheel.X, _c.HeightAt(wheel.X, wheel.Z), wheel.Z);
                LookAt(_digAt, _digAt + side * 3, 1.6f);
            }),
            (1.0, Click),
            (1.3, () => { _digAt = _shovel.LastStroke; GD.Print($"[shovelcheck] {(Sh()?.full == true && H(_digAt) < -0.05 ? "PASS" : "FAIL")}: a spadeful out by her front wheel (full {Sh()?.full}, ground there {H(_digAt) * 100:0.0} cm)"); }),
            (1.4, () => { _throwAt = _digAt + side * 2.6f; _throwAt.Y = _c.HeightAt(_throwAt.X, _throwAt.Z); LookAt(_throwAt, _digAt - side * 0.5f, 3.0f); }),
            (1.8, Click),
            (2.1, () => { _throwAt = _shovel.LastStroke; GD.Print($"[shovelcheck] {(Sh()?.full == false && H(_throwAt) > 0.05 ? "PASS" : "FAIL")}: thrown {new Vector2(_throwAt.X - _digAt.X, _throwAt.Z - _digAt.Z).Length():0.0} m out (full {Sh()?.full}, ground there +{H(_throwAt) * 100:0.0} cm)"); }),
            (2.2, () => { LookAt(_digAt, _digAt + side * 3, 1.6f); }),
            (2.6, Click),
            (2.8, () => { LookAt(_throwAt, _digAt - side * 0.5f, 3.0f); }),
            (3.3, Click),
            (3.4, () => GD.Print($"[shovelcheck] dug twice: ground at the hole {H(_digAt) * 100:0.0} cm, at the heap +{H(_throwAt) * 100:0.0} cm")),
            (3.5, () =>
            {
                // From above and behind the hole, looking down on the hole and the heap beyond it.
                var m = _digAt.Lerp(_throwAt, 0.5f);
                var back = -_body.GlobalBasis.Z;
                var eye = m + new Vector3(back.X, 0, back.Z).Normalized() * 2.6f;
                var d = (m - new Vector3(eye.X, _c.HeightAt(eye.X, eye.Z) + 2.4f, eye.Z)).Normalized();
                _p.Look(new Vector3(eye.X, 2.4f, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
            }),
            (4.6, () => { var st = Data.SpecOf(_t).kitStow["shovel"]; var c = Design(st); LookAt(c, c + side * 3, 1.5f); _shovel.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z); }),
            (4.9, () => GD.Print($"[shovelcheck] {(Sh()?.place == "stowed" ? "PASS" : "FAIL")}: Q by her puts it back on her ({Sh()?.place})")),
            (5.0, () => GetTree().Quit()),
        };
        while (_shovelStep < steps.Length && s >= steps[_shovelStep].at) steps[_shovelStep++].act();
    }
    static float S0 => (float)Data.Config.kit.shovel.blade;

    /// <summary>
    /// --bagcheck: her lifting bag taken off her by a click, laid by a click at the ground under her right side
    /// between her axles, its hose put on her exhaust by a click; then her engine started and given revs: the bag
    /// blows up and lifts her right side. Each by the desktop's own clicks.
    /// </summary>
    public bool BagCheck;
    int _bagStep;
    double _bagLog, _bagSide0;
    Vector3 _bagAim;

    void RunBagCheck()
    {
        double s = _sim.time - 3;
        if (s < 0) return;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Vector3 Design(double[] p) => DesignOf(ID).Value * new Vector3((float)p[0], (float)p[1], (float)p[2]);
        KitPiece Bag() { foreach (var k in _sim.kit.Values) if (k.kind == "bag") return k; return null; }
        void LookAt(Vector3 at, Vector3 from, float back, float high = 1.65f)
        {
            var away = new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized();
            var eye = at + away * back;
            eye.Y = _c.HeightAt(eye.X, eye.Z) + high;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, high, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        var right = _body.GlobalBasis.X;
        double Side() => Vehicle.DesignToWorld(_t, new[] { Data.SpecOf(_t).axles.front.halfTrack, 0.8, 0 })[1];
        (double at, Action act)[] steps =
        {
            (0.2, () => { var st = Data.SpecOf(_t).kitStow["bag"]; var c = Design(st) + Vector3.Up * 0.2f; LookAt(c, c + right * 3, 1.8f, 2.2f); }),
            (0.4, Click),
            (0.7, () => GD.Print($"[bagcheck] {(Bag()?.place == "held" ? "PASS" : "FAIL")}: took her lifting bag off her ({Bag()?.id} {Bag()?.size ?? "small"} {Bag()?.place})")),
            (0.8, () =>
            {
                // Under her right side, midway between her axles, just in from her side.
                var A = Data.SpecOf(_t).axles;
                var p = Design(new[] { A.front.halfTrack - 0.35, 0, (A.front.z + A.rear.z) / 2 });
                _bagAim = new Vector3(p.X, _c.HeightAt(p.X, p.Z), p.Z);
                LookAt(_bagAim, _bagAim + right * 3, 2.2f, 1.2f);
            }),
            (1.0, Click),
            (1.3, () => GD.Print($"[bagcheck] {(Bag()?.down == true && Bag()?.place == "held" ? "PASS" : "FAIL")}: laid flat under her, hose in hand ({Bag()?.place}, down {Bag()?.down}, {new Vector2((float)Bag().at[0] - _bagAim.X, (float)Bag().at[1] - _bagAim.Z).Length():0.00} m off)")),
            (1.4, () => { var pipe = new Vector3((float)LiftBag.Tailpipe(_t)[0], (float)LiftBag.Tailpipe(_t)[1], (float)LiftBag.Tailpipe(_t)[2]); var lo = Design(new[] { Data.SpecOf(_t).exhaust[0], 1.6, Data.SpecOf(_t).exhaust[2] }); LookAt(lo, lo + right * 3, 1.4f); }),
            (1.6, Click),
            (1.9, () => GD.Print($"[bagcheck] {(Bag()?.place == "rigged" && Bag()?.ends[0] == ID + "/exhaust" ? "PASS" : "FAIL")}: hose on her exhaust ({Bag()?.place} {Bag()?.ends[0]})")),
            (2.0, () => { var m = _bagAim; LookAt(m, m + right * 3 - _body.GlobalBasis.Z * 2, 6f, 2.0f); }),
            (2.2, () => { Board(); Say("master", 1); Say("stop", 0); Say("starter", 1); _bagSide0 = Side(); }),
            (8.0, () => { Say("starter", 0); Say("handThrottle", 0.7); }),
            (50.0, () =>
            {
                var k = Bag();
                double rose = Side() - _bagSide0;
                GD.Print($"[bagcheck] {(rose > 0.1 ? "PASS" : "FAIL")}: the bag lifted her right side {rose * 100:0} cm (bag {k.lift * 100:0} cm high, pushing {k.load / 1000:0.0} kN, gas {k.gas:0.00} m3)");
                Say("handThrottle", 0);
            }),
            (50.5, () => GetTree().Quit()),
        };
        while (_bagStep < steps.Length && s >= steps[_bagStep].at) steps[_bagStep++].act();
        if (_t.starter && _t.engine.running && s > 3) Say("starter", 0);
        if (s >= _bagLog && s > 2.5)
        {
            _bagLog = Math.Floor(s + 2);
            var k = Bag();
            GD.Print($"[bagcheck] {s:0.0} s: rpm {_t.engine.rpm:0} bag {k?.place} lift {k?.lift * 100:0} cm gas {k?.gas:0.000} m3 push {k?.load / 1000:0.0} kN side +{(Side() - _bagSide0) * 100:0} cm");
        }
    }
}
