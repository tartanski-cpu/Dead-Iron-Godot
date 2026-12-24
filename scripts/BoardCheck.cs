using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --boardcheck[=dir] (docs/ANYTRUCK.md; on a place with a barn; best with --rumourseed=N): every truck got into by the
/// player's own key (F; with --fakexr the headset's Y): the barn's second truck, started, driven and left running;
/// back to the first; her hook in hand keeps you hers; a seat taken is refused; the Brock and the Drover (stood on level ground near
/// the barn for this check only); then each rumoured wreck. With a folder, pictures. With --save it ends in the second
/// truck's seat and saves; then --resume checks you are back in it. PASS or FAIL each, then quits.
/// </summary>
public partial class Drive
{
    public bool BoardCheck, BoardResumed;
    public string BoardShots;
    List<(double wait, Action act)> _boardSteps;
    double _boardNext;
    readonly List<string> _boardFails = new();
    int _boardPass;

    void RunBoardCheck()
    {
        if (_boardSteps == null) { _boardSteps = PlanBoardCheck(); _boardNext = _sim.time + _boardSteps[0].wait; if (!_p.Xr) Input.MouseMode = Input.MouseModeEnum.Captured; if (_p.Xr) FakeButtons ??= new(); }
        while (_boardSteps.Count > 0 && _sim.time >= _boardNext)
        {
            var act = _boardSteps[0].act;
            _boardSteps.RemoveAt(0);
            act();
            if (_boardSteps.Count > 0) _boardNext = _sim.time + _boardSteps[0].wait;
        }
    }

    List<(double wait, Action act)> PlanBoardCheck()
    {
        var S = new List<(double, Action)>();
        GD.Print("[boardcheck] put at: " + string.Join("  ", _sim.trucks.Values.Where(t => t.wreck == null).Select(t => $"{t.id} {t.spec} ({t.pos[0]:0.0}, {t.pos[1]:0.0}, {t.pos[2]:0.0}) handbrake {t.handbrake}")));
        void Ok(string what, bool ok)
        {
            if (ok) _boardPass++; else _boardFails.Add(what);
            GD.Print($"[boardcheck] {(ok ? "PASS" : "FAIL")}: {what}");
        }
        void Shot(string name)
        {
            GD.Print($"[boardcheck] {name}: {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} triangles; drawn whole: {string.Join(" ", _shown)}");
            if (BoardShots != null && DisplayServer.GetName() != "headless") GetViewport().GetTexture().GetImage().SavePng($"{BoardShots}/{name}.png");
        }
        TruckState Of(string id) => _sim.trucks[id];
        Vector3 At(string id, double x, double y, double z) => W(Vehicle.DesignToWorld(Of(id), new[] { x, y, z }));
        // Stood somewhere, looking at a point.
        void Stand(Vector3 at, Vector3 look)
        {
            var d = look - at;
            float yaw = MathF.Atan2(-d.X, -d.Z);
            if (_p.Xr) _p.StandAt(at, yaw);
            else _p.Look(new Vector3(at.X, 1.65f, at.Z), yaw, MathF.Atan2(look.Y - _c.HeightAt(at.X, at.Z) - 1.65f, new Vector2(d.X, d.Z).Length()));
        }
        void ByDoor(string id) { var z = Data.SpecOf(Of(id)).driverEye[2]; Stand(At(id, -2.6, 0, z - 0.6), At(id, 0, 1.4, z)); }
        // The player's own way in and out: F, or Y held a moment.
        void InOut()
        {
            if (_p.Xr) { FakeButtons.Add(_p.Left.Name + "by_button"); return; }
            foreach (var down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = Key.F, PhysicalKeycode = Key.F, Pressed = down });
        }
        void Press() { S.Add((0.05, InOut)); S.Add((0.3, () => FakeButtons?.Clear())); }
        void GoTo(string id) { S.Add((0.1, () => ByDoor(id))); S.Add((0.4, () => Ok($"by the door of {id} ({Of(id).spec}): she is the truck you are at" + (ID == id ? "" : $" [at {ID}: {string.Join(", ", _sim.trucks.Values.Select(t => $"{t.id} {FromBody(t, _p.Eye.GlobalPosition):0.0} m"))}]"), ID == id))); }
        void GetIn(string id)
        {
            Press();
            S.Add((0.2, () => Ok($"in the seat of {id}, and nobody's else", _seated && ID == id && Of(id).driver == ME && _sim.trucks.Values.Count(t => t.driver == ME) == 1)));
        }
        void GetOut(string id)
        {
            Press();
            S.Add((0.2, () => Ok($"out of {id}", !_seated && Of(id).driver == null)));
        }
        void Finish()
        {
            S.Add((0.2, () =>
            {
                FakeButtons = null;
                GD.Print($"[boardcheck] {_boardPass} passed, {_boardFails.Count} failed{(_boardFails.Count > 0 ? ": " + string.Join("; ", _boardFails) : "")}");
                GetTree().Quit(_boardFails.Count == 0 ? 0 : 1);
            }));
        }
        const string B = "truck-2";
        double[] was1 = null, was2 = null;
        double Moved(string id, double[] was) => M.len2(Of(id).pos[0] - was[0], Of(id).pos[2] - was[2]);

        if (BoardResumed)
        {
            S.Add((1, () =>
            {
                Ok("the save put you back in the second truck's seat", _seated && ID == B && Of(B).driver == ME);
                Ok($"she stands where she was driven to ({Of(B).pos[0]:0.00}, {Of(B).pos[2]:0.00}), not in her bay", Others.Count > 0 && new Vector2((float)Of(B).pos[0] - Others[0].at.X, (float)Of(B).pos[2] - Others[0].at.Z).Length() > 1);
                Shot("resumed");
            }));
            GetOut(B);
            Finish();
            return S;
        }

