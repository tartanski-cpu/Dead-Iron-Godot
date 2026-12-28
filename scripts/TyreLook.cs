using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// One wheel on a truck as drawn: her kind's plain wheel (one material for all four), or, once it has a look of its own
/// (a wreck's, painted, being worked on), the same shape in the skin's shader with its own paint. One draw call either
/// way, none with the wheel off her. Its tyre's foot is pressed by shaders/tyre.gdshaderinc.
/// </summary>
public sealed class TyreLook
{
    static readonly Dictionary<string, ShaderMaterial> _mats = new();
    /// <summary>A kind's plain tyre material.</summary>
    public static ShaderMaterial Of(string kind, VehicleSpec T)
    {
        if (_mats.TryGetValue(kind + SkinLook.On, out var m)) return m;
        m = new ShaderMaterial { Shader = SkinLook.Of(GD.Load<Shader>("res://shaders/tyre.gdshader")) };
        SkinLook.Pictures(m);
        m.SetShaderParameter("tyre_r", (float)T.wheel.radius);
        m.SetShaderParameter("tyre_rim", (float)(Data.Pack(kind).works?.wheel?.rim ?? 0.3));
        return _mats[kind + SkinLook.On] = m;
    }

    readonly MeshInstance3D _node;
    readonly Mesh _plain;
    readonly int _i;
    PartSkin _skin;

    public TyreLook(MeshInstance3D node, Mesh plain, int i) { (_node, _plain, _i) = (node, plain, i); }

    /// <summary>How its tyre stands now: let down by, bulged by, turned.</summary>
    public void Foot(float flat, float load, float spin)
    {
        var m = _skin?.Mesh ?? _node;
        m.SetInstanceShaderParameter("tyre_flat", flat);
        m.SetInstanceShaderParameter("tyre_load", load);
        m.SetInstanceShaderParameter("tyre_spin", spin);
    }

    /// <summary>Each frame she is drawn: on her or off, in the plain look or its own.</summary>
    public void Update(TruckState t, double now)
    {
        string id = "wheel" + _i;
        bool on = !Loose.IsGone(t, id);
        _node.Visible = on;
        if (!on) return;
        var look = Loose.LookAt(t, id);
        var work = t.work?.GetValueOrDefault(id);
        bool own = !look.kept && look.age > 0.05 || look.paint != null || work != null;
        if (own && _skin == null)
        {
            _skin = PartSkin.Make(t.spec, id, Data.SpecOf(t));
            if (_skin != null) _node.AddChild(_skin.Root);
            _node.Mesh = _skin == null ? _plain : null;
        }
        else if (!own && _skin != null)
        {
            _skin.Root.QueueFree();
            _skin = null;
            _node.Mesh = _plain;
        }
        _skin?.Update(look, work, 0, now);
    }
}
