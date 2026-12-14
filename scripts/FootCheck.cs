using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// --footcheck (stage 5): her engine bay worked on foot by made-up hands, logged. On desktop the
/// eye stands at her left side and looks at each thing in turn and clicks: the bonnet's side panel
/// up, the fuel cap off, a hand on the priming lever (it pumps by itself) and off, the dipstick
/// drawn, the drain tap opened and shut. Then a made-up headset hand grips the priming lever and
/// pumps it three times, and the stop lever is worked.
/// </summary>
public partial class Drive
{
    public bool FootCheck;
    int _footStep;
    double _footLog;
    readonly Pointer _fakeHand = new();

    Control Bay(string id) => _bay.Controls.Find(c => c.Id == id);

    void RunFootCheck()
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        // Stand at her left by the bonnet and look at a thing (the eye 0.7 m from it, a little above).
        void Aim(string id)
        {
            var at = Bay(id).GrabPoint();
            var side = -_body.GlobalBasis.X;
            var eye = at + side * 0.6f + Vector3.Up * 0.35f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click() { Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }); Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false }); }
        void LetGo() => Input.ParseInputEvent(new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = true });
        // A headset hand at a lever's knob, gripping, then swung down and up.
        void Hand(string id, double phase)
        {
            var c = Bay(id);
            var knob = c.Root.GlobalTransform * new Vector3(-0.14f * MathF.Cos((float)phase), -0.14f * MathF.Sin((float)phase), 0);
            var f = new CabHands.Frame[2];
            f[0] = new CabHands.Frame { Tracked = false };
            f[1] = new CabHands.Frame { Tracked = true, Grip = phase < 0 ? c.GrabPoint() : knob, RayOrigin = knob, RayDir = Vector3.Down, GripDown = phase >= 0 };
            _bay.Hands.UpdateXR(f);
        }
        (double at, Action act)[] steps =
        {
            (0.3, () => Aim("bonnetLeft")), (0.5, Click),
            (1.2, () => Aim("fuelCap")), (1.4, Click),
            (1.8, () => Aim("primer")), (2.0, Click), (4.0, LetGo),
            (4.3, () => Aim("dipstick")), (4.5, Click), (5.3, LetGo),
            (5.6, () => Aim("drainTap")), (5.8, Click), (6.6, Click),
            (7.0, () => Hand("primer", -1)),
            (7.2, () => Hand("primer", 0.0)), (7.4, () => Hand("primer", 0.8)), (7.6, () => Hand("primer", 0.0)), (7.8, () => Hand("primer", 0.8)), (8.0, () => Hand("primer", 0.0)), (8.2, () => Hand("primer", 0.8)),
            (8.4, () => { var f = new CabHands.Frame[2]; _bay.Hands.UpdateXR(f); }),
            (8.6, () => Hand("stopLever", -1)), (8.8, () => Hand("stopLever", 0.6)), (9.0, () => Hand("stopLever", 0.9)), (9.2, () => Hand("stopLever", 0.6)),
            (9.4, () => { var f = new CabHands.Frame[2]; _bay.Hands.UpdateXR(f); }),
        };
        while (_footStep < steps.Length && s >= steps[_footStep].at) steps[_footStep++].act();
        if (s >= _footLog)
        {
            _footLog = Math.Floor(s * 2 + 1) / 2;
            var y = _t.systems;
            GD.Print($"[footcheck] {s:0.0} s: bonnet {_t.bonnet[0]} fuelCap {_t.parts.fuelCap} drain {_t.parts.drain} primed {y.primed:0.000} tank {y.tank:0.00} stopLever {y.stopLever:0.00} | aimed {_bay.Hands.DeskHover?.Id ?? "-"} held {_bay.Hands.DeskHeld?.Id ?? "-"} vr {_bay.Hands.OnControl(1)?.Id ?? "-"}");
        }
    }
}

