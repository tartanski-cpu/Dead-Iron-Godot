using Godot;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Step 4: the old mechanic's opinion, asked for (the web game's App.updateHint on its notice
/// board; the words are sim/Hints.cs). A card stood in the air before your eyes where you asked,
/// headset and desktop alike: what to notice and what to do about it, read from her state each frame,
/// so it moves on as you do the job. Asked again, it is put away.
/// Desktop H (on foot), a controller's D-pad down (on foot), the headset's right B.
/// </summary>
public sealed class MechanicCard
{
    readonly Node3D _root;
    readonly Label3D _text;
    string _shown = "";
    public bool Open => _root.Visible;

    public MechanicCard(Node parent)
    {
        _root = new Node3D { Name = "Mechanic", Visible = false };
        parent.AddChild(_root);
        // A dark card behind the words (two draw calls while it is up, none otherwise).
        var card = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.86f, 0.46f) },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.05f, 0.06f, 0.05f, 0.88f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true, RenderPriority = 20,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _root.AddChild(card);
        _text = new Label3D
        {
            PixelSize = 0.001f, FontSize = 30, OutlineSize = 0, Width = 780, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            NoDepthTest = true, RenderPriority = 21, Modulate = new Color(0.93f, 0.92f, 0.86f), Shaded = false,
            Position = new Vector3(-0.39f, 0, 0.002f),   // (its box's left edge at the origin: put at the card's left)
        };
        _root.AddChild(_text);
    }

    /// <summary>Asked (or put away): stood 0.8 m before the eyes, level, facing them.</summary>
    public void Toggle(Camera3D eye)
    {
        _root.Visible = !_root.Visible;
        if (!_root.Visible) return;
        var fw = -eye.GlobalBasis.Z;
        fw.Y = 0;
        fw = fw.LengthSquared() > 1e-6f ? fw.Normalized() : Vector3.Forward;
        var at = eye.GlobalPosition + fw * 0.8f + Vector3.Down * 0.08f;
        _root.GlobalTransform = new Transform3D(Basis.LookingAt(fw, Vector3.Up), at);   // (its face, +Z, toward the eyes)
        _shown = "";
    }

    /// <summary>Each frame while it is up: his words for her as she is now.</summary>
    public void Update(TruckState t, Dictionary<string, ItemState> items, bool xr)
    {
        if (!_root.Visible) return;
        var (notice, todo) = Hints.Mechanic(t, items);
        string foot = xr ? "B: put this away (ask again when you have done it)" : Pad.I?.InUse == true ? "D-pad down: put this away (ask again when you have done it)" : "H: put this away (ask again when you have done it)";
        string text = $"THE OLD MECHANIC SAYS\n \n{notice}\n \n{todo}\n \n{foot}";
        if (text == _shown) return;
        _shown = text;
        _text.Text = text;
    }
}
