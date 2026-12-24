using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --cranecheck: a wrecker's crane and tipping cab worked on foot by made-up hands, logged (any kind
/// with a crane; `--truck=drover --fault=none`). She is started first, as her crane runs off her engine. On desktop the eye stands by her crane box and clicks and holds
/// LEGS OUT, then SLEW (one way), then JIB up, BOOM out; then a made-up headset hand presses HOIST
/// down with its trigger; then, her engine stopped, the eye clicks her CAB TILT button: the cab goes
/// forward, and a second press lets it down. Each held button runs only while the click is held.
/// </summary>
public partial class Drive
{
    public bool CraneCheck;
    int _craneStep;
    double _craneLog;

    void RunCraneCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Control Find(string channel) => _bay.Controls.Find(c => c.Channel == channel);
        void Aim(string channel)
        {
            var c = Find(channel);
            if (c == null) { GD.Print($"[cranecheck] no {channel} button"); return; }
            var at = c.GrabPoint();
            // (The box faces out of her left side: stand 0.6 m off it, a little above.)
            var side = -_body.GlobalBasis.X;
            var eye = at + side * 0.6f + Vector3.Up * 0.25f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Down() => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
        void Up() => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false });
        void Hand(string channel, bool trigger)
        {
            var f = new CabHands.Frame[2];
            var c = Find(channel);
            f[1] = new CabHands.Frame { Tracked = true, Grip = c.GrabPoint(), RayOrigin = c.GrabPoint() + Vector3.Up * 0.3f, RayDir = Vector3.Down, TriggerDown = trigger, Trigger = trigger ? 1 : 0 };
            _bay.Hands.UpdateXR(f);
        }
        void Away() { var f = new CabHands.Frame[2]; _bay.Hands.UpdateXR(f); }
        (double at, Action act)[] steps =
        {
            // (Her crane runs off her engine: master on, crank her first; run with --fault=none.)
            (0.2, () => Say("stop", 0)), (0.3, () => Say("master", 1)), (0.5, () => Say("starter", 1)), (3.5, () => Say("starter", 0)),
            (4.0, () => Aim("legsOut")), (4.3, Down), (10.0, Up),
            (10.3, () => Aim("jibRight")), (10.6, Down), (14.0, Up),
            (14.3, () => Aim("jibUp")), (14.6, Down), (17.0, Up),
            (17.3, () => Aim("jibOut")), (17.6, Down), (20.0, Up),
            (20.5, () => Hand("hoistOut", false)), (20.7, () => Hand("hoistOut", true)), (23.0, () => Hand("hoistOut", false)), (23.2, Away),
            (23.5, () => Say("stop", 1)),
            (27.0, () => Aim("cabTilt")), (27.3, Down), (27.5, Up),
            (31.0, Down), (31.2, Up),
        };
        while (_craneStep < steps.Length && s >= steps[_craneStep].at) steps[_craneStep++].act();
        if (s >= _craneLog)
        {
            _craneLog = Math.Floor(s + 1);
            var j = _t.jib;
            GD.Print($"[cranecheck] {s:0.0} s: running {_t.engine.running} rpm {_t.engine.rpm:0} master {_t.master} stop {_t.stop} legs {j?.legs[0]:0.00}/{j?.legs[1]:0.00} slew {j?.slew:0.00} luff {j?.luff:0.00} ext {j?.ext:0.00} cable {_t.winch.cable:0.00} cab {(_t.bonnet[0] ? "tipped" : "down")} | aimed {_bay.Hands.DeskHover?.Id ?? "-"} vr {_bay.Hands.OnControl(1)?.Id ?? "-"} remote {_remote?.Hand} hook {(_hook.Busy ? "carried" : "-")}");
        }
    }
}
