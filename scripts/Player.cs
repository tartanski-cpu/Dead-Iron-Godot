using System;
using Godot;

namespace DeadIron;

/// <summary>
/// You: in the headset an XR origin with a camera and two hands (left stick walks, right stick
/// snap-turns); on a desktop a camera worked with the mouse and WASD (click to capture the
/// mouse, Esc to let it go, Shift to run, J to fly). Both stand on the ground, or sit in a cab
/// (`SitAt`, each frame while seated: the truck's driving is scripts/Drive.cs).
/// </summary>
public partial class Player : Node3D
{
    public bool Xr { get; private set; }
    public Camera3D Eye { get; private set; }
    public XRController3D Left, Right;
    /// <summary>The hands' grip poses (where the hand closes round the controller), for taking hold of things; Left and Right are the aim poses (buttons, pointing).</summary>
    public XRController3D LeftGrip, RightGrip;

    Chunk _c;
    XROrigin3D _origin;
    /// <summary>The hands' frame (XR): the origin's, but in a seat the RIGID seat's, so your hands stay on her while your eyes are steadied.</summary>
    Node3D _handFrame;
    float _yaw, _pitch;
    bool _fly;
    bool _snapReady = true;
    const float WalkSpeed = 1.6f, RunSpeed = 6f, FlySpeed = 25f, EyeHeight = 1.7f, SnapDeg = 30f;

    /// <summary>While the bench drive runs, it moves you, not your sticks.</summary>
    public bool Driven;

    /// <summary>In a seat: the head goes where the cab's eye is, the mouse (or your head) looks round from there.</summary>
    public bool Seated { get; private set; }
    Transform3D _seat, _xrSeat, _rigid;
    float _sYaw, _sPitch;

    /// <summary>Your body and neck steadying your head in the seat (the web game's rideComfort).</summary>
    public readonly RideComfort Ride = new();
    public float RideVrCoupling, RideDesktopCoupling, RideDesktopRigidTime = 0.4f;
    float _deskRigid;

    /// <summary>The ride's numbers (data/stage1.json `ride...`).</summary>
    public void ConfigureRide(Settings s)
    {
        RideVrCoupling = s.F("rideVrCoupling", 0);
        RideDesktopCoupling = s.F("rideDesktopCoupling", 0);
        RideDesktopRigidTime = s.F("rideDesktopRigidTime", 0.4f);
        Ride.LeanDeg = s.F("rideLeanDeg", 3);
        Ride.HeaveM = s.F("rideHeaveM", 0.03f);
        Ride.Tau = s.F("rideTau", 0.12f);
        Ride.JumpM = s.F("rideJumpM", 1);
        Ride.HeaveReference = s.F("rideHeaveReference", 4);
    }

    /// <summary>
    /// Sit with your eyes at `eye` (world; -z forward), this frame. The first call recentres the
    /// headset on it. `steady`: in her cab, where your body steadies your head (`Ride`); not for a
    /// camera outside her.
    /// </summary>
    public void SitAt(Transform3D eye, bool steady = false)
    {
        _rigid = eye;
        if (!Seated) Ride.Reset();
        if (steady)
        {
            float dt = (float)GetProcessDeltaTime();
            // Desktop: rigid while the pointer holds a control, so it holds still under it.
            _deskRigid = Math.Clamp(_deskRigid + (MouseOnControl ? 1 : -1) * dt / RideDesktopRigidTime, 0, 1);
            float coupling = Xr ? RideVrCoupling : RideDesktopCoupling + (1 - RideDesktopCoupling) * _deskRigid;
            var b = Ride.Update(dt, coupling, eye.Basis.Orthonormalized(), eye.Origin.Y, out double up);
            _seat = new Transform3D(b, eye.Origin + Vector3.Up * (float)up);
        }
        else
        {
            Ride.Reset();
            _seat = eye;
        }
        if (!Seated)
        {
            Seated = true;
            if (!_seatLook) { _sYaw = 0; _sPitch = -0.12f; }
            if (Xr)
            {
                // Your head (in the play space) put on the cab's eye, turned so you face her front.
                var head = Eye.Transform;
                var f = -head.Basis.Z;
                float headYaw = MathF.Atan2(-f.X, -f.Z);
                var turn = new Basis(Vector3.Up, -headYaw);
                _xrSeat = new Transform3D(turn, turn * -head.Origin);
            }
        }
        ApplySeat();
    }

    /// <summary>Where a hand closes (world): its grip pose, or its aim pose where the runtime gives no grip.</summary>
    public Vector3 GripAt(int hand)
    {
        var g = hand == 0 ? LeftGrip : RightGrip;
        var a = hand == 0 ? Left : Right;
        // (The OpenXR action is grip_pose; which name the tracker gives it is asked once it is there.)
        if (g.Pose == "grip" && XRServer.GetTracker(g.Tracker) is XRPositionalTracker t && t.GetPose("grip") == null && t.GetPose("grip_pose") != null) g.Pose = "grip_pose";
        bool has = g.GetHasTrackingData();
        a.GetNode<Node3D>("Box").Visible = !has;
        g.GetNode<Node3D>("Box").Visible = has;
        return has ? g.GlobalPosition : a.GlobalPosition;
    }

