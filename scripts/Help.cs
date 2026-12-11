using Godot;

namespace DeadIron;

/// <summary>
/// The controls on the screen (desktop; the web game's F1 help): the keys that work, by where,
/// the controller's layout, and the keys kept for what is not ported yet. F1, a controller's Menu
/// in the seat or its D-pad up on foot (as the web game) shows it, again hides it.
/// </summary>
public partial class Help : CanvasLayer
{
    public static Help I { get; private set; }
    CenterContainer _panel;

    public override void _Ready()
    {
        I = this;
        Layer = 20;
        // (Centred on the screen: a dark card round the text.)
        _panel = new CenterContainer { Visible = false, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        _panel.SetAnchorsPreset(Godot.Control.LayoutPreset.FullRect);
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.05f, 0.06f, 0.05f, 0.88f), ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 12, ContentMarginBottom = 12, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        var (keys, pad) = Keys.Help();
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 36);
        foreach (var t in new[] { keys, pad })
        {
            var l = new Label { Text = t };
            l.AddThemeFontSizeOverride("font_size", 12);
            l.AddThemeConstantOverride("line_spacing", -1);
            l.AddThemeColorOverride("font_color", new Color(0.92f, 0.9f, 0.82f));
            l.AddThemeFontOverride("font", new SystemFont { FontNames = new[] { "Consolas", "DejaVu Sans Mono", "Courier New", "monospace" } });
            row.AddChild(l);
        }
        card.AddChild(row);
        _panel.AddChild(card);
        AddChild(_panel);
    }

    public bool Shown => _panel.Visible;

    public void Toggle()
    {
        _panel.Visible = !_panel.Visible;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Keys.Hit(e, "toggleHelp")) Toggle();
    }
}