/// <summary>
/// --toolcheck (stage 5, step 2): her tools and supplies by made-up hands, logged (best with
/// --fault=fuel or --fault=abandoned). A headset hand takes the diesel can off the mat, tips it
/// over her open filler, puts it back; takes the spanner to her bleed screw and opens it; the
/// primer is pumped until fuel comes solid; the screw is shut; the booster goes on at her open
/// locker; the penetrating oil goes on her stop lever, which is worked free. Then on desktop
/// key 4 takes the water can, the eye looks at her radiator's neck and the click is held down.
/// Then she is started.
/// </summary>
public partial class Drive
{
    public bool ToolCheck;
    int _toolStep;
    double _toolLog;
    Vector3 _toolGrip;
    Basis _toolBasis = Basis.Identity;
    bool _toolGripDown, _toolTrig;

    void RunToolCheck(double dt)
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Vector3 Mat(string kind) => _tools.HomeOf(kind) + new Vector3(0, 0.08f, 0);
        var tip = new Basis(Vector3.Right, -1.2f);
        // A hand that puts a thing's spout (Toolkit.SpoutOf, as the toolkit reckons it) at a place.
        void SpoutAt(Vector3 p, Vector3 spout, Basis b) { _toolBasis = b; _toolGrip = p - b * spout; }
        void Take(string kind) { _toolGrip = Mat(kind); _toolBasis = Basis.Identity; _toolGripDown = true; }
        void Release() => _toolGripDown = false;
        void Look(Vector3 at)
        {
            var side = -_body.GlobalBasis.X;
            var eye = at + side * 0.6f + Vector3.Up * 0.45f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        (double at, Action act)[] steps =
        {
            (0.2, () => { Say("bonnetLeft", 1); Say("fuelCap", 1); Say("locker", 1); }),
            (0.5, () => Take("jerry")),
            (0.8, () => SpoutAt(_bay.Place("filler").Value + new Vector3(0, 0.06f, 0), new Vector3(0, 0.33f, -0.11f), tip)),
            (7.0, Release),
            (7.3, () => Take("spanner")),
            (7.6, () => SpoutAt(_bay.Place("bleedScrew").Value, new Vector3(0, 0.05f, -0.12f), Basis.Identity)),
            (7.8, () => _toolTrig = true), (8.0, () => _toolTrig = false),
            (8.1, () => { for (int i = 0; i < 25; i++) Say("prime", 1); }),
            (8.4, () => _toolTrig = true), (8.7, () => _toolTrig = false),
            (8.9, Release),
            (9.0, () => Take("booster")),
            (9.3, () => { _toolGrip = _bay.Find("locker").GrabPoint(); }),
            (9.5, Release),
            (9.8, () => Take("oilcan")),
            (10.1, () => SpoutAt(_bay.Find("stopLever").GrabPoint(), new Vector3(0, 0.2f, -0.07f), Basis.Identity)),
            (10.3, () => _toolTrig = true), (10.5, () => _toolTrig = false),
            (10.7, Release),
            (10.8, () => { for (int i = 0; i < 12; i++) Say("stopWork", 1); }),
            // Desktop: the water can on key 4, poured into the radiator's open neck.
            (11.0, () => { Say("radCap", 1); Input.ParseInputEvent(new InputEventKey { Keycode = Key.Key6, PhysicalKeycode = Key.Key6, Pressed = true }); }),
            (11.3, () => Look(_bay.Place("radiatorCap").Value)),
            (11.5, () => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true })),
            (14.0, () => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false })),
            (14.2, () => Input.ParseInputEvent(new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = true })),
            (14.5, () => { Say("master", 1); Say("stop", 0); Say("starter", 1); }),
            (17.0, () => Say("starter", 0)),
        };
        while (_toolStep < steps.Length && s >= steps[_toolStep].at) steps[_toolStep++].act();
        if (s < 11.0)
        {
            var f = new CabHands.Frame[2];
            f[1] = new CabHands.Frame { Tracked = true, Grip = _toolGrip, RayOrigin = _toolGrip, RayDir = Vector3.Down, GripDown = _toolGripDown, TriggerDown = _toolTrig, Trigger = _toolTrig ? 1 : 0 };
            _tools.UpdateXR(f, new[] { Basis.Identity, _toolBasis }, _t, dt);
        }
        if (s >= _toolLog)
        {
            _toolLog = Math.Floor(s * 2 + 1) / 2;
            var y = _t.systems;
            string Am(string k) => _sim.items[k].place + (_sim.items[k].amount > 0 ? $" {_sim.items[k].amount:0.0}" : "");
            GD.Print($"[toolcheck] {s:0.0} s: tank {y.tank:0.0} bleed {y.bleedOpen} primed {y.primed:0.00} boost {y.boost} stopOiled {y.stopOiled} stopSeized {y.stopSeized} coolant {y.coolant:0.00} running {_t.engine.running} rpm {_t.engine.rpm:0} | jerry {Am("jerry")} water {Am("water")} spanner {Am("spanner")} booster {Am("booster")} hand {_tools.Held(1) ?? "-"} pouring {_tools.Pouring:0.0}");
        }
    }
}

