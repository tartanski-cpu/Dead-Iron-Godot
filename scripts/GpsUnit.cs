using Godot;
using System;
using System.Collections.Generic;

namespace DeadIron;

/// <summary>
/// THE GPS ON THE DASH (the web game's view/gpsUnit.ts, CONFIG.gps): a small 1990s unit on every cab's
/// dash, a grey-green liquid crystal screen of big square pixels in four shades. The map turns under a
/// fixed arrow (her way is always up) and zooms out as she goes faster; the way she has come is a dotted
/// trail; along its top her speed, heading and height; a north ring in the corner; a scale; two zoom
/// buttons on its chin (- out, + in).
///
/// The chart (the whole place in the screen's shades) is the web game's own, printed by its page
/// (tools/export/maps.cjs: data/places/&lt;id&gt;/gps.u8.gzdata, one shade number a pixel). Each refresh
/// (`hz` a second, stepping as such a screen did) is drawn here into a 240 x 180 picture, on the CPU,
/// only while you are in her or near her (`awake` m). One draw call for the screen; the case is in her
/// merged body where her export has it (the Ranger's), else one more.
/// The radio's tips are dotted rings on it until she is found (`Tips`, scripts/RumourWorld.cs).
/// Not yet: the routes planned on map tables (the Godot game has none yet).
/// </summary>
public sealed class GpsUnit
{
    // The web's numbers (CONFIG.gps), read from the place's gps.json.
    readonly int _w = 240, _h = 180, _hz = 5;
    readonly float _awake = 12, _jump = 60, _near = 320, _far = 1200, _rangeSpeed = 15, _every = 8;
    readonly int _most = 600;
    readonly float[] _zoom = { 0.5f, 1, 2, 4, 8 };
    readonly byte[][] _shade = new byte[4][];
    // The chart.
    readonly byte[] _chart;
    readonly int _cw, _ch;
    readonly float _cell, _sizeX, _sizeZ, _ox, _oz;

    readonly Image _img;
    readonly byte[] _px;
    readonly ImageTexture _tex;
    readonly MeshInstance3D _screen;
    public readonly List<Control> Buttons = new();

    readonly List<Vector2> _trail = new();
    Vector3? _last;
    float _speed, _range, _since = 99, _shown;
    int _zoomAt = 1;

    /// <summary>How the unit stands on the dash: leant back and turned to the driver (the web's GPS_TURN, 'YXZ').</summary>
    static readonly Vector2 TURN = new(-0.35f, -0.3f);
    const float TOP = 0.0075f, CHIN = 0.055f, W_M = 0.2f, H_M = 0.15f;

    /// <summary>Whether a piece of her model is the exported unit's screen (a 240 x 180 picture, a few centimetres across): left out of her merged body, drawn here.</summary>
    public static bool IsScreen(MeshInstance3D mi)
    {
        if (mi.Mesh == null || mi.Mesh.GetSurfaceCount() != 1) return false;
        if (mi.GetActiveMaterial(0) is not BaseMaterial3D m || m.AlbedoTexture == null) return false;
        if (m.AlbedoTexture.GetWidth() != 240 || m.AlbedoTexture.GetHeight() != 180) return false;
        var s = mi.Mesh.GetAabb().Size;
        return s.X < 0.4f && s.Y < 0.4f && s.Z < 0.4f;
    }

    /// <summary>
    /// Where her model's own unit's screen is (her export was made with it hung in her: the Ranger's), as the
    /// frame of a 0.2 x 0.15 m quad in her body's frame; null when she has none.
    /// </summary>
    public static Transform3D? ExportedScreen(Node src)
    {
        foreach (var n in src.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (n is not MeshInstance3D mi || !IsScreen(mi)) continue;
            var v = mi.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (v.Length < 4) continue;
            var xf = TruckMerge.LocalTo(mi, src);
            // (three.js's plane: top left, top right, bottom left, bottom right.)
            Vector3 a = xf * v[0], b = xf * v[1], c = xf * v[2], d = xf * v[3];
            var right = b - a;
            var up = a - c;
            float k = right.Length() / W_M;
            var x = right.Normalized();
            var y = up.Normalized();
            return new Transform3D(new Basis(x, y, x.Cross(y)).Scaled(Vector3.One * k), (a + b + c + d) / 4);
        }
        return null;
    }

