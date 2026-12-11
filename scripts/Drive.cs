using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Stage 2: one Ranger you can get into and drive, on the web game's own vehicle model (sim/,
/// a plain C# library checked against the web game's golden traces). The model steps at its own
/// fixed 60 Hz; she is drawn between its last two steps, so she moves smoothly at 72 or 90 Hz.
///
/// Her body is one merged mesh; each wheel is its own, hung, steered and turned as the model
/// says. The other Rangers along the trail stand still, as solid posts to her.
///
/// Desktop: F gets in (by her) and out; in the seat W accelerator, S brake, A / D steer, E starter
/// (hold), I master switch, Space handbrake, Shift / C gear up / down, R range, T four-wheel drive,
/// K diff lock, O stop knob. Headset: Y in and out; right trigger accelerator, left trigger brake,
/// left stick steers, X starter (hold, master on with it), A / B gear up / down, left grip
/// handbrake, right stick click low range and 4WD, left stick click diff lock.
/// </summary>
public partial class Drive : Node3D
{
    const string ID = "truck-1", ME = "me";
    const double DT = 1.0 / 60;

    Simulation _sim;
    TruckState _t;
    VehicleSpec _T;
    Kit _kit;
    Player _p;
    Hud _hud;
    Node3D _body;
    readonly List<Node3D> _holders = new();
    readonly List<Node3D> _tyres = new();
    readonly List<double> _spin = new();
    double _acc;
    readonly double[] _prevPos = new double[3], _prevQuat = new double[4];
    readonly List<Intent> _due = new();
    readonly Stopwatch _clock = new();
    double _simMs;
    double _steer;
    bool _seated;
    string _said = "", _footer;
    /// <summary>The view from behind her (desktop V), in place of the driver's eyes.</summary>
    public bool Chase;
    /// <summary>Driven by itself along the trail (--autodrive: for pictures and a check without hands).</summary>
    public bool Auto;
    /// <summary>The view from behind and beside her, low, looking back along her wheels (--chase=side: for her ruts).</summary>
    public bool Side;
    DeformPatch _patch;
    /// <summary>Places the hands-off drive goes through on its way (the test bogs beside the trail), in order.</summary>
    public List<Vector3> Via = new();
    int _viaAt;
    Chunk _c;
    int _routeAt;
    public double Time => _sim?.time ?? 0;

    /// <summary>The model's numbers and the Ranger's pack, from res://data/sim (once, before anything asks for them).</summary>
    public static void LoadData() => Data.Load("res://data/sim", path => Godot.FileAccess.GetFileAsString(path), new[] { "ranger" });

    /// <summary>The model's ground from the place's near square: heights, softness, surfaces, trees.</summary>
    public static GridGround LoadGround(Chunk c)
    {
        int n = c.NearN;
        var soft = new byte[n * n];
        var surf = new byte[n * n];
        for (int i = 0; i < n * n; i++) { soft[i] = c.Ground[2 * i]; surf[i] = c.Ground[2 * i + 1]; }
        var g = new GridGround(c.NearH, n, n, c.NearStep, soft, surf, n, n, c.NearStep);
        // Every grown tree is solid and an anchor (the web game's plant-<n>): trunks by size.
        var sc = Data.Config.scenery;
        for (int k = 0; k < c.Trees.Count; k++)
        {
            var t = c.Trees[k];
            if (t[3] < sc.plantAnchorSize) continue;
            g.AddObstacle(new Obstacle { x = t[0], z = t[2], r = sc.plantTrunk * t[3] });
            g.Anchors[$"plant-{k}"] = new Anchor { id = $"plant-{k}", kind = "tree", x = t[0], z = t[2] };
        }
        return g;
    }