        S.Add((0.5, () => { Ok("a new game: at the first truck", ID == FIRST); }));
        // ---- the barn's second truck, driven ----
        GoTo(B);
        S.Add((0.1, () => Shot("second-truck-door")));
        GetIn(B);
        S.Add((0.1, () => { was1 = (double[])Of(FIRST).pos.Clone(); was2 = (double[])Of(B).pos.Clone(); Shot("second-truck-seat"); Say("stop", 0); Say("master", 1); Say("starter", 1); }));
        S.Add((2.5, () => { Say("starter", 0); }));
        S.Add((0.5, () => { Ok("her engine runs, and only hers", Of(B).engine.running && !Of(FIRST).engine.running); Say("handbrake", 0); Say("gear", 1); Say("handThrottle", 0.35); }));
        S.Add((4, () => { Ok($"she drives ({Moved(B, was2):0.0} m) and the first stays put ({Moved(FIRST, was1):0.000} m)", Moved(B, was2) > 1.5 && Moved(FIRST, was1) < 0.02); Shot("second-truck-driving"); Say("handThrottle", 0); Say("gear", 0); Say("handbrake", 1); }));
        S.Add((1.5, () => { }));
        if (GameSave.SaveNow != null)
        {
            S.Add((0.1, () => { GameSave.SaveNow(); Ok("saved in her seat", true); }));
            Finish();
            return S;
        }
        GetOut(B);
        // ---- back to the first, the second left running ----
        GoTo(FIRST);
        S.Add((0.1, () => { Ok("the second is still drawn whole, her engine running and heard", _shown.Contains(B) && Of(B).engine.running && _rigs[B].audio?.Quiet == false); Shot("first-truck-door"); }));
        GetIn(FIRST);
        S.Add((0.2, () => Say("throttle", 0)));
        GetOut(FIRST);
        S.Add((0.1, () => { Of(B).driver = "somebody"; ByDoor(B); }));
        Press();
        S.Add((0.3, () => { Ok("a seat somebody is in is refused", !_seated && Of(B).driver == "somebody"); Of(B).driver = null; Say("stop", 1); }));
        S.Add((3, () => { Ok("the second truck's stop knob stops her", !Of(B).engine.running); Say("master", 0); }));
        if (!_p.Xr)
        {
            // Her hook in your hand: you stay hers, however near the other is.
            S.Add((0.1, () => { ByDoor(FIRST); }));
            S.Add((0.3, () => { var h = W(_sim.HookHome(Of(FIRST))); var o = h + (h - W(Of(FIRST).pos)) with { Y = 0 } * (1.6f / new Vector2(h.X - W(Of(FIRST).pos).X, h.Z - W(Of(FIRST).pos).Z).Length()); Stand(o, h); }));
            S.Add((0.3, () => FootClick(true)));
            S.Add((0.3, () => { FootClick(false); Ok("the first truck's hook in hand", ID == FIRST && _hook.Carrying); var z = Data.SpecOf(Of(B)).body.rub.ends[0]; Stand(At(B, 0, 0, z - 0.5), At(B, 0, 1, 0)); }));
            S.Add((0.3, () => Ok("beside the second with it: still at the first", ID == FIRST)));
            S.Add((0.1, () => { _hook.DeskPutDown(); }));
            S.Add((0.4, () => Ok("put down: now at the second", ID == B)));
            S.Add((0.1, () => { ByDoor(FIRST); }));
        }
        // ---- other kinds ----
        S.Add((0.1, () => GD.Print("[boardcheck] stood at: " + string.Join("  ", _sim.trucks.Values.Where(t => t.wreck == null).Select(t => $"{t.id} {t.spec} ({t.pos[0]:0.0}, {t.pos[1]:0.0}, {t.pos[2]:0.0}) handbrake {t.handbrake} driver {t.driver}")))));
        foreach (var t in _sim.trucks.Values.Where(t => t.wreck == null && t.id != FIRST && t.id != B).ToList())
        {
            string id = t.id, kind = t.spec;
            GoTo(id);
            S.Add((0.1, () => Shot($"{kind}-door")));
            GetIn(id);
            S.Add((0.4, () => Shot($"{kind}-seat")));
            GetOut(id);
        }
        // ---- the rumoured wrecks ----
        foreach (var t in DeadIron.Sim.Rumours.Wrecks(_sim).ToList())
        {
            string id = t.id, what = $"{t.wreck}-{t.spec}-{t.id[12..]}";
            S.Add((0.1, () => { var z = Data.SpecOf(Of(id)).driverEye[2]; Stand(At(id, -14, 0, z - 9), At(id, 0, 1, 0)); }));
            S.Add((1, () => { ByDoor(id); var d = DoorOf(id); Stand(d + (d - W(Of(id).pos)) with { Y = 0 } * 1.2f, W(Of(id).pos)); }));
            S.Add((0.05, () => Shot($"{what}-still")));
            GoTo(id);
            S.Add((0.1, () => { var d = DoorOf(id); Stand(d + (d - W(Of(id).pos)) with { Y = 0 } * 1.2f, W(Of(id).pos)); }));
            S.Add((0.1, () => { Shot($"{what}-whole"); ByDoor(id); }));
            GetIn(id);
            S.Add((1.0, () => { Shot($"{what}-seat"); Say("handbrake", 0); }));
            S.Add((0.5, () => { Ok("her handbrake stays let off", !Of(id).handbrake); Say("handbrake", 1); }));
            GetOut(id);
        }
        Finish();
        return S;
    }

    Vector3 DoorOf(string id) => W(Vehicle.DesignToWorld(_sim.trucks[id], new[] { -1.4, 0, Data.SpecOf(_sim.trucks[id]).driverEye[2] }));
}
