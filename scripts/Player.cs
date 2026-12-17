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
    /// <summary>The XR origin (null on a desktop), for scripts/Diag.cs.</summary>
    public XROrigin3D Origin => _origin;
    /// <summary>The hands' frame (XR): the origin's, but in a seat the RIGID seat's, so your hands stay on her while your eyes are steadied.</summary>
    Node3D _handFrame;
    float _yaw, _pitch;
    bool _fly;
    bool _snapReady = true;
    const float WalkSpeed = 1.6f, FlySpeed = 25f, EyeHeight = 1.7f;
    /// <summary>Degrees a flick of the right stick turns you (the start menu's Comfort setting).</summary>
    public static float SnapDeg = 30f;
    // Desktop on foot, as the web game's CONFIG.desktop (numbers in data/stage1.json "desk..."):
    // walk, run (Shift, or the stick pushed right over), sprint (running straight on), crouch, lie, jump.
    float _deskWalk = 1.8f, _runMul = 2.4f, _sprintAfter = 1.2f, _sprintRamp = 0.8f, _sprintMul = 1.5f, _sprintFwd = 0.8f;
    float _crouchEye = 1.0f, _lieEye = 0.3f, _liePace = 0.4f, _eyeSpeed = 3f, _jumpSpeed = 2.8f, _gravity = 9.81f;
    float _look = 0.0022f, _padLook = 2.2f, _runStick = 0.9f;
    bool _crouch, _lie, _keyCrouch, _keyLie, _keyJump;
    float _eyeNow = 1.7f, _hop, _hopV, _sprintFor;

    /// <summary>Headset: the hands that have hold of the world this frame (set by scripts/Drive.cs: a grip that nothing else took).</summary>
    public readonly bool[] GrabHands = new bool[2];
    readonly WorldGrab _grab = new(), _seatGrab = new();
    /// <summary>Grab-the-world's height over your feet (m): pulled down you crouch, up you climb (the web game's loco.lift).</summary>
    float _grabLift;
    /// <summary>Grab-the-world in her cab: how far you have shifted yourself from where you sat (m, her rigid seat's frame).</summary>
    Vector3 _seatShift;
    // As the web game's CONFIG.locomotion.grab (data/stage1.json "grab..."): lowest crouch, highest you stay up
    // when you let go, highest climb, how fast you come down, how far in her cab you may shift.
    float _grabLowest = 1.2f, _grabHighest = 0.6f, _grabClimb = 3.4f, _grabFall = 2.5f, _seatReach = 2.5f;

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
        _deskWalk = s.F("deskWalk", _deskWalk);
        _runMul = s.F("deskRun", _runMul);
        _sprintAfter = s.F("deskSprintAfter", _sprintAfter);
        _sprintRamp = s.F("deskSprintRamp", _sprintRamp);
        _sprintMul = s.F("deskSprint", _sprintMul);
        _crouchEye = s.F("deskCrouchEye", _crouchEye);
        _lieEye = s.F("deskLieEye", _lieEye);
        _liePace = s.F("deskLiePace", _liePace);
        _jumpSpeed = s.F("deskJump", _jumpSpeed);
        _look = s.F("deskLook", _look);
        _padLook = s.F("padLookRate", _padLook);
        _runStick = s.F("padRunStick", _runStick);
        _grabLowest = s.F("grabLowest", _grabLowest);
        _grabHighest = s.F("grabHighest", _grabHighest);
        _grabClimb = s.F("grabClimb", _grabClimb);
        _grabFall = s.F("grabFall", _grabFall);
        _seatReach = s.F("grabSeatReach", _seatReach);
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
            _seatShift = Vector3.Zero;
            _seatGrab.Reset();
            _grab.Reset();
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
        if (Xr) SeatGrab();
        ApplySeat();
    }

    /// <summary>A hand's grip (or aim) pose in the hands' frame, where the headset tracks it.</summary>
    Vector3 HandLocal(int hand)
    {
        var g = hand == 0 ? LeftGrip : RightGrip;
        return g.GetHasTrackingData() ? g.Position : (hand == 0 ? Left : Right).Position;
    }

    /// <summary>Headset, in the seat: a free hand's grip shifts you in her cab, within reach of where you sat
    /// (the web game's seatShift). In her rigid seat's frame, so the cab holds still under your hand however she moves.</summary>
    void SeatGrab()
    {
        var at = new Transform3D(Basis.Identity, _seatShift) * _xrSeat;
        Vector3? H(int h) => GrabHands[h] ? at * HandLocal(h) : null;
        var g = _seatGrab.Update(H(0), H(1));
        for (int h = 0; h < 2; h++) if (_seatGrab.Started[h]) Tick(h);
        _seatShift = (_seatShift + g.D).LimitLength(_seatReach);
    }

    void Tick(int h) => (h == 0 ? Left : Right).TriggerHapticPulse("haptic", 0, 0.3, 0.03, 0);

    /// <summary>Headset, on foot: the gripping hands pull you along, up or down, and two of them turn you.
    /// Never stopped by anything (the web game's rule: a hand's pull goes through a truck or a wall).</summary>
    void GrabMove(float dt)
    {
        Vector3? H(int h) => GrabHands[h] ? _handFrame.GlobalTransform * HandLocal(h) : null;
        var g = _grab.Update(H(0), H(1));
        for (int h = 0; h < 2; h++) if (_grab.Started[h]) Tick(h);
        bool holding = GrabHands[0] || GrabHands[1];
        if (!holding && _grabLift <= _grabHighest && g.D == Vector3.Zero) return;
        var t = _origin.GlobalTransform;
        if (g.Turn != 0)
        {
            var rot = new Basis(Vector3.Up, g.Turn);
            var piv = new Vector3(g.Pivot.X, t.Origin.Y, g.Pivot.Z);
            t.Basis = rot * t.Basis;
            t.Origin = piv + rot * (t.Origin - piv);
        }
        t.Origin += new Vector3(g.D.X, 0, g.D.Z);
        _grabLift = Mathf.Clamp(_grabLift + g.D.Y, -_grabLowest, _grabClimb);
        // Climbed up: you stay up while a hand has hold; let go and you come down to the highest you may stand.
        if (!holding && _grabLift > _grabHighest) _grabLift = Mathf.Max(_grabHighest, _grabLift - _grabFall * dt);
        var head = t * Eye.Position;
        t.Origin.Y = _c.FeetAt(head.X, head.Z) + _lift + _grabLift;
        _origin.GlobalTransform = t;
        HandsWithOrigin();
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

    /// <summary>Where you stand and which way you face, as Place takes it (for the save, scripts/GameSave.cs):
    /// the headset's floor origin, or the desktop eye's feet.</summary>
    public (Vector3 at, float yaw) Where()
    {
        if (Xr) return (_origin.GlobalPosition - Vector3.Up * _lift, _origin.Rotation.Y);
        return (Eye.GlobalPosition - Vector3.Up * EyeHeight, _yaw);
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
            var shift = new Transform3D(Basis.Identity, _seatShift);
            _origin.GlobalTransform = _seat * shift * _xrSeat;
            _handFrame.GlobalTransform = _rigid * shift * _xrSeat;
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
            _origin.Current = true;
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
            // (A second camera for the views from outside: only the picture is taken from it; your own
            // eyes, Eye, stay where you are for aiming, walking, her controls and your ears.)
            _view = new Camera3D { Name = "View", Far = 5000, Near = 0.05f, Fov = 70, Current = false };
            AddChild(_view);
        }
        Place(at, yaw);
    }

    /// <summary>Stand at a point on the ground, facing `yaw` (radians, the web game's sense: 0 faces -z).</summary>
    public void Place(Vector3 at, float yaw)
    {
        at.Y = _c.HeightAt(at.X, at.Z);
        _grabLift = 0;
        _grab.Reset();
        if (Xr)
        {
            _origin.GlobalPosition = at + Vector3.Up * _lift;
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
    /// <summary>Desktop: the free-fly camera (J) is on.</summary>
    public bool Flying { get => _fly; set => _fly = value; }

    /// <summary>Desktop, on foot: look up or down (rad; for pictures).</summary>
    public void Pitch(float pitch) { _pitch = pitch; Eye.Rotation = new Vector3(_pitch, _yaw, 0); }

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

    Camera3D _view;

    /// <summary>Desktop: this frame's picture is taken from `t` (world), its lens `fovScale` of your own.</summary>
    public void ShowFrom(Transform3D t, float fovScale = 1)
    {
        if (_view == null) return;
        _view.GlobalTransform = t;
        _view.Fov = Eye.Fov * fovScale;
        if (!_view.Current) _view.MakeCurrent();
    }

    /// <summary>Desktop: the picture from your own eyes again.</summary>
    public void ShowOwn()
    {
        if (_view != null && _view.Current) Eye.MakeCurrent();
    }

    /// <summary>Where the picture is taken from (your eyes, or a view from outside).</summary>
    public Transform3D Shown => _view != null && _view.Current ? _view.GlobalTransform : Eye.GlobalTransform;

    /// <summary>Desktop, in the seat: the right stick swings a camera round her, so it does not turn your head.</summary>
    public bool StickTaken;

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
            if (Keys.Hit(e, "flyMode")) _fly = !_fly;
            // (Latched from the key's own event, so a tap shorter than a frame still counts.)
            if (Keys.Hit(e, "crouch")) _keyCrouch = true;
            if (Keys.Hit(e, "lie")) _keyLie = true;
            if (Keys.Hit(e, "jump")) _keyJump = true;
        }
        if (e is InputEventMouseMotion sm && Input.MouseMode == Input.MouseModeEnum.Captured && Seated)
        {
            _sYaw = Mathf.Clamp(_sYaw - sm.Relative.X * _look, -2.4f, 2.4f);
            _sPitch = Mathf.Clamp(_sPitch - sm.Relative.Y * _look, -1.3f, 1.2f);
            return;
        }
        if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured && !Driven)
        {
            _yaw -= mm.Relative.X * _look;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * _look, -1.5f, 1.5f);
            Eye.Rotation = new Vector3(_pitch, _yaw, 0);
        }
    }

    /// <summary>Desktop, in the seat: look ahead again (the web game's Tab, a controller's right stick click).</summary>
    public void LookAhead() { _sYaw = 0; _sPitch = -0.12f; }

    /// <summary>Desktop: the controller's right stick looks round (in the seat and on foot), and a press of any of its buttons takes the mouse as a click would.</summary>
    void PadLook(float dt)
    {
        var pad = Pad.I;
        if (pad == null || !pad.Active) return;
        if (pad.AnyPressed && Input.MouseMode != Input.MouseModeEnum.Captured && GetWindow().HasFocus()) Input.MouseMode = Input.MouseModeEnum.Captured;
        var rs = pad.Stick(false);
        if (rs == Vector2.Zero) return;
        float rate = _padLook * dt;
        if (Seated && StickTaken) return;
        if (Seated)
        {
            _sYaw = Mathf.Clamp(_sYaw - rs.X * rate, -2.4f, 2.4f);
            _sPitch = Mathf.Clamp(_sPitch + rs.Y * rate, -1.3f, 1.2f);
        }
        else if (!Driven)
        {
            _yaw -= rs.X * rate;
            _pitch = Mathf.Clamp(_pitch + rs.Y * rate, -1.5f, 1.5f);
            Eye.Rotation = new Vector3(_pitch, _yaw, 0);
        }
    }

    // Headset: the tracking space is centred on your head once its pose first arrives, so you stand
    // where the game puts you whatever your boundary is. (The tracking origin is the boundary's middle:
    // sitting at the PC some 6 m from a drawn room boundary, you started 6 m off, inside the barn's wall
    // or down its pit, and saw grey.) Height is kept: the floor stays the floor.
    // A frame later your head's height over the tracking floor is read: if it is under standing height
    // (seated, or a floor the headset has wrong: one started David under the ground) the world's floor is
    // lowered by the difference while on foot, so your eyes are at a standing person's (the web game's seated lift).
    bool _centred, _lifted;
    float _lift;
    const float StandEye = 1.65f;

    public override void _Process(double delta)
    {
        if (Xr && !_centred && Eye.Position != Vector3.Zero)
        {
            XRServer.CenterOnHmd(XRServer.RotationMode.ResetButKeepTilt, true);
            _centred = true;
            GD.Print($"headset centred (head was at {Eye.Position} in the tracking space)");
        }
        else if (Xr && _centred && !_lifted)
        {
            _lifted = true;
            _lift = Mathf.Max(0, StandEye - Eye.Position.Y);
            _origin.GlobalPosition += Vector3.Up * _lift;
            GD.Print($"headset: head {Eye.Position.Y:0.00} m over the floor, lifted {_lift:0.00} m");
        }
        if (Xr) { GripAt(0); GripAt(1); }
        if (!Xr) PadLook((float)delta);
        if (Driven || Seated) return;
        float dt = (float)delta;
        if (Xr) { GrabMove(dt); XrMove(dt); }
        else DeskMove(dt);
    }

    void DeskMove(float dt)
    {
        var pad = Pad.I;
        var ls = pad?.Stick(true) ?? Vector2.Zero;
        bool capture = Input.MouseMode == Input.MouseModeEnum.Captured;
        float mx = Mathf.Clamp((Keys.Down("right") ? 1 : 0) - (Keys.Down("left") ? 1 : 0) + ls.X, -1, 1);
        float my = Mathf.Clamp((Keys.Down("forward") ? 1 : 0) - (Keys.Down("back") ? 1 : 0) + ls.Y, -1, 1);
        if (_fly)
        {
            var dirF = new Vector3(mx, 0, -my);
            float speedF = FlySpeed * (Keys.Down("fast") ? 4 : 1);
            var pf = Eye.GlobalPosition + Eye.GlobalBasis * dirF.LimitLength() * speedF * dt;
            if (Keys.Down("up")) pf.Y += speedF * dt;
            if (Keys.Down("down")) pf.Y -= speedF * dt;
            pf.Y = Mathf.Max(pf.Y, _c.HeightAt(pf.X, pf.Z) + 0.5f);
            Eye.GlobalPosition = pf;
            return;
        }
        // Crouch (C, the right stick's click) a toggle; lie down (Z, LB + the right stick's click); a jump (Space, X) gets you up.
        bool rsClick = pad != null && pad.Pressed(Pad.Btn.Rs) && !pad.Down(Pad.Btn.Lb);
        bool lieKey = capture && (_keyLie || (pad?.Combo(Pad.Btn.Rs) ?? false));
        bool jumpKey = capture && (_keyJump || (pad?.Pressed(Pad.Btn.X) ?? false));
        bool crouchKey = capture && (_keyCrouch || rsClick);
        _keyLie = _keyJump = _keyCrouch = false;
        if (_lie && (lieKey || jumpKey || crouchKey)) { _lie = false; _crouch = crouchKey; jumpKey = false; }
        else if (lieKey) _lie = true;
        else
        {
            if (crouchKey) _crouch = !_crouch;
            if (jumpKey) { _crouch = false; if (_hop <= 0) _hopV = _jumpSpeed; }
        }
        // Walk; run with Shift or the stick right over; running straight on opens into a sprint.
        bool run = (Keys.Down("fast") || ls.Length() > _runStick) && !_lie && !_crouch;
        var dir = new Vector3(mx, 0, -my);
        float len = dir.Length();
        if (run && len > 0.1f && my / Mathf.Max(len, 1e-3f) >= _sprintFwd) _sprintFor += dt; else _sprintFor = 0;
        float sprint = 1 + (_sprintMul - 1) * Mathf.Clamp((_sprintFor - _sprintAfter) / _sprintRamp, 0, 1);
        float speed = _deskWalk * (run ? _runMul * sprint : 1) * (_lie ? _liePace : 1);
        var p = Eye.GlobalPosition + new Basis(Vector3.Up, _yaw) * dir.LimitLength() * speed * dt;
        // Eyes eased to standing, crouching or lying height; a jump's hop on top.
        float want = _lie ? _lieEye : _crouch ? _crouchEye : EyeHeight;
        _eyeNow = Mathf.MoveToward(_eyeNow, want, _eyeSpeed * dt);
        if (_hopV != 0 || _hop > 0)
        {
            _hop += _hopV * dt;
            _hopV -= _gravity * dt;
            if (_hop <= 0) { _hop = 0; _hopV = 0; }
        }
        // (Not through the barn's walls: scripts/Barn.cs.)
        if (Barn.I != null) p = Barn.I.Feet(Eye.GlobalPosition, Barn.I.KeepOut(Eye.GlobalPosition, p), Eye.GlobalPosition.Y - _eyeNow - _hop);
        p.Y = _c.FeetAt(p.X, p.Z) + _eyeNow + _hop;
        Eye.GlobalPosition = p;
    }

    void HandsWithOrigin() => _handFrame.GlobalTransform = _origin.GlobalTransform;

    void XrMove(float dt)
    {
        // (A hand holding the barn crane's pendant: its stick runs the crane, scripts/BarnCrane.cs.)
        int pend = Barn.I?.PendantHand ?? -1;
        var stick = pend == 0 ? Vector2.Zero : Left.GetVector2("primary");
        if (stick.LengthSquared() > 0.04f)
        {
            var head = Eye.GlobalBasis;
            var fwd = new Vector3(-head.Z.X, 0, -head.Z.Z).Normalized();
            var right = new Vector3(head.X.X, 0, head.X.Z).Normalized();
            var p = _origin.GlobalPosition + (fwd * stick.Y + right * stick.X) * WalkSpeed * 1.5f * dt;
            // (The head, not the origin, is kept out of the barn's walls: scripts/Barn.cs.)
            if (Barn.I != null)
            {
                var feet = new Vector3(Eye.GlobalPosition.X, 0, Eye.GlobalPosition.Z);
                var moved = feet + (p - _origin.GlobalPosition);
                p += Barn.I.KeepOut(feet, moved) - moved;
                // (Down in the pit, kept between its walls: the head, as the feet.)
                var kept = Barn.I.Feet(Eye.GlobalPosition, new Vector3(Eye.GlobalPosition.X, 0, Eye.GlobalPosition.Z) + (p - _origin.GlobalPosition), _origin.GlobalPosition.Y - _lift - _grabLift);
                p += kept - (new Vector3(Eye.GlobalPosition.X, 0, Eye.GlobalPosition.Z) + (p - _origin.GlobalPosition));
            }
            p.Y = _c.FeetAt(Eye.GlobalPosition.X + p.X - _origin.GlobalPosition.X, Eye.GlobalPosition.Z + p.Z - _origin.GlobalPosition.Z) + _lift + _grabLift;
            _origin.GlobalPosition = p;
            HandsWithOrigin();
        }
        float turn = pend == 1 ? 0 : Right.GetVector2("primary").X;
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
