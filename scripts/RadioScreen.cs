using System;
using Godot;

namespace DeadIron;

/// <summary>
/// A radio's little display (the cab's CB set and the barn's radio; the web game's cbSet.ts, barnRadio.ts):
/// dark while it is off; lit green with CH, its channel and, when a tip has come that you have not read in
/// your notebook, MSG. One quad with a small picture of its own, made again only when what it says changes.
/// </summary>
public sealed class RadioScreen
{
    const int W = 66, H = 30;
    readonly byte[] _px = new byte[W * H * 4];
    readonly Image _img;
    readonly ImageTexture _tex;
    public readonly MeshInstance3D Quad;
    string _shown = "?";

    public RadioScreen(Node parent, Transform3D at, Vector2 size)
    {
        _img = Image.CreateFromData(W, H, false, Image.Format.Rgba8, _px);
        _tex = ImageTexture.CreateFromImage(_img);
        Quad = new MeshInstance3D
        {
            Name = "RadioScreen", Mesh = new QuadMesh { Size = size }, Transform = at,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = _tex, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 15,
        };
        parent.AddChild(Quad);
        Show(false, 0, false);
    }

    public void Show(bool on, int channel, bool message)
    {
        string key = on ? $"{channel}{(message ? "!" : "")}" : "";
        if (key == _shown) return;
        _shown = key;
        Rect(0, 0, W, H, on ? new Color8(0x8f, 0xd1, 0x6a) : new Color8(0x2b, 0x32, 0x29));
        if (on)
        {
            Text("CH", 3, 4, 1);
            if (message) Text("MSG", 3, 19, 1);
            string n = channel.ToString().PadLeft(2);
            Text(n, W - 3 - 11 * 3, 5, 3);
        }
        _img.SetData(W, H, false, Image.Format.Rgba8, _px);
        _tex.Update(_img);
    }

    readonly record struct Color8(byte R, byte G, byte B);
    void Rect(int x, int y, int w, int h, Color8 c)
    {
        for (int j = Math.Max(0, y); j < Math.Min(H, y + h); j++)
            for (int i = Math.Max(0, x); i < Math.Min(W, x + w); i++)
            {
                int k = (j * W + i) * 4;
                _px[k] = c.R; _px[k + 1] = c.G; _px[k + 2] = c.B; _px[k + 3] = 255;
            }
    }
    /// <summary>In the dash GPS's 5 x 7 lettering, `s` px a dot, from its top left.</summary>
    void Text(string text, int x, int y, int s)
    {
        for (int c = 0; c < text.Length; c++)
            if (GpsUnit.FONT.TryGetValue(text[c], out var g))
                for (int k = 0; k < 35; k++)
                    if (g[k] == '1') Rect(x + (c * 6 + k % 5) * s, y + k / 5 * s, s, s, new Color8(0x14, 0x24, 0x0c));
    }
}
