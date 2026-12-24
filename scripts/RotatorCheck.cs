using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --rotatorcheck[=DIR] (docs/ROTATOR.md; with --truck=drover --fault=none --start=trail --along=200): a Ranger lies on
/// her side beside the rotator (put there for this check only). In the seat she is started; then on foot, by keys and
/// clicks as a player: the remote off her side, legs out, the boom slewed over, run out and raised, the left line let
/// down, its hook on the casualty's upper roof edge, wound in until she comes over on her wheels; then both boom lines
/// on slings round her, lifted together, slewed back and set down. Logged, with pictures in DIR if given.
/// </summary>
public partial class Drive
{
    public bool RotatorCheck;
    public static string RotatorShots;
    /// <summary>--rotatorlift: only the lifting half; --rotatorright: only the righting half (to run the two side by side).</summary>
    public static bool RotatorLift, RotatorHalf;
    int _rotStep;
    double _rotSince = -1, _rotLog, _rotFrame;
    int _rotN, _rotWait;
    string _rotShot;
    Action _rotAfter;
    bool _rotIn;
    double _rotH, _rotSlew;

    /// <summary>What her boom, legs, lines and remote cost to draw: each mesh one call, a multimesh its shape times its copies.</summary>
    void RotatorCost()
    {
        int calls = 0;
        long tris = 0;
        void Count(Node n)
        {
            var (mesh, copies) = n switch { MeshInstance3D m => (m.Mesh, 1), MultiMeshInstance3D mm => (mm.Multimesh.Mesh, mm.Multimesh.VisibleInstanceCount < 0 ? mm.Multimesh.InstanceCount : mm.Multimesh.VisibleInstanceCount), _ => (null, 0) };
            if (mesh != null && copies > 0) { calls++; tris += mesh.GetFaces().Length / 3 * copies; }
            foreach (var c in n.GetChildren()) Count(c);
        }
        foreach (var n in new[] { "Crane", "lgb1", "lgr1" }) Count(_body.FindChild(n, true, false));
        foreach (var n in new[] { "RotatorWires", "RotatorHooks", "RotatorBlocks", "RotatorRemote" }) Count(_body.GetParent().FindChild(n, true, false));
        GD.Print($"[rotatorcheck] her boom, legs, lines and remote: {calls} draw calls, {tris} triangles");
    }