    /// <summary>Desktop, in the seat: where you look from her driver's eyes (radians; for pictures, --seatlook).</summary>
    public void SeatLook(float yaw, float pitch) { _sYaw = yaw; _sPitch = pitch; _seatLook = true; }
    bool _seatLook;

    /// <summary>Headset, in the seat: put your head back on her driver's eyes (the web game's left stick click).</summary>
    public void Recentre() { if (Seated && Xr) Seated = false; }

    /// <summary>Headset, in the seat: turn yourself a step about your own head (the web game's left stick pushed aside).</summary>
    public void SeatSnap(float sign)
    {
        if (!Seated || !Xr) return;
        var head = _xrSeat * Eye.Transform.Origin;
        var r = new Basis(Vector3.Up, -sign * Mathf.DegToRad(SnapDeg));
        _xrSeat = new Transform3D(r * _xrSeat.Basis, head + r * (_xrSeat.Origin - head));
        ApplySeat();
    }

    /// <summary>Out of the seat, standing at `at` facing `yaw`.</summary>
    public void StandAt(Vector3 at, float yaw)
    {
        Seated = false;
        Place(at, yaw);
    }

    void ApplySeat()
    {
        if (Xr)
        {
            _origin.GlobalTransform = _seat * _xrSeat;
            _handFrame.GlobalTransform = _rigid * _xrSeat;
        }
        else Eye.GlobalTransform = new Transform3D(_seat.Basis * Basis.FromEuler(new Vector3(_sPitch, _sYaw, 0)), _seat.Origin);
    }

