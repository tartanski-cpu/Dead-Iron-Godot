using System;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --jobcheck[=DIR] (docs/JOBS.md; on a place with a barn and jobs, with --jobseed=N): a recovery job played through.
/// The first job in the notebook, its ring on the map and the GPS; a second called over the barn's radio; then the
/// rotator, stood on the road above a casualty down a bank (put there for the check: driving there is tests/Golden
/// --jobsites' part), rights her, slings her, brings her up and sets her at the road's edge, and the first half is
/// paid; put down in the yard, the rest. With --save, then --jobcheck --resume: what a save brings back. Logged, with
/// pictures and a clip's frames in DIR if given.
/// </summary>
public partial class Drive
{
    public bool JobCheck, JobResumed;
    public static string JobShots;
    /// <summary>--jobkind=KIND: the job played through is one of these (a lorry: carrier).</summary>
    public static string JobKind;
    /// <summary>--jobsling: she stands on her wheels already, and the check is only the slings: hooked on, hauled up, swung in, let go.</summary>
    public static bool JobSling;
    int _jobGoes, _jobStep, _jobN, _jobWait;
    double _jobSince = -1, _jobFrame;
    string _jobShot;
    Action _jobAfter;
    bool _jobFilm;
    Job _job;

    void RunJobCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var J = _rumours.Jobs.J;
        var barn = Barn.I.GlobalTransform;
        void Say2(bool ok, string what) => GD.Print($"[jobcheck] {(ok ? "PASS" : "FAIL")}: {what}");
        void EyeAt(Vector3 eye, Vector3 at)
        {
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Key_(Key k) { foreach (var down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down }); }
        // (Drawn coarsely between pictures: a software renderer here takes a second over a full frame.)
        void Shot(string name) { if (JobShots == null) return; _jobShot = name; _jobWait = 3; GetViewport().Scaling3DScale = 1; }
        if (_jobWait > 0)
        {
            if (--_jobWait > 0) return;
            GD.Print($"[jobcheck] picture {_jobShot}: {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} triangles");
            var img = GetViewport().GetTexture().GetImage();
            if (_jobShot.StartsWith("clip")) { img.Resize(854, 480, Image.Interpolation.Bilinear); img.SaveJpg($"{JobShots}/{_jobShot}.jpg", 0.85f); }
            else img.SavePng($"{JobShots}/{_jobShot}.png");
            GetViewport().Scaling3DScale = 0.25f;
        }
        if (_jobAfter != null) { _jobAfter(); _jobAfter = null; }
        var her = _job != null && _sim.trucks.TryGetValue(_job.truck, out var h) ? h : null;
        var site = _job != null ? J.Sites[_job.site] : null;
        // The road there: its point (scene frame), its way, and which side of it she lies.
        Vector3 road = default, way = default;
        float side = 1;
        if (site != null)
        {
            road = new Vector3((float)(site.at[0] - PlaceOx), 0, (float)(site.at[1] - PlaceOz));
            road.Y = _c.HeightAt(road.X, road.Z);
            int k = Enumerable.Range(1, _c.Route.Count - 2).OrderBy(i => new Vector2(_c.Route[i].X - road.X, _c.Route[i].Z - road.Z).Length()).First();
            way = _c.Route[k + 1] - _c.Route[k - 1];
            way.Y = 0;
            way = way.Normalized();
            var p = site.poses[_job.kind];
            side = MathF.Sign(new Vector3((float)(p[0] - PlaceOx) - road.X, 0, (float)(p[2] - PlaceOz) - road.Z).Dot(way.Cross(Vector3.Up)));
        }
        var outward = way.Cross(Vector3.Up) * side;
        // From along the road and out over the bank, a little above it: the rotator and the casualty both in view.
        void Watch()
        {
            var p = site.poses[_job.kind];
            var lies = new Vector3((float)(p[0] - PlaceOx), (float)p[1], (float)(p[2] - PlaceOz));
            var eye = lies + way * 12 + outward * 2;
            eye.Y = Math.Max(_c.HeightAt(eye.X, eye.Z) + 1.7f, road.Y + 2.4f);
            EyeAt(eye, (lies + road + Vector3.Up * 3) / 2);
        }
        var j = _t.jib;
        double Slew() { var d = Vehicle.WorldToDesign(_t, her.pos); var P = _T.crane.pivot; return Math.IEEERemainder(Math.Atan2(d[0] - P[0], -(d[2] - P[2])) - j.slew, 2 * Math.PI); }
        double Reach() { var d = Vehicle.WorldToDesign(_t, her.pos); var P = _T.crane.pivot; return M.len2(d[0] - P[0], d[2] - P[2]); }
        void Hook(string name)
        {
            string at = her.id + "/" + name;
            Say("hookTake", 1);
            Say("hookAt", 1, Vehicle.TowPointWorld(_sim.trucks, at).at);
            SayPart("hookAttach", 1, at, null);
        }
        void Unhook() { Say("hookTake", 1); Say("hookAt", 1, _sim.HookHome(_t, 0)); Say("hookDrop", 1); }
        // The boom swung over her, its head no further out than her weight can be held.
        double wantLuff = 0, wantExt = 0;
        if (her != null && _T.crane != null)
        {
            double r = Math.Min(Reach(), Math.Min(8.5, 0.8 * _T.crane.moment / (Data.SpecOf(her).mass * 9.81)));
            wantExt = Math.Clamp(r / 0.67 - 4.6, 0.5, 5.4);
            wantLuff = Math.Clamp(Math.Acos(Math.Clamp(r / (4.6 + wantExt), -1, 1)), 0.2, 1.15);
        }
        bool Aimed()
        {
            double a = Slew();
            Say("jibRight", a > 0.01 ? 1 : 0); if (a <= 0.01) Say("jibLeft", a < -0.01 ? 1 : 0);
            Say("jibUp", j.luff < wantLuff - 0.01 ? 1 : 0); if (j.luff >= wantLuff - 0.01) Say("jibDown", j.luff > wantLuff + 0.01 ? 1 : 0);
            Say("jibOut", j.ext < wantExt - 0.03 ? 1 : 0); if (j.ext >= wantExt - 0.03) Say("jibIn", j.ext > wantExt + 0.03 ? 1 : 0);
            return Math.Abs(a) < 0.012 && Math.Abs(j.luff - wantLuff) < 0.012 && Math.Abs(j.ext - wantExt) < 0.035;
        }
        void Hands() { foreach (var c in new[] { "jibLeft", "jibRight", "jibUp", "jibDown", "jibOut", "jibIn", "hoistIn", "hoistOut" }) Say(c, 0); }
        bool Slack() => _t.winch.tension < 200 && M.len3(her.vel[0], her.vel[1], her.vel[2]) < 0.05;
        string drover = _sim.trucks.Values.FirstOrDefault(t => t.spec == "drover" && t.wreck == null)?.id;
        (Action enter, Func<bool> done, double most, Action leave)[] steps =
        {
            (() => { if (JobShots != null) _hud.Visible = false; EyeAt(barn * new Vector3(-4, 3.2f, -24), barn * new Vector3(-3, 1.6f, -3)); }, null, 0.4, () =>
            {
                Say2(drover != null, $"a rotator stands in the barn ({drover})");
                Say2(J.S.list.Count(q => !q.home) >= 2 && J.S.list.Any(q => q.called && !q.home), $"{J.S.list.Count(q => !q.home)} jobs on the map, the first called: {J.S.list.First(q => q.called).title}; £{J.S.money} earned");
                Shot("1-barn");
                _jobAfter = () => { EyeAt(barn * new Vector3(2.4f, 1.6f, -16), barn * new Vector3(2.4f, 1.4f, -3)); Key_(Key.Period); };
            }),
            (null, null, 0.6, () => { Say2(_rumours.Book.Out && !_rumours.Unread, "the notebook opens"); Shot("2-notebook"); _jobAfter = () => { Key_(Key.Period); Key_(Key.Period); }; }),
            (null, null, 0.3, () => { Say2(!_rumours.Book.Out, "turned to its other page, and put away"); _rumours.R.S.barnRadio = true; J.S.next = J.S.heard; EyeAt(barn * new Vector3(2.9f, 1.55f, 5), barn * new Vector3(3, 1.25f, 7.4f)); }),
            (null, null, 1.2, () => { Say2(J.S.list.Count(q => q.called) == 2 && _rumours.Unread, $"a second call over the barn's radio: {J.S.list.Last(q => q.called).text}"); Key_(Key.M); }),
            (null, null, 0.6, () => { Shot("3-map"); _jobAfter = () => Key_(Key.M); }),
            (() =>
            {
                // (A job down a bank for choice, a Ranger if there is one.)
                _job = J.S.list.Where(q => !q.home && (JobKind == null || q.kind == JobKind)).OrderByDescending(q => J.Sites[q.site].bank).ThenByDescending(q => q.kind == "ranger").First();
                GD.Print($"[jobcheck] the job: {_job.title}: {_job.text}");
            }, null, 0.2, null),
            (() =>
            {
                var back = (float)Data.Pack("drover").spec.crane.pivot[2];
                var at = road + way * back;
                // (The same truck moved, not a new one: her rig here holds her state.)
                var d = _sim.trucks[drover];
                var put = Vehicle.NewTruck(_sim.ground, drover, at.X, at.Z, Math.Atan2(-way.X, -way.Z), "healthy", "drover");
                Array.Copy(put.pos, d.pos, 3); Array.Copy(put.quat, d.quat, 4);
                Array.Clear(d.vel); d.vel[1] = -0.2; Array.Clear(d.angVel);
                FocusOn(drover);
                Watch();
            }, null, 1.5, () =>
            {
                Say2(!_sim.Resting(her.id) && Jobs.Tilt(her) > 50 && !_job.up, $"come near, she is awake and still over ({Jobs.Tilt(her):0} deg), nothing paid");
                Shot("4-the-casualty");
                _jobAfter = () => { Board(); Say("master", 1); Say("stop", 0); Say("starter", 1); _p.SeatLook(0, -0.45f); };
            }),
            (null, () => _t.engine.running && s > _jobSince + 3, 15, () => { Say("starter", 0); Say("handThrottle", 0.5); Shot("5-gps"); _jobAfter = () => { Leave(); Watch(); Say("legsOut", 1); _jobFilm = true; }; }),
            (null, () => Array.TrueForAll(j.legLoad, l => l > 25000), 16, () => { Say("legsOut", 0); Say2(Array.TrueForAll(j.legLoad, l => l > 5000), "her four legs down on the road"); }),
            (null, Aimed, 50, () => { Hands(); Hook(Vehicle.TowPointWorld(_sim.trucks, her.id + "/roofLeft").at[1] > Vehicle.TowPointWorld(_sim.trucks, her.id + "/roofRight").at[1] ? "roofLeft" : "roofRight"); }),
            (null, null, 0.3, () => { Say2(_t.winch.hook == "anchored", $"hooked on ({_t.winch.anchor})"); Say("hoistIn", 1); }),
            (null, () => Jobs.Tilt(her) < 28, 60, () => { Hands(); Shot("6-coming-over"); _jobAfter = () => Say("hoistOut", 1); }),
            (null, Slack, 25, () => { Hands(); Unhook(); Say2(Jobs.Tilt(her) < 30, $"stood up on her wheels ({Jobs.Tilt(her):0} deg), {J.OffRoad(her.pos[0], her.pos[2]):0.0} m from the road's middle"); }),
            (null, Aimed, 40, () => { Hands(); Hook("slingMid"); }),
            (null, null, 0.3, () => Say("hoistIn", 1)),
            (null, () => her.pos[1] > _t.pos[1] + 0.5 || j.moment > 1 || _t.winch.cable < 0.8, 60, () => { Hands(); Shot("7-lifted"); Say2(her.pos[1] > _t.pos[1] - 0.2, $"slung and wound up out of the bank, load {j.moment * 100:0} %"); _jobAfter = () => Say("jibUp", 1); }),
            (null, () => Reach() < 4.3 || j.luff > 1.17, 40, () => { Hands(); Say("jibIn", 1); }),
            (null, () => Reach() < 4.3 || j.ext < 0.1, 30, () => { Hands(); Say("hoistOut", 1); }),
            (null, Slack, 40, () => { Hands(); Unhook(); }),
            (null, () => _job.up, 8, () =>
            {
                // (She turns as she hangs, and may come down half on the slope: slung again from where she stands, as a player would.)
                if (!_job.up && ++_jobGoes < 4)
                {
                    GD.Print($"[jobcheck] set down {J.OffRoad(her.pos[0], her.pos[2]):0.0} m from the road's middle, {Jobs.Tilt(her):0} deg: slung again");
                    _jobStep -= 7;
                    return;
                }
                _jobFilm = false;
                Say2(_job.up && !_job.home, $"set down {J.OffRoad(her.pos[0], her.pos[2]):0.0} m from the road's middle, {Jobs.Tilt(her):0} deg: paid £{_job.upPay}, £{J.S.money} earned"); if (JobShots != null) _hud.Visible = true;
            }),
            (null, null, 0.3, () => { Shot("8-paid"); }),
            (null, null, 0.3, () =>
            {
                // (Brought in: put down before the barn's doors. The way home is only driving.)
                var at = barn * new Vector3(0, 0, -16);
                her.pos[0] = at.X; her.pos[2] = at.Z; her.pos[1] = _c.HeightAt(at.X, at.Z) + 1.6;
                var q = barn.Basis.GetRotationQuaternion();
                her.quat[0] = q.X; her.quat[1] = q.Y; her.quat[2] = q.Z; her.quat[3] = q.W;
                her.vel[1] = -0.2;
                EyeAt(barn * new Vector3(-7, 2.2f, -26), barn * new Vector3(0, 1.2f, -14));
            }),
            (null, () => _job.home, 10, () => { Say2(_job.home, $"at the barn: the rest paid, £{J.S.money} of £{_job.pay}"); if (!_rumours.Book.Out) Key_(Key.Period); }),
            (null, null, 0.6, () => { Shot("9-home"); }),
            (null, null, 0.5, () => { GameSave.SaveNow?.Invoke(); GD.Print($"[jobcheck] a save keeps £{J.S.money}, {J.S.list.Count} jobs, {_rumours.Woken().Count} woken trucks"); GD.Print("JOB CHECK DONE"); GetTree().Quit(); }),
        };
        // (--resume: only what the save brought back.)
        if (JobResumed && _jobStep == 1) { Say2(J.S.money > 0 && J.S.list.Count(q => q.home) == 1 && J.S.list.Where(q => q.home).All(q => !_sim.trucks.ContainsKey(q.truck)) && J.S.list.Count(q => !q.home) >= 3, $"taken back: £{J.S.money} earned, {J.S.list.Count(q => !q.home)} jobs open, the finished truck gone"); GetTree().Quit(); return; }
        // (--jobsling: straight to the slings, with her already stood up on her wheels where she lay.)
        if (JobSling && _jobStep == 2) _jobStep = 5;
        if (JobSling && _jobStep == 9)
        {
            _jobStep = 13;
            var q = her.quat;
            var nose = new Quaternion((float)q[0], (float)q[1], (float)q[2], (float)q[3]) * Vector3.Forward;
            var up = Vehicle.NewTruck(_sim.ground, her.id, her.pos[0], her.pos[2], Math.Atan2(-nose.X, -nose.Z), "healthy", her.spec);
            Array.Copy(up.pos, her.pos, 3); Array.Copy(up.quat, her.quat, 4);
            Array.Clear(her.vel); Array.Clear(her.angVel);
        }
        // (And it ends with her let go: the whole job is the full check's.)
        if (JobSling && _jobStep == 19) _jobStep = steps.Length - 1;
        if (_jobStep < steps.Length)
        {
            var st = steps[_jobStep];
            if (_jobSince < 0) { _jobSince = s; if (_jobStep == 0 && JobShots != null) GetViewport().Scaling3DScale = 0.25f; st.enter?.Invoke(); }
            bool late = s - _jobSince >= st.most;
            if (st.done?.Invoke() == true || late)
            {
                if (late && st.done != null) GD.Print($"[jobcheck] step {_jobStep} ran out of time ({st.most} s)");
                _jobStep++;
                _jobSince = -1;
                st.leave?.Invoke();
            }
        }
        // (Frames for a clip while she works.)
        if (_jobFilm && JobShots != null && _jobWait == 0 && s >= _jobFrame) { _jobFrame = s + 1.2; Shot($"clip-{_jobN++:000}"); }
    }
}
