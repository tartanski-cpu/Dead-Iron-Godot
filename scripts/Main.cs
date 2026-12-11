using System;
using Godot;

namespace DeadIron;

/// <summary>
/// A square of the Rubicon with its trees and a row of merged Rangers along the trail (stage 1,
/// "prove the Quest"), and at the start one Ranger to drive on the web game's own vehicle model
/// (stage 2: scripts/Drive.cs), with a frame readout and a bench drive. The scene is built from data (data/stage1.json and the exported place); nothing
/// in it is placed by hand in the editor.
///
/// Command line (after --): --bench runs the drive at once and quits with its result;
/// --shot=path.png saves a picture after a few frames and quits (for checks without a screen);
/// --view=x,y,z,yaw,pitch puts the desktop camera there first (scripts/capture.sh);
/// --autodrive drives the truck along the trail by itself, --handcheck works her cab's controls with
/// made-up headset hands (scripts/Drive.cs RunHandCheck), --deskcheck with made-up mouse clicks and drags, --chase views her from behind (--chase=side: from above her right rear quarter, for her ruts),
/// --shot-at=s takes the picture once her model has run s seconds.
/// </summary>
public partial class Main : Node3D
{
    Settings _s;
    Chunk _c;
    Terrain _terrain;
    Player _player;
    Hud _hud;
    Bench _bench;
    Drive _drive;
    string _shot;
    /// <summary>--view=x,y,z,yawDeg,pitchDeg: a desktop camera put there for a picture (y is above the ground).</summary>
    float[] _view;
    bool _benchThenQuit, _autodrive, _chase, _handcheck, _deskcheck, _side;
    /// <summary>--seatlook=yawDeg,pitchDeg: where the desktop looks from the seat, for pictures.</summary>
    float[] _seatLook;
    /// <summary>--shot-at=seconds: the picture taken once the truck's model has run this long (with --autodrive).</summary>
    double _shotAt = -1;
    int _frame;
    bool _front;
    double _autoSpeed = 2.2;
    /// <summary>--startat=m: the truck (and you) start this far along the trail (to try the test water at once).</summary>
    float _startAt = -1;
    /// <summary>--watercheck: the model's water against the web game's own answers at the same points, then quit.</summary>
    bool _waterCheck;
    /// <summary>--frames=dir,from,to: a picture every frame while the model's time is between from and to (s), then quit (for clips; the model steps at most 0.1 s a frame, so a slow machine makes them 10 a second of her time).</summary>
    string _framesDir;
    double _framesFrom, _framesTo;
    int _framesSaved;

