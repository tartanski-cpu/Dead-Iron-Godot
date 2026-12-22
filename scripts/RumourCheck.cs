using System;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --rumourcheck[=dir] (docs/RUMOURS.md; best with --rumourseed=N): on desktop, in the barn: the eye looks at the
/// barn's radio and clicks it on; the first tip (its wait shortened for the check) comes over it; the notebook is
/// opened and the MSG goes; the map shows the wedge; then in her seat her CB set is lit by the master switch, and
/// off channel 16 nothing is heard. Then to each wreck in turn: found, and awake. Logged; with a folder, a
/// picture of each.
/// </summary>
public partial class Drive
{
    public bool RumourCheck;
    public string RumourShots;
    /// <summary>--rumourwrecks: the wrecks alone (quicker, for pictures).</summary>
    public bool RumourWrecksOnly;
    /// <summary>--rumourcab: her set in the cab and the first two wrecks alone (with --save, then --resume: what a save brings back).</summary>
    public bool RumourCabOnly;
    /// <summary>Whether this game has the rumoured wrecks at all (scripts/Main.cs: not in the other checks).</summary>
    public static bool WithRumours = true;
    int _rumourStep;

    void RunRumourCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var R = _rumours.R;
        void Say_(string what, bool good) => GD.Print($"[rumourcheck] {(good ? "PASS" : "FAIL")}: {what}");
        void Shot(string name)
        {
            if (RumourShots == null) return;
            var info = $"{RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} triangles";
            GetViewport().GetTexture().GetImage().SavePng($"{RumourShots}/{name}.png");
            GD.Print($"[rumourcheck] picture {name}: {info}");
        }
        void LookFrom(Vector3 eye, Vector3 at)
        {
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        void Key_(Key k) { foreach (var down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down }); }
        Control Cb(string ch) => _controls.Find(c => c.Channel == ch);
        void Press(string ch) { var c = Cb(ch); c.PressStart(); c.PressEnd(); }
        var barn = Barn.I.GlobalTransform;
        var wrecks = DeadIron.Sim.Rumours.Wrecks(_sim).ToList();
        Vector3 At(TruckState t) => new((float)t.pos[0], (float)t.pos[1], (float)t.pos[2]);
        var steps = new System.Collections.Generic.List<(double at, Action act)>
        {
            (0.3, () => { Say_($"{wrecks.Count} wrecks dealt, asleep", wrecks.Count == R.C.projects + R.C.donors && wrecks.All(t => _sim.Resting(t.id))); LookFrom(barn * new Vector3(2.9f, 1.55f, 6.1f), barn * new Vector3(3f, 1.25f, 7.44f)); }),
            (0.6, () => { Shot("barn-radio-off"); Click(); }),
            (0.9, () => { Say_("the barn's radio clicked on", R.S.barnRadio); R.S.next = R.S.heard + 0.5; }),
            (2.6, () => { Say_($"a tip came: {R.S.list.FirstOrDefault()?.title}; not read yet {_rumours.Unread}", R.S.list.Count == 1 && _rumours.Unread); }),
            (2.8, () => { Shot("barn-radio-msg"); Key_(Key.Period); }),
            (3.2, () => { Say_("the notebook opened, MSG gone", _rumours.Book.Out && !_rumours.Unread); R.S.next = R.S.heard + 0.5; }),
            (4.8, () => { Say_($"a second tip: {R.S.list.LastOrDefault()?.title}", R.S.list.Count == 2); R.S.next = R.S.heard + 0.5; }),
            (6.2, () => { Say_("no third while two are unfound", R.S.list.Count == 2); Shot("notebook"); Key_(Key.Period); }),
            (6.4, () => { Key_(Key.M); }),
            (7.0, () => { Shot("map-wedges"); Key_(Key.M); }),
            (7.1, () => { LookFrom(barn * new Vector3(0, 1.65f, -12), barn * new Vector3(0, 1.0f, -20)); }),
            (7.2, () => { _table.Lay(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z); _p.Pitch(-0.75f); }),
            (7.6, () => { Shot("table-wedges"); _table.Zoom(1); _table.Zoom(1); }),
            (8.0, () => { Shot("table-zoomed"); _table.RollUp(); }),
            (8.1, () => { Board(); Say("master", 0); }),
            (8.4, () => { Say_("her set dead with the master off", R.Refusal(_t, 0, 0) != null); Say("master", 1); }),
            (8.7, () => { Say_("on 16 with the master on: listening", R.Refusal(_t, 0, 0) == null && R.Channel(_t) == 16); Press("cbDown"); }),
            (9.0, () => { Say_($"CH -: channel {R.Channel(_t)}, not listening", R.Channel(_t) == 15 && R.Refusal(_t, 0, 0) != null); Shot("cab-radio-15"); Press("cbUp"); Press("cbUp"); }),
            (9.3, () => { Say_($"CH + twice: channel {R.Channel(_t)}", R.Channel(_t) == 1); Press("cb16"); }),
            (9.6, () => { Say_("16: listening again", R.Refusal(_t, 0, 0) == null); _p.SeatLook(0, 0); }),
            (9.9, () => { Shot("cab-radio-16"); Leave(); }),
        };
        double w = 10.5;
        if (RumourWrecksOnly) { steps.Clear(); w = 0.4; }
        void Stands(string when) => GD.Print($"[rumourcheck] {when}: {R.S.list.Count} tips, {wrecks.Count(t => R.Of(t.id)?.found == true)} found, " + string.Join("; ", wrecks.Select(t => $"{t.spec} {t.pos[0]:0.000},{t.pos[1]:0.000},{t.pos[2]:0.000}{(R.Of(t.id)?.found == true ? " found" : "")}")));
        if (_rumourStep == 0) Stands("at the start");
        if (RumourCabOnly)
        {
            steps.RemoveAll(x => x.at < 8.05);
            steps = steps.Select(x => (at: x.at - 7.8, act: x.act)).ToList();
            steps.Insert(0, (0.1, new Action(() => { R.S.barnRadio = true; R.S.next = R.S.heard; })));
            w = 2.4;
        }
        if (RumourShots != null) _hud.Visible = false;
        foreach (var t in RumourCabOnly ? wrecks.Take(2) : wrecks)
        {
            string id = t.id;
            steps.Add((w, () =>
            {
                var o = _sim.trucks[id];
                // From ahead of her and to one side (in at the open front of a shed), a little above.
                var q = new Basis(new Quaternion((float)o.quat[0], (float)o.quat[1], (float)o.quat[2], (float)o.quat[3]));
                var ahead = -q.Z; ahead.Y = 0; ahead = ahead.Normalized();
                var side = ahead.Cross(Vector3.Up);
                var eye = At(o) + ahead * (o.shed != null ? 11.5f : 6.5f) + side * (o.shed != null ? 3.2f : 4.2f);
                eye.Y = Math.Max(_c.HeightAt(eye.X, eye.Z) + 1.7f, At(o).Y + 0.8f);
                LookFrom(eye, At(o));
            }));
            steps.Add((w + 1.3, () =>
            {
                var o = _sim.trucks[id];
                Say_($"{id[12..]} {o.wreck} {o.spec} ({o.wreckAt}, age {o.decay.age:0.00}) found ({R.Of(id)?.title}), awake, {Math.Sqrt(o.vel[0] * o.vel[0] + o.vel[1] * o.vel[1] + o.vel[2] * o.vel[2]):0.00} m/s, stands {o.pos[1] - _c.HeightAt((float)o.pos[0], (float)o.pos[2]):0.00} m over the ground", R.Of(id)?.found == true && !_sim.Resting(id));
                Shot($"wreck-{id[12..]}-{o.wreck}-{o.spec}");
            }));
            w += 1.4;
        }
        steps.Add((w, () => Key_(Key.M)));
        steps.Add((w + 0.5, () => { Shot("map-found"); Key_(Key.M); }));
        steps.Add((w + 0.8, () =>
        {
            var woken = _rumours.Woken();
            Say_($"a save would keep {woken.Count} wrecks", RumourCabOnly || woken.Count == wrecks.Count);
            Stands("at the end");
            for (int i = 0; i < 3 && GameSave.SaveNow != null; i++) { var ms = Godot.Time.GetTicksUsec(); GameSave.SaveNow(); GD.Print($"[rumourcheck] saved in {(Godot.Time.GetTicksUsec() - ms) / 1000.0:0.0} ms"); }
            GD.Print("RUMOUR CHECK DONE");
            GetTree().Quit();
        }));
        while (_rumourStep < steps.Count && s >= steps[_rumourStep].at) steps[_rumourStep++].act();
    }
}
