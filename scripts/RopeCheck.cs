using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --ropecheck (the recovery kit: the kinetic rope; best with --start=trail --along=200, flat ground): a second
/// truck stands behind hers (for this check only, scripts/Main.cs), parked with her handbrake on, as a stuck one. On desktop
/// the eye looks at her coiled rope and clicks (in hand), looks at her rear tow hook and clicks (an end on),
/// at the other's front tow hook and clicks (rigged); takes that end off again by clicking it, and puts it back.
/// Then you get in, start her and drive off with the rope slack: the snatch drags the other, brakes on. Logged.
/// </summary>
public partial class Drive
{
    public bool RopeCheck;
    int _ropeStep;
    double _ropeLog, _ropePeak;
    double[] _rope2At;
    const string OTHER = "truck-2";

    void RunRopeCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var o = _sim.trucks[OTHER];
        KitPiece Rope() { foreach (var k in _sim.kit.Values) if (k.kind == "rope" && k.id.EndsWith("@" + ID)) return k; return null; }
        Vector3 At(TruckState t, double[] p) { var w = Vehicle.DesignToWorld(t, p); return new Vector3((float)w[0], (float)w[1], (float)w[2]); }
        Vector3 Tow(TruckState t, string name) => At(t, Data.SpecOf(t).towPoints[name]);
        // The eye `back` m from a point (on the side toward `from`), looking at it.
        void LookAt(Vector3 at, Vector3 from, float back)
        {
            var away = new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized();
            var eye = at + away * back;
            var d = (at - new Vector3(eye.X, _c.HeightAt(eye.X, eye.Z) + 1.65f, eye.Z)).Normalized();
            _p.Look(new Vector3(eye.X, 1.65f, eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        void SayOther(string control, double value) => _due.Add(new Intent { playerId = ME, targetId = OTHER, control = control, value = value });
        Vector3 Right(TruckState t) => At(t, new double[] { 3, 1, 0 }) - At(t, new double[] { 0, 1, 0 });
        double Gap() => Tow(_t, "rear").DistanceTo(Tow(o, "front"));
        (double at, Action act)[] steps =
        {
            (0.2, () => { GD.Print($"[ropecheck] the other ({o.spec}) {Gap():0.0} m from her rear hook to its front; her rope {Rope()?.id} {Rope()?.place}"); }),
            // Her coil, from her right side.
            (0.3, () => { var c = At(_t, Data.SpecOf(_t).kitStow["rope"]); LookAt(c, c + Right(_t), 1.3f); }),
            (0.5, Click),
            (0.8, () => GD.Print($"[ropecheck] {(Rope()?.place == "held" ? "PASS" : "FAIL")}: desktop took her rope ({Rope()?.place}) '{_rope.Line.Trim()}'")),
            (0.9, () => { var h = Tow(_t, "rear"); LookAt(h, Tow(o, "front"), 1.3f); }),
            (1.1, Click),
            (1.4, () => GD.Print($"[ropecheck] {(Rope()?.ends[0] == ID + "/rear" ? "PASS" : "FAIL")}: an end on her rear tow hook ({Rope()?.ends[0]})")),
            (1.5, () => { var h = Tow(o, "front"); LookAt(h, Tow(_t, "rear"), 1.3f); }),
            (1.7, Click),
            (2.0, () => GD.Print($"[ropecheck] {(Rope()?.place == "rigged" && Rope()?.ends[1] == OTHER + "/front" ? "PASS" : "FAIL")}: the other end on the other's front tow hook: rigged ({Rope()?.place} {Rope()?.ends[0]} - {Rope()?.ends[1]})")),
            // (For a picture: from beside the two, the rope between.)
            (2.05, () => { var m = Tow(_t, "rear").Lerp(Tow(o, "front"), 0.5f); var eye = m + Right(_t).Normalized() * 7 + Vector3.Up * 2.5f; var d = (m - eye).Normalized(); _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y)); }),
            (2.3, () => { var h = Tow(o, "front"); LookAt(h, Tow(_t, "rear"), 1.3f); }),
            (2.5, Click),
            (2.8, () => GD.Print($"[ropecheck] {(Rope()?.place == "held" && Rope()?.ends[0] == ID + "/rear" ? "PASS" : "FAIL")}: clicked the other's end: off into hand, hers still on ({Rope()?.place} {Rope()?.ends[0]})")),
            (2.9, () => { var h = Tow(o, "front"); LookAt(h, Tow(_t, "rear"), 1.3f); }),
            (3.0, Click),
            (3.3, () => GD.Print($"[ropecheck] {(Rope()?.place == "rigged" ? "PASS" : "FAIL")}: back on ({Rope()?.place})")),
            // In, started, first gear, and away with the rope slack.
            (3.5, () => { Board(); Say("master", 1); Say("stop", 0); Say("starter", 1); }),
            (10.0, () => { Say("starter", 0); GD.Print($"[ropecheck] engine {(_t.engine.running ? "running" : "NOT running")}"); _rope2At = (double[])o.pos.Clone(); Say("handbrake", 0); Say("gear", 1); Say("throttle", 1); }),
            (30.0, () =>
            {
                Say("throttle", 0);
                double moved = M.len3(o.pos[0] - _rope2At[0], 0, o.pos[2] - _rope2At[2]);
                GD.Print($"[ropecheck] {(moved > 3 && _ropePeak > 5000 ? "PASS" : "FAIL")}: the rope drew the other {moved:0.0} m (most pull {_ropePeak / 1000:0.0} kN, rope {Rope()?.place}, health {Rope()?.health:0.00})");
            }),
            (30.5, () => GetTree().Quit()),
        };
        while (_ropeStep < steps.Length && s >= steps[_ropeStep].at) steps[_ropeStep++].act();
        if (_t.starter && _t.engine.running && s > 4) Say("starter", 0);
        if (o.snatch != null) _ropePeak = Math.Max(_ropePeak, M.len3(o.snatch.f[0], o.snatch.f[1], o.snatch.f[2]));
        if (s >= _ropeLog)
        {
            _ropeLog = Math.Floor(s * 2 + 1) / 2;
            double f = o.snatch != null ? M.len3(o.snatch.f[0], o.snatch.f[1], o.snatch.f[2]) : 0;
            GD.Print($"[ropecheck] {s:0.0} s: gap {Gap():0.00} m pull {f / 1000:0.0} kN her {_t.speed:0.0} m/s the other's {o.speed:0.0} m/s rope {Rope()?.place}");
        }
    }
}