    public override void _Ready()
    {
        _s = Settings.Load("res://data/stage1.json");
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a == "--bench") _benchThenQuit = true;
            if (a.StartsWith("--shot=")) _shot = a.Substring(7);
            if (a == "--autodrive") _autodrive = true;
            if (a == "--handcheck") _handcheck = true;
            if (a == "--deskcheck") _deskcheck = true;
            if (a.StartsWith("--seatlook=")) _seatLook = Array.ConvertAll(a.Substring(11).Split(','), float.Parse);
            if (a == "--chase") _chase = true;
            if (a == "--chase=side") { _chase = true; _side = true; }
            if (a == "--chase=front") { _chase = true; _front = true; }
            if (a.StartsWith("--autospeed=")) _autoSpeed = double.Parse(a.Substring(12), System.Globalization.CultureInfo.InvariantCulture);
            if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a.Substring(10), System.Globalization.CultureInfo.InvariantCulture);
            if (a.StartsWith("--startat=")) _startAt = float.Parse(a.Substring(10), System.Globalization.CultureInfo.InvariantCulture);
            if (a == "--watercheck") _waterCheck = true;
            if (a.StartsWith("--frames=")) { var f = a.Substring(9).Split(','); _framesDir = f[0]; _framesFrom = double.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture); _framesTo = double.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture); }
            if (a.StartsWith("--view=")) _view = Array.ConvertAll(a.Substring(7).Split(','), float.Parse);
        }

        bool xr = StartXr();
        _c = Chunk.Load(_s.S("place"));
        // The ground that gives (data/deform.json): its test bogs go on before anything reads the ground.
        var deform = DeformPatch.LoadJson();
        var bogs = DeformPatch.LayWallows(_c, deform.GetProperty("wallows"));
        // The test water (data/water.json pools): its beds cut before anything reads the ground.
        var pools = Water.LayPools(_c);
        if (_startAt >= 0) StartAlong(_startAt);

        Sky(xr);
        _terrain = new Terrain { Name = "Terrain" };
        AddChild(_terrain);
        _terrain.Build(_c, _s);
        var trees = new Node3D { Name = "Trees" };
        AddChild(trees);
        Trees.Build(trees, _c, _s);
        Drive.LoadData();
        var model = GD.Load<PackedScene>(_s.S("truckModel"));
        var parked = PlaceTrucks(model);

        _player = new Player { Name = "Player" };
        AddChild(_player);
        // Stand a few metres behind the first truck, looking at her.
        var fwd = new Vector3(-MathF.Sin(_c.StartYaw), 0, -MathF.Cos(_c.StartYaw));
        _player.Setup(_c, xr, _c.Start - fwd * 9 + new Vector3(fwd.Z, 0, -fwd.X) * 2.5f, _c.StartYaw);

        if (_view != null && !xr) _player.Look(new Vector3(_view[0], _view[1], _view[2]), Mathf.DegToRad(_view[3]), Mathf.DegToRad(_view[4]));

        _hud = new Hud { Name = "Hud", Refresh = xr ? _s.F("refreshRate", 72) : (float)DisplayServer.ScreenGetRefreshRate() };
        if (!(_hud.Refresh > 0)) _hud.Refresh = 60;
        AddChild(_hud);
        _hud.Setup(_player, GetViewport());
        _hud.Footer = xr ? "left stick walk · right stick turn · Y or X: get in the truck · right trigger: 60 s bench drive" : "WASD walk · Shift run · J fly · click: mouse look · F: get in the truck · B: 60 s bench drive · H: hide";
        _drive = new Drive { Name = "Drive", WaterPools = pools };
        AddChild(_drive);
        _drive.Setup(_c, _player, _hud, model, parked, _s, _terrain, deform);
        // The water's surface: the place's rivers and lakes and the test pools, one mesh (scripts/Water.cs).
        var water = new Water { Name = "Water" };
        AddChild(water);
        water.Build(_c, _drive.Ground.Water, _s.S("place"), GetNode<Node3D>("Sun").GlobalBasis.Z);
        if (_waterCheck) { WaterCheck(); GetTree().Quit(); return; }
        _drive.Auto = _autodrive;
        _drive.HandCheck = _handcheck;
        _drive.DeskCheck = _deskcheck;
        if (_seatLook != null) _player.SeatLook(Mathf.DegToRad(_seatLook[0]), Mathf.DegToRad(_seatLook[1]));
        _drive.Chase = _chase;
        _drive.Side = _side;
        _drive.Front = _front;
        _drive.AutoSpeed = _autoSpeed;
        // (Started up the trail: straight through the test ford instead of back to the bogs.)
        _drive.Via = _startAt >= 0 ? pools.FindAll(p => p.r < 10).ConvertAll(p => new Vector3((float)p.x, 0, (float)p.z)) : bogs;
        _bench = new Bench { Name = "Bench" };
        AddChild(_bench);
        _bench.Setup(_player, _hud, _c, _s);
        if (_benchThenQuit) _bench.Start();
    }

    /// <summary>The start moved `along` m up the trail (its route measured from the point nearest the start), facing along it.</summary>
    void StartAlong(float along)
    {
        int k = 0;
        float best = float.MaxValue;
        for (int i = 0; i < _c.Route.Count; i++)
        {
            float d = new Vector2(_c.Route[i].X - _c.Start.X, _c.Route[i].Z - _c.Start.Z).Length();
            if (d < best) { best = d; k = i; }
        }
        float acc = 0;
        while (k < _c.Route.Count - 2)
        {
            float step = new Vector2(_c.Route[k + 1].X - _c.Route[k].X, _c.Route[k + 1].Z - _c.Route[k].Z).Length();
            if (acc + step >= along) break;
            acc += step;
            k++;
        }
        var a = _c.Route[k];
        var dir = (_c.Route[k + 1] - a);
        dir.Y = 0;
        dir = dir.Normalized();
        var at = a + dir * (along - acc);
        _c.Start = new Vector3(at.X, _c.HeightAt(at.X, at.Z), at.Z);
        _c.StartYaw = MathF.Atan2(-dir.X, -dir.Z);
    }

    /// <summary>
    /// The model's water (sim/Water.cs) asked at the points the web game answered when the place
    /// was exported (data/&lt;place&gt;/water.json "checks"): surface and current to 3 mm (the export rounds its points to a centimetre),
    /// depth to 5 cm (the ground here is the 1 m grid; the web reads its own finer survey in places).
    /// Points within the test pools' reach are left out (their beds are cut here only).
    /// </summary>
    void WaterCheck()
    {
        var map = _drive.Ground.Water;
        using var doc = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsString(_s.S("place") + "/water.json"));
        int n = 0, bad = 0, badDepth = 0;
        double worst = 0, worstDepth = 0;
        foreach (var c in doc.RootElement.GetProperty("checks").EnumerateArray())
        {
            double x = c[0].GetDouble(), z = c[1].GetDouble();
            bool nearPool = false;
            foreach (var p in map.Pools) if (Sim.M.len2(p.x - x, p.z - z) < p.r + 14) nearPool = true;
            if (nearPool) continue;
            n++;
            bool wet = map.At(x, z, out var surf, out var depth, out var cx, out var cz);
            if (c.GetArrayLength() == 2) { if (wet) { bad++; GD.Print($"  dry in the web, wet here at {x}, {z}"); } continue; }
            if (!wet) { bad++; GD.Print($"  wet in the web, dry here at {x}, {z}"); continue; }
            double e = Math.Max(Math.Abs(surf - c[2].GetDouble()), Math.Max(Math.Abs(cx - c[4].GetDouble()), Math.Abs(cz - c[5].GetDouble())));
            worst = Math.Max(worst, e);
            if (e > 0.003) bad++;
            double ed = Math.Abs(depth - c[3].GetDouble());
            worstDepth = Math.Max(worstDepth, ed);
            if (ed > 0.05) badDepth++;
        }
        GD.Print($"watercheck: {n} points, {bad} differ in surface or current (worst {worst * 1000:0.0} mm), {badDepth} in depth by more than 5 cm (worst {worstDepth * 100:0.0} cm) {(bad == 0 ? "PASS" : "FAIL")}");
    }

    /// <summary>The headset if there is one: OpenXR, its refresh rate, the viewport handed to it.</summary>
    bool StartXr()
    {
        var xr = XRServer.FindInterface("OpenXR") as OpenXRInterface;
        if (xr == null || !xr.IsInitialized()) return false;
        var vp = GetViewport();
        vp.UseXR = true;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        vp.Msaa3D = _s.I("msaaQuest", 2) >= 4 ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Msaa2X;
        vp.Scaling3DScale = _s.F("renderScale", 1);
        xr.SessionBegun += () =>
        {
            float want = _s.F("refreshRate", 72);
            foreach (var r in xr.GetAvailableDisplayRefreshRates())
                if (Mathf.IsEqualApprox((float)r.AsDouble(), want)) xr.DisplayRefreshRate = want;
            GD.Print($"XR session: refresh {xr.DisplayRefreshRate} Hz");
        };
        return true;
    }

    void Sky(bool xr)
    {
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.32f, 0.5f, 0.78f),
            SkyHorizonColor = new Color(0.72f, 0.78f, 0.84f),
            GroundHorizonColor = new Color(0.55f, 0.55f, 0.52f),
            GroundBottomColor = new Color(0.3f, 0.3f, 0.28f),
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky, ProcessMode = Godot.Sky.ProcessModeEnum.Quality, RadianceSize = Godot.Sky.RadianceSizeEnum.Size64 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = 0.9f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogLightColor = new Color(0.7f, 0.76f, 0.84f),
            FogDepthBegin = _s.F("fogStart", 900),
            FogDepthEnd = _s.F("fogEnd", 2600),
        };
        AddChild(new WorldEnvironment { Environment = env });
        var sun = new DirectionalLight3D
        {
            Name = "Sun",
            Rotation = new Vector3(Mathf.DegToRad(-50), Mathf.DegToRad(-35), 0),
            LightEnergy = 1.1f,
            ShadowEnabled = xr ? _s.B("questShadows") : _s.B("pcShadows", true),
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = _s.F("shadowRange", 80),
        };
        AddChild(sun);
    }

    /// <summary>
    /// The merged Ranger standing along the trail beside the track, `trucks` less one of her (the
    /// first, at the start, is the one you drive: scripts/Drive.cs). Returns where each stands
    /// (her model's frame: her centre of mass), so the driven one finds them solid.
    /// </summary>
    System.Collections.Generic.List<Transform3D> PlaceTrucks(PackedScene scene)
    {
        var placed = new System.Collections.Generic.List<Transform3D>();
        var src = scene.Instantiate<Node3D>();
        // (Her wheels come in her model on their own, for the driven truck: hung at rest for these.)
        Drive.RestWheels(src, Sim.Data.Pack("ranger").spec);
        ControlData.PlaceAtRest(src, Drive.ControlsData());
        var merged = TruckMerge.Merge(src);
        src.Free();
        // Her model's origin is her body as the web game posed her; stand her lowest point (the
        // tyres) on the ground, a few centimetres in.
        float lift = -merged.Mesh.GetAabb().Position.Y - 0.04f;
        int n = _s.I("trucks", 7);
        float spacing = _s.F("truckSpacing", 45);
        var holder = new Node3D { Name = "Trucks" };
        AddChild(holder);
        float along = 0;
        int ri = 0;
        for (int k = 1; k < n; k++)
        {
            Vector3 at;
            float yaw;
            {
                // Walk the trail `spacing` metres further and stand her 4 m to one side.
                along += spacing;
                float d = 0;
                while (ri < _c.Route.Count - 2 && d < spacing) { d += (_c.Route[ri + 1] - _c.Route[ri]).Length(); ri++; }
                var dir = (_c.Route[Math.Min(ri + 1, _c.Route.Count - 1)] - _c.Route[ri]).Normalized();
                var side = new Vector3(-dir.Z, 0, dir.X) * (k % 2 == 0 ? 4 : -4);
                at = _c.Route[ri] + side;
                yaw = MathF.Atan2(-dir.X, -dir.Z);
            }
            at.Y = _c.HeightAt(at.X, at.Z);
            var t = (MeshInstance3D)merged.Duplicate();
            t.Mesh = merged.Mesh;
            t.Position = at + Vector3.Up * lift;
            t.Rotation = new Vector3(0, yaw, 0);
            t.Name = $"Ranger{k}";
            holder.AddChild(t);
            placed.Add(t.Transform);
        }
        merged.Free();
        return placed;
    }

    public override void _Process(double delta)
    {
        _frame++;
        _terrain.Update(_player.Eye.GlobalPosition);
        if (_shot != null && (_shotAt >= 0 ? _drive.Time >= _shotAt : _frame == 30))
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(_shot);
            GD.Print($"saved {_shot}");
            GetTree().Quit();
        }
        if (_framesDir != null && _drive.Time >= _framesFrom)
        {
            if (_drive.Time > _framesTo) { GD.Print($"saved {_framesSaved} frames"); GetTree().Quit(); return; }
            GetViewport().GetTexture().GetImage().SavePng($"{_framesDir}/f{_framesSaved++:0000}.png");
        }
        if (_benchThenQuit && !_bench.Running && _frame > 10)
        {
            GD.Print(_bench.Result);
            GetTree().Quit();
        }
    }
}
