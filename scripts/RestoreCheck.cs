using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --restorecheck=&lt;what&gt;[,dir] (docs/RESTORE.md; on a place with a barn): the workshop done by the player's own look,
/// clicks and keys. `look`: each kind as new, as a wreck and stripped, for pictures. `hands`: tools off the panel, every panel,
/// door and wheel off her and on again (scripts/RestoreBot.cs does it as a player would). PASS or FAIL each, then quits.
/// </summary>
public partial class Drive
{
    /// <summary>What is checked, and the folder for its pictures (null: none).</summary>
    public static string RestoreCheck, RestoreShots;
    public static bool RestoreBlind;
    List<(double wait, Action act)> _rs;
    double _rsNext;
    readonly List<string> _rsFails = new();
    int _rsPass, _rsFrame;

    void RunRestoreCheck()
    {
        if (_rs == null)
        {
            _rs = new();
            // (--blind: nothing drawn, for the rules' own checks: many times faster where pictures are made without a graphics card.)
            if (RestoreBlind) GetViewport().Disable3D = true;
            Input.MouseMode = Input.MouseModeEnum.Captured;
            switch (RestoreCheck) { case "look": PlanLook(); break; case "hands": Play(PlanHands()); break; case "metal": Play(PlanMetal()); break; case "engine": Play(PlanEngine()); break; case "board": Play(PlanBoard()); break; case "tools": Play(PlanTools()); break; case "full": Play(PlanFull()); break; }
            Then(0.2, () => { GD.Print($"[restorecheck] {_rsPass} passed, {_rsFails.Count} failed{(_rsFails.Count > 0 ? ": " + string.Join("; ", _rsFails) : "")}"); GetTree().Quit(_rsFails.Count == 0 ? 0 : 1); });
            _rsNext = _sim.time + _rs[0].wait;
        }
        // (One step a drawn frame: what a step looks at has been drawn since the last.)
        if (Godot.Engine.GetProcessFrames() < (ulong)_rsFrame + 2 || _rs.Count == 0 || _sim.time < _rsNext) return;
        _rsFrame = (int)Godot.Engine.GetProcessFrames();
        var act = _rs[0].act;
        _rs.RemoveAt(0);
        act();
        if (_rs.Count > 0) _rsNext = _sim.time + _rs[0].wait;
    }

    void Then(double wait, Action act) => _rs.Add((wait, act));
    /// <summary>A plan written as one run of steps, each giving how long to wait after it.</summary>
    void Play(IEnumerable<double> plan)
    {
        var at = plan.GetEnumerator();
        void Next() { if (at.MoveNext()) _rs.Insert(0, (at.Current, Next)); }
        Then(0.1, Next);
    }
    void Ok(string what, bool ok) { if (ok) _rsPass++; else _rsFails.Add(what); GD.Print($"[restorecheck] {(ok ? "PASS" : "FAIL")}: {what}"); }
    void Shot(string name)
    {
        GD.Print($"[restorecheck] {name}: {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} triangles");
        if (RestoreShots != null && !GetViewport().Disable3D) GetViewport().GetTexture().GetImage().SavePng($"{RestoreShots}/{name}.png");
    }
    /// <summary>A picture taken in a blind run: the world drawn for a moment.</summary>
    IEnumerable<double> Snap(string name)
    {
        GetViewport().Disable3D = false;
        for (int i = 0; i < 3; i++) yield return 0.01;
        Shot(name);
        GetViewport().Disable3D = RestoreBlind;
    }
    /// <summary>Stood with the eyes at a point (world), looking at another.</summary>
    void EyeAt(Vector3 eye, Vector3 at)
    {
        var d = (at - eye).Normalized();
        _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
    }
    Vector3 On(string id, double x, double y, double z) => W(Vehicle.DesignToWorld(_sim.trucks[id], new[] { x, y, z }));

    /// <summary>How far in the bay a kind's centre of gravity stands: the long ones backed in to where the crane's trolley comes over their engines.</summary>
    static double InBay(string kind) => kind is "drover" or "carrier" ? -1.6 : -3.5;

    /// <summary>A truck stood in the barn's far bay for the check only.</summary>
    TruckState Stand(string id, string kind, Decay decay, double along = 0)
    {
        var b = _sim.workshop.World(along, 0, InBay(kind));
        return _sim.Add(id, b[0], b[2], _sim.workshop.yaw, "healthy", kind, 0, decay);
    }

    void PlanLook()
    {
        _hud.Visible = false;
        string kind = Kind, id = "look-" + kind;
        Then(0.1, () => { Barn.I.SetLights(true); Stand(id, kind, null, 7.4); });
        void View(string name) { Then(0.6, () => EyeAt(On(id, -3.6, 2.3, -5), On(id, 0, 1.0, -0.3))); Then(0.1, () => Shot($"{kind}-{name}")); }
        View("new");
        Then(0.1, () => { _sim.trucks[id].bonnet = new[] { true, true }; _sim.trucks[id].doors[0] = true; });
        Then(1, () => { });
        View("open");
        Then(0.1, () =>
        {
            _sim.trucks.Remove(id);
            Stand(id + "2", kind, new Decay { age = 0.85, livery = 2, seed = 7 }, 7.4).wreck = "project";
            id += "2";
        });
        View("old");
        Then(0.1, () => EyeAt(On(id, -2.4, 1.6, -1.6), On(id, -0.8, 1.1, -0.9)));
        Then(0.3, () => Shot(kind + "-near"));
        Then(0.1, () =>
        {
            var t = _sim.trucks[id];
            foreach (var p in Data.Pack(kind).places) if (!t.gone.Contains(p.id) && p.eye == null && p.wheel == null) t.gone.Add(p.id);
        });
        View("stripped");
        Then(0.1, () => { foreach (var p in Data.Pack(kind).places) if (!_sim.trucks[id].gone.Contains(p.id)) _sim.trucks[id].gone.Add(p.id); });
        View("bare");
    }
}