/// <summary>
/// --partcheck (stage 5, step 3): her parts off and on by made-up hands, logged. A headset hand
/// takes the spanner to her starter's two bolts (trigger held on each), puts it back; an empty hand
/// takes the starter off, lays it on the ground, picks it up, offers it up (on, loose), and the
/// spanner puts its bolts back. Then on desktop: key 2 the spanner, the click held on each of the
/// bonnet top's four bolts, Q; a click takes the bonnet top off and Q sets it down; the same for
/// the radiator, which is then set down on the ground.
/// </summary>
public partial class Drive
{
    public bool PartCheck;
    int _partStep;
    double _partLog;
    Vector3 _partGrip;
    bool _partGripDown, _partTrig;

    void RunPartCheck(double dt)
    {
        double s = _sim.time;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        var ph = _partHands;
        void Key(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
        void Click(bool down) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down });
        void Look(Vector3 at)
        {
            var side = -_body.GlobalBasis.X;
            var eye = at + side * 0.6f + Vector3.Up * 0.45f;
            var d = (at - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        // (The spanner's jaws: Toolkit.SpoutOf's default.)
        var jaws = new Vector3(0, 0.05f, -0.12f);
        string lying = null;
        var steps = new List<(double at, Action act)>
        {
            (0.2, () => Say("bonnetLeft", 1)),
            (0.5, () => { _partGrip = _tools.HomeOf("spanner") + new Vector3(0, 0.08f, 0); _partGripDown = true; }),
            (0.8, () => _partGrip = ph.BoltWorld("starter", 0) - jaws),
            (0.9, () => _partTrig = true), (2.8, () => _partTrig = false),
            (3.0, () => _partGrip = ph.BoltWorld("starter", 1) - jaws),
            (3.1, () => _partTrig = true), (5.0, () => _partTrig = false),
            (5.2, () => _partGripDown = false),
            (5.5, () => { _partGrip = ph.GripWorld("starter"); }),
            (5.6, () => _partGripDown = true),
            (6.0, () => _partGrip += -_body.GlobalBasis.X * 0.9f),
            (6.3, () => _partGripDown = false),
            (7.0, () => { foreach (var o in _sim.parts.Values) lying = o.id; _partGrip = ph.LyingWorld(lying); }),
            (7.1, () => _partGripDown = true),
            (7.4, () => _partGrip = ph.GripWorld("starter") + new Vector3(0.05f, 0.02f, 0)),
            (7.6, () => _partGripDown = false),
            (8.0, () => { _partGrip = _tools.HomeOf("spanner") + new Vector3(0, 0.08f, 0); _partGripDown = true; }),
            (8.2, () => _partGrip = ph.BoltWorld("starter", 0) - jaws),
            (8.3, () => _partTrig = true), (10.2, () => _partTrig = false),
            (10.4, () => _partGrip = ph.BoltWorld("starter", 1) - jaws),
            (10.5, () => _partTrig = true), (12.4, () => _partTrig = false),
            (12.6, () => _partGripDown = false),
            // Desktop: the bonnet top, then the radiator.
            (13.0, () => { Key(Godot.Key.Key2, true); Key(Godot.Key.Key2, false); }),
        };
        double at = 13.2;
        void Bolts(string place, int n)
        {
            for (int i = 0; i < n; i++)
            {
                int k = i;
                steps.Add((at, () => Look(ph.BoltWorld(place, k))));
                steps.Add((at + 0.1, () => Click(true)));
                steps.Add((at + 2.0, () => Click(false)));
                at += 2.2;
            }
        }
        Bolts("bonnetTop", 4);
        steps.Add((at, () => { Key(Godot.Key.Q, true); Key(Godot.Key.Q, false); }));
        steps.Add((at + 0.2, () => Look(ph.GripWorld("bonnetTop"))));
        steps.Add((at + 0.4, () => { Click(true); Click(false); }));
        steps.Add((at + 0.7, () => { Look(_body.GlobalTransform * new Vector3(-2.2f, 0.6f, -0.8f)); }));
        steps.Add((at + 0.9, () => { Key(Godot.Key.Q, true); Key(Godot.Key.Q, false); }));
        at += 1.2;
        steps.Add((at, () => { Key(Godot.Key.Key2, true); Key(Godot.Key.Key2, false); }));
        at += 0.2;
        Bolts("radiator", 4);
        steps.Add((at, () => { Key(Godot.Key.Q, true); Key(Godot.Key.Q, false); }));
        steps.Add((at + 0.2, () => Look(ph.GripWorld("radiator"))));
        steps.Add((at + 0.4, () => { Click(true); Click(false); }));
        steps.Add((at + 0.7, () => Look(_body.GlobalTransform * new Vector3(-1.2f, -0.6f, -3.4f))));
        steps.Add((at + 0.9, () => { Click(true); Click(false); }));
        PartCheckEnd = at + 1.5;
        // (For pictures: her engine bay from in front and above her left wing, before and after.)
        void View()
        {
            var eye = _body.GlobalTransform * new Vector3(-1.3f, 1.75f, -3.7f);
            var d = (_body.GlobalTransform * new Vector3(0, 0.45f, -1.9f) - eye).Normalized();
            _p.Look(new Vector3(eye.X, eye.Y - _c.HeightAt(eye.X, eye.Z), eye.Z), MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        steps.Insert(1, (0.3, View));
        steps.Add((PartCheckEnd, View));
        while (_partStep < steps.Count && s >= steps[_partStep].at) steps[_partStep++].act();
        if (s < 13.0)
        {
            var f = new CabHands.Frame[2];
            f[1] = new CabHands.Frame { Tracked = true, Grip = _partGrip, RayOrigin = _partGrip, RayDir = Vector3.Down, GripDown = _partGripDown, TriggerDown = _partTrig, Trigger = _partTrig ? 1 : 0 };
            var mine = _tools.UpdateXR(f, new[] { Basis.Identity, Basis.Identity }, _t, dt);
            if (!mine[1]) ph.UpdateXR(f, new[] { Basis.Identity, Basis.Identity }, _t);
        }
        if (s >= _partLog)
        {
            _partLog = Math.Floor(s * 2 + 1) / 2;
            string un = string.Join(" ", _t.unbolted.Select(kv => $"{kv.Key}={kv.Value}"));
            string loose = string.Join(" ", _sim.parts.Values.Select(o => $"{o.id}:{o.where}{(o.where == "lying" ? $"@{o.at[0]:0.0},{o.at[1]:0.0}" : "")}"));
            GD.Print($"[partcheck] {s:0.0} s: gone [{string.Join(",", _t.gone)}] unbolted [{un}] loose [{loose}] coolant {_t.systems.coolant:0.00} hand {_tools.Held(1) ?? "-"}{(ph.Holding ? " +part" : "")}");
        }
    }

    public double PartCheckEnd = 1e9;
}
