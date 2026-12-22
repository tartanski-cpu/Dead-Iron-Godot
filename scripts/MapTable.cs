using Godot;
using System;

namespace DeadIron;

/// <summary>
/// YOUR MAP, ROLLED OUT AS A TABLE (the web game's map table, change sets 277, 294 and 304: a plan board
/// with `table` and `owner` set). The same printed sheet as the map in hand (data/places/&lt;id&gt;/map.jpg),
/// 1.2 m a side on a folding table, north to north, with your red arrow on it; zoomed in, a part of the
/// sheet fills it (shaders/paper_map.gdshader's view_rect: the arrow keeps its size).
///
/// Desktop, on foot: G lays it out a step ahead of you (again: rolled up, wherever you are). The mouse
/// wheel while you look at the sheet zooms in and out about the place you look at; the buttons on its edge
/// (-, +, ROLL UP) are clicked; + and - zoom about your arrow while it is on the part shown.
/// Headset: with the map in hand, its trigger lays it out ahead of you. A grip on the sheet drags it about
/// (zoomed in); a trigger with the hand at a button presses it.
/// Draws, while out: 4 (the sheet, the table, its button strip, their lettering).
/// Not yet (the web's): lines drawn with the pencil and measured, the photo side, the rumours on it.
/// </summary>
public sealed class MapTable
{
    readonly MapHands _maps;
    readonly Func<float, float, float> _ground;
    readonly Node3D _root;
    readonly MeshInstance3D _sheet;
    readonly ShaderMaterial _mat;
    readonly Node3D _strip;

    /// <summary>The sheet's side, the table's height and how far ahead it is laid (m), the web's CONFIG.plan.map near enough.</summary>
    public const float SIDE = 1.2f, HEIGHT = 0.82f, AHEAD = 1.15f;
    /// <summary>How far in it zooms (the part of the sheet shown, at least), each step's factor.</summary>
    const float LEAST = 1f / 16, STEP = 0.5f;
    /// <summary>The buttons: their size (m) and centres along the strip (m from its middle).</summary>
    static readonly float[] BUTTON_AT = { -0.36f, -0.18f, 0.24f };
    static readonly float[] BUTTON_W = { 0.13f, 0.13f, 0.3f };
    const float BUTTON_D = 0.09f, BUTTON_H = 0.025f;
    /// <summary>VR: how near a hand must be to a button, to the sheet (m).</summary>
    const float HAND_REACH = 0.08f;

    // The part of the sheet shown: its top left corner and its span (uv).
    float _cx, _cy, _span = 1;
    bool _out;
    readonly bool[] _trigWas = new bool[2], _gripWas = new bool[2];
    int _dragHand = -1;
    Vector2 _dragFrom, _markUv = new(0.5f, 0.5f);

    public bool Out => _out;
    public float Span => _span;