    /// <summary>
    /// The unit in her cab: `parent` her body (or her tipping cab), `bodyToParent` from her body's frame to it,
    /// `map` its place in her design frame (works.cab.map), `lettering` its scale, `designToBody` the offset.
    /// `exported`: her own exported unit's screen (ExportedScreen), else the case is drawn too.
    /// </summary>
    public GpsUnit(Place place, Node3D parent, Transform3D bodyToParent, Vector3 map, float lettering, Vector3 designToBody, Transform3D? exported, Action<string, double> emit)
    {
        string dir = $"res://data/places/{place.Id}";
        var j = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString(dir + "/gps.json")).RootElement;
        float F(string k) => (float)j.GetProperty(k).GetDouble();
        _cell = F("cell");
        _cw = j.GetProperty("width").GetInt32();
        _ch = j.GetProperty("height").GetInt32();
        _w = j.GetProperty("pixels")[0].GetInt32();
        _h = j.GetProperty("pixels")[1].GetInt32();
        _hz = j.GetProperty("hz").GetInt32();
        _awake = F("awake");
        _jump = F("jump");
        _near = (float)j.GetProperty("range")[0].GetDouble();
        _far = (float)j.GetProperty("range")[1].GetDouble();
        _rangeSpeed = F("rangeSpeed");
        _every = (float)j.GetProperty("trail").GetProperty("every").GetDouble();
        _most = j.GetProperty("trail").GetProperty("most").GetInt32();
        var z = j.GetProperty("zoom");
        _zoom = new float[z.GetArrayLength()];
        for (int i = 0; i < _zoom.Length; i++) _zoom[i] = (float)z[i].GetDouble();
        _zoomAt = Math.Max(0, Array.IndexOf(_zoom, 1f));
        for (int k = 0; k < 4; k++)
        {
            int c = j.GetProperty("shades")[k].GetInt32();
            _shade[k] = new[] { (byte)((c >> 16) & 255), (byte)((c >> 8) & 255), (byte)(c & 255), (byte)255 };
        }
        _chart = Place.Bytes(dir + "/gps.u8.gzdata");
        var meta = place.Meta;
        _sizeX = (float)meta.GetProperty("sizeX").GetDouble();
        _sizeZ = (float)meta.GetProperty("sizeZ").GetDouble();
        _ox = place.Ox;
        _oz = place.Oz;
        _range = _near;

        _px = new byte[_w * _h * 4];
        _img = Image.CreateFromData(_w, _h, false, Image.Format.Rgba8, _px);
        _tex = ImageTexture.CreateFromImage(_img);
        Blank();

