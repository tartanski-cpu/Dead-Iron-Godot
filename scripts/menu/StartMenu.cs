using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DeadIron;

/// <summary>
/// The start menu (scenes/menu.tscn, the scene the game opens on): a traditional game's front
/// menu over the last map's ground with a truck on it. The pages are MenuUi; on a desktop they
/// fill the window, in the headset they stand on a board in front of you (MenuBoard). Choosing a
/// map loads the game scene (scenes/main.tscn) with that map (GameStart); holding Esc or the left
/// menu button there comes back here (MenuReturn).
///
/// Command line (after --): the game's own switches (--bench, --shot=, --view=, --autodrive,
/// --handcheck, --deskcheck, --chase, --shot-at=) and --play go straight to the game, as before
/// the menu. For checks without a screen: --menushot=path.png saves a picture and quits;
/// --menupage=maps|together|settings|credits opens that page first (none: the backdrop alone, for the map's card); --menutab=n the settings' tab;
/// --menuboard shows the headset's board on a desktop, seen from where your head would be;
/// --menugo clicks Continue, plays a few seconds and comes back (the round trip); --menucheck works the menu with a made-up mouse (desktop) or a made-up hand's beam (with
/// --menuboard) and prints whether it went where it should.
/// </summary>
public partial class StartMenu : Node3D
{
    public const string ScenePath = "res://scenes/menu.tscn";
    const string GamePath = "res://scenes/main.tscn";
    static readonly string[] GameSwitches = { "--bench", "--shot=", "--view=", "--autodrive", "--handcheck", "--deskcheck", "--footcheck", "--toolcheck", "--inputcheck", "--seatcheck", "--showhelp", "--fault=", "--chase", "--shot-at=", "--seatlook=", "--place=", "--along=", "--bayview=", "--open=", "--play", "--watercheck", "--startat=", "--autospeed=", "--frames=" };

    MenuUi _ui;
    MenuBoard _board;
    Backdrop _backdrop;
    TextureRect _shade;
    Godot.Control _layerRoot;
    XROrigin3D _origin;
    XRCamera3D _head;
    Camera3D _deskHead;
    bool _xr, _boardTest, _placed;
    string _shot, _page;
    int _tab = -1, _frame;
    bool _check, _go;
    /// <summary>--menuto=id: the menu as usual (in the headset too), then that map started after 3 s, as a hand choosing it would (for tests over the cable).</summary>
    string _menuTo;

