using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The cab light's lens (the web game's view/truck/domeLamp.ts): its lens is its switch. A press
/// sends `dome` (the model turns it on, or off again: sim `Simulation.DomeLit`); it glows while lit.
/// </summary>
public sealed class DomeLamp : Control
{
    public override Kinds Kind => Kinds.Press;
    bool _pressed;
    readonly StandardMaterial3D _lens;

    public DomeLamp(ControlData d, Node3D body, MeshInstance3D mesh) : base(d, body, mesh)
    {
        _lens = mesh?.Mesh.SurfaceGetMaterial(0) as StandardMaterial3D;
    }

    public override Vector3 GrabPoint() => Moving.GlobalPosition;
    public override double DistanceTo(Vector3 world) => ToLocal(world).DistanceTo(Rest.Origin);

    public override void PressStart()
    {
        if (_pressed) return;
        _pressed = true;
        Moving.Position = Rest.Origin + new Vector3(0, 0.003f, 0);
        Haptic(0.5f, 0.03f);
        Emit(Channel, 1);
    }

    public override void PressEnd()
    {
        if (!_pressed) return;
        _pressed = false;
        Moving.Position = Rest.Origin;
        Emit(Channel, 0);
    }

    public override void Sync(TruckState t)
    {
        if (_lens == null || Hovered) return;
        bool lit = Simulation.DomeLit(t);
        _lens.Emission = lit ? new Color(1f, 0.89f, 0.69f) : Colors.Black;
        _lens.EmissionEnergyMultiplier = lit ? 2f : 1f;
    }
}

/// <summary>
/// The cab light's light (CONFIG.domeLight; the web game's view/cabLight.ts). The web game lays a
/// lamp of its own into every lit shader to spare the Quest a light; here it is ONE omni light
/// with no shadow, `range` metres, switched off (hidden) whenever her lamp is not lit, so it costs
/// nothing then. Lit, Godot's Mobile renderer adds it to each mesh it reaches (her cab, her
/// body, the ground just round her).
/// </summary>
public sealed class CabLamp
{
    readonly OmniLight3D _light;

    public CabLamp(TruckParts parts, string lensMesh)
    {
        var R = parts.Data.Raw;
        if (!R.ContainsKey("dome")) return;
        var a = R["dome"].AsGodotDictionary()["at"].AsGodotArray();
        var at = new Vector3((float)a[0].AsDouble(), (float)a[1].AsDouble(), (float)a[2].AsDouble());
        var D = Json.ParseString(Godot.FileAccess.GetFileAsString("res://data/sim/config.json")).AsGodotDictionary()["domeLight"].AsGodotDictionary();
        int c = (int)D["colour"].AsDouble();
        float below = (float)D["below"].AsDouble();
        _light = new OmniLight3D
        {
            Name = "CabLight",
            LightColor = new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f),
            // (The web game's `strength` is a torch's close up; Godot's energy is about a fifth of it for the same look in her cab.)
            LightEnergy = (float)D["strength"].AsDouble() * 0.2f,
            OmniRange = (float)D["range"].AsDouble(),
            OmniAttenuation = 0.5f,
            ShadowEnabled = false,
            Visible = false,
            Transform = parts.Into(lensMesh, new Transform3D(Basis.Identity, at - new Vector3(0, below, 0))),
        };
        parts.ParentOf(lensMesh).AddChild(_light);
    }

    public void Update(TruckState t)
    {
        if (_light != null) _light.Visible = Simulation.DomeLit(t);
    }
}
