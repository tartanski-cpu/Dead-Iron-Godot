using System;
using Godot;

namespace DeadIron;

/// <summary>
/// What stands behind the start menu: the last map's ground and trees with one of her trucks at
/// its start, the same pieces the game is made of (Terrain, Trees, the merged Ranger). On a
/// desktop a camera drifts slowly round her (she sits right of the menu); in the headset you
/// stand still a few metres off her (a moving view would be uncomfortable) and the menu board
/// stands between.
/// </summary>
public partial class Backdrop : Node3D
{
    public Vector3 TruckAt;
    public float TruckYaw;
    Camera3D _cam;
    Chunk _c;
    double _t;
    /// <summary>Radians a second the desktop camera goes round her, and how far off and how high it is.</summary>
    const float Orbit = 0.022f, Radius = 10.5f, Height = 2.3f;

    public void Build(Chunk c, Settings s, bool xr)
    {
        _c = c;
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.32f, 0.5f, 0.78f),
            SkyHorizonColor = new Color(0.72f, 0.78f, 0.84f),
            GroundHorizonColor = new Color(0.55f, 0.55f, 0.52f),
            GroundBottomColor = new Color(0.3f, 0.3f, 0.28f),
        };
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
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
                FogDepthBegin = s.F("fogStart", 900),
                FogDepthEnd = s.F("fogEnd", 2600),
            }
        });
        AddChild(new DirectionalLight3D
        {
            Rotation = new Vector3(Mathf.DegToRad(-50), Mathf.DegToRad(-35), 0),
            LightEnergy = 1.1f,
            ShadowEnabled = xr ? s.B("questShadows") : s.B("pcShadows", true),
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = s.F("shadowRange", 80),
        });
        var terrain = new Terrain { Name = "Terrain" };
        AddChild(terrain);
        terrain.Build(c, s);
        var trees = new Node3D { Name = "Trees" };
        AddChild(trees);
        Trees.Build(trees, c, s);

        // One merged truck of the kind you start with standing at the trail's start, as the game's parked ones are made (Main.PlaceTrucks).
        Drive.LoadData();
        SkinLook.Begin(s);
        string kind = s.S("truck", "ranger");
        if (!Drive.Exported(kind)) kind = "ranger";
        var src = GD.Load<PackedScene>(Drive.ModelPath(kind)).Instantiate<Node3D>();
        Drive.RestWheels(src, Sim.Data.Pack(kind).spec);
        ControlData.PlaceAtRest(src, Drive.ControlsData(kind));
        var truck = TruckMerge.Merge(src);
        src.Free();
        float lift = -truck.Mesh.GetAabb().Position.Y - 0.04f;
        TruckAt = c.Start;
        TruckAt.Y = c.HeightAt(TruckAt.X, TruckAt.Z);
        TruckYaw = c.StartYaw;
        truck.Position = TruckAt + Vector3.Up * lift;
        truck.Rotation = new Vector3(0, TruckYaw, 0);
        TruckSkin.Parked(kind)?.Node(truck);
        AddChild(truck);

        if (!xr)
        {
            _cam = new Camera3D { Name = "MenuCamera", Fov = 58, Near = 0.1f, Far = 5000, Current = true };
            AddChild(_cam);
            Aim();
        }
    }

    /// <summary>Desktop: her and the hills softly out of focus behind a page of options, sharp behind the title.</summary>
    public void Blur(bool on)
    {
        if (_cam == null) return;
        _cam.Attributes = on ? new CameraAttributesPractical { DofBlurFarEnabled = true, DofBlurFarDistance = 4, DofBlurFarTransition = 6, DofBlurAmount = 0.12f } : null;
    }

    public override void _Process(double delta)
    {
        if (_cam == null) return;
        _t += delta;
        Aim();
    }

    /// <summary>The desktop camera, a slow turn round her; she sits right of the middle, the menu on the left.</summary>
    void Aim()
    {
        float a = TruckYaw + 2.3f + (float)(_t * Orbit);
        var at = TruckAt + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * Radius;
        at.Y = Mathf.Max(_c.HeightAt(at.X, at.Z), TruckAt.Y) + Height;
        _cam.GlobalPosition = at;
        _cam.LookAt(TruckAt + Vector3.Up * 1.1f, Vector3.Up);
        _cam.RotateObjectLocal(Vector3.Up, 0.36f);
    }
}
