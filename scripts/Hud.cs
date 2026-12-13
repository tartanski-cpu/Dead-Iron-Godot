using System.Collections.Generic;
using System.Text;
using Godot;

namespace DeadIron;

/// <summary>
/// The readout: frame rate, frame time (mean and worst of the last second), frames late for the
/// headset's refresh, the CPU's and GPU's time for a frame, and what was drawn. In the headset
/// it hangs low in front of your eyes; on a desktop it is in the top corner. H hides it.
/// </summary>
public partial class Hud : Node
{
    Label3D _l3;
    Label _l2;
    Rid _viewport;
    readonly List<float> _frames = new();
    double _acc;
    public float Refresh = 72;
    public string Extra = "";
    public string Footer = "";
    public bool Visible = true;

    public float LastCpu, LastGpu;
    public int LastDraws, LastPrims, LastObjects;

    public void Setup(Player p, Viewport vp)
    {
        _viewport = vp.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_viewport, true);
        if (p.Xr)
        {
            _l3 = new Label3D
            {
                // Low and to the left, out of the way of what you look at, turned to face the eye
                // (13 Dec: it sat right in front of you); small, read by glancing down-left.
                Position = new Vector3(-0.28f, -0.34f, -0.7f),
                Rotation = new Vector3(-0.45f, 0.38f, 0),
                PixelSize = 0.00026f,
                FontSize = 30,
                OutlineSize = 6,
                NoDepthTest = true,
                RenderPriority = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.Off,
                Modulate = new Color(1, 1, 0.85f),
            };
            p.Eye.AddChild(_l3);
        }
        else
        {
            var layer = new CanvasLayer();
            AddChild(layer);
            _l2 = new Label { Position = new Vector2(12, 8) };
            _l2.AddThemeFontSizeOverride("font_size", 18);
            _l2.AddThemeColorOverride("font_outline_color", Colors.Black);
            _l2.AddThemeConstantOverride("outline_size", 5);
            layer.AddChild(_l2);
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Keys.Hit(e, "toggleOverlay")) Visible = !Visible;
    }

    public override void _Process(double delta)
    {
        _frames.Add((float)delta * 1000f);
        LastCpu = (float)RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewport) + (float)RenderingServer.GetFrameSetupTimeCpu();
        LastGpu = (float)RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewport);
        LastDraws = (int)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
        LastPrims = (int)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
        LastObjects = (int)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame);
        _acc += delta;
        if (_acc < 0.5) return;
        _acc = 0;
        float sum = 0, worst = 0;
        int late = 0;
        float budget = 1000f / Refresh;
        foreach (var f in _frames) { sum += f; if (f > worst) worst = f; if (f > budget * 1.5f) late++; }
        float mean = sum / _frames.Count;
        float secs = sum / 1000f;
        _frames.Clear();
        var sb = new StringBuilder();
        sb.AppendLine($"Dead Iron · Godot · stage 2 · {(_l3 != null ? "headset" : "desktop")}");
        sb.AppendLine($"{Engine.GetFramesPerSecond():0} fps   frame {mean:0.0} ms (worst {worst:0.0})   late {late / secs:0.0}/s");
        sb.AppendLine($"cpu {LastCpu:0.0} ms   gpu {LastGpu:0.0} ms   budget {budget:0.0} ms");
        sb.AppendLine($"draws {LastDraws}   tris {LastPrims / 1000}k   objects {LastObjects}");
        if (Extra.Length > 0) sb.AppendLine(Extra);
        if (Footer.Length > 0) sb.Append(Footer);
        var text = sb.ToString();
        if (_l3 != null) { _l3.Text = text; _l3.Visible = Visible; }
        if (_l2 != null) { _l2.Text = text; _l2.Visible = Visible; }
    }
}
