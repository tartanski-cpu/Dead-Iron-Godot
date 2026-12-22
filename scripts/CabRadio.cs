using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace DeadIron;

/// <summary>
/// The CB set in the cab you drive (the web game's view/truck/cbSet.ts; docs/RUMOURS.md): CH -, CH + and 16
/// worked, its display live. The set itself is in her model already; where her export has its keys as pieces of
/// their own (the Ranger, the Drover, the Brock) those are the ones pressed, else (the Scout, the Laird) three
/// caps are laid over the ones drawn. TALK, WEB and the volume knob are drawn and do nothing yet.
/// </summary>
public sealed class CabRadio
{
    public readonly RadioScreen Screen;
    public readonly List<Control> Keys = new();

    /// <summary>The set's own frame (the web's: the middle of its face, +z out of it) and its keys' x (m).</summary>
    static readonly (string channel, string label, float x, int colour)[] KEYS =
    {
        ("cbDown", "Radio: channel down", 0f, 0x4a4e52), ("cbUp", "Radio: channel up", 0.045f, 0x4a4e52), ("cb16", "Radio: channel 16 (word of old trucks)", 0.09f, 0xd4a017),
    };
    const float SCREEN_X = -0.06f, SCREEN_W = 0.075f, SCREEN_H = 0.034f;

    public CabRadio(JsonElement cab, double[] driverEye, Vector3 designToBody, Node3D parent, Func<Transform3D, Transform3D> inCab, List<Control> controls, Action<string, double> emit)
    {
        Transform3D set;
        var had = controls.Find(c => c.Channel == "cbDown");
        if (had != null) set = had.Root.Transform * new Transform3D(Basis.Identity, new Vector3(0, 0, -0.008f));
        else
        {
            // (The web's cbPlace: on her middle, over and ahead of her driver's eyes; or where her works say.)
            var at = new Vector3(0, (float)driverEye[1] + 0.18f, (float)driverEye[2] - 0.55f);
            float tilt = 0.7f, yaw = 0;
            if (cab.TryGetProperty("cb", out var w) && w.ValueKind == JsonValueKind.Object)
            {
                var a = w.GetProperty("at");
                at = new Vector3((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble());
                tilt = (float)w.GetProperty("tilt").GetDouble();
                if (w.TryGetProperty("yaw", out var y)) yaw = (float)y.GetDouble();
            }
            set = inCab(new Transform3D(Basis.FromEuler(new Vector3(tilt, yaw, 0)), at + designToBody));
            foreach (var (channel, label, x, colour) in KEYS)
            {
                var d = new ControlData
                {
                    id = "cb-" + channel, channel = channel, mesh = "cb" + channel, type = "CbKey", label = label,
                    Root = set * new Transform3D(Basis.Identity, new Vector3(x, 0, 0.008f)),
                    MovingRest = new Transform3D(Basis.Identity, new Vector3(0, 0, 0.002f)),
                };
                var box = new BoxMesh { Size = new Vector3(0.033f, 0.023f, 0.0125f) };
                var am = new ArrayMesh();
                am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, box.GetMeshArrays());
                am.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = Place.Hex(colour), Roughness = 0.75f });
                var c = Control.Make(d, parent, new MeshInstance3D { Mesh = am, Name = "mesh", Position = new Vector3(0, 0, 0.0063f), VisibilityRangeEnd = 15 });
                c.Emit = emit;
                Keys.Add(c);
            }
        }
        // (Clear of the dark display drawn in her model, which a laid-over set can stand a few millimetres behind.)
        Screen = new RadioScreen(parent, set * new Transform3D(Basis.Identity, new Vector3(SCREEN_X, 0, had != null ? 0.0036f : 0.0075f)), new Vector2(SCREEN_W, SCREEN_H));
    }
}