    public MapTable(Node parent, MapHands maps, Func<float, float, float> ground)
    {
        _maps = maps;
        _ground = ground;
        _root = new Node3D { Name = "MapTable", Visible = false };
        parent.AddChild(_root);
        // (Unshaded, as the map in hand: the print reads the same by day; the arrow drawn twice its size in hand, the table being twice as far.)
        _mat = maps.NewSheetMaterial(lit: false);
        if (_mat != null) _mat.SetShaderParameter("mark_size", (float)_mat.GetShaderParameter("mark_size") * 2.2f);
        // (The sheet lies face up, its top (v = 0) to the north, world -Z.)
        _sheet = new MeshInstance3D
        {
            Name = "Sheet", Mesh = new QuadMesh { Size = new Vector2(SIDE, SIDE), Orientation = PlaneMesh.OrientationEnum.Y },
            MaterialOverride = _mat, Position = new Vector3(0, HEIGHT + 0.002f, 0),
        };
        _root.AddChild(_sheet);

        // The table: a board a little bigger than the sheet, four legs, and the strip of buttons on one edge.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var wood = new Color(0.42f, 0.32f, 0.21f);
        var leg = new Color(0.25f, 0.24f, 0.22f);
        float b = SIDE / 2 + 0.05f;
        Box(st, new Vector3(0, HEIGHT - 0.018f, 0), new Vector3(2 * b, 0.036f, 2 * b), wood);
        foreach (var (x, z) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            Box(st, new Vector3(x * (b - 0.06f), (HEIGHT - 0.036f) / 2, z * (b - 0.06f)), new Vector3(0.04f, HEIGHT - 0.036f, 0.04f), leg);
        // (The strip: in its own frame, along x, toward +z the player's side; placed on the edge nearest you when laid.)
        _strip = new Node3D { Name = "Buttons" };
        _root.AddChild(_strip);
        var bs = new SurfaceTool();
        bs.Begin(Mesh.PrimitiveType.Triangles);
        Box(bs, new Vector3(0, 0, 0), new Vector3(SIDE * 0.75f, 0.03f, BUTTON_D + 0.04f), wood * 0.8f);
        for (int i = 0; i < 3; i++)
            Box(bs, new Vector3(BUTTON_AT[i], 0.015f + BUTTON_H / 2, 0), new Vector3(BUTTON_W[i], BUTTON_H, BUTTON_D), i == 2 ? new Color(0.55f, 0.18f, 0.12f) : new Color(0.16f, 0.17f, 0.15f));
        bs.GenerateNormals();
        st.GenerateNormals();
        var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f };
        // (Table and strip one mesh would be one draw: the strip turns with you, so it is the table's child mesh merged here by hand.)
        _root.AddChild(new MeshInstance3D { Name = "Table", Mesh = st.Commit(), MaterialOverride = mat });
        _strip.AddChild(new MeshInstance3D { Mesh = bs.Commit(), MaterialOverride = mat });
        var words = new Label3D
        {
            Text = "−            +                    ROLL UP", FontSize = 48, PixelSize = 0.0011f, Shaded = true, OutlineSize = 0,
            Modulate = new Color(0.95f, 0.92f, 0.82f), Position = new Vector3(-0.005f, 0.015f + BUTTON_H + 0.002f, 0),
            RotationDegrees = new Vector3(-90, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
        };
        _strip.AddChild(words);
    }

    /// <summary>Laid out on the ground a step ahead of the eyes, north to north, its buttons on your side. False on a place with no sheet.</summary>
    public bool Lay(Vector3 eye, Vector3 look)
    {
        if (_mat == null) return false;
        look.Y = 0;
        look = look.LengthSquared() > 1e-6f ? look.Normalized() : Vector3.Forward;
        var at = eye + look * AHEAD;
        at.Y = _ground(at.X, at.Z);
        _root.Position = at;
        // The strip on the edge you face from: of the four edges, the one most toward you.
        var toYou = -look;
        float yaw = MathF.Round(MathF.Atan2(toYou.X, toYou.Z) / (MathF.PI / 2)) * (MathF.PI / 2);
        var side = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        _strip.Transform = new Transform3D(new Basis(Vector3.Up, yaw), side * (SIDE / 2 + 0.05f + (BUTTON_D + 0.04f) / 2) + Vector3.Up * (HEIGHT - 0.035f));
        _cx = 0; _cy = 0; _span = 1;
        _out = true;
        _root.Visible = true;
        Apply();
        return true;
    }

    public void RollUp()
    {
        _out = false;
        _root.Visible = false;
        _dragHand = -1;
    }

    /// <summary>Zoom in (dir +1) or out (-1) about a place on the sheet as shown (uv of the table's face, 0..1); null: its middle.</summary>
    public void Zoom(int dir, Vector2? about = null)
    {
        // (By the buttons: about your arrow while it is on the part shown, else the middle.)
        var mine = (_markUv - new Vector2(_cx, _cy)) / _span;
        var a = about ?? (mine.X is > 0 and < 1 && mine.Y is > 0 and < 1 ? mine : new Vector2(0.5f, 0.5f));
        // The sheet's point under `a` stays under it.
        var p = new Vector2(_cx, _cy) + a * _span;
        float span = Math.Clamp(dir > 0 ? _span * STEP : _span / STEP, LEAST, 1);
        _cx = p.X - a.X * span;
        _cy = p.Y - a.Y * span;
        _span = span;
        Apply();
    }

    void Apply()
    {
        _cx = Math.Clamp(_cx, 0, 1 - _span);
        _cy = Math.Clamp(_cy, 0, 1 - _span);
        _mat.SetShaderParameter("view_rect", new Vector3(_cx, _cy, _span));
        Marks?.Shown(new Vector3(_cx, _cy, _span));
    }

    /// <summary>A point in the world over the sheet: its place on the table's face (uv 0..1), or null off it.</summary>
    Vector2? FaceUv(Vector3 p)
    {
        var l = p - (_root.Position + Vector3.Up * HEIGHT);
        float u = l.X / SIDE + 0.5f, v = l.Z / SIDE + 0.5f;
        return u is >= 0 and <= 1 && v is >= 0 and <= 1 ? new Vector2(u, v) : null;
    }

    /// <summary>Where a line of sight meets the table's top (within `reach`), or null.</summary>
    Vector3? Hit(Vector3 eye, Vector3 look, float reach = 3.5f)
    {
        float top = _root.Position.Y + HEIGHT;
        if (look.Y > -1e-3f) return null;
        float t = (top - eye.Y) / look.Y;
        return t > 0 && t < reach ? eye + look * t : null;
    }

    /// <summary>Which button (0 -, 1 +, 2 roll up) a point is at, or -1.</summary>
    int ButtonAt(Vector3 p, float slack)
    {
        var l = _strip.Transform.AffineInverse() * (p - _root.Position);
        if (MathF.Abs(l.Z) > BUTTON_D / 2 + slack || l.Y < -0.03f || l.Y > 0.08f + slack) return -1;
        for (int i = 0; i < 3; i++) if (MathF.Abs(l.X - BUTTON_AT[i]) < BUTTON_W[i] / 2 + slack) return i;
        return -1;
    }

    void Press(int i)
    {
        if (i == 0) Zoom(-1);
        else if (i == 1) Zoom(1);
        else if (i == 2) RollUp();
    }

    /// <summary>Desktop: the click, looking at a button. True if it took it.</summary>
    public bool DeskClick(Vector3 eye, Vector3 look)
    {
        if (!_out) return false;
        // (The strip's top is a little below the sheet's: meet its plane.)
        float top = _root.Position.Y + HEIGHT - 0.035f + 0.015f + BUTTON_H;
        if (look.Y > -1e-3f) return false;
        float t = (top - eye.Y) / look.Y;
        if (t <= 0 || t > 3.5f) return false;
        int i = ButtonAt(eye + look * t, 0.01f);
        if (i < 0) return false;
        Press(i);
        return true;
    }

    /// <summary>Desktop: the mouse wheel while looking at the sheet zooms about where you look. True if it took it.</summary>
    public bool DeskWheel(Vector3 eye, Vector3 look, int dir)
    {
        if (!_out || Hit(eye, look) is not Vector3 p || FaceUv(p) is not Vector2 uv) return false;
        Zoom(dir, uv);
        return true;
    }

    /// <summary>
    /// VR, each frame: the map in hand laid out by its trigger; a trigger at a button presses it; a grip on
    /// the sheet drags it. Returns which hands it has (the rest leave them alone).
    /// </summary>
    public bool[] UpdateXR(Camera3D eye, Vector3[] grips, bool[] tracked, bool[] gripDown, bool[] trigDown)
    {
        var busy = new bool[2];
        for (int h = 0; h < 2; h++)
        {
            bool tp = trigDown[h] && !_trigWas[h], gp = gripDown[h] && !_gripWas[h];
            _trigWas[h] = trigDown[h];
            _gripWas[h] = gripDown[h];
            if (!tracked[h]) continue;
            if (tp && _maps.MapHand == h)
            {
                var e = eye.GlobalTransform;
                if (Lay(e.Origin, -e.Basis.Z)) _maps.PutAwayMap();
                busy[h] = true;
                continue;
            }
            if (!_out) continue;
            int bi = ButtonAt(grips[h], HAND_REACH * 0.5f);
            if (bi >= 0) { busy[h] = true; if (tp) Press(bi); continue; }
            var over = grips[h] - (_root.Position + Vector3.Up * HEIGHT);
            if (_dragHand == h)
            {
                if (!gripDown[h]) { _dragHand = -1; continue; }
                if (FaceUv(grips[h]) is Vector2 uv)
                {
                    // The sheet follows the hand: what was under it stays under it.
                    var d = uv - _dragFrom;
                    _cx -= d.X * _span; _cy -= d.Y * _span;
                    _dragFrom = uv;
                    Apply();
                }
                busy[h] = true;
            }
            else if (gp && over.Y > -0.03f && over.Y < HAND_REACH && FaceUv(grips[h]) is Vector2 uv0)
            {
                _dragHand = h;
                _dragFrom = uv0;
                busy[h] = true;
            }
        }
        return busy;
    }

    /// <summary>Each frame while out: your arrow on it (web frame x, z; heading rad, 0 north, + to the west).</summary>
    public void Mark(float x, float z, float heading)
    {
        if (!_out) return;
        Marks?.Update();
        _markUv = _maps.Uv(x, z);
        _mat.SetShaderParameter("mark_at", _markUv);
        _mat.SetShaderParameter("heading", heading);
    }

    /// <summary>The radio's tips on it (scripts/RumourWorld.cs), or null.</summary>
    public MapMarks Marks { get; private set; }
    public void TakeMarks() { if (_mat != null) Marks = new MapMarks(_root, _maps, _mat); }

    /// <summary>The table's place (for pictures and checks).</summary>
    public Vector3 At => _root.Position;

    static void Box(SurfaceTool st, Vector3 c, Vector3 size, Color col)
    {
        st.SetColor(col);
        var h = size / 2;
        Vector3 P(int i) => c + new Vector3((i & 1) != 0 ? h.X : -h.X, (i & 2) != 0 ? h.Y : -h.Y, (i & 4) != 0 ? h.Z : -h.Z);
        int[][] faces = { new[] { 1, 3, 7, 5 }, new[] { 4, 6, 2, 0 }, new[] { 2, 6, 7, 3 }, new[] { 0, 1, 5, 4 }, new[] { 5, 7, 6, 4 }, new[] { 0, 2, 3, 1 } };
        foreach (var f in faces)
        {
            st.AddVertex(P(f[0])); st.AddVertex(P(f[2])); st.AddVertex(P(f[1]));
            st.AddVertex(P(f[0])); st.AddVertex(P(f[3])); st.AddVertex(P(f[2]));
        }
    }
}