        // The unit's frame in her body: at her works' place, leant back and turned, scaled by her lettering.
        // (Her own exported unit: its screen is drawn over where her export's was, and the case is hers already.)
        bool withCase = exported == null;
        var unit = new Transform3D(Basis.FromEuler(new Vector3(TURN.X, TURN.Y, 0)).Scaled(Vector3.One * lettering), map + designToBody);
        var xf = bodyToParent * (exported is { } ex ? ex * new Transform3D(Basis.Identity, new Vector3(0, 0, -0.0005f)) : unit);
        _screen = new MeshInstance3D
        {
            Name = "GpsScreen",
            Mesh = new QuadMesh { Size = new Vector2(W_M, H_M) },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = _tex, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = xf * new Transform3D(Basis.Identity, new Vector3(0, 0, 0.0005f)),
        };
        parent.AddChild(_screen);
        if (withCase)
        {
            parent.AddChild(new MeshInstance3D
            {
                Name = "GpsCase",
                Mesh = new BoxMesh { Size = new Vector3(W_M + 0.03f, H_M + TOP + CHIN, 0.035f) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Place.Hex(0x2c2e2b), Roughness = 0.8f },
                Transform = xf * new Transform3D(Basis.Identity, new Vector3(0, (TOP - CHIN) / 2, -0.019f)),
            });
            // Its zoom buttons on the chin: OUT then IN (the web's gpsButtons), worked as any button in her cab.
            float by = -H_M / 2 - CHIN / 2;
            float[] bx = { W_M / 2 - 0.075f, W_M / 2 - 0.028f };
            for (int k = 0; k < 2; k++)
            {
                var d = new ControlData
                {
                    id = k == 1 ? "gpsIn" : "gpsOut", channel = k == 1 ? "gpsIn" : "gpsOut", mesh = "gps" + k, type = "Button", mode = "pulse", size = 0.65,
                    label = k == 1 ? "GPS: zoom in" : "GPS: zoom out",
                    Root = xf * new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), new Vector3(bx[k], by, -0.0015f)),
                    MovingRest = new Transform3D(Basis.Identity, new Vector3(0, 0.024f * 0.65f, 0)),
                };
                var mesh = new CylinderMesh { TopRadius = 0.009f, BottomRadius = 0.0095f, Height = 0.008f, RadialSegments = 12, Rings = 1 };
                mesh.Material = new StandardMaterial3D { AlbedoColor = Place.Hex(0x8a8d86), Roughness = 0.7f };
                var am = new ArrayMesh();
                am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, mesh.GetMeshArrays());
                am.SurfaceSetMaterial(0, mesh.Material);
                var c = Control.Make(d, parent, new MeshInstance3D { Mesh = am, Name = "mesh" });
                c.Emit = emit;
                Buttons.Add(c);
            }
        }
    }

    /// <summary>The radio's tips (null: none on this place).</summary>
    public List<Sim.Rumour> Tips;

    /// <summary>A zoom button pressed (+1 in, -1 out): the next step, shown at once.</summary>
    public void Zoom(int dir)
    {
        _zoomAt = Math.Clamp(_zoomAt + Math.Sign(dir), 0, _zoom.Length - 1);
        _since = 99;
        _shown = 1.5f;
    }

    /// <summary>
    /// Each frame: `at` where she is (the scene's frame), `heading` her yaw (0 north, + to the west), `awake`
    /// whether you are in her or near her (else the screen keeps its last picture and costs nothing).
    /// </summary>
    public void Update(double dt, Vector3 at, float heading, Vector3 eye)
    {
        float x = at.X + _ox, z = at.Z + _oz;
        if (_last is { } l && new Vector2(x - l.X, z - l.Z).Length() > _jump) { _trail.Clear(); _last = null; _speed = 0; }
        int n = _trail.Count;
        if (n == 0 || (_trail[n - 1] - new Vector2(x, z)).Length() >= _every)
        {
            _trail.Add(new Vector2(x, z));
            if (_trail.Count > _most) _trail.RemoveAt(0);
        }
        _since += (float)dt;
        if (_since < 1f / _hz) return;
        if (eye.DistanceTo(_screen.GlobalPosition) > _awake) return;
        if (_last is { } p) _speed += (new Vector2(x - p.X, z - p.Z).Length() / Math.Max(1e-3f, Math.Min(_since, 1)) - _speed) * 0.5f;
        _last = new Vector3(x, at.Y, z);
        _since = 0;
        float want = (_near + (_far - _near) * Math.Min(1, _speed / _rangeSpeed)) / _zoom[_zoomAt];
        _range += (want - _range) * 0.35f;
        Draw(x, at.Y, z, heading);
    }

    // ---- the picture ----

    void Put(int i, int j, int k)
    {
        if ((uint)i >= (uint)_w || (uint)j >= (uint)_h) return;
        Buffer.BlockCopy(_shade[k], 0, _px, (j * _w + i) * 4, 4);
    }
    void Rect(int x, int y, int w, int h, int k) { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) Put(i, j, k); }

    void Blank()
    {
        Rect(0, 0, _w, _h, 0);
        Text("ACQUIRING SATELLITES", _w / 2, _h / 2, 1, 3, 0);
        Upload();
    }

    void Upload()
    {
        _img.SetData(_w, _h, false, Image.Format.Rgba8, _px);
        _tex.Update(_img);
    }

    void Draw(float x, float y, float z, float heading)
    {
        int bar = (int)Math.Round(_h * 0.13);
        float ax = _w / 2f, ay = bar + (_h - bar) * 0.66f;
        float perM = _w / _range;
        float cs = MathF.Cos(heading), sn = MathF.Sin(heading);
        // The map, turned so her way is up: each screen pixel back to the place (the web's canvas rotate(heading)).
        for (int j = bar; j < _h; j++)
        {
            float dy = (j + 0.5f - ay) / perM;
            for (int i = 0; i < _w; i++)
            {
                float dx = (i + 0.5f - ax) / perM;
                float wx = x + cs * dx + sn * dy, wz = z - sn * dx + cs * dy;
                int ci = (int)MathF.Floor((wx + _sizeX / 2) / _cell), cj = (int)MathF.Floor((wz + _sizeZ / 2) / _cell);
                int k = (uint)ci < (uint)_cw && (uint)cj < (uint)_ch ? _chart[cj * _cw + ci] : 0;
                Buffer.BlockCopy(_shade[k], 0, _px, (j * _w + i) * 4, 4);
            }
        }
        (float, float) ToScreen(Vector2 w)
        {
            float dx = (w.X - x) * perM, dz = (w.Y - z) * perM;
            return (ax + cs * dx - sn * dz, ay + sn * dx + cs * dz);
        }
        // The radio's tips: dotted rings, the middle of each wedge, until she is found (the web's gpsUnit.ts).
        if (Tips != null)
            foreach (var told in Tips)
            {
                if (told.found || told.from == null) continue;
                double b = (told.bearing[0] + told.bearing[1]) / 2 * Math.PI / 180, d = (told.dist[0] + told.dist[1]) / 2;
                var (rx, ry) = ToScreen(new Vector2((float)(told.from[0] + d * Math.Sin(b)), (float)(told.from[1] - d * Math.Cos(b))));
                float rad = (float)Math.Max(60, (told.dist[1] - told.dist[0]) / 2) * perM;
                // (Wholly off the screen, or round all of it: nothing to draw.)
                float to = new Vector2(rx - _w / 2f, ry - _h / 2f).Length();
                if (Math.Abs(to - rad) > _w) continue;
                int dots = Math.Clamp((int)(MathF.Tau * rad / 5), 12, 900);
                for (int k = 0; k < dots; k++)
                {
                    float q = k * MathF.Tau / dots;
                    int px = (int)(rx + MathF.Cos(q) * rad), py = (int)(ry + MathF.Sin(q) * rad);
                    if (py >= bar) { Put(px, py, 3); Put(px + 1, py, 3); Put(px, py + 1, 3); Put(px + 1, py + 1, 3); }
                }
            }
        // The way she has come: a dotted trail (2 px dots every 4 px).
        float carry = 0;
        for (int t = 1; t < _trail.Count; t++)
        {
            var (x0, y0) = ToScreen(_trail[t - 1]);
            var (x1, y1) = ToScreen(_trail[t]);
            float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            for (float s = carry; s < len; s += 4)
            {
                int px = (int)(x0 + (x1 - x0) * s / len), py = (int)(y0 + (y1 - y0) * s / len);
                if (py >= bar) { Put(px, py, 2); Put(px + 1, py, 2); Put(px, py + 1, 2); Put(px + 1, py + 1, 2); }
                carry = s + 4 - len;
            }
            if (len <= 0) continue;
        }
        // Her arrow, fixed, pointing up (outlined in the lightest shade).
        float a = Math.Max(8, MathF.Round(_w / 18f));
        var tip = new Vector2(ax, ay - a); var r = new Vector2(ax + a * 0.7f, ay + a * 0.7f); var notch = new Vector2(ax, ay + a * 0.25f); var lft = new Vector2(ax - a * 0.7f, ay + a * 0.7f);
        Kite(tip, r, notch, lft, 1.4f, 0);
        Kite(tip, r, notch, lft, 1f, 3);
        // North on a ring in the corner: where north is now, and a needle across it.
        int nr = (int)Math.Round(_h * 0.075);
        float nx = _w - nr - 4, ny = bar + nr + 4;
        for (int s = 0; s < 64; s++) { float q = s * Mathf.Tau / 64; Put((int)(nx + MathF.Cos(q) * nr), (int)(ny + MathF.Sin(q) * nr), 3); }
        float ux = MathF.Sin(heading), uy = -MathF.Cos(heading);
        Text("N", (int)(nx + ux * nr * 0.62f), (int)(ny + uy * nr * 0.62f), 1, 3, 0);
        for (float s = -0.85f; s <= 0.3f; s += 0.05f) if (s > 0 || ((int)(s * 20) % 2 == 0)) Put((int)(nx + ux * nr * s), (int)(ny + uy * nr * s), 3);
        // The strip along the top: speed, heading, height.
        Rect(0, 0, _w, bar, 3);
        int deg = (int)Math.Round(((-heading * 180 / Math.PI) % 360 + 360) % 360) % 360;
        string pts = new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }[(int)Math.Round(deg / 45.0) % 8];
        Text($"{Math.Round(_speed * 3.6)}KMH", 4, bar / 2, 2, 0, -1);
        Text($"{pts} {deg:000}", _w / 2, bar / 2, 2, 0, 0);
        Text($"{Math.Round(y)}M", _w - 4, bar / 2, 2, 0, 1);
        // The scale, bottom left.
        int nice = 50;
        foreach (var m in new[] { 50, 100, 200, 250, 500, 1000, 2000 }) if (m * perM <= _w * 0.3f) nice = m;
        int len2 = (int)Math.Round(nice * perM);
        Rect(6, _h - 7, len2, 2, 3);
        Rect(6, _h - 11, 1, 6, 3);
        Rect(6 + len2 - 1, _h - 11, 1, 6, 3);
        Text(nice >= 1000 ? $"{nice / 1000}KM" : $"{nice}M", 10 + len2, _h - 8, 1, 3, -1);
        // Over the zoom buttons: their signs; and the zoom for a moment after a press.
        Text("-", (int)((W_M / 2 - 0.075f + W_M / 2) / W_M * _w), _h - 8, 1, 3, 0);
        Text("+", (int)((W_M / 2 - 0.028f + W_M / 2) / W_M * _w), _h - 8, 1, 3, 0);
        if (_shown > 0)
        {
            _shown -= 1f / _hz;
            Text($"ZOOM X{_zoom[_zoomAt]}", _w - 6, bar + 4 + (int)Math.Round(_h * 0.15) + 12, 1, 3, 1);
        }
        Upload();
    }

    /// <summary>The arrow's kite (tip, right barb, notch, left barb) about its middle scaled by `grow`, filled in shade `k`.</summary>
    void Kite(Vector2 tip, Vector2 r, Vector2 notch, Vector2 l, float grow, int k)
    {
        var mid = new Vector2(tip.X, (tip.Y + r.Y) / 2);
        Vector2 G(Vector2 p) => mid + (p - mid) * grow;
        tip = G(tip); r = G(r); notch = G(notch); l = G(l);
        for (int j = (int)tip.Y - 1; j <= (int)Math.Max(r.Y, l.Y) + 1; j++)
            for (int i = (int)l.X - 1; i <= (int)r.X + 1; i++)
            {
                var p = new Vector2(i + 0.5f, j + 0.5f);
                if (InTri(p, tip, r, notch) || InTri(p, tip, notch, l)) Put(i, j, k);
            }
    }
    static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float S(Vector2 u, Vector2 v) => (v.X - u.X) * (p.Y - u.Y) - (v.Y - u.Y) * (p.X - u.X);
        float d1 = S(a, b), d2 = S(b, c), d3 = S(c, a);
        return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
    }

    // ---- lettering: a 5 x 7 pixel font, as such screens had ----

    internal static readonly Dictionary<char, string> FONT = new()
    {
        ['0'] = "01110100011001110101110011000101110", ['1'] = "00100011000010000100001000010001110",
        ['2'] = "01110100010000100010001000100011111", ['3'] = "11111000100010000010000011000101110",
        ['4'] = "00010001100101010010111110001000010", ['5'] = "11111100001111000001000011000101110",
        ['6'] = "00110010001000011110100011000101110", ['7'] = "11111000010001000100010000100001000",
        ['8'] = "01110100011000101110100011000101110", ['9'] = "01110100011000101111000010001001100",
        ['A'] = "01110100011000111111100011000110001", ['C'] = "01110100011000010000100001000101110",
        ['D'] = "11100100101000110001100011001011100", ['E'] = "11111100001000011110100001000011111",
        ['G'] = "01110100011000010111100011000101111", ['H'] = "10001100011000111111100011000110001",
        ['I'] = "01110001000010000100001000010001110", ['K'] = "10001100101010011000101001001010001",
        ['L'] = "10000100001000010000100001000011111", ['M'] = "10001110111010110101100011000110001",
        ['N'] = "10001100011100110101100111000110001", ['O'] = "01110100011000110001100011000101110",
        ['P'] = "11110100011000111110100001000010000", ['Q'] = "01110100011000110001101011001001101",
        ['R'] = "11110100011000111110101001001010001", ['S'] = "01111100001000001110000010000111110",
        ['T'] = "11111001000010000100001000010000100", ['U'] = "10001100011000110001100011000101110",
        ['W'] = "10001100011000110101101011010101010", ['X'] = "10001100010101000100010101000110001",
        ['Z'] = "11111000010001000100010001000011111", ['+'] = "00000001000010011111001000010000000",
        ['-'] = "00000000000000011111000000000000000", ['.'] = "00000000000000000000000000110001100",
        [' '] = "00000000000000000000000000000000000",
    };

    /// <summary>Lettering at (x, y) (its middle height), `scale` px a dot, in shade `k`; `align` -1 left, 0 centre, 1 right.</summary>
    void Text(string s, int x, int y, int scale, int k, int align)
    {
        int adv = 6 * scale, width = s.Length * adv - scale;
        int x0 = align < 0 ? x : align == 0 ? x - width / 2 : x - width;
        int y0 = y - 7 * scale / 2;
        for (int c = 0; c < s.Length; c++)
        {
            if (!FONT.TryGetValue(char.ToUpperInvariant(s[c]), out var g)) continue;
            for (int r = 0; r < 7; r++)
                for (int q = 0; q < 5; q++)
                    if (g[r * 5 + q] == '1') Rect(x0 + c * adv + q * scale, y0 + r * scale, scale, scale, k);
        }
    }
}