    public override void _Ready()
    {
        var args = Args.User;
        if (args.Any(a => GameSwitches.Any(g => g.EndsWith("=") ? a.StartsWith(g) : a == g || a.StartsWith(g + "="))))
        {
            CallDeferred(MethodName.ToGame);
            return;
        }
        foreach (var a in args)
        {
            if (a.StartsWith("--menushot=")) _shot = a.Substring(11);
            if (a.StartsWith("--menupage=")) _page = a.Substring(11);
            if (a.StartsWith("--menutab=")) _tab = int.Parse(a.Substring(10));
            if (a == "--menuboard") _boardTest = true;
            if (a == "--menucheck") _check = true;
            if (a == "--menugo") _go = true;
            if (a.StartsWith("--menuto=")) _menuTo = a.Substring(9);
        }

        MenuPrefs.ApplyGlobal();
        PadButtons();
        _xr = StartXr();
        bool boarded = _xr || _boardTest;
        var s = Settings.Load("res://data/stage1.json");
        var maps = MapInfo.Load();
        var last = maps.FirstOrDefault(m => m.Id == MenuPrefs.LastMap && m.Ported) ?? maps.FirstOrDefault(m => m.Ported);
        // (The backdrop stands on the stage 1 square: loading a whole place for it would hold up the menu.)
        var c = Chunk.Load(s.S("place"));

        _backdrop = new Backdrop { Name = "Backdrop" };
        AddChild(_backdrop);
        _backdrop.Build(c, s, boarded);

        _ui = new MenuUi { Name = "MenuUi", Maps = maps, Xr = _xr, Boarded = boarded, StartMap = Go };
        if (boarded) BuildBoard(c);
        else
        {
            var layer = new CanvasLayer { Name = "Menu" };
            AddChild(layer);
            _layerRoot = new Godot.Control { MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
            MenuLook.Fill(_layerRoot);
            layer.AddChild(_layerRoot);
            _shade = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
            MenuLook.Fill(_shade);
            _layerRoot.AddChild(_shade);
            _layerRoot.AddChild(_ui);
            _ui.PageShown = Shade;
            Fit();
        }
        _ui.Build();
        if (_page == "none") { _ui.Visible = false; if (_shade != null) _shade.Visible = false; }
        else if (_page != null) _ui.Show(_page);
        if (_tab >= 0) _ui.NextTab(_tab);
    }

    /// <summary>A pad's A chooses and B goes back (Godot's own ui actions have only the keys for those two).</summary>
    static void PadButtons()
    {
        foreach (var (action, button) in new[] { ("ui_accept", JoyButton.A), ("ui_cancel", JoyButton.B) })
        {
            bool has = false;
            foreach (var e in InputMap.ActionGetEvents(action)) if (e is InputEventJoypadButton j && j.ButtonIndex == button) has = true;
            if (!has) InputMap.ActionAddEvent(action, new InputEventJoypadButton { ButtonIndex = button, Device = -1 });
        }
    }

    void ToGame() => GetTree().ChangeSceneToFile(GamePath);

    /// <summary>The headset if there is one (as Main.StartXr).</summary>
    bool StartXr()
    {
        // (--fakexr: the headset's nodes without a headset, scripts/Diag.cs.)
        Diag.ReadArgs();
        if (Diag.FakeXr) return true;
        if (Diag.StartMobileVr(GetViewport())) return true;
        var xr = XRServer.FindInterface("OpenXR") as OpenXRInterface;
        if (xr == null || !xr.IsInitialized()) return false;
        var vp = GetViewport();
        vp.UseXR = true;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        // The headset's session begins while the menu is up, so the menu asks for the game's refresh
        // rate (Main's own request comes after the session has begun when it is loaded from here).
        var settings = Settings.Load("res://data/stage1.json");
        float want = settings.F("refreshRate", 72);
        // (Its picture as the game's: size, smoothing and foveation, scripts/Main.cs HeadsetPicture.)
        Main.HeadsetPicture(xr, vp, settings);
        void Rate()
        {
            foreach (var r in xr.GetAvailableDisplayRefreshRates())
                if (Mathf.IsEqualApprox((float)r.AsDouble(), want)) xr.DisplayRefreshRate = want;
        }
        xr.SessionBegun += Rate;
        Rate();
        return true;
    }

    /// <summary>
    /// You, standing a few metres off her (to her side and ahead, so she shows past the board's
    /// right edge), and the board in front of you. Without a headset (--menuboard) a camera
    /// stands where your head would be.
    /// </summary>
    void BuildBoard(Chunk c)
    {
        var t = _backdrop.TruckAt;
        float y = _backdrop.TruckYaw;
        var fwd = new Vector3(-MathF.Sin(y), 0, -MathF.Cos(y));
        var side = new Vector3(-fwd.Z, 0, fwd.X);
        var at = t + fwd * 7.5f + side * 3.5f;
        at.Y = c.HeightAt(at.X, at.Z);
        // Face 40 degrees left of her, so she stands to the right of the board, not behind it.
        var look = t - at; look.Y = 0;
        float yaw = MathF.Atan2(-look.X, -look.Z) + 0.7f;

        _origin = new XROrigin3D { Name = "Origin", Position = at, Rotation = new Vector3(0, yaw, 0) };
        AddChild(_origin);
        var hands = new XRController3D[2];
        if (_xr)
        {
            _head = new XRCamera3D { Name = "Head", Near = 0.05f, Far = 5000 };
            _origin.AddChild(_head);
            hands[0] = new XRController3D { Tracker = "left_hand", Name = "Left" };
            hands[1] = new XRController3D { Tracker = "right_hand", Name = "Right" };
            foreach (var h in hands)
            {
                _origin.AddChild(h);
                h.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.04f, 0.04f, 0.1f) } });
            }
        }
        else
        {
            _deskHead = new Camera3D { Name = "Head", Near = 0.05f, Far = 5000, Fov = 80, Current = true, Position = new Vector3(0, 1.65f, 0) };
            _origin.AddChild(_deskHead);
        }
        _board = new MenuBoard { Name = "Board", Hands = _xr ? hands : null };
        _origin.AddChild(_board);
        _board.Build(_ui);
        PlaceBoard(new Vector3(0, 1.65f, 0), Vector3.Forward);
    }

    /// <summary>The board 1.4 m ahead of the head (level), its middle a little below the eyes, facing you.</summary>
    void PlaceBoard(Vector3 head, Vector3 facing)
    {
        facing.Y = 0;
        facing = facing.LengthSquared() < 1e-4f ? Vector3.Forward : facing.Normalized();
        var at = head + facing * 1.4f + Vector3.Down * 0.12f;
        _board.Position = at;
        _board.Basis = Basis.LookingAt(facing, Vector3.Up); // its picture (+z) toward you
    }

    /// <summary>Desktop: the menu's 900 points fill the window's height; its width is the window's.</summary>
    void Fit()
    {
        var size = GetViewport().GetVisibleRect().Size;
        float k = size.Y / MenuUi.H;
        _ui.Scale = new Vector2(k, k);
        _ui.Position = Vector2.Zero;
        _ui.Size = new Vector2(size.X / k, MenuUi.H);
    }

    /// <summary>The backdrop's shade: a dark band under the title page's menu; the whole view darkened (and her blurred) under the others.</summary>
    void Shade(string page)
    {
        bool title = page == "title";
        var g = new Gradient();
        if (title)
        {
            g.Offsets = new[] { 0f, 0.32f, 0.62f };
            g.Colors = new[] { new Color(0.047f, 0.051f, 0.035f, 0.92f), new Color(0.047f, 0.051f, 0.035f, 0.75f), new Color(0.047f, 0.051f, 0.035f, 0) };
        }
        else
        {
            g.Offsets = new[] { 0f, 1f };
            g.Colors = new[] { new Color(0.047f, 0.051f, 0.035f, 0.8f), new Color(0.047f, 0.051f, 0.035f, 0.8f) };
        }
        _shade.Texture = new GradientTexture2D { Gradient = g, FillFrom = Vector2.Zero, FillTo = new Vector2(1, 0), Width = 256, Height = 4 };
        _backdrop.Blur(!title);
    }

    void Go(MapInfo m)
    {
        GameStart.MapId = m.Id;
        GameStart.Place = m.Place;
        MenuPrefs.LastMap = m.Id;
        // A moment for "Loading…" to be drawn before the scene changes (the change stalls a few seconds).
        GetTree().CreateTimer(0.15).Timeout += ToGame;
    }

    public override void _Process(double delta)
    {
        _frame++;
        if (_layerRoot != null) Fit();
        if (_xr && !_placed && _head.Position.Y > 0.3f)
        {
            // Once the headset knows where your head is: the board in front of it, at its height.
            _placed = true;
            PlaceBoard(_head.Position, -_head.Basis.Z);
        }
        if (_check) Check();
        if (GameStart.RoundTrip && _frame == 10) { GD.Print("ROUND TRIP back in the menu: PASS"); GetTree().Quit(); }
        else if (_go && _frame == 10) { GameStart.RoundTrip = true; Press("CONTINUE", true); }
        else if (_go && _frame == 12) Press("CONTINUE", false);
        if (_menuTo != null && _frame == 216)
        {
            var m = MapInfo.Load().FirstOrDefault(x => x.Id == _menuTo);
            GD.Print($"menu: --menuto={_menuTo} {(m != null ? "starting it" : "no such map")}");
            if (m != null) Go(m);
        }
        if (_shot != null && _frame == (_check ? 90 : 30))
        {
            GetViewport().GetTexture().GetImage().SavePng(_shot);
            GD.Print($"saved {_shot}");
            GetTree().Quit();
        }
    }

    // ---------------------------------------------------------------- the check without a screen or a headset

    readonly List<string> _checkLog = new();
    int _step;

    /// <summary>
    /// Desktop: a made-up mouse clicks "Settings", then Esc goes back, then it clicks "New game".
    /// Board: a made-up right hand points its beam at "Settings" and pulls the trigger, then the
    /// stick goes back, then the beam takes "Play together". Each step says where the menu went.
    /// </summary>
    void Check()
    {
        int f = _frame;
        if (f == 10) Press("SETTINGS", true);
        if (f == 12) Press("SETTINGS", false);
        if (f == 20) Expect("settings");
        if (f == 22) { if (_board != null) _board.Vp.PushInput(new InputEventAction { Action = "ui_cancel", Pressed = true }); else Input.ParseInputEvent(new InputEventAction { Action = "ui_cancel", Pressed = true }); }
        if (f == 30) Expect("title");
        string next = _board != null ? "PLAY TOGETHER" : "NEW GAME";
        if (f == 32) Press(next, true);
        if (f == 34) Press(next, false);
        if (f == 44) Expect(_board != null ? "together" : "maps");
        // Then a pad: B back to the title, D-pad down twice (Continue, New game, Play together), A.
        if (f == 46) Pad(JoyButton.B);
        if (f == 50) Pad(JoyButton.DpadDown);
        if (f == 53) Pad(JoyButton.DpadDown);
        if (f == 56) Pad(JoyButton.A);
        if (f == 62) Expect("together");
        // And keys: Esc, the down arrow once, Enter (New game).
        if (f == 64) Key0(Key.Escape);
        if (f == 68) Key0(Key.Down);
        if (f == 71) Key0(Key.Enter);
        if (f == 76)
        {
            Expect("maps");
            bool ok = !_checkLog.Any(l => l.StartsWith("FAIL"));
            GD.Print($"MENU CHECK {(ok ? "PASS" : "FAIL")} ({(_board != null ? "headset beam" : "desktop mouse")}): {string.Join("; ", _checkLog)}");
            if (_shot == null) GetTree().Quit(ok ? 0 : 1);
        }
    }

    void Pad(JoyButton b)
    {
        foreach (bool down in new[] { true, false })
        {
            var e = new InputEventJoypadButton { ButtonIndex = b, Pressed = down };
            if (_board != null) _board.Vp.PushInput(e); else Input.ParseInputEvent(e);
        }
    }

    void Key0(Key k)
    {
        foreach (bool down in new[] { true, false })
        {
            var e = new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down };
            if (_board != null) _board.Vp.PushInput(e); else Input.ParseInputEvent(e);
        }
    }

    void Expect(string page) => _checkLog.Add($"{(_ui.Page == page ? "ok" : "FAIL")} {page} (on {_ui.Page})");

    void Press(string text, bool down)
    {
        var b = FindButton(_ui, text);
        if (b == null) { _checkLog.Add($"FAIL no button {text}"); return; }
        var r = b.GetGlobalRect();
        var px = r.GetCenter();
        if (_board != null)
        {
            // A hand 30 cm right of and 35 cm below the head, its beam on the button's middle.
            var head = _origin.GlobalTransform * new Vector3(0, 1.65f, 0);
            var hand = _origin.GlobalTransform * new Vector3(0.25f, 1.3f, -0.25f);
            var target = _board.WorldOf(px);
            _board.Aim(1, hand, target - hand, down);
            _board.Aim(0, head + new Vector3(0, -1, 0), Vector3.Down, false);
        }
        else
        {
            Input.ParseInputEvent(new InputEventMouseMotion { Position = px, GlobalPosition = px });
            Input.ParseInputEvent(new InputEventMouseButton { Position = px, GlobalPosition = px, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 });
        }
    }

    static Button FindButton(Node n, string text)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is Button b && b.IsVisibleInTree() && b.Text == text) return b;
            var f = FindButton(c, text);
            if (f != null) return f;
        }
        return null;
    }
}
