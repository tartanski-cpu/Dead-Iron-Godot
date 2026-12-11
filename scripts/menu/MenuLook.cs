using Godot;

namespace DeadIron;

/// <summary>The start menu's colours, fonts and the small pieces its pages are made of (built in code, as the rest of the scene is).</summary>
public static class MenuLook
{
    public static readonly Color Orange = new(0.784f, 0.471f, 0.184f);
    public static readonly Color Text = new(0.914f, 0.902f, 0.855f);
    public static readonly Color Bright = new(1, 1, 1);
    public static readonly Color Dim = new(0.725f, 0.702f, 0.608f);
    public static readonly Color Muted = new(0.49f, 0.478f, 0.424f);
    public static readonly Color Warm = new(0.79f, 0.725f, 0.596f);
    public static readonly Color PanelBg = new(0.078f, 0.082f, 0.063f, 0.92f);
    public static readonly Color Edge = new(0.24f, 0.247f, 0.196f);
    public static readonly Color Dark = new(0.047f, 0.051f, 0.035f);
    public static readonly Color Chip = new(0.149f, 0.157f, 0.125f);

    static FontFile _black, _heavy, _bold, _medium;
    /// <summary>Inter Display Black (the logo, page titles), ExtraBold (menu items), Inter Bold and Medium (the rest). OFL: data/menu/fonts/OFL.txt.</summary>
    public static FontFile Black => _black ??= GD.Load<FontFile>("res://data/menu/fonts/InterDisplay-Black.otf");
    public static FontFile Heavy => _heavy ??= GD.Load<FontFile>("res://data/menu/fonts/InterDisplay-ExtraBold.otf");
    public static FontFile Bold => _bold ??= GD.Load<FontFile>("res://data/menu/fonts/Inter-Bold.otf");
    public static FontFile Medium => _medium ??= GD.Load<FontFile>("res://data/menu/fonts/Inter-Medium.otf");

    public static Label Label(string text, Font font, int size, Color color)
    {
        var l = new Label { Text = text, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        l.AddThemeFontOverride("font", font);
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    public static StyleBoxFlat Box(Color bg, int radius = 0, Color? border = null, int borderWidth = 0)
    {
        var b = new StyleBoxFlat { BgColor = bg };
        b.SetCornerRadiusAll(radius);
        if (border is Color c) { b.BorderColor = c; b.SetBorderWidthAll(borderWidth); }
        return b;
    }

    /// <summary>Puts `c` at (x, y) of size (w, h) in its parent; `fromRight`: x is from the right edge; `centred`: x is from the middle.</summary>
    public static T Place<T>(T c, float x, float y, float w, float h, bool fromRight = false, bool centred = false) where T : Godot.Control
    {
        if (fromRight)
        {
            c.AnchorLeft = c.AnchorRight = 1;
            c.OffsetLeft = -x - w; c.OffsetRight = -x;
        }
        else if (centred)
        {
            c.AnchorLeft = c.AnchorRight = 0.5f;
            c.OffsetLeft = x; c.OffsetRight = x + w;
        }
        else { c.OffsetLeft = x; c.OffsetRight = x + w; }
        c.OffsetTop = y; c.OffsetBottom = y + h;
        return c;
    }

    public static void Fill(Godot.Control c) { c.AnchorRight = c.AnchorBottom = 1; c.OffsetLeft = c.OffsetTop = c.OffsetRight = c.OffsetBottom = 0; }

    /// <summary>A button's look in every state: `normal` until it has the focus (hovering gives it the focus), `focus` then.</summary>
    public static void Style(Button b, StyleBox normal, StyleBox focus, Color text, Color focusText)
    {
        b.AddThemeStyleboxOverride("normal", normal);
        b.AddThemeStyleboxOverride("disabled", normal);
        foreach (var s in new[] { "hover", "pressed", "hover_pressed", "focus" }) b.AddThemeStyleboxOverride(s, focus);
        b.AddThemeColorOverride("font_color", text);
        b.AddThemeColorOverride("font_disabled_color", Muted);
        foreach (var s in new[] { "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(s, focusText);
        b.FocusMode = Godot.Control.FocusModeEnum.All;
        b.MouseEntered += () => { if (b.IsVisibleInTree()) b.GrabFocus(); };
    }

    /// <summary>A key cap ("Esc", "W") or a pad button (round, coloured) for the hint line.</summary>
    public static Godot.Control Cap(string text, Color? round = null)
    {
        var p = new PanelContainer { MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        if (round is Color rc)
        {
            var sb = Box(rc, 14);
            sb.ContentMarginLeft = sb.ContentMarginRight = 8; sb.ContentMarginTop = sb.ContentMarginBottom = 2;
            p.AddThemeStyleboxOverride("panel", sb);
            p.AddChild(Label(text, Bold, 14, new Color(0.07f, 0.07f, 0.07f)));
        }
        else
        {
            var sb = Box(new Color(0, 0, 0, 0), 6, new Color(0.545f, 0.525f, 0.451f), 2);
            sb.ContentMarginLeft = sb.ContentMarginRight = 8; sb.ContentMarginTop = sb.ContentMarginBottom = 2;
            p.AddThemeStyleboxOverride("panel", sb);
            p.AddChild(Label(text, Bold, 14, Text));
        }
        p.SizeFlagsVertical = Godot.Control.SizeFlags.ShrinkCenter;
        return p;
    }
}
