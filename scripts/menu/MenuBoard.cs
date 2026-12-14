using Godot;

namespace DeadIron;

/// <summary>
/// The start menu in the headset: the same pages (MenuUi) drawn into a picture on a board
/// standing in front of you, 1.6 m by 0.9 m. Each hand points with a pale beam; where a beam
/// meets the board is the mouse, and the trigger is its button. B (or Y) goes back, a stick
/// moves up, down and across as the arrow keys do, a grip changes the settings' tab.
/// The beams are worked by `Aim`, so a check without a headset can point them too (--menucheck).
/// </summary>
public partial class MenuBoard : Node3D
{
    public const float W = 1.6f, Hm = 0.9f;
    public SubViewport Vp;
    public MenuUi Ui;
    /// <summary>The two hands' aim poses (null without a headset).</summary>
    public XRController3D[] Hands;
    /// <summary>Drawn over everything (the in-game menu in a cab: her dash and screen are nearer than the board).</summary>
    public bool OnTop;

    readonly MeshInstance3D[] _beam = new MeshInstance3D[2];
    readonly MeshInstance3D[] _dot = new MeshInstance3D[2];
    readonly bool[] _trig = new bool[2], _cancel = new bool[2], _grip = new bool[2];
    int _active = 1;
    Vector2 _mouse = new(-1, -1);
    bool _mouseDown;
    float _repeat;
    Vector2I _stickDir;