    void RunRotatorCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var o = _sim.trucks.TryGetValue(OTHER, out var there) ? there : null;
        var j = _t.jib;
        static Vector3 At(double[] w) => new((float)w[0], (float)w[1], (float)w[2]);
        static double Tilt(TruckState t) => Math.Acos(Math.Clamp(1 - 2 * (t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2]), -1, 1)) * 180 / Math.PI;
        Vector3 Hers(double x, double y, double z) => At(Vehicle.DesignToWorld(_t, new[] { x, y, z }));
        void EyeAt(Vector3 eye, Vector3 at)
        {
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        // The eye standing `back` m from a thing, on the side of `from`.
        void LookAt(Vector3 at, Vector3 from, float back)
        {
            var a = at + new Vector3(from.X - at.X, 0, from.Z - at.Z).Normalized() * back;
            EyeAt(new Vector3(a.X, _c.HeightAt(a.X, a.Z) + 1.65f, a.Z), at);
        }
        void Side() => EyeAt(Hers(9.5, 4.4, 14.5), Hers(2.5, 2.6, 2.6));
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        void K(string name, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = System.Linq.Enumerable.First(Keys.ALL, b => b.Name == name).Codes[0], Pressed = down });
        void Say2(bool ok, string what) => GD.Print($"[rotatorcheck] {(ok ? "PASS" : "FAIL")}: {what}");
        // (Drawn coarsely between pictures: a software renderer here takes a second over a full frame.)
        void Shot(string name) { if (RotatorShots == null) return; _rotShot = name; _rotWait = 3; GetViewport().Scaling3DScale = 1; }
        if (_rotWait > 0)
        {
            if (--_rotWait > 0) return;
            var img = GetViewport().GetTexture().GetImage();
            if (_rotShot.StartsWith("clip")) { img.Resize(854, 480, Image.Interpolation.Bilinear); img.SaveJpg($"{RotatorShots}/{_rotShot}.jpg", 0.85f); }
            else img.SavePng($"{RotatorShots}/{_rotShot}.png");
            GetViewport().Scaling3DScale = 0.25f;
        }
        if (_rotAfter != null) { _rotAfter(); _rotAfter = null; }
        Vector3 HookOf(int k) => At(_t.Line(k).hook == "home" || _t.Line(k).hookPos == null ? _sim.HookHome(_t, k) : _t.Line(k).hookPos);
        Vector3 Place(string name) => At(Vehicle.TowPointWorld(_sim.trucks, OTHER + "/" + name).at);
        // (Slings are taken by the strap down her side nearest you: here, from her right.)
        Vector3 Beside(string name) { var p = Kit.Of(Data.SpecOf(o)).TOWS[name]; return At(Vehicle.DesignToWorld(o, new[] { 4, 1.6, p[2] })); }
        Vector3 Strap(string name) { var b = Beside(name); var p = Place(name); return At(Kit.HandPlace(_sim.trucks, OTHER + "/" + name, new double[] { p.X, p.Y, p.Z }, new double[] { b.X, b.Y, b.Z })); }
        string Upper(string a, string b) => Place(a).Y > Place(b).Y ? a : b;
        // Steps: what to do on coming to it; when it is done; at most this long.
        (Action enter, Func<bool> done, double most, Action leave)[] steps =
        {
            (() =>
            {
                var at = Vehicle.DesignToWorld(_t, new[] { 6.0, 0, _T.crane.pivot[2] });
                _sim.Add(OTHER, at[0], at[2], _c.StartYaw, "healthy", "ranger", RotatorLift ? Math.PI / 2 : -Math.PI / 2);
                // (--rotatorlift: the second half alone, her boom already out over a truck that rolls back onto her wheels.)
                if (RotatorLift) { j.slew = Math.PI / 2; j.luff = 0.97; j.ext = 3; _t.Line(0).cable = 7; }
                Board(); Say("master", 1); Say("stop", 0); Say("starter", 1);
            }, () => _t.engine.running && s > 3, 15, () => { Say("starter", 0); Say("handThrottle", 0.5); }),
            (null, null, 1, () => { Leave(); Side(); RotatorCost(); }),
            (null, null, 0.5, () => { Shot("1-stowed"); _rotAfter = () => LookAt(_remote.HomeAt(), Hers(-6, 0, 4), 1.4f); }),
            (null, null, 0.4, () => { Shot("2-remote-on-her"); _rotAfter = Click; }),
            (null, null, 0.4, () => { Say2(_remote.Hand == 2, "a click took the remote off her side"); Side(); K("legsOut", true); }),
            (null, () => Array.TrueForAll(j.legLoad, l => l > 25000), 14, () => { K("legsOut", false); Say2(Array.TrueForAll(j.legLoad, l => l > 5000), $"O: four legs out and down, {string.Join(" / ", Array.ConvertAll(j.legLoad, l => (l / 9810).ToString("0.0")))} t"); K("craneRight", true); K("craneFwd", true); K("boomOut", true); }),
            (null, () => { if (j.luff > 0.96) K("craneFwd", false); if (j.ext > 3) K("boomOut", false); return Math.Abs(Math.IEEERemainder(j.slew - Math.PI / 2, 2 * Math.PI)) < 0.02 && j.luff > 0.96 && j.ext > 3; }, 30, () => { foreach (var k in new[] { "craneRight", "craneFwd", "boomOut" }) K(k, false); Say2(j.luff > 0.9 && j.ext > 2.9, $"arrows and Home: slewed to {j.slew * 57.3:0} deg, raised to {j.luff * 57.3:0}, run out {j.ext:0.0} m"); K("craneDown", true); }),
            (null, () => HookOf(0).Y < _c.HeightAt(HookOf(0).X, HookOf(0).Z) + 2, 60, () => { K("craneDown", false); Shot("3-boom-over"); _rotAfter = () => LookAt(HookOf(0), Hers(0, 0, 3), 1.3f); }),
            (null, null, 0.4, Click),
            (null, null, 0.4, () => { Say2(_t.Line(0).hook == "held", $"a click took the left boom line's hook ({_t.Line(0).hook})"); LookAt(Place(Upper("roofLeft", "roofRight")), Hers(4, 0, 12), 1.5f); }),
            (null, null, 0.4, () => { Shot("4-hook-places"); GD.Print("[rotatorcheck] " + _hook.Line(false, false).Trim()); _rotAfter = Click; }),
            (null, null, 0.4, () => { Say2(_t.Line(0).hook == "anchored" && _t.Line(0).anchor.StartsWith(OTHER + "/roof"), $"and put it on her upper roof edge ({_t.Line(0).anchor})"); Side(); K("toggleOverlay", true); K("toggleOverlay", false); K("craneUp", true); _rotIn = true; }),
            (null, () => Tilt(o) < 60, 60, () => Shot("5-coming-over")),
            (null, () => Tilt(o) < 25, 60, () => { K("craneUp", false); K("craneDown", true); }),
            (null, () => _t.Line(0).tension < 200 && Tilt(o) < 18, 12, () => K("craneDown", false)),
            (null, null, 1.5, () => { K("craneDown", false); Say2(Tilt(o) < 18, $"wound in, the Ranger came over from her side onto her wheels ({Tilt(o):0} deg)"); Shot("6-upright"); _rotAfter = () => LookAt(HookOf(0), Hers(6, 0, 12), 1.3f); }),
            (null, null, 0.4, Click),
            (null, null, 0.4, () => { Say2(_t.Line(0).hook == "held", "her hook taken off again"); LookAt(Strap("slingRear"), Beside("slingRear"), 1.8f); }),
            (null, null, 0.4, () => { GD.Print("[rotatorcheck] " + _hook.Line(false, false).Trim()); Click(); }),
            (null, null, 0.4, () => { Say2(_t.Line(0).anchor?.Contains("sling") == true, $"onto slings ({_t.Line(0).anchor})"); K("nextLine", true); K("nextLine", false); Side(); }),
            (null, null, 0.3, () => K("craneDown", true)),
            (null, () => HookOf(1).Y < _c.HeightAt(HookOf(1).X, HookOf(1).Z) + 2.4, 60, () => { K("craneDown", false); LookAt(HookOf(1), Hers(10, 0, 0), 1.3f); }),
            (null, null, 0.4, Click),
            (null, null, 0.4, () => LookAt(Strap("slingFront"), Beside("slingFront"), 1.8f)),
            (null, null, 0.4, () => { GD.Print("[rotatorcheck] " + _hook.Line(false, false).Trim()); Click(); }),
            (null, null, 0.4, () => { Say2(_t.Line(1).anchor?.Contains("sling") == true && _t.Line(1).anchor != _t.Line(0).anchor, $"the right boom line's hook onto the other slings ({_t.Line(1).anchor})"); Side(); K("nextLine", true); K("nextLine", false); }),
            (null, null, 0.3, () => { _rotH = o.pos[1]; K("craneUp", true); }),
            (null, () => o.pos[1] > _rotH + 1, 60, () => { K("craneUp", false); Say2(o.pos[1] > _rotH + 0.9 && Tilt(o) < 15, $"both lines wound together: lifted {o.pos[1] - _rotH:0.0} m, {Tilt(o):0} deg off level, load {j.moment * 100:0} %"); }),
            (null, null, 1.5, () => { Shot("7-lifted"); GD.Print("[rotatorcheck]" + _remote.Line(false, false).Replace("\n", " | ")); _rotSlew = j.slew; K("craneLeft", true); }),
            (null, () => Math.Abs(Math.IEEERemainder(j.slew - _rotSlew, 2 * Math.PI)) > 0.6, 20, () => { K("craneLeft", false); K("craneDown", true); Shot("8-slewed"); }),
            (null, () => _t.Line(0).tension + _t.Line(1).tension < 200, 40, () => { K("craneDown", false); }),
            (null, null, 2, () => { Say2(Tilt(o) < 18 && Tilt(_t) < 8, $"slewed 35 deg and set down: she stands at {Tilt(o):0} deg, the rotator at {Tilt(_t):0.0}"); _rotIn = false; Shot("9-set-down"); K("putDown", true); K("putDown", false); }),
            (null, null, 0.4, () => { Say2(!_remote.Held, "Q hung the remote back"); _rotSlew = j.slew; _remote.Hold(new Vector2(0.9f, 0.1f), false, false, false, false); }),
            (null, null, 1, () => { _remote.Hold(Vector2.Zero, false, false, false, false); Say2(Math.Abs(Math.IEEERemainder(j.slew - _rotSlew, 2 * Math.PI)) > 0.1, "a headset hand's stick to the right slews her"); }),
            (null, null, 0.3, () => GetTree().Quit()),
        };
        if (RotatorLift && _rotStep == 6) { foreach (var k in new[] { "craneRight", "craneFwd", "boomOut" }) K(k, false); _rotStep = 16; LookAt(HookOf(0), Hers(6, 0, 12), 1.3f); }
        if (RotatorHalf && _rotStep == 16) { GetTree().Quit(); return; }
        if (_rotStep < steps.Length)
        {
            var st = steps[_rotStep];
            if (s < 0.2) GetViewport().Scaling3DScale = 0.25f;
            if (_rotSince < 0) { _rotSince = s; st.enter?.Invoke(); }
            bool late = s - _rotSince >= st.most;
            if (st.done?.Invoke() == true || late)
            {
                if (late && st.done != null) GD.Print($"[rotatorcheck] step {_rotStep} ran out of time ({st.most} s)");
                _rotStep++;
                _rotSince = -1;
                st.leave?.Invoke();
            }
        }
        // (Frames for a clip, eight a second of the game's time, while she works.)
        if (_rotIn && RotatorShots != null && s >= _rotFrame && Keys.Down("craneUp") | Keys.Down("craneLeft") | Keys.Down("craneDown") && !_hook.Busy)
        {
            _rotFrame = s + 0.8;
            Shot($"clip-{_rotN++:000}");
        }
        if (s >= _rotLog)
        {
            _rotLog = Math.Floor(s / 3 + 1) * 3;
            GD.Print($"[rotatorcheck] {s:0} s step {_rotStep}: rpm {_t.engine.rpm:0} legs {j.legs[0]:0.0} slew {j.slew * 57.3:0} luff {j.luff * 57.3:0} ext {j.ext:0.0} load {j.moment * 100:0} % lines {_t.Line(0).tension / 9810:0.0}/{_t.Line(1).tension / 9810:0.0} t cable {_t.Line(0).cable:0.0}/{_t.Line(1).cable:0.0} casualty {(o != null ? Tilt(o) : 0):0} deg, rotator {Tilt(_t):0.0} · draws {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)}");
        }
    }
}