    public void Setup(Chunk c, Player p, Hud hud, PackedScene model, IReadOnlyList<Transform3D> parked, Terrain terrain, System.Text.Json.JsonElement deform)
    {
        _p = p;
        _hud = hud;
        _c = c;
        // What the ground remembers of her wheels (data/deform.json "model"): the soil map, or the web game's dig map.
        var ground = LoadGround(c);
        IDig dig = deform.GetProperty("model").GetString() == "dig"
            ? new DigMap()
            : new SoilMap(ground, SoilConfig.FromJson(deform.GetProperty("soil").GetRawText()));
        _sim = new Simulation(ground, dig);
        _patch = new DeformPatch { Name = "Soil" };
        AddChild(_patch);
        _patch.Setup(dig, ground, terrain, c, deform.GetProperty("patch"), terrain.Detail);
        _t = _sim.Add(ID, c.Start.X, c.Start.Z, c.StartYaw, "healthy", "ranger");
        _T = Data.SpecOf(_t);
        _kit = Kit.Of(_T);
        // The trucks standing along the trail are solid to her: three posts along each.
        foreach (var x in parked)
            foreach (var z in _T.body.posts)
            {
                var at = x * new Vector3((float)-_T.com[0], (float)(1 - _T.com[1]), (float)(z - _T.com[2]));
                _sim.ground.AddObstacle(new Obstacle { x = at.X, z = at.Z, r = _T.body.postRadius });
            }
        Array.Copy(_t.pos, _prevPos, 3);
        Array.Copy(_t.quat, _prevQuat, 4);
        BuildView(model);
    }

    /// <summary>Her wheels' places at rest in her model's frame (her centre of mass): for a parked truck's merge.</summary>
    public static void RestWheels(Node3D src, VehicleSpec T)
    {
        var K = Kit.Of(T);
        foreach (var n in src.FindChildren("wheel*", "", true, false))
        {
            if (n is not Node3D w || !int.TryParse(w.Name.ToString().Substring(5).Split('_')[0], out int i) || i >= K.MOUNTS.Count) continue;
            var m = K.MOUNTS[i].p;
            w.Position = new Vector3((float)m.x, (float)(m.y - Kit.RestLength(T, K.MOUNTS[i].front)), (float)m.z);
            w.Rotation = new Vector3(0, i % 2 == 0 ? Mathf.Pi : 0, 0);
        }
    }

    static int WheelIndex(Node n)
    {
        var name = n.Name.ToString();
        if (!name.StartsWith("wheel")) return -1;
        return int.TryParse(name.Substring(5).Split('_')[0], out int i) ? i : -1;
    }

    void BuildView(PackedScene model)
    {
        var src = model.Instantiate<Node3D>();
        _body = new Node3D { Name = "Ranger" };
        AddChild(_body);
        var body = TruckMerge.Merge(src, n => WheelIndex(n) < 0);
        body.Name = "Body";
        _body.AddChild(body);
        // One wheel's shape (all four are alike), drawn at each corner.
        var wheel = TruckMerge.Merge(src, n => WheelIndex(n) == 0);
        src.Free();
        for (int i = 0; i < _t.wheels.Count; i++)
        {
            var holder = new Node3D { Name = $"Wheel{i}" };
            var tyre = new MeshInstance3D { Mesh = wheel.Mesh, Name = "Tyre" };
            holder.AddChild(tyre);
            _body.AddChild(holder);
            _holders.Add(holder);
            _tyres.Add(tyre);
            _spin.Add(0);
        }
        wheel.Free();
        Draw(1, 0);
    }

    // ---- controls ----

    void Say(string control, double value, double[] args = null)
    {
        _due.Add(new Intent { playerId = ME, targetId = ID, control = control, value = value, args = args });
        if (control != "steer" && control != "throttle" && control != "brake") GD.Print($"[drive] {control} {value:0.##}");
    }