    public void Build(Godot.Control ui)
    {
        Ui = ui as MenuUi;
        Vp = new SubViewport
        {
            Size = new Vector2I(1600, 900),
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            GuiEmbedSubwindows = true,
        };
        AddChild(Vp);
        ui.Size = new Vector2(1600, 900);
        Vp.AddChild(ui);
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoTexture = Vp.GetTexture(),
            // Cut out, not blended: the board is solid (cheaper on the Quest), only its rounded corners left out.
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = 0.5f,
            DisableFog = true,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
            NoDepthTest = OnTop,
            RenderPriority = OnTop ? 1 : 0,
        };
        AddChild(new MeshInstance3D { Name = "Board", Mesh = new QuadMesh { Size = new Vector2(W, Hm) }, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        var beamMat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.65f, 0.83f, 1f, 0.75f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DisableFog = true, NoDepthTest = OnTop, RenderPriority = OnTop ? 2 : 0 };
        var dotMat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.8f, 0.92f, 1f), DisableFog = true, NoDepthTest = true, RenderPriority = 2 };
        for (int h = 0; h < 2; h++)
        {
            _beam[h] = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.003f, 0.003f, 1) }, MaterialOverride = beamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            _dot[h] = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.007f, Height = 0.014f, RadialSegments = 8, Rings = 4 }, MaterialOverride = dotMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            AddChild(_beam[h]);
            AddChild(_dot[h]);
        }
    }

    public override void _Process(double delta)
    {
        if (Hands == null) return;
        for (int h = 0; h < 2; h++)
        {
            var c = Hands[h];
            if (c == null || !c.GetHasTrackingData()) { _beam[h].Visible = _dot[h].Visible = false; continue; }
            float t = (float)c.GetFloat("trigger");
            bool trig = _trig[h] ? t > 0.35f : t > 0.6f;
            Aim(h, c.GlobalPosition, -c.GlobalBasis.Z, trig);

            bool back = c.IsButtonPressed("by_button");
            if (back && !_cancel[h]) Action("ui_cancel");
            _cancel[h] = back;
            bool grip = c.IsButtonPressed("grip_click") || c.GetFloat("grip") > 0.8f;
            if (grip && !_grip[h]) Ui?.NextTab(h == 0 ? -1 : 1);
            _grip[h] = grip;
        }
        Sticks((float)delta);
    }

    /// <summary>A stick held over: one step, then steps again after a pause, as a held arrow key does.</summary>
    void Sticks(float dt)
    {
        var v = Vector2.Zero;
        foreach (var c in Hands) if (c != null && c.GetHasTrackingData()) { var s = c.GetVector2("primary"); if (s.LengthSquared() > v.LengthSquared()) v = s; }
        var dir = Vector2I.Zero;
        if (Mathf.Abs(v.Y) > 0.6f && Mathf.Abs(v.Y) >= Mathf.Abs(v.X)) dir.Y = v.Y > 0 ? -1 : 1;
        else if (Mathf.Abs(v.X) > 0.6f) dir.X = v.X > 0 ? 1 : -1;
        if (dir == Vector2I.Zero) { _stickDir = dir; return; }
        if (dir != _stickDir) _repeat = 0.45f;
        else { _repeat -= dt; if (_repeat > 0) return; _repeat = 0.16f; }
        _stickDir = dir;
        Action(dir.Y < 0 ? "ui_up" : dir.Y > 0 ? "ui_down" : dir.X < 0 ? "ui_left" : "ui_right");
    }

    void Action(string name)
    {
        Vp.PushInput(new InputEventAction { Action = name, Pressed = true });
        Vp.PushInput(new InputEventAction { Action = name, Pressed = false });
    }

    /// <summary>The board's picture under a ray from `from` along `dir` (pixels), or null if it misses.</summary>
    public Vector2? Hit(Vector3 from, Vector3 dir, out float dist)
    {
        dist = 0;
        var inv = GlobalTransform.AffineInverse();
        var o = inv * from;
        var d = inv.Basis * dir;
        if (o.Z <= 0 || d.Z >= -1e-4f) return null;
        dist = -o.Z / d.Z;
        var p = o + d * dist;
        if (Mathf.Abs(p.X) > W / 2 || Mathf.Abs(p.Y) > Hm / 2) return null;
        return new Vector2((p.X / W + 0.5f) * 1600, (0.5f - p.Y / Hm) * 900);
    }

    /// <summary>One hand's beam this frame: draws it, moves the board's mouse to where it lands, and presses with the trigger.</summary>
    public void Aim(int h, Vector3 from, Vector3 dir, bool trigger)
    {
        dir = dir.Normalized();
        var hit = Hit(from, dir, out float dist);
        bool pressedNow = trigger && !_trig[h];
        _trig[h] = trigger;
        float len = hit != null ? dist : 0.3f;
        _beam[h].Visible = true;
        // (The box is stretched along its OWN length: Basis.Scaled stretches along the world's axes,
        // which bent the drawn beam off the true ray, so it seemed not to point at what it lit.)
        var b = Basis.LookingAt(dir, Mathf.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        _beam[h].GlobalTransform = new Transform3D(new Basis(b.X, b.Y, b.Z * len), from + dir * len / 2);
        _dot[h].Visible = hit != null;
        if (hit == null) return;
        _dot[h].GlobalPosition = from + dir * (dist - 0.003f);
        if (pressedNow) _active = h;
        if (h != _active && !pressedNow) return;
        var px = hit.Value;
        if ((px - _mouse).LengthSquared() > 0.25f)
        {
            Vp.PushInput(new InputEventMouseMotion { Position = px, GlobalPosition = px, Relative = _mouse.X < 0 ? Vector2.Zero : px - _mouse, ButtonMask = _mouseDown ? MouseButtonMask.Left : 0 });
            _mouse = px;
        }
        if (trigger != _mouseDown)
        {
            _mouseDown = trigger;
            Vp.PushInput(new InputEventMouseButton { Position = px, GlobalPosition = px, ButtonIndex = MouseButton.Left, Pressed = trigger, ButtonMask = trigger ? MouseButtonMask.Left : 0 });
        }
    }

    /// <summary>Where a point of the picture (pixels) is in the world, for the check.</summary>
    public Vector3 WorldOf(Vector2 px) => GlobalTransform * new Vector3((px.X / 1600 - 0.5f) * W, (0.5f - px.Y / 900) * Hm, 0);
}
