using Godot;
using System;

namespace DeadIron;

/// <summary>
/// YOUR PAPER MAP AND HAND COMPASS (the web game's view/paperMap.ts and view/compass.ts, carried things
/// of your own, not in the world). The sheet is the web game's own print of the place
/// (data/places/&lt;id&gt;/map.jpg, made by tools/export/maps.cjs): contours, tracks on their pale band,
/// footpaths dotted, the real names, the rose in its corner. A red arrow on it is where you are and the
/// way you face (shaders/paper_map.gdshader: one draw call). The compass's card swings to north (world
/// -Z, the maps' grid north) as a card on a pivot in liquid does (`Swing`).
///
/// Desktop: M holds the map up before your eyes (again: put away), K the compass, on foot and in the seat.
/// Headset: a grip with the hand reached over your shoulder, behind your head, takes the map out; a grip
/// at your belt, the compass. Held while the grip is held; let go, it is put away.
/// Drawn only while out: the map one draw call, the compass two.
/// </summary>
public sealed class MapHands
{
    readonly Node3D _root;
    readonly MeshInstance3D _sheet;
    readonly ShaderMaterial _sheetMat;
    readonly Node3D _compass;
    readonly MeshInstance3D _card;
    readonly Swing _swing = new();
    readonly float _ox, _oz;
    // (The sheet's layout, as the web printed it: map.json.)
    readonly float _size, _scale, _offX, _offZ, _sizeX, _sizeZ;
    public readonly bool HasMap;

    /// <summary>Sizes (m): the sheet held on desktop, in a VR hand; the compass's radius (the web's CONFIG.map, CONFIG.compass).</summary>
    const float DESK_SHEET = 0.62f, DESK_AWAY = 0.5f, HAND_SHEET = 0.42f, RADIUS = 0.036f;
    /// <summary>VR: where the map and compass are taken from (m from the eyes), and how near the hand must be.</summary>
    const float SHOULDER_BACK = 0.16f, SHOULDER_REACH = 0.26f, BELT_DOWN = 0.6f, BELT_AHEAD = 0.12f, BELT_REACH = 0.18f;

    bool _deskMap, _deskCompass;
    /// <summary>VR: which hand has the map, the compass (-1 none).</summary>
    int _mapHand = -1, _compassHand = -1;
    readonly bool[] _gripWas = new bool[2];

    public bool MapOut => _deskMap || _mapHand >= 0;
    public bool CompassOut => _deskCompass || _compassHand >= 0;