    Vector3 W(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>Where her driver's door is (world), to get in by.</summary>
    Vector3 DoorAt() => W(Vehicle.DesignToWorld(_t, new[] { -1.4, 0, _T.driverEye[2] }));

    bool NearDoor()
    {
        var head = _p.Eye.GlobalPosition;
        var d = DoorAt();
        return new Vector2(head.X - d.X, head.Z - d.Z).Length() < 3.0f;
    }

    void Board()
    {
        if (_seated) return;
        _seated = true;
        Say("board", 1);
    }

    void Leave()
    {
        if (!_seated) return;
        _seated = false;
        Say("leave", 1);
        var at = W(Vehicle.DesignToWorld(_t, new[] { -2.0, 0, _T.driverEye[2] }));
        var f = W(Vehicle.DesignToWorld(_t, new[] { 0.0, 0, -1 })) - W(Vehicle.DesignToWorld(_t, new[] { 0.0, 0, 0 }));
        _p.StandAt(at, MathF.Atan2(-f.X, -f.Z));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_p.Xr || e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (k.Keycode == Key.F) { if (_seated) Leave(); else if (NearDoor()) Board(); return; }
        if (!_seated) return;
        switch (k.Keycode)
        {
            case Key.I: Say("master", _t.master ? 0 : 1); break;
            case Key.Space: Say("handbrake", _t.handbrake ? 0 : 1); break;
            case Key.Shift: Say("gear", _t.gear + 1); break;
            case Key.C: Say("gear", _t.gear - 1); break;
            case Key.R: Say("range", _t.range == 1 ? 0 : 1); break;
            case Key.T: Say("fourWD", _t.fourWD ? 0 : 1); break;
            case Key.K: Say("diffLock", _t.diffLock ? 0 : 1); break;
            case Key.O: Say("stop", _t.stop ? 0 : 1); break;
            case Key.V: Chase = !Chase; break;
        }
    }

    readonly Dictionary<string, bool> _was = new();

    /// <summary>A headset button pressed this frame (not held from before).</summary>
    bool Pressed(XRController3D c, string button)
    {
        string key = c.Name + button;
        bool down = c.IsButtonPressed(button);
        bool was = _was.TryGetValue(key, out var w) && w;
        _was[key] = down;
        return down && !was;
    }

    void Controls(double dt)
    {
        double throttle = 0, brake = 0, steerWant = 0;
        bool starter = false;
        if (Auto) { AutoDrive(); return; }
        if (_p.Xr)
        {
            if (Pressed(_p.Left, "by_button")) { if (_seated) Leave(); else if (NearDoor()) Board(); }
            if (!_seated) return;
            throttle = _p.Right.GetFloat("trigger");
            brake = _p.Left.GetFloat("trigger");
            steerWant = _p.Left.GetVector2("primary").X;
            starter = _p.Left.IsButtonPressed("ax_button");
            if (starter && !_t.master) Say("master", 1);
            if (Pressed(_p.Right, "ax_button")) Say("gear", _t.gear + 1);
            if (Pressed(_p.Right, "by_button")) Say("gear", _t.gear - 1);
            if (Pressed(_p.Left, "grip_click")) Say("handbrake", _t.handbrake ? 0 : 1);
            if (Pressed(_p.Right, "primary_click")) { bool low = _t.range == 1; Say("range", low ? 0 : 1); Say("fourWD", low ? 1 : 0); }
            if (Pressed(_p.Left, "primary_click")) Say("diffLock", _t.diffLock ? 0 : 1);
            _steer = steerWant;
            Feel(dt);
            LogButtons();
        }
        else
        {
            if (!_seated) return;
            throttle = Input.IsKeyPressed(Key.W) ? 1 : 0;
            brake = Input.IsKeyPressed(Key.S) ? 1 : 0;
            starter = Input.IsKeyPressed(Key.E);
            steerWant = (Input.IsKeyPressed(Key.D) ? 1 : 0) - (Input.IsKeyPressed(Key.A) ? 1 : 0);
            // Keys steer at a hand's pace, and let go the wheel comes back.
            double rate = steerWant == 0 ? 2.5 : 1.4;
            _steer += Math.Clamp(steerWant - _steer, -rate * dt, rate * dt);
        }
        if (throttle != _t.throttle) Say("throttle", throttle);
        if (brake != _t.brake) Say("brake", brake);
        if (Math.Abs(_steer - _t.steer) > 0.002) Say("steer", _steer);
        if (starter != _t.starter) Say("starter", starter ? 1 : 0);
    }

    /// <summary>
    /// Hands off: in, master on, started, low range and four-wheel drive, second, and along the
    /// trail at a walking throttle, steering for a point on it 10 m ahead.
    /// </summary>
    void AutoDrive()
    {
        double s = _sim.time;
        if (!_seated) { Board(); Say("master", 1); Say("starter", 1); return; }
        if (s > 2.5 && _t.starter) Say("starter", 0);
        if (s < 4) return;
        if (_t.range == 1) { Say("range", 0); Say("fourWD", 1); Say("handbrake", 0); Say("gear", 2); }
        var pos = W(_t.pos);
        float best = float.MaxValue;
        for (int i = Math.Max(0, _routeAt - 5); i < Math.Min(_c.Route.Count, _routeAt + 40); i++)
        {
            float d = new Vector2(_c.Route[i].X - pos.X, _c.Route[i].Z - pos.Z).Length();
            if (d < best) { best = d; _routeAt = i; }
        }
        int k = _routeAt;
        while (k < _c.Route.Count - 1 && new Vector2(_c.Route[k].X - pos.X, _c.Route[k].Z - pos.Z).Length() < 10) k++;
        var to = _c.Route[k] - pos;
        // Off the trail through the next test bog, then back onto it.
        if (_viaAt < Via.Count)
        {
            var v = Via[_viaAt] - pos;
            if (new Vector2(v.X, v.Z).Length() < 4) _viaAt++;
            else to = v;
        }
        var f = _body.GlobalBasis.Z * -1;
        double ang = Math.Atan2(f.X * to.Z - f.Z * to.X, f.X * to.X + f.Z * to.Z);
        double steer = Math.Clamp(ang * 1.6, -1, 1);
        if (Math.Abs(steer - _t.steer) > 0.01) Say("steer", steer);
        double throttle = Math.Abs(_t.speed) < 2.2 ? 0.6 : 0.25;
        if (Math.Abs(throttle - _t.throttle) > 0.01) Say("throttle", throttle);
    }

    double _buzz;
    string _buttons = "";

    /// <summary>
    /// Her engine felt through the hands while there is no sound yet (stage 3): the starter
    /// cranking as a strong rattle in the left hand, her running as a light hum in both, stronger
    /// with revs.
    /// </summary>
    void Feel(double dt)
    {
        _buzz -= dt;
        if (_buzz > 0) return;
        _buzz = 0.1;
        var e = _t.engine;
        if (e.cranking) _p.Left.TriggerHapticPulse("haptic", 60, 0.6, 0.12, 0);
        else if (e.running)
        {
            double amp = 0.08 + 0.25 * Math.Clamp(e.rpm / _T.engine.maxRpm, 0, 1);
            _p.Left.TriggerHapticPulse("haptic", e.rpm / 60 * _T.engine.cylinders / 2, amp, 0.12, 0);
            _p.Right.TriggerHapticPulse("haptic", e.rpm / 60 * _T.engine.cylinders / 2, amp, 0.12, 0);
        }
    }

    /// <summary>Every change of the headset's buttons in the seat, with what the truck did, to the log (adb logcat -s godot): for finding what a press did.</summary>
    void LogButtons()
    {
        string b = "";
        foreach (var (c, side) in new[] { (_p.Left, "L"), (_p.Right, "R") })
            foreach (var name in new[] { "ax_button", "by_button", "grip_click", "primary_click", "menu_button" })
                if (c.IsButtonPressed(name)) b += $"{side}.{name} ";
        if (b == _buttons) return;
        _buttons = b;
        GD.Print($"[drive] buttons: {(b.Length > 0 ? b : "none")}| master {_t.master} starter {_t.starter} engine {(_t.engine.running ? "running" : _t.engine.cranking ? "cranking" : "stopped")} {_t.engine.rpm:0} rpm gear {_t.gear} volts {_t.systems.volts:0.0}");
    }

    // ---- the model and her drawing ----

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        Controls(delta);
        _acc += Math.Min(delta, 0.1);
        _clock.Restart();
        int ticks = 0;
        while (_acc >= DT && ticks < 6)
        {
            Array.Copy(_t.pos, _prevPos, 3);
            Array.Copy(_t.quat, _prevQuat, 4);
            _sim.Step(_due, DT);
            _due.Clear();
            _acc -= DT;
            ticks++;
        }
        if (ticks > 0) _simMs = _simMs * 0.9 + _clock.Elapsed.TotalMilliseconds / ticks * 0.1;
        Draw(_acc / DT, delta);
        _patch.Follow(_body.GlobalPosition, delta);
        // Dust off her tyres, by the ground each is on (drawing only).
        var vel = W(_t.vel);
        for (int i = 0; i < _holders.Count; i++)
        {
            var w = _t.wheels[i];
            if (!w.contact) continue;
            var at = _holders[i].GlobalPosition - _body.GlobalBasis.Y * (float)_kit.R;
            _patch.Wheel(at, vel, (float)Math.Abs(w.omega * _kit.R - _t.speed), (float)delta);
        }
        Readout();
    }

