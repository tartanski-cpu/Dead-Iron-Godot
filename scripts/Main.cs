using System;
using Godot;

namespace DeadIron;

/// <summary>
/// Stage 1, "prove the Quest": a square of the Rubicon with its trees and a row of merged
/// Rangers along the trail, drawn as the full game would draw them, with a frame readout and a
/// bench drive. The scene is built from data (data/stage1.json and the exported place); nothing
/// in it is placed by hand in the editor.
///
/// Command line (after --): --bench runs the drive at once and quits with its result;
/// --shot=path.png saves a picture after a few frames and quits (for checks without a screen);
/// --view=x,y,z,yaw,pitch puts the desktop camera there first (scripts/capture.sh).
/// </summary>
public partial class Main : Node3D
{
    Settings _s;
    Chunk _c;
    Terrain _terrain;
    Player _player;
    Hud _hud;
    Bench _bench;
    string _shot;
    /// <summary>--view=x,y,z,yawDeg,pitchDeg: a desktop camera put there for a picture (y is above the ground).</summary>
    float[] _view;
    bool _benchThenQuit;
    int _frame;

    public override void _Ready()
    {
        _s = Settings.Load("res://data/stage1.json");
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a == "--bench") _benchThenQuit = true;
            if (a.StartsWith("--shot=")) _shot = a.Substring(7);
            if (a.StartsWith("--view=")) _view = Array.ConvertAll(a.Substring(7).Split(','), float.Parse);
        }

        bool xr = StartXr();
        _c = Chunk.Load(_s.S("place"));

        Sky(xr);
        _terrain = new Terrain { Name = "Terrain" };
        AddChild(_terrain);
        _terrain.Build(_c, _s);
        var trees = new Node3D { Name = "Trees" };
        AddChild(trees);
        Trees.Build(trees, _c, _s);
        PlaceTrucks();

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
        _hud.Footer = xr ? "left stick walk · right stick turn · right trigger: 60 s bench drive" : "WASD walk · Shift run · F fly · click: mouse look · B: 60 s bench drive · H: hide";
        _bench = new Bench { Name = "Bench" };
        AddChild(_bench);
        _bench.Setup(_player, _hud, _c, _s);
        if (_benchThenQuit) _bench.Start();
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

    /// <summary>The merged Ranger, `trucks` of her, along the trail from the start, beside the track.</summary>
    void PlaceTrucks()
    {
        var scene = GD.Load<PackedScene>(_s.S("truckModel"));
        var src = scene.Instantiate<Node3D>();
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
        for (int k = 0; k < n; k++)
        {
            Vector3 at;
            float yaw;
            if (k == 0) { at = _c.Start; yaw = _c.StartYaw; }
            else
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
        }
        merged.Free();
    }

    public override void _Process(double delta)
    {
        _frame++;
        _terrain.Update(_player.Eye.GlobalPosition);
        if (_shot != null && _frame == 30)
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(_shot);
            GD.Print($"saved {_shot}");
            GetTree().Quit();
        }
        if (_benchThenQuit && !_bench.Running && _frame > 10)
        {
            GD.Print(_bench.Result);
            GetTree().Quit();
        }
    }
}
