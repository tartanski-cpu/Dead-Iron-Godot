using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// YOUR NOTEBOOK (the web game's view/notebook.ts; docs/RUMOURS.md): what has come over channel 16, newest
/// first, on a ruled page, each tip ticked once she is found. Nothing is put before your eyes when a tip comes:
/// the radio gives two notes and shows MSG until you open this.
/// Desktop: "." holds it up, and puts it away. Headset: a grip at your breast pocket takes it out, held while held.
/// Drawn only while out (two draw calls); its page is written again only when it changes.
/// </summary>
public sealed partial class Notebook
{
    const float W = 0.15f, H = 0.2f;
    const int PW = 768, PH = 1024;
    const float POCKET_DOWN = 0.32f, POCKET_AHEAD = 0.12f, POCKET_REACH = 0.13f;

    readonly Node3D _root;
    readonly SubViewport _vp;
    readonly PageDraw _page;
    readonly StandardMaterial3D[] _mats;
    readonly int _most, _general;
    string _written = "?";
    bool _desk;
    int _hand = -1;
    readonly bool[] _gripWas = new bool[2];
    public bool Out => _desk || _hand >= 0;

    sealed partial class PageDraw : Godot.Control
    {
        public Notebook Book;
        public override void _Draw() => Book.Write(this);
    }

    readonly List<Rumour> _tips = new();

    public Notebook(Node parent, int most, int general)
    {
        _most = most;
        _general = general;
        _root = new Node3D { Name = "Notebook", Visible = false };
        parent.AddChild(_root);
        _vp = new SubViewport { Size = new Vector2I(PW, PH), Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _root.AddChild(_vp);
        _page = new PageDraw { Book = this, Size = new Vector2(PW, PH) };
        _vp.AddChild(_page);
        var cover = new StandardMaterial3D { AlbedoColor = Place.Hex(0x2f3b2a), Roughness = 0.85f };
        var paper = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = _vp.GetTexture(), TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic };
        _mats = new[] { cover, paper };
        _root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(W + 0.012f, H + 0.012f, 0.004f) }, MaterialOverride = cover, Position = new Vector3(0, 0, -0.004f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        _root.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(W, H) }, MaterialOverride = paper, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public void Toggle() => _desk = !_desk;

    /// <summary>VR, each frame: a grip pressed at the breast pocket takes it; held while held. Which hands are its own.</summary>
    public bool[] UpdateXR(Camera3D eye, Vector3[] grips, bool[] gripDown)
    {
        var busy = new bool[2];
        var pocket = Pocket(eye);
        for (int h = 0; h < 2; h++)
        {
            bool down = gripDown[h], pressed = down && !_gripWas[h];
            _gripWas[h] = down;
            if (!down) { if (_hand == h) _hand = -1; continue; }
            if (pressed && _hand < 0 && grips[h].DistanceTo(pocket) < POCKET_REACH) _hand = h;
            busy[h] = _hand == h;
        }
        return busy;
    }

    public static Vector3 Pocket(Camera3D eye)
    {
        var e = eye.GlobalTransform;
        var flat = -e.Basis.Z;
        flat.Y = 0;
        flat = flat.LengthSquared() > 1e-6f ? flat.Normalized() : Vector3.Forward;
        return e.Origin + Vector3.Down * POCKET_DOWN + flat * POCKET_AHEAD;
    }

    /// <summary>Each frame: placed while it is out, and its page written if what it says has changed.</summary>
    public void Draw(Camera3D eye, bool xr, Vector3[] grips, List<Rumour> tips)
    {
        bool desk = !xr && _desk, hand = xr && _hand >= 0;
        _root.Visible = desk || hand;
        if (!_root.Visible) return;
        string key = "";
        foreach (var r in tips) key += r.id + (r.found ? "+" : "-");
        if (key != _written)
        {
            _written = key;
            _tips.Clear();
            for (int i = tips.Count - 1; i >= 0 && _tips.Count < _most; i--) _tips.Add(tips[i]);
            _page.QueueRedraw();
            _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        for (int i = 0; i < 2; i++) { _mats[i].NoDepthTest = desk; _mats[i].RenderPriority = desk ? 31 + i : 0; }
        var e = eye.GlobalTransform;
        if (desk) _root.GlobalTransform = new Transform3D(e.Basis * new Basis(Vector3.Right, -0.2f), e.Origin + e.Basis * new Vector3(0.07f, -0.04f, -0.36f));
        else
        {
            // Held by its foot, its page to the eyes.
            var g = grips[_hand];
            var toEye = (e.Origin - g).Normalized();
            var up = (Vector3.Up - toEye * toEye.Dot(Vector3.Up)).Normalized();
            _root.GlobalTransform = new Transform3D(Basis.LookingAt(-toEye, up), g + up * (H * 0.5f - 0.01f) + toEye * 0.03f);
        }
    }

    void Write(CanvasItem c)
    {
        var font = Hand();
        const int line = 57;
        c.DrawRect(new Rect2(0, 0, PW, PH), Place.Hex(0xf3ecd6));
        for (int y = 114; y < PH; y += line) c.DrawLine(new Vector2(0, y), new Vector2(PW, y), new Color(0.35f, 0.47f, 0.67f, 0.35f), 2);
        c.DrawLine(new Vector2(69, 0), new Vector2(69, PH), new Color(0.75f, 0.24f, 0.2f, 0.5f), 2);
        var pencil = Place.Hex(0x3a3a40);
        c.DrawString(font, new Vector2(84, 90), $"Heard on {_general}", HorizontalAlignment.Left, -1, 50, pencil);
        float at = 114 + line - 12;
        void Wrap(string text, int size, Color col)
        {
            string row = "";
            void Put() { if (row != "" && at < PH - 14) c.DrawString(font, new Vector2(84, at), row, HorizontalAlignment.Left, -1, size, col); at += line; }
            foreach (var word in text.Split(' '))
            {
                string next = row == "" ? word : row + " " + word;
                if (row != "" && font.GetStringSize(next, HorizontalAlignment.Left, -1, size).X > PW - 20 - 84) { Put(); row = word; }
                else row = next;
            }
            Put();
        }
        if (_tips.Count == 0) Wrap($"Nothing yet. Word of old trucks comes over channel {_general}: a cab's radio, or the barn's switched on.", 38, pencil with { A = 0.65f });
        foreach (var t in _tips)
        {
            if (at >= PH - 14) break;
            float top = at;
            var col = pencil with { A = t.found ? 0.5f : 1 };
            Wrap(t.title, 43, col);
            Wrap(t.text, 36, col);
            if (!t.found) continue;
            var tick = Place.Hex(0x2f6b2a);
            c.DrawLine(new Vector2(16, top - 16), new Vector2(32, top), tick, 7);
            c.DrawLine(new Vector2(32, top), new Vector2(58, top - 38), tick, 7);
        }
    }

    static Font _font;
    /// <summary>The engine's own lettering leant over a little: a pencil's, near enough.</summary>
    public static Font Hand() => _font ??= new FontVariation { BaseFont = ThemeDB.FallbackFont, VariationTransform = new Transform2D(new Vector2(1, 0), new Vector2(0.18f, 1), Vector2.Zero), VariationEmbolden = 0.25f };
}
