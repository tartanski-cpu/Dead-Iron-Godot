using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static DeadIron.MenuLook;

namespace DeadIron;

/// <summary>
/// The start menu's pages, drawn for a 900-pixel-high screen: the title, choose your country,
/// play together (laid out, switched off until the multiplayer stage), settings and credits.
/// On a desktop it is scaled to the window over the moving view of a truck; in the headset the
/// same pages are drawn into a picture on a board in front of you (`Boarded`: scripts/menu/MenuBoard.cs).
/// Keys, a pad and a pointer all work it: hovering a thing gives it the focus, so one highlight
/// follows whichever you use.
/// </summary>
public partial class MenuUi : Godot.Control
{
    public const float H = 900;
    public bool Boarded, Xr;
    public List<MapInfo> Maps;
    /// <summary>Start this map (the scene goes to the game).</summary>
    public Action<MapInfo> StartMap;
    /// <summary>The page now shown (title, maps, together, settings, credits), for the backdrop's shade.</summary>
    public Action<string> PageShown;

    readonly Dictionary<string, Godot.Control> _pages = new();
    readonly Stack<string> _back = new();
    public string Page { get; private set; } = "";
    HBoxContainer _hints;
    bool _pad;
    Label _loading;

    // Title
    Button _continue;
    Label _continueSub;
    TextureRect _boardPic;
    // Maps
    readonly List<Button> _cards = new();
    MapInfo _sel;
    TextureRect _selPic;
    Label _selName, _selBlurb, _selSize, _selGround, _selDetail;
    Button _start, _carry;
    // Together
    Label[] _joinBoxes;
    string _joinCode = "";
    Label _hostCode;
    GridContainer _joinPad;
    // Settings
    readonly List<Button> _tabs = new();
    readonly List<Godot.Control> _tabPages = new();
    int _tab;
    Label _help;
    Label _nameShow;

    public void Build()
    {
        MouseFilter = MouseFilterEnum.Pass;
        if (Boarded)
        {
            var bg = new Panel { MouseFilter = MouseFilterEnum.Ignore };
            bg.AddThemeStyleboxOverride("panel", Box(new Color(0.063f, 0.067f, 0.051f, 0.96f), 18, new Color(0.29f, 0.3f, 0.25f), 3));
            Fill(bg);
            AddChild(bg);
        }
        _pages["title"] = BuildTitle();
        _pages["maps"] = BuildMaps();
        _pages["together"] = BuildTogether();
        _pages["settings"] = BuildSettings();
        _pages["credits"] = BuildCredits();
        foreach (var p in _pages.Values) { Fill(p); p.Visible = false; AddChild(p); }

        var foot = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        foot.AddThemeStyleboxOverride("panel", Box(new Color(0.03f, 0.035f, 0.024f, Boarded ? 0.6f : 0.85f), Boarded ? 14 : 0));
        foot.AnchorTop = foot.AnchorBottom = 1; foot.AnchorRight = 1;
        foot.OffsetTop = -64; foot.OffsetBottom = 0;
        AddChild(foot);
        _hints = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _hints.AddThemeConstantOverride("separation", 10);
        Place(_hints, 40, 0, 1200, 64);
        foot.AddChild(_hints);
        var build = Label("Dead Iron · Godot port", Medium, 13, Muted);
        build.HorizontalAlignment = HorizontalAlignment.Right; build.VerticalAlignment = VerticalAlignment.Center;
        Place(build, 40, 0, 400, 64, fromRight: true);
        foot.AddChild(build);

        _loading = Label("", Black, 44, Text);
        _loading.HorizontalAlignment = HorizontalAlignment.Center; _loading.VerticalAlignment = VerticalAlignment.Center;
        Fill(_loading);
        _loading.Visible = false;
        AddChild(_loading);
        Show("title", remember: false);
    }

    // ---------------------------------------------------------------- pages

    Godot.Control Page0(string crumb, string title)
    {
        var p = new Godot.Control { MouseFilter = MouseFilterEnum.Ignore };
        if (crumb != null)
        {
            p.AddChild(Place(Label(crumb.ToUpperInvariant(), Bold, 15, Orange), 60, 46, 800, 22));
            p.AddChild(Place(Label(title.ToUpperInvariant(), Black, 44, Text), 60, 66, 1000, 60));
        }
        return p;
    }

    Godot.Control BuildTitle()
    {
        var p = Page0(null, null);
        float x = Boarded ? 70 : 110, y = Boarded ? 50 : 70;
        var dead = Label("DEAD", Black, Boarded ? 80 : 96, new Color(0.937f, 0.914f, 0.839f));
        var iron = Label("IRON", Black, Boarded ? 80 : 96, Orange);
        foreach (var l in new[] { dead, iron }) { l.AddThemeColorOverride("font_shadow_color", new Color(0.357f, 0.227f, 0.11f)); l.AddThemeConstantOverride("shadow_offset_y", 4); l.AddThemeConstantOverride("shadow_offset_x", 0); }
        float lh = Boarded ? 74 : 88;
        p.AddChild(Place(dead, x - 4, y, 600, lh + 20));
        p.AddChild(Place(iron, x - 4, y + lh, 600, lh + 20));
        p.AddChild(Place(Label("F I N D   I T   ·   F I X   I T   ·   D R I V E   I T   H O M E", Medium, 17, Dim), x, y + 2 * lh + 22, 700, 24));

        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 2);
        Place(list, x, y + 2 * lh + 66, 620, 520);
        p.AddChild(list);
        (_continue, _continueSub) = Item(list, "Continue", "", () => { var m = LastMap(); if (m != null) Go(m, resume: true); });
        Item(list, "New game", null, () => Show("maps"));
        Item(list, "Play together", "Host, or join a friend with a code", () => Show("together"));
        Item(list, "Settings", null, () => Show("settings"));
        Item(list, "Credits", null, () => Show("credits"));
        var (quit, _) = Item(list, "Quit", null, () => GetTree().Quit());
        quit.AddThemeColorOverride("font_color", Muted);