    void Draw(double alpha, double dt)
    {
        float a = (float)Math.Clamp(alpha, 0, 1);
        var p0 = W(_prevPos);
        var p1 = W(_t.pos);
        var q0 = new Quaternion((float)_prevQuat[0], (float)_prevQuat[1], (float)_prevQuat[2], (float)_prevQuat[3]);
        var q1 = new Quaternion((float)_t.quat[0], (float)_t.quat[1], (float)_t.quat[2], (float)_t.quat[3]);
        _body.GlobalTransform = new Transform3D(new Basis(q0.Slerp(q1, a).Normalized()), p0.Lerp(p1, a));
        for (int i = 0; i < _holders.Count; i++)
        {
            var w = _t.wheels[i];
            var m = _kit.MOUNTS[i].p;
            bool left = i % 2 == 0;
            _spin[i] += Math.Clamp(w.omega * dt, -1.2, 1.2);
            _holders[i].Position = new Vector3((float)m.x, (float)(m.y - w.length), (float)m.z);
            _holders[i].Rotation = new Vector3(0, (float)(-w.steer + (left ? Math.PI : 0)), 0);
            _tyres[i].Rotation = new Vector3((float)(left ? _spin[i] : -_spin[i]), 0, 0);
        }
        if (_seated && Chase && Side)
        {
            // Above and behind her right side, looking down past her at the ground her wheels leave.
            var fw = -_body.GlobalBasis.Z;
            float yaw = MathF.Atan2(-fw.X, -fw.Z);
            var b = new Basis(Vector3.Up, yaw + 0.22f) * new Basis(Vector3.Right, -0.5f);
            var at = _body.GlobalPosition + new Basis(Vector3.Up, yaw) * new Vector3(3.4f, 7.0f, 10.0f);
            _p.SitAt(new Transform3D(b, at));
        }
        else if (_seated && Chase)
        {
            // Behind and above her, looking at her: turned with her heading only.
            var fw = -_body.GlobalBasis.Z;
            float yaw = MathF.Atan2(-fw.X, -fw.Z);
            var b = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, -0.22f);
            var at = _body.GlobalPosition + new Basis(Vector3.Up, yaw) * new Vector3(0, 2.8f, 9.5f);
            _p.SitAt(new Transform3D(b, at));
        }
        else if (_seated)
        {
            var eye = _body.GlobalTransform * new Vector3((float)(_T.driverEye[0] - _T.com[0]), (float)(_T.driverEye[1] - _T.com[1]), (float)(_T.driverEye[2] - _T.com[2]));
            _p.SitAt(new Transform3D(_body.GlobalBasis, eye));
        }
    }

    string SoilLine()
    {
        string wheels = $" · sunk {_t.wheels[0].sink * 100:0}/{_t.wheels[1].sink * 100:0}/{_t.wheels[2].sink * 100:0}/{_t.wheels[3].sink * 100:0} cm";
        if (_sim.dig is not SoilMap s) return $" · dig map{wheels}";
        return $" · soil: {s.Moved:0.00} m³ moved, {s.Flung:0.00} flung, {s.Size} tiles, picture {_patch.UploadMs:0.0} ms{wheels}";
    }

    void Readout()
    {
        var e = _t.engine;
        string engine = e.running ? $"running {e.rpm:0} rpm" : e.cranking ? $"cranking {e.rpm:0} rpm" : "stopped";
        string gear = _t.gear < 0 ? "R" : _t.gear == 0 ? "N" : _t.gear.ToString();
        string text = $"Ranger: engine {engine} · gear {gear} {(_t.range == 0 ? "low" : "high")}{(_t.fourWD ? " 4WD" : "")}{(_t.diffLock ? " lock" : "")} · {Math.Abs(_t.speed) * 3.6:0} km/h"
            + $"{(_t.handbrake ? " · handbrake" : "")}{(_t.master ? "" : " · master off")}{(_t.stop ? " · stop pulled" : "")}\nmodel {_simMs:0.00} ms a tick" + SoilLine();
        if (!_seated) text += NearDoor() ? (_p.Xr ? " · Y: get in" : " · F: get in") : "";
        else text += _p.Xr ? " · Y out · X start · triggers drive · A/B gears · left grip handbrake" : " · F out · V view · I master · E start · W/S/A/D · Shift/C gears · Space handbrake · R/T/K range, 4WD, lock";
        if (text != _said) { _hud.Extra = text; _said = text; }
        // (The walking help is off while you sit in her.)
        _footer ??= _hud.Footer;
        _hud.Footer = _seated ? "" : _footer;
    }
}
