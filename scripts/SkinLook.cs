using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The trucks' real metal (docs/TRUCK_LOOK.md; menu, Picture, "Real metal and rust"): the same skins and the same tables
/// drawn by shaders/truck_rich.gdshaderinc, out of scanned pictures, in place of the flat colours. No draw call or
/// triangle more. Here: which shader, and what every material of it is given once.
/// </summary>
public static class SkinLook
{
    /// <summary>The setting (`richTrucks`; --plaintrucks / --richtrucks), and whether the PC's extras are in (`richFine`).</summary>
    public static bool On { get; private set; }
    static bool _fine;
    static float _far = 14;
    static readonly Dictionary<Shader, Shader> _of = new();
    static readonly Dictionary<string, (ImageTexture3D tex, Vector3 from, Vector3 scale)?> _shade = new();
    static ImageTexture3D _grid;
    static TextureLayered _colour, _relief;
    static Vector3 _top = new(0.10f, 0.22f, 0.52f), _level = new(0.52f, 0.62f, 0.74f), _ground = new(0.10f, 0.09f, 0.06f);

    public static void Begin(Settings s)
    {
        bool fine = s.B("richFine", true);
        On = s.B("richTrucks", true);
        foreach (var a in Args.User) { if (a == "--plaintrucks") On = false; if (a == "--richtrucks") On = true; if (a == "--richlow") fine = false; }
        if (fine != _fine) _of.Clear();
        (_fine, _far) = (fine, s.F("richFar", 14));
    }

    /// <summary>What her bright metal sees round it, from the place's own sky (linear light).</summary>
    public static void See(Vector3 top, Vector3 level, Vector3 ground) { (_top, _level, _ground) = (top, level, ground); }

    static Vector4 _roofX, _roofZ;
    static Vector2 _roof = Vector2.One * -1000;
    /// <summary>The barn's roof: under it bright metal mirrors the barn, not the sky. Its pose and half its width and depth; none for a place without one.</summary>
    public static void Roof(Transform3D? barn, float halfWide, float halfDeep)
    {
        _roof = Vector2.One * -1000;
        if (barn is not { } t) return;
        var b = t.AffineInverse();
        _roofX = new Vector4(b.Basis.X.X, b.Basis.Y.X, b.Basis.Z.X, b.Origin.X);
        _roofZ = new Vector4(b.Basis.X.Z, b.Basis.Y.Z, b.Basis.Z.Z, b.Origin.Z);
        _roof = new Vector2(halfWide, halfDeep);
    }

    /// <summary>A skin's shader as the look in use has it.</summary>
    public static Shader Of(Shader s)
    {
        if (!On) return s;
        if (_of.TryGetValue(s, out var v)) return v;
        var code = s.Code;
        int at = code.IndexOf("render_mode", StringComparison.Ordinal);
        at = code.IndexOf('\n', at) + 1;
        v = new Shader { Code = code.Insert(at, "#define RICH\n" + (_fine ? "#define FINE\n" : "")) };
        return _of[s] = v;
    }

    /// <summary>A skin's material given its pictures; `kind` for one on a truck (how much sky each spot of her sees), null for a part alone.</summary>
    public static void Dress(ShaderMaterial m, string kind)
    {
        if (!On) return;
        Pictures(m);
        m.SetShaderParameter("rust_grid", _grid ??= Grid());
        m.SetShaderParameter("fine_far", _far);
        m.SetShaderParameter("see_top", _top);
        m.SetShaderParameter("see_level", _level);
        m.SetShaderParameter("see_ground", _ground);
        m.SetShaderParameter("roof_x", _roofX);
        m.SetShaderParameter("roof_z", _roofZ);
        m.SetShaderParameter("roof_half", _roof);
        if (kind == null || Shade(kind) is not { } s) return;
        m.SetShaderParameter("shade_map", s.tex);
        m.SetShaderParameter("shade_from", s.from);
        m.SetShaderParameter("shade_scale", s.scale);
    }

    /// <summary>The scanned pictures alone, for what is not in a skin (a plain tyre, a wreck's cab fittings: shaders/rich_plain.gdshaderinc).</summary>
    public static void Pictures(ShaderMaterial m)
    {
        if (!On) return;
        _colour ??= GD.Load<TextureLayered>("res://data/textures/truck_colour.webp");
        _relief ??= GD.Load<TextureLayered>("res://data/textures/truck_relief.webp");
        m.SetShaderParameter("tex_colour", _colour);
        m.SetShaderParameter("tex_relief", _relief);
    }

    /// <summary>The rust field's own lattice of numbers (sim/RustField.cs `Hash`) as a picture 48 x 48 x 128, each at its place round and round: covers x -8..39, y -4..43, z -44..83 of the field's fine squares, all a truck reaches.</summary>
    static ImageTexture3D Grid()
    {
        const int X = 48, Y = 48, Z = 128;
        var pages = new Godot.Collections.Array<Image>();
        for (int z = 0; z < Z; z++)
        {
            var px = new byte[X * Y];
            int k = z < 84 ? z : z - Z;
            for (int y = 0; y < Y; y++)
                for (int x = 0; x < X; x++)
                    px[y * X + x] = (byte)Math.Round(255 * RustField.Hash(x < 40 ? x : x - X, y < 44 ? y : y - Y, k));
            pages.Add(Image.CreateFromData(X, Y, false, Image.Format.R8, px));
        }
        var t = new ImageTexture3D();
        t.Create(Image.Format.R8, X, Y, Z, false, pages);
        return t;
    }

    static (ImageTexture3D tex, Vector3 from, Vector3 scale)? Shade(string kind)
    {
        if (_shade.TryGetValue(kind, out var had)) return had;
        string path = $"res://data/skins/{kind}.shade.gzdata";
        if (!Godot.FileAccess.FileExists(path)) return _shade[kind] = null;
        using var un = new GZipStream(new MemoryStream(Godot.FileAccess.GetFileAsBytes(path)), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        un.CopyTo(ms);
        var b = ms.ToArray();
        int nx = BitConverter.ToInt32(b, 0), ny = BitConverter.ToInt32(b, 4), nz = BitConverter.ToInt32(b, 8);
        float F(int i) => BitConverter.ToSingle(b, 12 + 4 * i);
        var pages = new Godot.Collections.Array<Image>();
        for (int z = 0; z < nz; z++) pages.Add(Image.CreateFromData(nx, ny, false, Image.Format.R8, b[(28 + z * nx * ny)..(28 + (z + 1) * nx * ny)]));
        var t = new ImageTexture3D();
        t.Create(Image.Format.R8, nx, ny, nz, false, pages);
        float d = F(3);
        return _shade[kind] = (t, new Vector3(F(0), F(1), F(2)) - Vector3.One * d / 2, new Vector3(1 / (nx * d), 1 / (ny * d), 1 / (nz * d)));
    }
}
