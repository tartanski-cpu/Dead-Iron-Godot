using System;
using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// --seatcheck (with --fakexr): the headset's seat buttons held as a hand holds them, for half a second.
/// Y held gets you out and you stay out; Y held by her door gets you in; the in-game menu opened in
/// her seat rides with her when she moves; Y while the menu is up leaves you in her. PASS or FAIL each, then quits.
/// </summary>
public partial class Drive
{
    public bool SeatCheck;
    /// <summary>Headset buttons held by a check (controller name + button), in place of the real ones.</summary>
    public static HashSet<string> FakeButtons;
    int _seatStep;
    readonly List<string> _seatFails = new();
    Vector3 _boardInBody;

    void SeatSay(string what, bool ok)
    {
        if (!ok) _seatFails.Add(what);
        GD.Print($"[seatcheck] {(ok ? "PASS" : "FAIL")} {what}");
    }

    void RunSeatCheck()
    {
        double s = _sim.time;
        FakeButtons ??= new HashSet<string>();
        string y = _p.Left.Name + "by_button";
        // Y held through each window (a press lasts many frames).
        bool hold = (s >= 1.0 && s < 1.5) || (s >= 2.5 && s < 3.0) || (s >= 5.0 && s < 5.5);
        if (hold) FakeButtons.Add(y); else FakeButtons.Remove(y);
        var menu = GetTree().Root.FindChild("MenuReturn", true, false) as MenuReturn;
        (double at, Action act)[] steps =
        {
            (0.5, () => Board()),
            (2.0, () => SeatSay("Y held half a second in the seat: out, and still out", !_seated)),
            (3.5, () => SeatSay("Y held by her door: in", _seated)),
            (3.6, () =>
            {
                menu?.Toggle();
                SeatSay("the in-game menu is up in the headset", menu?.Board != null);
                if (menu?.Board != null) _boardInBody = _body.GlobalTransform.AffineInverse() * menu.Board.GlobalPosition;
            }),
            (3.7, () => { _t.pos[0] += 6; _t.pos[2] += 3; }),
            (4.5, () =>
            {
                var now = menu?.Board != null ? _body.GlobalTransform.AffineInverse() * menu.Board.GlobalPosition : Vector3.Zero;
                GD.Print($"[seatcheck] board in her frame: before {_boardInBody}, after {now}");
                SeatSay("the menu rode with her when she moved 6.7 m", menu?.Board != null && (now - _boardInBody).Length() < 0.1f);
            }),
            (4.6, () =>
            {
                // (With a screen: a picture from her seat with the menu up, into the user folder.)
                if (DisplayServer.GetName() != "headless") GetViewport().GetTexture().GetImage().SavePng("user://seatcheck-menu.png");
            }),
            (6.0, () => SeatSay("Y while the menu is up: still in her", _seated)),
            (6.1, () =>
            {
                menu?.Toggle();
                FakeButtons = null;
                GD.Print($"[seatcheck] {(_seatFails.Count == 0 ? "ALL PASS" : "FAILED: " + string.Join("; ", _seatFails))}");
                GetTree().Quit(_seatFails.Count == 0 ? 0 : 1);
            }),
        };
        while (_seatStep < steps.Length && s >= steps[_seatStep].at) steps[_seatStep++].act();
    }
}