        if (Boarded)
        {
            // On the board there is no moving view behind the menu: a picture of the map you would carry on with.
            _boardPic = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
            p.AddChild(Place(_boardPic, 60, 110, 760, 428, fromRight: true));
        }
        return p;
    }

    (Button, Label) Item(VBoxContainer list, string title, string sub, Action press)
    {
        var b = new Button { Text = title.ToUpperInvariant(), Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, sub != null ? 86 : 64) };
        b.AddThemeFontOverride("font", Heavy);
        b.AddThemeFontSizeOverride("font_size", Boarded ? 34 : 38);
        var n = Box(new Color(0, 0, 0, 0)); n.BorderWidthLeft = 5; n.BorderColor = new Color(0, 0, 0, 0); n.ContentMarginLeft = 26; n.ContentMarginTop = 6; n.ContentMarginBottom = sub != null ? 30 : 6;
        var f = (StyleBoxFlat)n.Duplicate(); f.BgColor = new Color(Orange, 0.28f); f.BorderColor = Orange;
        Style(b, n, f, new Color(0.847f, 0.827f, 0.749f), Bright);
        Label sl = null;
        if (sub != null)
        {
            sl = Label(sub, Medium, 16, Warm);
            sl.AnchorTop = sl.AnchorBottom = 1; sl.OffsetLeft = 31; sl.OffsetTop = -34; sl.OffsetRight = 640; sl.OffsetBottom = -10;
            b.AddChild(sl);
        }
        b.Pressed += press;
        list.AddChild(b);
        return (b, sl);
    }

    Godot.Control BuildMaps()
    {
        var p = Page0("New game", "Choose your country");
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        Place(grid, 60, 150, 1010, 640);
        p.AddChild(grid);
        foreach (var m in Maps) grid.AddChild(Card(m));

        var panel = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", Box(PanelBg, 10, Edge, 1));
        Place(panel, 50, 110, 440, 696, fromRight: true);
        p.AddChild(panel);
        _selPic = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
        panel.AddChild(Place(_selPic, 1, 1, 438, 220));
        _selName = Label("", Heavy, 30, Text);
        panel.AddChild(Place(_selName, 24, 232, 400, 40));
        _selBlurb = Label("", Medium, 15, Dim);
        _selBlurb.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        panel.AddChild(Place(_selBlurb, 24, 274, 392, 66));
        var stats = new HBoxContainer();
        stats.AddThemeConstantOverride("separation", 10);
        panel.AddChild(Place(stats, 24, 346, 392, 56));
        _selSize = Stat(stats, "Size"); _selGround = Stat(stats, "Ground"); _selDetail = Stat(stats, "Detail");
        var opts = new VBoxContainer();
        opts.AddThemeConstantOverride("separation", 0);
        panel.AddChild(Place(opts, 24, 414, 392, 140));
        opts.AddChild(Choice("Weather", new[] { "Comes later" }, 0, null, small: true));
        opts.AddChild(Choice("Time of day", new[] { "Comes later" }, 0, null, small: true));
        // The kinds exported so far (port goal 7: each is data + model), kept as the setting `truck`.
        var trucks = Drive.Trucks();
        string want = Settings.Load("res://data/stage1.json").S("truck", "ranger");
        int at = Math.Max(0, trucks.FindIndex(k => k.kind == want));
        opts.AddChild(Choice("Start with a truck", trucks.Select(k => k.name).ToArray(), at, i => MenuPrefs.Set("truck", trucks[i].kind), small: true));
        // A map with a saved game (scripts/GameSave.cs) offers it, or a new game in the barn in its place.
        _carry = BigButton("Carry on");
        _carry.Pressed += () => { if (_sel != null && _sel.Ported) Go(_sel, resume: true); };
        panel.AddChild(Place(_carry, 24, 566, 190, 56));
        _start = BigButton("Start");
        _start.Pressed += () => { if (_sel != null && _sel.Ported) Go(_sel, resume: false); };
        panel.AddChild(Place(_start, 24, 566, 392, 56));
        var note = Label("Each map keeps its own game. A new game starts in the barn.", Medium, 13, Muted);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        panel.AddChild(Place(note, 24, 640, 392, 20));
        return p;
    }

    Button Card(MapInfo m)
    {
        var b = new Button { CustomMinimumSize = new Vector2(241, 150), ClipContents = true };
        Style(b, CardNormal, CardHover, Text, Text);
        var pic = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore, Texture = Thumb(m) };
        Place(pic, 3, 3, 235, 144);
        if (!m.Ported) pic.Modulate = new Color(0.55f, 0.55f, 0.55f);
        b.AddChild(pic);
        var shade = new TextureRect { MouseFilter = MouseFilterEnum.Ignore, Texture = new GradientTexture2D { Gradient = new Gradient { Colors = new[] { new Color(0, 0, 0, 0), new Color(0, 0, 0, 0.85f) }, Offsets = new[] { 0.35f, 1f } }, FillFrom = new Vector2(0, 0), FillTo = new Vector2(0, 1), Width = 4, Height = 64 }, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
        Place(shade, 3, 3, 235, 144);
        b.AddChild(shade);
        b.AddChild(Place(Label(m.Name, Bold, 16, Text), 12, 100, 220, 22));
        b.AddChild(Place(Label(m.Region, Medium, 12, new Color(0.81f, 0.776f, 0.678f)), 12, 121, 220, 18));
        string badge = !m.Ported ? "NOT PORTED YET" : m.Id == MenuPrefs.LastMap ? "LAST PLAYED" : m.Test ? "TEST MAP" : null;
        if (badge != null)
        {
            var bp = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            var sb = Box(!m.Ported ? new Color(0.24f, 0.25f, 0.21f) : m.Test && m.Id != MenuPrefs.LastMap ? new Color(0.33f, 0.376f, 0.29f) : Orange, 3);
            sb.ContentMarginLeft = sb.ContentMarginRight = 7; sb.ContentMarginTop = sb.ContentMarginBottom = 2;
            bp.AddThemeStyleboxOverride("panel", sb);
            bp.AddChild(Label(badge, Bold, 11, Bright));
            bp.AnchorLeft = bp.AnchorRight = 1; bp.OffsetRight = -9; bp.OffsetLeft = -9; bp.OffsetTop = 9; bp.GrowHorizontal = GrowDirection.Begin;
            b.AddChild(bp);
        }
        // Pointing at a card (or moving onto it with the keys) only lights its edge faintly; the map
        // stays the one you chose until you click (or press) another.
        b.Pressed += () => { Select(m); (_carry.Visible ? _carry : _start).GrabFocus(); };
        _cards.Add(b);
        return b;
    }

    static Texture2D Thumb(MapInfo m) => m.Thumb != null && ResourceLoader.Exists(m.Thumb) ? GD.Load<Texture2D>(m.Thumb) : null;

    Label Stat(HBoxContainer row, string name)
    {
        var p = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        var sb = Box(Chip, 6); sb.ContentMarginLeft = sb.ContentMarginRight = 9; sb.ContentMarginTop = sb.ContentMarginBottom = 6;
        p.AddThemeStyleboxOverride("panel", sb);
        var v = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        v.AddThemeConstantOverride("separation", 0);
        v.AddChild(Label(name.ToUpperInvariant(), Bold, 10, new Color(0.6f, 0.58f, 0.5f)));
        var val = Label("", Bold, 15, Text);
        v.AddChild(val);
        p.AddChild(v);
        row.AddChild(p);
        return val;
    }

    static readonly StyleBoxFlat CardNormal = Box(new Color(0.1f, 0.1f, 0.08f), 8, new Color(0, 0, 0, 0), 3);
    static readonly StyleBoxFlat CardHover = Box(new Color(0.1f, 0.1f, 0.08f), 8, new Color(Orange, 0.4f), 3);
    static readonly StyleBoxFlat CardChosen = Box(new Color(0.16f, 0.12f, 0.07f), 8, Orange, 4);

    void Select(MapInfo m)
    {
        _sel = m;
        // The chosen card keeps its orange edge whatever the pointer does.
        for (int i = 0; i < _cards.Count && i < Maps.Count; i++)
        {
            bool chosen = Maps[i] == m;
            _cards[i].AddThemeStyleboxOverride("normal", chosen ? CardChosen : CardNormal);
            foreach (var st in new[] { "hover", "pressed", "hover_pressed", "focus" }) _cards[i].AddThemeStyleboxOverride(st, chosen ? CardChosen : CardHover);
        }
        _selPic.Texture = Thumb(m);
        _selName.Text = m.Name;
        _selBlurb.Text = m.Blurb;
        _selSize.Text = m.Size; _selGround.Text = m.Ground; _selDetail.Text = m.Detail;
        bool saved = m.Ported && GameSave.Has(m.Id);
        _carry.Visible = saved;
        _start.Position = new Vector2(saved ? 226 : 24, _start.Position.Y);
        _start.Size = new Vector2(saved ? 190 : 392, _start.Size.Y);
        _start.Text = m.Ported ? (saved ? "NEW GAME" : "START") : "NOT PORTED YET";
        _start.Disabled = !m.Ported;
    }

    Button BigButton(string text, bool ghost = false)
    {
        var b = new Button { Text = text.ToUpperInvariant() };
        b.AddThemeFontOverride("font", Heavy);
        b.AddThemeFontSizeOverride("font_size", 21);
        var n = ghost ? Box(new Color(0, 0, 0, 0), 7, new Color(0.42f, 0.416f, 0.353f), 2) : Box(Orange, 7);
        var f = ghost ? Box(new Color(Orange, 0.25f), 7, Orange, 2) : Box(Orange.Lightened(0.15f), 7, Bright, 3);
        Style(b, n, f, ghost ? new Color(0.85f, 0.83f, 0.75f) : Bright, Bright);
        b.AddThemeStyleboxOverride("disabled", Box(new Color(0.24f, 0.25f, 0.21f), 7));
        return b;
    }

    /// <summary>A setting or option: its name on the left, ‹ value › on the right. Left and right (keys, pad) step it; a click steps it on.</summary>
    Button Choice(string name, string[] values, int index, Action<int> changed, bool small = false, string help = null, bool bar = false)
    {
        var b = new Button { CustomMinimumSize = new Vector2(0, small ? 44 : 54) };
        var n = Box(new Color(0, 0, 0, 0), 6);
        if (small) { n.BorderWidthTop = 1; n.BorderColor = new Color(0.2f, 0.208f, 0.169f); }
        var f = Box(new Color(Orange, 0.18f), 6, new Color(Orange, 0.6f), 2);
        Style(b, n, f, Text, Text);
        var left = Label(name, Medium, small ? 15 : 18, Text);
        Place(left, small ? 0 : 18, 0, 400, small ? 44 : 54);
        left.VerticalAlignment = VerticalAlignment.Center;
        b.AddChild(left);
        var right = Label("", Bold, small ? 15 : 18, Bright);
        right.HorizontalAlignment = HorizontalAlignment.Right; right.VerticalAlignment = VerticalAlignment.Center;
        right.AnchorLeft = right.AnchorRight = 1; right.OffsetLeft = -380; right.OffsetRight = small ? 0 : -18; right.OffsetBottom = small ? 44 : 54;
        b.AddChild(right);
        ProgressBar pb = null;
        if (bar)
        {
            pb = new ProgressBar { ShowPercentage = false, MinValue = 0, MaxValue = values.Length - 1, MouseFilter = MouseFilterEnum.Ignore };
            pb.AddThemeStyleboxOverride("background", Box(new Color(0.227f, 0.235f, 0.192f), 4));
            pb.AddThemeStyleboxOverride("fill", Box(Orange, 4));
            pb.AnchorLeft = pb.AnchorRight = 1; pb.OffsetLeft = -380; pb.OffsetRight = -150; pb.OffsetTop = 23; pb.OffsetBottom = 31;
            b.AddChild(pb);
        }
        bool fixedOne = values.Length < 2 || changed == null;
        void Show()
        {
            right.Text = fixedOne ? values[index] : $"‹  {values[index]}  ›";
            right.AddThemeColorOverride("font_color", fixedOne && values[index] == "Comes later" ? Muted : Bright);
            if (pb != null) pb.Value = index;
        }
        void Step(int d)
        {
            if (fixedOne) return;
            index = (index + d + values.Length) % values.Length;
            Show();
            changed(index);
        }
        Show();
        b.Pressed += () => Step(1);
        b.GuiInput += e =>
        {
            if (e.IsActionPressed("ui_left")) { Step(-1); b.AcceptEvent(); }
            else if (e.IsActionPressed("ui_right")) { Step(1); b.AcceptEvent(); }
        };
        if (help != null) b.FocusEntered += () => { if (_help != null) _help.Text = help; };
        return b;
    }

    Godot.Control BuildTogether()
    {
        var p = Page0("Play together", "Host or join");
        var ribbon = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        var rs = Box(new Color(0.227f, 0.235f, 0.192f), 20); rs.ContentMarginLeft = rs.ContentMarginRight = 18; rs.ContentMarginTop = rs.ContentMarginBottom = 7;
        ribbon.AddThemeStyleboxOverride("panel", rs);
        ribbon.AddChild(Label("COMES WITH THE MULTIPLAYER STAGE  ·  LAID OUT NOW, NOT WORKING YET", Bold, 14, new Color(0.89f, 0.776f, 0.42f)));
        Place(ribbon, -330, 160, 660, 34, centred: true);
        p.AddChild(ribbon);

        // Host: the code is made now, so you can see what one looks like.
        var host = Column(p, -680, "Host a game", "Your map, your yard. Friends join with this code, on a Quest or a PC.");
        _hostCode = Label(NewCode(), Black, 56, Bright);
        host.AddChild(Place(_hostCode, 34, 118, 520, 80));
        var hn = Label("Letters and numbers that can't be mixed up (no O or 0, no I or 1). Say it out loud or over the radio.", Medium, 15, Dim);
        hn.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        host.AddChild(Place(hn, 34, 204, 530, 46));
        var hv = new VBoxContainer();
        host.AddChild(Place(hv, 34, 262, 530, 100));
        hv.AddChild(Choice("Map", new[] { MapName(MenuPrefs.LastMap) ?? Maps[0].Name }, 0, null, small: true));
        hv.AddChild(Choice("Voice chat", new[] { "Comes later" }, 0, null, small: true));
        var open = BigButton("Open the yard");
        open.Disabled = true;
        host.AddChild(Place(open, 34, 380, 530, 56));

        var join = Column(p, 80, "Join a friend", "Type their code. You'll arrive in their barn.");
        var boxes = new HBoxContainer();
        boxes.AddThemeConstantOverride("separation", 10);
        join.AddChild(Place(boxes, 34, 114, 530, 84));
        _joinBoxes = new Label[6];
        for (int i = 0; i < 6; i++)
        {
            if (i == 3) boxes.AddChild(Label("–", Black, 40, Muted));
            var bx = new PanelContainer { CustomMinimumSize = new Vector2(64, 80), MouseFilter = MouseFilterEnum.Ignore };
            bx.AddThemeStyleboxOverride("panel", Box(Chip, 8, new Color(0.29f, 0.3f, 0.25f), 2));
            var l = Label("", Black, 42, Bright);
            l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Center;
            bx.AddChild(l);
            boxes.AddChild(bx);
            _joinBoxes[i] = l;
        }
        var pad = KeyPad(k => TypeCode(k));
        _joinPad = pad;
        join.AddChild(Place(pad, 34, 214, 530, 170));
        var jb = BigButton("Join");
        jb.Disabled = true;
        join.AddChild(Place(jb, 34, 400, 530, 56));
        return p;
    }

    Godot.Control Column(Godot.Control page, float x, string title, string text)
    {
        var c = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        c.AddThemeStyleboxOverride("panel", Box(PanelBg, 12, Edge, 1));
        Place(c, x, 214, 600, 520, centred: true);
        c.AddChild(Place(Label(title.ToUpperInvariant(), Heavy, 30, Text), 34, 30, 530, 40));
        var l = Label(text, Medium, 15, Dim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        c.AddChild(Place(l, 34, 72, 530, 40));
        page.AddChild(c);
        return c;
    }

    const string CodeLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    static string NewCode()
    {
        var r = new Random();
        var s = new char[7];
        for (int i = 0; i < 7; i++) s[i] = i == 3 ? '-' : CodeLetters[r.Next(CodeLetters.Length)];
        return new string(s);
    }

    /// <summary>Keys on the screen (for the headset and a pad), the code's letters and numbers and a rub-out.</summary>
    GridContainer KeyPad(Action<string> key, bool space = false)
    {
        var g = new GridContainer { Columns = 11 };
        g.AddThemeConstantOverride("h_separation", 7);
        g.AddThemeConstantOverride("v_separation", 7);
        var keys = new List<string>();
        foreach (var ch in CodeLetters) keys.Add(ch.ToString());
        if (space) keys.Add("SPACE");
        keys.Add("⌫");
        foreach (var k in keys)
        {
            var b = new Button { Text = k == "⌫" ? "DEL" : k, CustomMinimumSize = new Vector2(42, 48) };
            b.AddThemeFontOverride("font", Bold);
            b.AddThemeFontSizeOverride("font_size", k.Length > 1 ? 13 : 18);
            Style(b, Box(new Color(0.188f, 0.196f, 0.165f), 6), Box(Orange, 6), Text, Bright);
            string kk = k;
            b.Pressed += () => key(kk);
            g.AddChild(b);
        }
        return g;
    }

    void TypeCode(string k)
    {
        if (k == "⌫") { if (_joinCode.Length > 0) _joinCode = _joinCode[..^1]; }
        else if (_joinCode.Length < 6 && CodeLetters.Contains(k)) _joinCode += k;
        for (int i = 0; i < 6; i++) _joinBoxes[i].Text = i < _joinCode.Length ? _joinCode[i].ToString() : "";
    }

    Godot.Control BuildSettings()
    {
        var p = Page0("Settings", "Settings");
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 6);
        Place(tabs, 60, 140, 1000, 50);
        p.AddChild(tabs);
        string[] names = { "Picture", "Sound", "Controls", "Comfort (VR)", "Player", "Testing" };
        var s = Settings.Load("res://data/stage1.json");
        for (int i = 0; i < names.Length; i++)
        {
            var t = new Button { Text = names[i].ToUpperInvariant() };
            t.AddThemeFontOverride("font", Bold);
            t.AddThemeFontSizeOverride("font_size", 16);
            var n = Box(new Color(0, 0, 0, 0)); n.ContentMarginLeft = n.ContentMarginRight = 22; n.BorderWidthBottom = 3; n.BorderColor = new Color(0, 0, 0, 0);
            var f = (StyleBoxFlat)n.Duplicate(); f.BorderColor = new Color(Orange, 0.6f);
            Style(t, n, f, new Color(0.6f, 0.58f, 0.5f), Bright);
            int ii = i;
            t.Pressed += () => Tab(ii);
            tabs.AddChild(t);
            _tabs.Add(t);
            var page = new VBoxContainer();
            page.AddThemeConstantOverride("separation", 6);
            Place(page, 60, 210, 880, 560);
            p.AddChild(page);
            _tabPages.Add(page);
        }

        var hp = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        var hs = Box(PanelBg, 10, Edge, 1); hs.ContentMarginLeft = hs.ContentMarginRight = 22; hs.ContentMarginTop = hs.ContentMarginBottom = 20;
        hp.AddThemeStyleboxOverride("panel", hs);
        Place(hp, 60, 210, 470, 300, fromRight: true);
        _help = Label("", Medium, 16, Dim);
        _help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _help.CustomMinimumSize = new Vector2(420, 0);
        _help.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        hp.AddChild(_help);
        p.AddChild(hp);

        bool On(string k, bool d) => s.B(k, d);
        int IndexOf(float[] vals, float v) { int best = 0; for (int i = 0; i < vals.Length; i++) if (Mathf.Abs(vals[i] - v) < Mathf.Abs(vals[best] - v)) best = i; return best; }

        // Picture: every line here is a number of data/stage1.json, read when the game starts.
        var pic = _tabPages[0];
        bool shadows = Xr ? On("questShadows", false) : On("pcShadows", true);
        pic.AddChild(Choice("Shadows", new[] { "Off", "On" }, shadows ? 1 : 0, i => { MenuPrefs.Set(Xr ? "questShadows" : "pcShadows", i == 1); },
            help: "Sun shadows near you. Off by default in the headset (they cost the Quest the most); on for a PC. This sets the one you are using now."));
        float[] trees = { 350, 650, 1000 };
        pic.AddChild(Choice("Tree distance", new[] { "350 m", "650 m", "1,000 m" }, IndexOf(trees, s.F("treeRange", 650)), i => MenuPrefs.Set("treeRange", trees[i]),
            help: "How far off trees are drawn. Each 256 m square of forest is one draw call, so further costs the Quest more."));
        pic.AddChild(Choice("Grown trees", new[] { "Off", "On" }, On("grownTrees", true) ? 1 : 0, i => MenuPrefs.Set("grownTrees", i == 1),
            help: "Trees with scanned leaves and bark that move in the wind, with a clear sky and softer light to go with them. Off: the simple trees and light as before. On Saddell only so far. Taken when a map starts."));
        pic.AddChild(Choice("Real metal and rust", new[] { "Off", "On" }, On("richTrucks", true) ? 1 : 0, i => MenuPrefs.Set("richTrucks", i == 1),
            help: "The trucks drawn from scanned paint, rust and steel, with ragged holes and what each tool leaves on the metal. Off: the flat colours as before. Taken when a map starts."));
        float[] scales = { 0.8f, 0.9f, 1.0f, 1.1f, 1.2f };
        pic.AddChild(Choice("Headset sharpness", new[] { "80 %", "90 %", "100 %", "110 %", "120 %" }, IndexOf(scales, s.F("renderScale", 1)), i => MenuPrefs.Set("renderScale", scales[i]),
            help: "Headset only: the size each eye's picture is drawn at, against the Quest's own recommended size (about 120 % matches a Quest 3's screen). Above 100 % is sharper and costs the graphics chip; below gives it room."));
        pic.AddChild(Choice("Headset smoothing", new[] { "2× MSAA", "4× MSAA" }, s.I("msaaQuest", 2) >= 4 ? 1 : 0, i => MenuPrefs.Set("msaaQuest", i == 1 ? 4 : 2),
            help: "Headset only: how much the edges of things are smoothed. 4× is smoother and costs more."));
        pic.AddChild(Choice("Cel look", new[] { "Off", "On" }, On("celLook", false) ? 1 : 0, i => MenuPrefs.Set("celLook", i == 1),
            help: "A drawn look: the sun in two flat tones, paint, rust and mud kept, and a dark outline round the trucks and the barn. The tones cost nothing; each outline is one more draw call (both eyes in one). Taken when a map starts."));
        pic.AddChild(Choice("Frame readout", new[] { "Off", "On" }, On("readout", true) ? 1 : 0, i => MenuPrefs.Set("readout", i == 1),
            help: "The frame rate and draw counts in the corner (desktop) or low in front of you (headset). H hides it in play."));

        var snd = _tabPages[1];
        var vols = new string[11];
        for (int i = 0; i <= 10; i++) vols[i] = $"{i * 10} %";
        snd.AddChild(Choice("Volume", vols, (int)Mathf.Round((float)MenuPrefs.Get("volume", 1.0).AsDouble() * 10), i => { MenuPrefs.Set("volume", i / 10.0); MenuPrefs.ApplyGlobal(); }, bar: true,
            help: "Everything you hear. More sound settings (engine, world, radio) come as those sounds are ported."));

        var ctl = _tabPages[2];
        ctl.AddChild(Info("Desktop", "WASD walk · Shift run · J fly · click: mouse look · F: in and out of the truck · B: 60 s bench drive · H: hide the readout · hold Esc: back to this menu"));
        ctl.AddChild(Info("Pad", "In this menu: D-pad or left stick to move, A to choose, B to go back, LB / RB for the tabs."));
        ctl.AddChild(Info("Headset", "Left stick walks, right stick turns · Y or X by her door: in and out · grip the wheel and levers, trigger the switches · right trigger: bench drive · hold the left menu button: back to this menu"));
        var ctlNote = Choice("Changing keys", new[] { "Comes later" }, 0, null, help: "Your own keys, as in the web game, come with the controls stage.");
        ctl.AddChild(ctlNote);

        var cmf = _tabPages[3];
        float[] snaps = { 30, 45, 60, 90 };
        cmf.AddChild(Choice("Snap turn", new[] { "30°", "45°", "60°", "90°" }, IndexOf(snaps, (float)MenuPrefs.Get("snapTurn", 30.0).AsDouble()), i => { MenuPrefs.Set("snapTurn", snaps[i]); MenuPrefs.ApplyGlobal(); },
            help: "How far a flick of the right stick turns you on foot (and in the seat, the left stick)."));
        cmf.AddChild(Choice("Seated play", new[] { "Comes later" }, 0, null, help: "Playing sitting down (lifted to standing height on foot), as in the web game: comes with the comfort settings."));

        var ply = _tabPages[4];
        _nameShow = Label("", Black, 40, Bright);
        var nameRow = new PanelContainer { CustomMinimumSize = new Vector2(0, 70), MouseFilter = MouseFilterEnum.Ignore };
        nameRow.AddThemeStyleboxOverride("panel", Box(Chip, 8, new Color(0.29f, 0.3f, 0.25f), 2));
        var nm = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        nm.AddThemeConstantOverride("margin_left", 18);
        nm.AddChild(_nameShow);
        nameRow.AddChild(nm);
        ply.AddChild(Label("YOUR NAME (OVER YOUR HEAD WHEN PLAYING TOGETHER)", Bold, 14, Orange));
        ply.AddChild(nameRow);
        ply.AddChild(KeyPad(k => TypeName(k), space: true));
        TypeName(null);

        var tst = _tabPages[5];
        var reset = Choice("Put every setting back", new[] { "Press to reset" }, 0, null, help: "Back to the numbers in data/stage1.json, the game's own.");
        reset.Pressed += () => { MenuPrefs.ResetSettings(); Rebuild(); };
        tst.AddChild(reset);
        tst.AddChild(Choice("A truck with nothing wrong", new[] { "Comes later" }, 0, null, help: "The web game's testing ticks (a sound truck, plenty of money) come with faults and the shop."));

        return p;
    }

    Label Info(string name, string text)
    {
        var l = Label($"{name}:  {text}", Medium, 17, Text);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(860, 0);
        return l;
    }

    void TypeName(string k)
    {
        var n = MenuPrefs.Name;
        if (k == "⌫") { if (n.Length > 0) n = n[..^1]; }
        else if (k == "SPACE") { if (n.Length > 0 && n.Length < 16) n += " "; }
        else if (k != null && n.Length < 16) n += n.Length == 0 || n.EndsWith(" ") ? k : k.ToLowerInvariant();
        if (k != null) MenuPrefs.Name = n;
        _nameShow.Text = n.Length > 0 ? n + "_" : "_";
    }

    void Tab(int i)
    {
        _tab = i;
        for (int k = 0; k < _tabs.Count; k++)
        {
            _tabPages[k].Visible = k == i;
            _tabs[k].AddThemeColorOverride("font_color", k == i ? Bright : new Color(0.6f, 0.58f, 0.5f));
            var n = (StyleBoxFlat)_tabs[k].GetThemeStylebox("normal").Duplicate();
            n.BorderColor = k == i ? Orange : new Color(0, 0, 0, 0);
            _tabs[k].AddThemeStyleboxOverride("normal", n);
        }
        _help.Text = i switch
        {
            0 => "Picture settings are read when the game starts.\n\nThey only change how much is drawn: a Quest and a PC still play the same game.",
            1 => "Sound.",
            2 => "What every key and button does.",
            3 => "For the headset.",
            4 => "Your name, for playing together.",
            _ => "For testing.",
        };
        _help.GetParent<Godot.Control>().Visible = i != 2 && i != 4;
        // Focus the page's first line, so keys and pad carry straight on.
        foreach (var c in _tabPages[i].GetChildren()) if (c is Button b) { b.CallDeferred(Godot.Control.MethodName.GrabFocus); return; }
        foreach (var c in _tabPages[i].GetChildren()) if (c is GridContainer g && g.GetChildCount() > 0) { ((Godot.Control)g.GetChild(0)).CallDeferred(Godot.Control.MethodName.GrabFocus); return; }
    }

    /// <summary>The settings page made again from the prefs (after a reset).</summary>
    void Rebuild()
    {
        var old = _pages["settings"];
        _tabs.Clear(); _tabPages.Clear();
        var fresh = BuildSettings();
        Fill(fresh);
        AddChild(fresh);
        MoveChild(fresh, old.GetIndex());
        old.QueueFree();
        _pages["settings"] = fresh;
        Tab(5);
    }

    Godot.Control BuildCredits()
    {
        var p = Page0("Credits", "Credits");
        var l = Label(
            "DEAD IRON\nA game about old trucks: find them, fix them by hand, drive them home.\n\n" +
            "ENGINE SOUNDS\nCut from the USC Optical Sound Effects Library (Gold, Red and Sunset Editorial), public domain (CC0), via the Internet Archive.\n" +
            "Steering: \"Tractor Steering Axle\" by DannWillis, Freesound 761067, CC0.\n\n" +
            "THE GROUND\nRubicon Trail: the US Geological Survey's 1 m lidar and OpenStreetMap's ways (© OpenStreetMap contributors, ODbL).\n\n" +
            "TYPE\nInter and Inter Display by Rasmus Andersson and the Inter Project Authors, SIL Open Font Licence.\n\n" +
            "MADE WITH\nThe Godot Engine (MIT licence) and the Godot OpenXR Vendors plugin.",
            Medium, 17, Text);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        p.AddChild(Place(l, 60, 150, 1000, 640));
        return p;
    }

    // ---------------------------------------------------------------- moving between pages

    MapInfo LastMap()
    {
        var id = MenuPrefs.LastMap;
        foreach (var m in Maps) if (m.Id == id && m.Ported) return m;
        return null;
    }

    string MapName(string id) { foreach (var m in Maps) if (m.Id == id) return m.Name; return null; }

    public void Show(string page, bool remember = true)
    {
        if (remember && Page != "") _back.Push(Page);
        Page = page;
        foreach (var kv in _pages) kv.Value.Visible = kv.Key == page;
        Godot.Control first = null;
        switch (page)
        {
            case "title":
                var last = LastMap();
                _continue.Visible = last != null;
                if (last != null) _continueSub.Text = $"{last.Name}, {last.Region}  ·  {MenuPrefs.Ago(MenuPrefs.LastPlayed)}";
                if (_boardPic != null) _boardPic.Texture = Thumb(last ?? Maps[0]);
                first = last != null ? _continue : (Godot.Control)_continue.GetParent().GetChild(1);
                break;
            case "maps":
                int at = 0;
                for (int i = 0; i < Maps.Count; i++) if (Maps[i].Id == MenuPrefs.LastMap) at = i;
                first = _cards[at];
                Select(Maps[at]);
                break;
            case "together":
                _joinCode = ""; TypeCode("");
                first = (Godot.Control)_joinPad.GetChild(0);
                break;
            case "settings":
                Tab(_tab);
                break;
        }
        first?.CallDeferred(Godot.Control.MethodName.GrabFocus);
        Hints();
        PageShown?.Invoke(page);
    }

    static Godot.Control FirstButton(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is Button b && b.Visible && !b.Disabled) return b;
            var f = FirstButton(c);
            if (f != null) return f;
        }
        return null;
    }

    public void Back()
    {
        if (_loading.Visible || _back.Count == 0) return;
        Show(_back.Pop(), remember: false);
    }

    void Go(MapInfo m, bool resume)
    {
        GameStart.Resume = resume;
        _loading.Text = $"LOADING {m.Name.ToUpperInvariant()}…";
        foreach (var p in _pages.Values) p.Visible = false;
        _loading.Visible = true;
        StartMap?.Invoke(m);
    }

    /// <summary>The hint line along the bottom: the headset's buttons, the pad's or the keys, whichever was used last.</summary>
    void Hints()
    {
        if (_hints == null) return;
        foreach (var c in _hints.GetChildren()) c.QueueFree();
        void Hint(string text, params Godot.Control[] caps)
        {
            foreach (var c in caps) _hints.AddChild(c);
            _hints.AddChild(Label(text + "      ", Medium, 16, Dim));
        }
        var green = new Color(0.435f, 0.749f, 0.353f); var red = new Color(0.851f, 0.325f, 0.31f); var grey = new Color(0.545f, 0.525f, 0.451f);
        bool tabs = Page == "settings";
        if (Xr)
        {
            Hint("point and pull the trigger: choose", Cap("Trigger", grey));
            Hint("back", Cap("B", red));
            Hint("move", Cap("Stick", grey));
            if (tabs) Hint("tabs", Cap("Grip", grey));
        }
        else if (_pad)
        {
            Hint("move", Cap("D-pad", grey));
            Hint("choose", Cap("A", green));
            Hint("back", Cap("B", red));
            if (tabs) Hint("tab", Cap("LB", grey), Cap("RB", grey));
        }
        else
        {
            Hint("or the mouse: move", Cap("↑"), Cap("↓"));
            Hint("choose", Cap("Enter"));
            Hint("back", Cap("Esc"));
            if (tabs) Hint("tab", Cap("Q"), Cap("E"));
            if (Page == "together") Hint("type a code", Cap("A–Z"));
        }
    }

    public override void _Input(InputEvent e)
    {
        bool pad = e is InputEventJoypadButton || (e is InputEventJoypadMotion jm && Mathf.Abs(jm.AxisValue) > 0.5f);
        bool keys = e is InputEventKey || e is InputEventMouseButton;
        if ((pad && !_pad) || (keys && _pad)) { _pad = pad; Hints(); }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_loading.Visible) return;
        if (e.IsActionPressed("ui_cancel")) { Back(); AcceptEvent(); return; }
        if (Page == "settings")
        {
            // On the Player tab the keyboard types your name (so Q and E type, and Tab changes tab there).
            if (_tab == 4 && e is InputEventKey nk && nk.Pressed && !nk.Echo && nk.Keycode != Key.Tab)
            {
                if (nk.Keycode == Key.Backspace) TypeName("⌫");
                else if (nk.Keycode == Key.Space) TypeName("SPACE");
                else if (nk.Unicode > 0 && char.IsLetterOrDigit((char)nk.Unicode)) TypeName(((char)nk.Unicode).ToString().ToUpperInvariant());
                else return;
                AcceptEvent();
                return;
            }
            int d = 0;
            if (e is InputEventKey k && k.Pressed && !k.Echo) d = k.Keycode == Key.Q ? -1 : k.Keycode == Key.E || k.Keycode == Key.Tab ? 1 : 0;
            if (e is InputEventJoypadButton jb && jb.Pressed) d = jb.ButtonIndex == JoyButton.LeftShoulder ? -1 : jb.ButtonIndex == JoyButton.RightShoulder ? 1 : 0;
            if (d != 0) { Tab((_tab + d + _tabs.Count) % _tabs.Count); AcceptEvent(); return; }
        }
        if (Page == "together" && e is InputEventKey tk && tk.Pressed && !tk.Echo)
        {
            if (tk.Keycode == Key.Backspace) { TypeCode("⌫"); AcceptEvent(); }
            else if (tk.Unicode > 0) { var ch = char.ToUpperInvariant((char)tk.Unicode).ToString(); if (CodeLetters.Contains(ch)) { TypeCode(ch); AcceptEvent(); } }
        }
    }

    /// <summary>A pressed tab switch from the headset's grip (MenuBoard).</summary>
    public void NextTab(int d) { if (Page == "settings") Tab((_tab + d + _tabs.Count) % _tabs.Count); }
}
