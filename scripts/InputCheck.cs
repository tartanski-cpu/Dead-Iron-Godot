using System;
using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// --inputcheck: the web game's keys and controller (scripts/Keys.cs, Pad.cs) pressed by a made-up
/// player, each checked against what the model then says: in by F, the cab's keys, the starter
/// held, the winch, then the controller's buttons and LB combos, out by Y; on foot the hot bar,
/// the mouse wheel, the controller's bumpers and B, and crouching. Prints PASS or FAIL for each
/// and quits.
/// </summary>
public partial class Drive
{
    public bool InputCheck;
    int _inStep;
    readonly List<string> _inFails = new();
    int _inPass;

    static void KeyEv(Key k, bool down, KeyLocation loc = KeyLocation.Unspecified) =>
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down, Location = loc });

    void Tap(Key k, KeyLocation loc = KeyLocation.Unspecified) { KeyEv(k, true, loc); KeyEv(k, false, loc); }

    void Check(string what, bool ok)
    {
        if (ok) _inPass++; else _inFails.Add(what);
        GD.Print($"[inputcheck] {(ok ? "PASS" : "FAIL")} {what}");
    }

    void Hold(Pad.Btn b, float v) { if (Pad.I.Fake != null) Pad.I.Fake[(int)b] = v; }

    void RunInputCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Pad.I.Fake ??= new float[16];
        (double at, Action act)[] steps =
        {
            (0.3, () => { var d = DoorAt(); _p.Look(new Vector3(d.X, 1.7f, d.Z), 0, 0); }),
            (0.5, () => Tap(Key.F)),
            (0.8, () => { Check("F gets in", _seated); Tap(Key.I); }),
            (1.0, () => { Check("I master on", _t.master); KeyEv(Key.E, true); }),
            (1.3, () => Check("E held: the starter", _t.starter)),
            (2.6, () => { KeyEv(Key.E, false); }),
            (2.8, () => { Check("E let go: starter off", !_t.starter); Tap(Key.L); }),
            (3.0, () => { Check("L lamps on", _t.lights); Tap(Key.Bracketright); }),
            (3.2, () => { Check("] hand throttle up", _t.handThrottle > 0.2); Tap(Key.Bracketleft); }),
            (3.4, () => { Check("[ hand throttle down", _t.handThrottle < 0.01); Tap(Key.Shift, KeyLocation.Left); }),
            (3.6, () => { Check("Left Shift gear up (N to 1)", _t.gear == 1); Tap(Key.C); }),
            (3.8, () => { Check("C gear down (to N)", _t.gear == 0); KeyEv(Key.Z, true); }),
            (4.0, () => { Check("Z held: winch in", _t.winchLever == 1); KeyEv(Key.Z, false); KeyEv(Key.X, true); }),
            (4.2, () => { Check("X held: winch out", _t.winchLever == -1); KeyEv(Key.X, false); }),
            (4.4, () => { Check("winch let go", _t.winchLever == 0); Tap(Key.Space); }),
            (4.6, () => { Check("Space handbrake off", !_t.handbrake); Tap(Key.Space); Tap(Key.K); }),
            (4.8, () => { Check("K diff lock", _t.diffLock); Tap(Key.K); Tap(Key.T); }),
            (5.0, () => { Check("T four-wheel drive toggled", _t.fourWD != _inWas4); Tap(Key.T); Hold(Pad.Btn.Lb, 1); }),
            (5.1, () => Hold(Pad.Btn.B, 1)),
            (5.25, () => { Hold(Pad.Btn.B, 0); }),
            (5.35, () => { Hold(Pad.Btn.Lb, 0); Check("pad LB + B: master off", !_t.master); }),
            (5.5, () => { Check("LB used for a combo is not a gear-down tap", _t.gear == 0); Hold(Pad.Btn.Rb, 1); }),
            (5.6, () => { Hold(Pad.Btn.Rb, 0); }),
            (5.7, () => { Check("pad RB gear up", _t.gear == 1); Hold(Pad.Btn.Lb, 1); }),
            (5.85, () => Hold(Pad.Btn.Lb, 0)),
            (6.05, () => { Check("pad LB tap gear down", _t.gear == 0); _inRange = _t.range; Hold(Pad.Btn.Up, 1); }),
            (6.15, () => Hold(Pad.Btn.Up, 0)),
            (6.25, () => { Check("pad D-pad up: range", _t.range != _inRange); Hold(Pad.Btn.B, 1); }),
            (6.32, () => Hold(Pad.Btn.B, 0)),
            (6.42, () => { Check("pad B: handbrake off", !_t.handbrake); Hold(Pad.Btn.Lb, 1); }),
            (6.47, () => Hold(Pad.Btn.X, 1)),
            (6.62, () => { Hold(Pad.Btn.X, 0); Hold(Pad.Btn.Lb, 0); }),
            (6.75, () => { Check("pad LB + X: lamps off", !_t.lights); Check("LB + X is not the winch", _t.winchLever == 0); Hold(Pad.Btn.Rt, 0.6f); }),
            (6.95, () => { Check("pad RT: accelerator", Math.Abs(_t.throttle - 0.6) < 0.05); Hold(Pad.Btn.Rt, 0); Hold(Pad.Btn.Lt, 1); }),
            (7.15, () => { Check("pad LT: foot brake", _t.brake > 0.9); Hold(Pad.Btn.Lt, 0); Hold(Pad.Btn.X, 1); }),
            (7.35, () => { Check("pad X held: winch in", _t.winchLever == 1); Hold(Pad.Btn.X, 0); Hold(Pad.Btn.Y, 1); }),
            (7.45, () => Hold(Pad.Btn.Y, 0)),
            (7.6, () => { Check("pad Y: out (standing still)", !_seated); KeyEv(Key.Key2, true); }),
            (7.7, () => { KeyEv(Key.Key2, false); Check("2: the spanner in hand", _tools.Held(1) == "spanner"); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true }); }),
            (7.8, () => { Check("mouse wheel: the next thing", _tools.Held(1) == "oilcan"); Tap(Key.Key1); }),
            (7.9, () => { Check("1: empty hands", _tools.Held(1) == null); Hold(Pad.Btn.Rb, 1); }),
            (8.0, () => Hold(Pad.Btn.Rb, 0)),
            (8.1, () => { Check("pad RB: a thing from the mat", _tools.Held(1) == "spanner"); Hold(Pad.Btn.B, 1); }),
            (8.2, () => Hold(Pad.Btn.B, 0)),
            (8.3, () => { Check("pad B: put back", _tools.Held(1) == null); _p.Flying = false; _inEye = _p.Eye.GlobalPosition.Y - _c.HeightAt(_p.Eye.GlobalPosition.X, _p.Eye.GlobalPosition.Z); Tap(Key.C); }),
            (8.8, () => { float e = _p.Eye.GlobalPosition.Y - _c.HeightAt(_p.Eye.GlobalPosition.X, _p.Eye.GlobalPosition.Z); Check($"C crouches ({_inEye:0.00} to {e:0.00} m)", e < _inEye - 0.4f); Tap(Key.C); Hold(Pad.Btn.Y, 1); }),
            (8.9, () => Hold(Pad.Btn.Y, 0)),
            (9.1, () => { Check("pad Y: in by her door", _seated); Tap(Key.V); }),
            (9.3, () => { Check($"V in the seat: from behind her ({ShownOff():0.0} m back)", _seatBehind && ShownOff() > 8); Hold(Pad.Btn.Back, 1); }),
            (9.4, () => Hold(Pad.Btn.Back, 0)),
            (9.6, () => { Check($"pad View: round her ({ShownOff():0.0} m off)", !_seatBehind && _cam.View == SeatCamera.Views.Orbit && ShownOff() > 6); Hold(Pad.Btn.Back, 1); }),
            (9.7, () => Hold(Pad.Btn.Back, 0)),
            (9.9, () => { Check($"pad View: fly-past ({ShownOff():0.0} m off)", _cam.View == SeatCamera.Views.Flyby && ShownOff() > 10); Hold(Pad.Btn.Back, 1); }),
            (10.0, () => Hold(Pad.Btn.Back, 0)),
            (10.2, () => { Check("pad View: back in the cab", _cam.View == SeatCamera.Views.Inside && !_seatBehind && ShownOff() < 0.01f); Tap(Key.F); }),
            (10.4, () => { Check("F: out", !_seated); _inBehind = _footBehind; Tap(Key.V); }),
            (10.6, () => { Check($"V on foot: yourself from behind ({ShownOff():0.0} m off)", _footBehind != _inBehind && (_footBehind ? ShownOff() > 3 : ShownOff() < 0.01f)); Tap(Key.V); }),
            (10.8, () =>
            {
                Check("V again: as it was", _footBehind == _inBehind);
                GD.Print($"[inputcheck] {_inPass} passed, {_inFails.Count} failed{(_inFails.Count > 0 ? ": " + string.Join("; ", _inFails) : "")}");
                GetTree().Quit(_inFails.Count == 0 ? 0 : 1);
            }),
        };
        if (s < 0.05) _inWas4 = _t.fourWD;
        // (Y in by her door wants you by it again: stood there before that step.)
        if (_inStep < steps.Length && steps[_inStep].at > 8.85 && steps[_inStep].at < 8.95) { var d = DoorAt(); _p.Look(new Vector3(d.X, 1.7f, d.Z), 0, 0); }
        while (_inStep < steps.Length && s >= steps[_inStep].at) steps[_inStep++].act();
    }
    bool _inWas4, _inBehind;
    float ShownOff() => _p.Shown.Origin.DistanceTo(_p.Eye.GlobalPosition);
    int _inRange;
    float _inEye;
}