    public void Setup(Chunk c, bool xr, Vector3 at, float yaw)
    {
        _c = c;
        Xr = xr;
        if (xr)
        {
            _origin = new XROrigin3D { Name = "Origin" };
            AddChild(_origin);
            Eye = new XRCamera3D { Name = "Head", Far = 5000, Near = 0.05f };
            _origin.AddChild(Eye);
            Left = new XRController3D { Tracker = "left_hand", Name = "Left" };
            Right = new XRController3D { Tracker = "right_hand", Name = "Right" };
            LeftGrip = new XRController3D { Tracker = "left_hand", Pose = "grip", Name = "LeftGrip" };
            RightGrip = new XRController3D { Tracker = "right_hand", Pose = "grip", Name = "RightGrip" };
            // (The hands hang in a frame of their own that goes with the origin, except in a seat,
            // where it stays on the rigid seat while the origin, and so your eyes, are steadied.
            // A controller just takes its tracked pose as its place in its parent.)
            _handFrame = new Node3D { Name = "Hands" };
            AddChild(_handFrame);
            _handFrame.AddChild(Left);
            _handFrame.AddChild(Right);
            _handFrame.AddChild(LeftGrip);
            _handFrame.AddChild(RightGrip);
            // A box in each hand: at the grip pose where the runtime gives one (where a hand takes hold), else at the aim pose.
            foreach (var h in new[] { Left, Right, LeftGrip, RightGrip })
                h.AddChild(new MeshInstance3D { Name = "Box", Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.04f, 0.1f) } });
        }
        else
        {
            Eye = new Camera3D { Name = "Eye", Far = 5000, Near = 0.05f, Fov = 70 };
            AddChild(Eye);
        }
        Place(at, yaw);
    }

    /// <summary>Stand at a point on the ground, facing `yaw` (radians, the web game's sense: 0 faces -z).</summary>
    public void Place(Vector3 at, float yaw)
    {
        at.Y = _c.HeightAt(at.X, at.Z);
        if (Xr)
        {
            _origin.GlobalPosition = at;
            _origin.Rotation = new Vector3(0, yaw, 0);
            HandsWithOrigin();
        }
        else
        {
            _yaw = yaw;
            _pitch = 0;
            Eye.GlobalPosition = at + Vector3.Up * EyeHeight;
            Eye.Rotation = new Vector3(_pitch, _yaw, 0);
        }
    }

    /// <summary>A desktop camera at (x, height above ground, z), turned and pitched, flying (for pictures).</summary>
    public void Look(Vector3 at, float yaw, float pitch)
    {
        _fly = true;
        _yaw = yaw;
        _pitch = pitch;
        Eye.GlobalPosition = new Vector3(at.X, _c.HeightAt(at.X, at.Z) + at.Y, at.Z);
        Eye.Rotation = new Vector3(pitch, yaw, 0);
    }

    /// <summary>Put the origin (XR) or the eye (desktop) at a point and heading, for the bench drive.</summary>
    public void Carry(Vector3 at, float yaw, float eyeHeight)
    {
        if (Xr)
        {
            _origin.GlobalPosition = at + Vector3.Up * (eyeHeight - 1.2f);
            _origin.Rotation = new Vector3(0, yaw, 0);
            HandsWithOrigin();
        }
        else
        {
            Eye.GlobalPosition = at + Vector3.Up * eyeHeight;
            Eye.Rotation = new Vector3(-0.08f, yaw, 0);
            _yaw = yaw;
            _pitch = -0.08f;
        }
    }

    /// <summary>Desktop, in the seat: the mouse's hand is on a control, so the mouse works it, not your look (unless the right button is held).</summary>
    public bool MouseOnControl;

    public override void _UnhandledInput(InputEvent e)
    {
        if (Xr) return;
        if (e is InputEventMouseMotion && Seated && MouseOnControl && !Input.IsMouseButtonPressed(MouseButton.Right)) return;
        if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            Input.MouseMode = Input.MouseModeEnum.Captured;
        if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            if (k.Keycode == Key.Escape) Input.MouseMode = Input.MouseModeEnum.Visible;
            if (k.Keycode == Key.J) _fly = !_fly;
        }
        if (e is InputEventMouseMotion sm && Input.MouseMode == Input.MouseModeEnum.Captured && Seated)
        {
            _sYaw = Mathf.Clamp(_sYaw - sm.Relative.X * 0.0025f, -2.4f, 2.4f);
            _sPitch = Mathf.Clamp(_sPitch - sm.Relative.Y * 0.0025f, -1.3f, 1.2f);
            return;
        }
        if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured && !Driven)
        {
            _yaw -= mm.Relative.X * 0.0025f;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * 0.0025f, -1.5f, 1.5f);
            Eye.Rotation = new Vector3(_pitch, _yaw, 0);
        }
    }

    public override void _Process(double delta)
    {
        if (Xr) { GripAt(0); GripAt(1); }
        if (Driven || Seated) return;
        float dt = (float)delta;
        if (Xr) XrMove(dt);
        else DeskMove(dt);
    }

    void DeskMove(float dt)
    {
        var dir = Vector3.Zero;
        if (Input.IsKeyPressed(Key.W)) dir.Z -= 1;
        if (Input.IsKeyPressed(Key.S)) dir.Z += 1;
        if (Input.IsKeyPressed(Key.A)) dir.X -= 1;
        if (Input.IsKeyPressed(Key.D)) dir.X += 1;
        float speed = _fly ? FlySpeed : Input.IsKeyPressed(Key.Shift) ? RunSpeed : WalkSpeed;
        if (_fly && Input.IsKeyPressed(Key.Shift)) speed *= 4;
        var basis = _fly ? Eye.GlobalBasis : new Basis(Vector3.Up, _yaw);
        var p = Eye.GlobalPosition + basis * dir.Normalized() * speed * dt;
        if (_fly)
        {
            if (Input.IsKeyPressed(Key.Space)) p.Y += speed * dt;
            if (Input.IsKeyPressed(Key.C)) p.Y -= speed * dt;
            p.Y = Mathf.Max(p.Y, _c.HeightAt(p.X, p.Z) + 0.5f);
        }
        else p.Y = _c.HeightAt(p.X, p.Z) + EyeHeight;
        Eye.GlobalPosition = p;
    }

    void HandsWithOrigin() => _handFrame.GlobalTransform = _origin.GlobalTransform;

    void XrMove(float dt)
    {
        var stick = Left.GetVector2("primary");
        if (stick.LengthSquared() > 0.04f)
        {
            var head = Eye.GlobalBasis;
            var fwd = new Vector3(-head.Z.X, 0, -head.Z.Z).Normalized();
            var right = new Vector3(head.X.X, 0, head.X.Z).Normalized();
            var p = _origin.GlobalPosition + (fwd * stick.Y + right * stick.X) * WalkSpeed * 1.5f * dt;
            p.Y = _c.HeightAt(p.X, p.Z);
            _origin.GlobalPosition = p;
            HandsWithOrigin();
        }
        float turn = Right.GetVector2("primary").X;
        if (Mathf.Abs(turn) < 0.3f) _snapReady = true;
        else if (_snapReady && Mathf.Abs(turn) > 0.7f)
        {
            _snapReady = false;
            // Turn about the head, not the origin, so you stay where you are.
            var head = Eye.GlobalPosition;
            var rot = new Basis(Vector3.Up, -Mathf.Sign(turn) * Mathf.DegToRad(SnapDeg));
            var t = _origin.GlobalTransform;
            t.Basis = rot * t.Basis;
            t.Origin = head + rot * (t.Origin - head);
            _origin.GlobalTransform = t;
            HandsWithOrigin();
        }
    }
}
