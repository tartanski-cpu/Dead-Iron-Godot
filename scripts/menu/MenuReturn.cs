using Godot;
using static DeadIron.MenuLook;

namespace DeadIron;

/// <summary>
/// The in-game menu: a tap of Esc (desktop) or the left controller's menu button (headset) opens it,
/// another tap (or Resume) shuts it. Resume, Start menu (back to the title page), Quit.
/// On desktop it is drawn over the game; in the headset it is a small board in front of you,
/// pointed at with the hands' beams as the start menu is (MenuBoard). The game goes on behind it.
/// </summary>
public partial class MenuReturn : Node
{
    public Player Player;
    public static bool Open { get; private set; }

    bool _was;
    float _trip;
    CanvasLayer _layer;
    Godot.Control _page;
    MenuBoard _board;
    /// <summary>The headset's board, where it stands in your rig (the XR origin): kept there each frame, so it rides with you in her cab or as you walk.</summary>
    Transform3D _boardInRig;
    Button _resume;

    public override void _Ready()
    {
        Open = false;
        // (After the drive and the player have put the rig where it is this frame, so the board rides with it, not a frame behind.)
        ProcessPriority = 1000;
        // (--ingamemenu: open it at the start, for a picture.)
        if (System.Array.IndexOf(Args.User, "--ingamemenu") >= 0) Callable.From(Toggle).CallDeferred();
    }
    public override void _ExitTree() => Open = false;

    public override void _Process(double delta)
    {
        bool down = Input.IsKeyPressed(Key.Escape);
        if (Player != null && Player.Xr && Player.Left != null && Player.Left.IsButtonPressed("menu_button")) down = true;
        if (down && !_was) Toggle();
        _was = down;
        if (_board != null && Rig() is Node3D rig) _board.GlobalTransform = rig.GlobalTransform * _boardInRig;
        if (GameStart.RoundTrip) { _trip += (float)delta; if (_trip > 4 && _trip < 100) { GD.Print($"ROUND TRIP in the game on {GameStart.MapId} ({GameStart.Place}), going back"); _trip = 100; ToMenu(); } }
        if (_layer != null && _page != null) Fit();
    }

    public void Toggle()
    {
        if (Open) { Close(); return; }
        Open = true;
        _page = Page();
        if (Player != null && Player.Xr)
        {
            _board = new MenuBoard { Name = "MenuBoard", Hands = new[] { Player.Left, Player.Right }, OnTop = true };
            AddChild(_board);
            _board.Build(_page);
            // 1.1 m ahead of your eyes, level, a little low, at 0.6 of the start menu's size.
            var eye = Player.Eye.GlobalTransform;
            var fwd = -eye.Basis.Z; fwd.Y = 0;
            fwd = fwd.LengthSquared() < 1e-4f ? Vector3.Forward : fwd.Normalized();
            _board.GlobalTransform = new Transform3D(Basis.LookingAt(fwd, Vector3.Up).Scaled(Vector3.One * 0.6f), eye.Origin + fwd * 1.1f + Vector3.Down * 0.1f);
            // From now on it is held in your rig, so in a moving truck it goes with her (it stood still in the world
            // and the truck drove through it), and drawn over her cab so her dash and screen do not cut it.
            if (Rig() is Node3D rig) _boardInRig = rig.GlobalTransform.AffineInverse() * _board.GlobalTransform;
        }
        else
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            _layer = new CanvasLayer { Layer = 120 };
            AddChild(_layer);
            var dim = new ColorRect { Color = new Color(0, 0, 0, 0.55f) };
            Fill(dim);
            _layer.AddChild(dim);
            _layer.AddChild(_page);
            Fit();
        }
        _resume.GrabFocus();
    }

    /// <summary>The headset's rig: the XR origin your head and hands hang from (moved with her cab while you sit in her).</summary>
    /// <summary>The headset's board while it is up (for --seatcheck).</summary>
    public Node3D Board => _board;

    Node3D Rig() => Player?.Eye?.GetParent() as Node3D;

    void Close()
    {
        Open = false;
        _board?.QueueFree(); _board = null;
        _layer?.QueueFree(); _layer = null;
        _page = null;
    }

    /// <summary>Desktop: the page's 900 points fill the window's height, centred across.</summary>
    void Fit()
    {
        var size = GetViewport().GetVisibleRect().Size;
        float k = size.Y / 900f;
        _page.Scale = new Vector2(k, k);
        _page.Position = new Vector2((size.X - 1600 * k) / 2, 0);
    }

    /// <summary>The page, 1600 x 900 points: a panel in the middle with the three buttons.</summary>
    Godot.Control Page()
    {
        var page = new Godot.Control { Size = new Vector2(1600, 900), MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        var panel = new PanelContainer();
        var sb = Box(PanelBg, 14, Edge, 2);
        sb.ContentMarginLeft = sb.ContentMarginRight = 48; sb.ContentMarginTop = 40; sb.ContentMarginBottom = 44;
        panel.AddThemeStyleboxOverride("panel", sb);
        Place(panel, 500, 210, 600, 480);
        page.AddChild(panel);
        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 14);
        panel.AddChild(list);
        list.AddChild(Label("DEAD IRON", Bold, 18, Orange));
        list.AddChild(Label("MENU", Black, 52, Text));
        list.AddChild(new Godot.Control { CustomMinimumSize = new Vector2(0, 10), MouseFilter = Godot.Control.MouseFilterEnum.Ignore });
        _resume = Item(list, "Resume", Close);
        Item(list, "Start menu", ToMenu);
        Item(list, "Quit game", () => { GameSave.SaveNow?.Invoke(); GetTree().Quit(); });
        return page;
    }

    static Button Item(VBoxContainer list, string text, System.Action press)
    {
        var b = new Button { Text = text.ToUpperInvariant(), Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, 66) };
        b.AddThemeFontOverride("font", Heavy);
        b.AddThemeFontSizeOverride("font_size", 34);
        var n = Box(new Color(0, 0, 0, 0)); n.BorderWidthLeft = 5; n.BorderColor = new Color(0, 0, 0, 0); n.ContentMarginLeft = 22;
        var f = (StyleBoxFlat)n.Duplicate(); f.BgColor = new Color(Orange, 0.28f); f.BorderColor = Orange;
        Style(b, n, f, new Color(0.847f, 0.827f, 0.749f), Bright);
        b.Pressed += press;
        list.AddChild(b);
        return b;
    }

    void ToMenu()
    {
        GameSave.SaveNow?.Invoke();
        Open = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        GetTree().ChangeSceneToFile(StartMenu.ScenePath);
    }
}
