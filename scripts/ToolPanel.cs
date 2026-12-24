using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE TOOL PANEL (the web game's flat tool panel, app/toolPanel.ts): every tool, can and kit as a tile with its picture and
/// its name, hung in the air before you; one taken off it is in your hand. Desktop: Tab, then look and click. Headset: the
/// right hand's A (or a grip over the right shoulder), then point and grip. What is not owned shows its price: taken, it is
/// bought off the barn's shelves. Drawn only while it is out: one draw call; its page is written again only when it changes.
/// </summary>
public sealed partial class ToolPanel
{
    const int COLS = 8, TW = 150, TH = 150, HEAD = 34, W = COLS * TW, H = HEAD * 3 + TH * 5;
    const float WIDE = 0.86f, TALL = WIDE * H / W;
    static readonly (string title, string[] kinds)[] ROWS = { ("YOUR TOOLS", Toolkit.TOOLS), ("ON THE BENCH", Toolkit.BENCH), ("OFF THE SHELVES", Shop.SUPPLIES) };

    sealed partial class Page : Godot.Control { public ToolPanel P; public override void _Draw() => P.Write(this); }

    readonly MeshInstance3D _sheet;
    readonly SubViewport _vp, _pics;
    readonly Page _page;
    readonly Simulation _sim;
    readonly List<(string kind, Rect2 at)> _tiles = new();
    readonly Dictionary<string, Rect2> _picAt = new();
    readonly string[] _hover = new string[2];
    string _written = "";
    bool _pictured;
    public bool Shown => _sheet.Visible;
    public string Hover => _hover[1] ?? _hover[0];

    public ToolPanel(Node parent, Simulation sim)
    {
        _sim = sim;
        _vp = new SubViewport { Size = new Vector2I(W, H), Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        parent.AddChild(_vp);
        _page = new Page { P = this, Size = new Vector2(W, H) };
        _vp.AddChild(_page);
        _pics = new SubViewport { Size = new Vector2I(8 * 128, 4 * 128), OwnWorld3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        parent.AddChild(_pics);
        _sheet = new MeshInstance3D
        {
            Name = "ToolPanel", TopLevel = true, Visible = false, Mesh = new QuadMesh { Size = new Vector2(WIDE, TALL) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = _vp.GetTexture(), TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic, NoDepthTest = true, RenderPriority = 40 },
        };
        parent.AddChild(_sheet);
        float y = 0;
        foreach (var (_, kinds) in ROWS)
        {
            y += HEAD;
            for (int i = 0; i < kinds.Length; i++) _tiles.Add((kinds[i], new Rect2(i % COLS * TW + 4, y + i / COLS * TH + 4, TW - 8, TH - 8)));
            y += (kinds.Length + COLS - 1) / COLS * TH;
        }
    }

    public void Toggle(Camera3D eye)
    {
        if (Shown) { Close(); return; }
        var e = eye.GlobalTransform;
        var fw = -e.Basis.Z;
        float pitch = Math.Clamp(MathF.Asin(fw.Y), -0.5f, 0.3f);
        var b = new Basis(Vector3.Up, MathF.Atan2(-fw.X, -fw.Z)) * new Basis(Vector3.Right, pitch);
        _sheet.GlobalTransform = new Transform3D(b, e.Origin - b.Z * 0.75f);
        _sheet.Visible = true;
        _written = "";
        if (!_pictured) { _pictured = true; Picture(); }
    }
    public void Close() { _sheet.Visible = false; _hover[0] = _hover[1] = null; }

    /// <summary>What a hand or the look points at on it.</summary>
    public string Point(int hand, Vector3 from, Vector3 dir)
    {
        _hover[hand] = null;
        if (!Shown) return null;
        var inv = _sheet.GlobalTransform.AffineInverse();
        var (p, d) = (inv * from, inv.Basis * dir);
        if (d.Z > -1e-3f || p.Z < -0.05f) return null;
        p -= d * (p.Z / d.Z);
        var at = new Vector2((p.X / WIDE + 0.5f) * W, (0.5f - p.Y / TALL) * H);
        foreach (var (kind, r) in _tiles) if (r.HasPoint(at)) return _hover[hand] = kind;
        return null;
    }

    /// <summary>A tile's middle in the world (the checks).</summary>
    public Vector3 TileAt(string kind)
    {
        var r = _tiles.First(t => t.kind == kind).at.GetCenter();
        return _sheet.GlobalTransform * new Vector3((r.X / W - 0.5f) * WIDE, (0.5f - r.Y / H) * TALL, 0);
    }

    /// <summary>All the things' pictures, taken once with the game's own models.</summary>
    void Picture()
    {
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 4, Position = new Vector3(4, -2, 10), Current = true };
        _pics.AddChild(cam);
        _pics.AddChild(new DirectionalLight3D { Rotation = new Vector3(-0.7f, 0.5f, 0), LightEnergy = 1.1f });
        cam.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.55f };
        for (int i = 0; i < _tiles.Count; i++)
        {
            var kind = _tiles[i].kind;
            if (!ToolModels.Has(kind)) continue;
            var m = ToolModels.Make(kind).Root;
            var turn = new Basis(Vector3.Right, 0.45f) * new Basis(Vector3.Up, -0.95f);
            Aabb box = default;
            bool first = true;
            foreach (var c in m.GetChildren())
                if (c is MeshInstance3D q && q.Visible) { q.VisibilityRangeEnd = 0; var b = new Transform3D(turn, Vector3.Zero) * (q.Transform * q.GetAabb()); box = first ? b : box.Merge(b); first = false; }
            float k = 0.88f / Math.Max(box.Size.X, box.Size.Y);
            m.Transform = new Transform3D(turn.Scaled(Vector3.One * k), new Vector3(i % 8 + 0.5f, -(i / 8) - 0.5f, 0) - box.GetCenter() * k);
            _pics.AddChild(m);
            _picAt[kind] = new Rect2(i % 8 * 128, i / 8 * 128, 128, 128);
        }
        _pics.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _drawAgain = 3;
    }
    int _drawAgain;

    string[] _held;
    public void Draw(Camera3D eye, bool xr, Simulation sim, string[] held)
    {
        if (!Shown) return;
        if (eye.GlobalPosition.DistanceTo(_sheet.GlobalPosition) > 1.8f) { Close(); return; }
        _held = held;
        string key = $"{_hover[0]}|{_hover[1]}|{held[0]}|{held[1]}|{sim.money:0}|{sim.items.Count}|" + string.Join(",", sim.items.Values.Where(i => i.place == "fitted").Select(i => i.id));
        if (key == _written && --_drawAgain < 0) return;
        _written = key;
        _page.QueueRedraw();
        _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    void Write(CanvasItem c)
    {
        var font = ThemeDB.FallbackFont;
        c.DrawRect(new Rect2(0, 0, W, H), new Color(0.09f, 0.1f, 0.085f));
        float y = 0;
        foreach (var (title, kinds) in ROWS)
        {
            c.DrawString(font, new Vector2(10, y + 25), title == "OFF THE SHELVES" ? $"{title}   (you have £{_sim.money:0})" : title, HorizontalAlignment.Left, -1, 22, new Color(0.81f, 0.9f, 0.69f));
            y += HEAD + (kinds.Length + COLS - 1) / COLS * TH;
        }
        foreach (var (kind, r) in _tiles)
        {
            var it = _sim.items.TryGetValue(kind, out var own) ? own : _sim.items.Values.FirstOrDefault(i => i.kind == kind);
            bool hover = _hover[0] == kind || _hover[1] == kind, held = it?.place == "held";
            c.DrawRect(r, held ? new Color(0.34f, 0.38f, 0.2f) : hover ? new Color(0.3f, 0.32f, 0.27f) : new Color(0.17f, 0.18f, 0.155f));
            if (hover) c.DrawRect(r, new Color(0.81f, 0.9f, 0.69f), false, 3);
            if (_picAt.TryGetValue(kind, out var src)) c.DrawTextureRectRegion(_pics.GetTexture(), new Rect2(r.Position + new Vector2(24, 2), new Vector2(94, 94)), src);
            string name = kind switch
            {
                "patchKit" => "filler, patches", "kitStarter" => "starter kit", "kitCarb" => "carburettor kit", "kitDistributor" => "points and cap", "kitRadiator" => "radiator core", "kitEngine" => "engine kit",
                "link" => "track links", _ => Toolkit.NameOf(kind),
            };
            int size = 18;
            while (size > 12 && font.GetStringSize(name, HorizontalAlignment.Left, -1, size).X > r.Size.X - 6) size--;
            c.DrawString(font, r.Position + new Vector2(0, 114), name, HorizontalAlignment.Center, r.Size.X, size, Colors.White);
            string sub = held ? "in hand" : it?.place == "fitted" ? "on a truck" : it == null ? $"£{Shop.SupplyPrice(kind):0}" : kind is "jerry" or "water" or "engineOil" ? $"{it.amount:0.0} L" : it.shelf ? $"{_sim.items.Values.Count(i => i.kind == kind)} yours" : "";
            c.DrawString(font, r.Position + new Vector2(0, 134), sub, HorizontalAlignment.Center, r.Size.X, 15, new Color(0.75f, 0.74f, 0.65f));
        }
    }
}