    public MapHands(Node parent, Place place)
    {
        _root = new Node3D { Name = "MapHands" };
        parent.AddChild(_root);
        if (place != null)
        {
            _ox = place.Ox;
            _oz = place.Oz;
            string dir = $"res://data/places/{place.Id}";
            if (Godot.FileAccess.FileExists(dir + "/map.json") && ResourceLoader.Exists(dir + "/map.jpg"))
            {
                var m = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString(dir + "/map.json")).RootElement;
                float F(string k) => (float)m.GetProperty(k).GetDouble();
                _size = F("size"); _scale = F("scale"); _offX = F("offX"); _offZ = F("offZ"); _sizeX = F("sizeX"); _sizeZ = F("sizeZ");
                float mark = F("mark");
                var code = ResourceLoader.Load<Shader>("res://shaders/paper_map.gdshader").Code;
                _sheetMat = new ShaderMaterial { Shader = new Shader { Code = code } };
                _sheetMat.SetShaderParameter("sheet", ResourceLoader.Load<Texture2D>(dir + "/map.jpg"));
                _sheetMat.SetShaderParameter("mark_size", mark);
                _sheet = new MeshInstance3D { Name = "PaperMap", Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = _sheetMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                _root.AddChild(_sheet);
                HasMap = true;
            }
        }

        // The compass: its olive case and the red marks on its rim one mesh, its card another.
        _compass = new Node3D { Name = "HandCompass", Visible = false };
        _root.AddChild(_compass);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Cyl(st, RADIUS, RADIUS * 1.02f, -0.011f, 0.003f, 28, new Color(0.247f, 0.275f, 0.196f));
        Cyl(st, RADIUS * 0.94f, RADIUS * 0.94f, 0.003f, 0.0042f, 28, new Color(0.133f, 0.145f, 0.114f));
        Box(st, new Vector3(0, 0.006f, -RADIUS * 0.93f), new Vector3(0.004f, 0.003f, RADIUS * 0.22f), new Color(0.784f, 0.157f, 0.118f));
        Box(st, new Vector3(0, 0.006f, RADIUS * 0.96f), new Vector3(0.004f, 0.003f, RADIUS * 0.12f), new Color(0.784f, 0.157f, 0.118f));
        st.GenerateNormals();
        var caseMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.8f };
        _compass.AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = caseMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        var cardTex = ResourceLoader.Exists("res://data/compass/card.png") ? ResourceLoader.Load<Texture2D>("res://data/compass/card.png") : null;
        var cardMat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = cardTex, AlbedoColor = cardTex == null ? new Color(0.95f, 0.94f, 0.89f) : Colors.White, Roughness = 0.7f, TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic };
        _card = new MeshInstance3D { Mesh = Disc(RADIUS * 0.88f, 0.0045f, 40), MaterialOverride = cardMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _compass.AddChild(_card);
        _deskMats = new BaseMaterial3D[] { caseMat, cardMat };
    }
    readonly BaseMaterial3D[] _deskMats;

    // ---- desktop ----

    /// <summary>M: the map up before the eyes, or put away. False when this place has no printed map.</summary>
    public bool ToggleMap()
    {
        if (!HasMap) return false;
        _deskMap = !_deskMap;
        return true;
    }

    /// <summary>K: the compass held up, or put away.</summary>
    public void ToggleCompass()
    {
        _deskCompass = !_deskCompass;
        if (_deskCompass) _swing.Reset();
    }

    // ---- headset ----

    /// <summary>
    /// VR, each frame: a grip pressed over the shoulder takes the map, at the belt the compass; held while
    /// held. Returns which hands are the map's or the compass's (the rest of the hands leave them alone).
    /// `beltBlocked`: hands whose grip at the belt is for something else (in the seat, a hand by her handbrake
    /// or gear stick: those sit low, where your belt is).
    /// </summary>
    public bool[] UpdateXR(Camera3D eye, Vector3[] grips, bool[] gripDown, bool[] beltBlocked = null)
    {
        var busy = new bool[2];
        var e = eye.GlobalTransform;
        var flat = -e.Basis.Z;
        flat.Y = 0;
        flat = flat.LengthSquared() > 1e-6f ? flat.Normalized() : Vector3.Forward;
        var shoulder = e.Origin - flat * SHOULDER_BACK + Vector3.Up * 0.02f;
        var belt = e.Origin + Vector3.Down * BELT_DOWN + flat * BELT_AHEAD;
        for (int h = 0; h < 2; h++)
        {
            bool down = gripDown[h], pressed = down && !_gripWas[h];
            _gripWas[h] = down;
            if (!down)
            {
                if (_mapHand == h) _mapHand = -1;
                if (_compassHand == h) _compassHand = -1;
                continue;
            }
            if (pressed && _mapHand < 0 && HasMap && grips[h].DistanceTo(shoulder) < SHOULDER_REACH) _mapHand = h;
            else if (pressed && _compassHand < 0 && beltBlocked?[h] != true && grips[h].DistanceTo(belt) < BELT_REACH) { _compassHand = h; _swing.Reset(); }
            busy[h] = _mapHand == h || _compassHand == h;
        }
        return busy;
    }

    /// <summary>The places a grip takes them from (VR), for the checks: over the shoulder, at the belt.</summary>
    public (Vector3 shoulder, Vector3 belt) Pockets(Camera3D eye)
    {
        var e = eye.GlobalTransform;
        var flat = -e.Basis.Z;
        flat.Y = 0;
        flat = flat.LengthSquared() > 1e-6f ? flat.Normalized() : Vector3.Forward;
        return (e.Origin - flat * SHOULDER_BACK + Vector3.Up * 0.02f, e.Origin + Vector3.Down * BELT_DOWN + flat * BELT_AHEAD);
    }

    // ---- each frame ----

    /// <summary>Places what is out, marks where you are on the sheet and swings the card.</summary>
    public void Draw(Camera3D eye, bool xr, Vector3[] grips, Basis[] hands, double dt)
    {
        var e = eye.GlobalTransform;
        if (_sheet != null)
        {
            bool desk = !xr && _deskMap, hand = xr && _mapHand >= 0;
            _sheet.Visible = desk || hand;
            if (_sheet.Visible)
            {
                Marks?.Update();
                SetOnTop(_sheetMat, desk);
                if (desk)
                {
                    _sheet.GlobalTransform = new Transform3D(e.Basis.Scaled(Vector3.One * DESK_SHEET), e.Origin + e.Basis * new Vector3(0, -0.02f, -DESK_AWAY));
                }
                else
                {
                    // Held up by its foot in the hand, its face to the eyes.
                    var g = grips[_mapHand];
                    var toEye = (e.Origin - g).Normalized();
                    var up = (Vector3.Up - toEye * toEye.Dot(Vector3.Up)).Normalized();
                    var at = g + up * (HAND_SHEET * 0.5f - 0.03f) + toEye * 0.02f;
                    _sheet.GlobalTransform = new Transform3D(Basis.LookingAt(-toEye, up).Scaled(Vector3.One * HAND_SHEET), at);
                }
                // You are here: your eyes' place and the way you face (in a seat, so is she).
                var fw = -e.Basis.Z;
                Mark(e.Origin.X + _ox, e.Origin.Z + _oz, MathF.Atan2(-fw.X, -fw.Z));
            }
        }
        bool cDesk = !xr && _deskCompass, cHand = xr && _compassHand >= 0;
        _compass.Visible = cDesk || cHand;
        if (_compass.Visible)
        {
            foreach (var m in _deskMats) { m.NoDepthTest = cDesk; m.RenderPriority = cDesk ? 30 : 0; }
            if (cDesk)
            {
                // Before the eyes, low and to the left, tipped toward you (the web's compass.hand.desk).
                var b = e.Basis * new Basis(Vector3.Right, 0.95f);
                _compass.GlobalTransform = new Transform3D(b, e.Origin + e.Basis * new Vector3(-0.1f, -0.11f, -0.3f));
            }
            else
            {
                // Flat in the palm, a little ahead of the fist, its face turned up to you.
                var b = hands[_compassHand] * new Basis(Vector3.Right, -0.5f);
                _compass.GlobalTransform = new Transform3D(b, grips[_compassHand] + hands[_compassHand] * new Vector3(0, 0.03f, -0.07f));
            }
            _card.Rotation = new Vector3(0, (float)_swing.Step(NorthTurn(_compass.GlobalBasis), dt), 0);
        }
    }

    /// <summary>The arrow at a place of the web's frame (x, z), facing `heading` (rad about +y; 0 north).</summary>
    public void Mark(float x, float z, float heading)
    {
        if (_sheetMat == null) return;
        _sheetMat.SetShaderParameter("mark_at", Uv(x, z));
        _sheetMat.SetShaderParameter("heading", heading);
    }

    /// <summary>Where a place of the web's frame (x, z) is on the sheet (uv: across, down), kept on it.</summary>
    public Vector2 Uv(float x, float z)
    {
        float hx = _sizeX / 2, hz = _sizeZ / 2;
        return new Vector2((_offX + (Math.Clamp(x, -hx, hx) + hx) / _scale) / _size, (_offZ + (Math.Clamp(z, -hz, hz) + hz) / _scale) / _size);
    }

    /// <summary>The same, not kept on it (a wedge that runs off the edge).</summary>
    public Vector2 UvFree(float x, float z) => new((_offX + (x + _sizeX / 2) / _scale) / _size, (_offZ + (z + _sizeZ / 2) / _scale) / _size);

    /// <summary>The radio's tips on this sheet (scripts/RumourWorld.cs), or null: none on this place.</summary>
    public MapMarks Marks { get; private set; }
    public void TakeMarks() { if (HasMap) Marks = new MapMarks(_root, this, _sheetMat); }

    /// <summary>A new material of the sheet (for your map rolled out as a table, scripts/MapTable.cs), lit or not.</summary>
    public ShaderMaterial NewSheetMaterial(bool lit)
    {
        if (_sheetMat == null) return null;
        var code = (_plain ?? (Shader)_sheetMat.Shader).Code;
        if (lit) code = code.Replace("render_mode unshaded, cull_disabled;", "render_mode cull_disabled;");
        var m = new ShaderMaterial { Shader = new Shader { Code = code } };
        foreach (var k in new[] { "sheet", "mark_size" }) m.SetShaderParameter(k, _sheetMat.GetShaderParameter(k));
        return m;
    }

    /// <summary>The scene's frame to the web's (x, z), as the sheet's layout is in it.</summary>
    public Vector2 Origin => new(_ox, _oz);

    /// <summary>Which VR hand has the map in it (-1 none); put it away (it is laid out as a table).</summary>
    public int MapHand => _mapHand;
    public void PutAwayMap() { _mapHand = -1; _deskMap = false; }

    /// <summary>Shown now (for the checks and pictures).</summary>
    public bool SheetShown => _sheet?.Visible == true;
    public bool CompassShown => _compass.Visible;
    public float CardAngle => _card.Rotation.Y;

    bool _onTop;
    Shader _plain, _over;
    void SetOnTop(ShaderMaterial m, bool on)
    {
        if (_plain == null) { _plain = (Shader)m.Shader; _over = new Shader { Code = _plain.Code.Replace("render_mode unshaded, cull_disabled;", "render_mode unshaded, cull_disabled, depth_test_disabled;") }; _onTop = false; }
        if (on == _onTop) return;
        _onTop = on;
        m.Shader = on ? _over : _plain;
        m.RenderPriority = on ? 30 : 0;
    }

    /// <summary>
    /// Which way a card under a frame turned `world` must turn about the frame's own up for its north
    /// mark (its -Z) to point at north (world -Z) laid into its plane; null when north is nearly along
    /// the pin (the web's northTurn).
    /// </summary>
    public static double? NorthTurn(Basis world)
    {
        var v = world.Orthonormalized().Inverse() * new Vector3(0, 0, -1);
        if (v.X * v.X + v.Z * v.Z < 0.01f) return null;
        return Math.Atan2(-v.X, -v.Z);
    }

    // ---- shapes ----

    static void Cyl(SurfaceTool st, float rTop, float rBot, float y0, float y1, int n, Color c)
    {
        st.SetColor(c);
        for (int i = 0; i < n; i++)
        {
            float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
            var b0 = new Vector3(MathF.Sin(a0) * rBot, y0, MathF.Cos(a0) * rBot);
            var b1 = new Vector3(MathF.Sin(a1) * rBot, y0, MathF.Cos(a1) * rBot);
            var t0 = new Vector3(MathF.Sin(a0) * rTop, y1, MathF.Cos(a0) * rTop);
            var t1 = new Vector3(MathF.Sin(a1) * rTop, y1, MathF.Cos(a1) * rTop);
            // (Godot's front faces wind clockwise as seen.)
            st.AddVertex(b0); st.AddVertex(t0); st.AddVertex(t1);
            st.AddVertex(b0); st.AddVertex(t1); st.AddVertex(b1);
            st.AddVertex(new Vector3(0, y1, 0)); st.AddVertex(t1); st.AddVertex(t0);
            st.AddVertex(new Vector3(0, y0, 0)); st.AddVertex(b0); st.AddVertex(b1);
        }
    }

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

    /// <summary>The card: a disc face up at height y, its picture's top at its -Z (north).</summary>
    static ArrayMesh Disc(float r, float y, int n)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetNormal(Vector3.Up);
        void V(float x, float z) { st.SetUV(new Vector2(x / r * 0.5f + 0.5f, z / r * 0.5f + 0.5f)); st.AddVertex(new Vector3(x, y, z)); }
        for (int i = 0; i < n; i++)
        {
            float a0 = i * Mathf.Tau / n, a1 = (i + 1) * Mathf.Tau / n;
            V(0, 0);
            V(MathF.Sin(a1) * r, MathF.Cos(a1) * r);
            V(MathF.Sin(a0) * r, MathF.Cos(a0) * r);
        }
        return st.Commit();
    }
}

/// <summary>A compass card on its pivot: a damped swing toward where it should point (the web's Swing, CONFIG.compass.swing).</summary>
public sealed class Swing
{
    public double Angle;
    double _rate;
    bool _fresh = true;
    public double Period = 1.1, Damping = 0.75;

    public double Step(double? want, double dt)
    {
        if (want == null) return Angle;
        if (_fresh || dt <= 0) { _fresh = false; _rate = 0; return Angle = want.Value; }
        double w = 2 * Math.PI / Period;
        double err = want.Value - Angle;
        err -= Math.Round(err / (2 * Math.PI)) * 2 * Math.PI;
        double left = Math.Min(dt, 0.1);
        while (left > 1e-6)
        {
            double h = Math.Min(left, 1.0 / 120);
            _rate += (w * w * err - 2 * Damping * w * _rate) * h;
            Angle += _rate * h;
            err -= _rate * h;
            left -= h;
        }
        return Angle;
    }

    public void Reset() => _fresh = true;
}
