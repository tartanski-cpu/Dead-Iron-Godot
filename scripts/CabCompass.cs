using Godot;
using System;

namespace DeadIron;

/// <summary>
/// HER DASH COMPASS (the web game's DashCompass, view/compass.ts): every cab has one hung beside her
/// radio, a drum card on an upright pin read through the housing's front past a red lubber line. The
/// export brings the housing in her body and the drum as it stood that moment; here the drum is found
/// (a small piece wearing the drum's picture, 2048 by 256), left out of her merged body, and drawn again
/// on its own so it turns: it swings to north (world -Z) as the web's card does (`Swing`).
/// One more draw call in her cab.
/// </summary>
public sealed class CabCompass
{
    readonly MeshInstance3D _drum;
    readonly Swing _swing = new();

    /// <summary>Whether a piece of her model is the drum: wears a 2048 x 256 picture and is a few centimetres across.</summary>
    public static bool IsDrum(MeshInstance3D mi)
    {
        if (mi.Mesh == null || mi.Mesh.GetSurfaceCount() != 1) return false;
        if (mi.GetActiveMaterial(0) is not BaseMaterial3D m || m.AlbedoTexture == null) return false;
        if (m.AlbedoTexture.GetWidth() != 2048 || m.AlbedoTexture.GetHeight() != 256) return false;
        var s = mi.Mesh.GetAabb().Size;
        return s.X < 0.12f && s.Y < 0.12f && s.Z < 0.12f && s.X > 0.02f;
    }

    /// <summary>The drum in her model (its middle and size in her body's frame, the picture it wears), or null.</summary>
    public static (Vector3 at, float radius, float height, Texture2D tex, bool inCab)? Find(Node src)
    {
        foreach (var n in src.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (n is not MeshInstance3D mi || !IsDrum(mi)) continue;
            var box = mi.Mesh.GetAabb();
            var xf = TruckMerge.LocalTo(mi, src);
            var mid = xf * (box.Position + box.Size / 2);
            var tex = ((BaseMaterial3D)mi.GetActiveMaterial(0)).AlbedoTexture;
            return (mid, box.Size.X / 2, box.Size.Y, tex, mi.Name.ToString().StartsWith("cab"));
        }
        return null;
    }

    public CabCompass(Node3D parent, Transform3D at, float radius, float height)
    {
        var tex = ResourceLoader.Exists("res://data/compass/drum.png") ? ResourceLoader.Load<Texture2D>("res://data/compass/drum.png") : null;
        _drum = new MeshInstance3D
        {
            Name = "CompassDrum",
            Mesh = Drum(radius, height, 40),
            MaterialOverride = new StandardMaterial3D { AlbedoTexture = tex, AlbedoColor = tex == null ? new Color(0.937f, 0.914f, 0.839f) : Colors.White, Roughness = 0.8f, TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = at,
        };
        parent.AddChild(_drum);
    }

    /// <summary>Each frame: the drum swings to north about her own up.</summary>
    public void Update(double dt)
    {
        var parent = (Node3D)_drum.GetParent();
        var turn = _swing.Step(MapHands.NorthTurn(parent.GlobalBasis), dt);
        _drum.Basis = new Basis(Vector3.Up, (float)turn);
    }

    /// <summary>The drum's card unrolled round an open cylinder as three.js's: its picture's left edge at +Z, going toward +X; its top at the top.</summary>
    static ArrayMesh Drum(float r, float h, int n)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < n; i++)
        {
            float u0 = (float)i / n, u1 = (float)(i + 1) / n;
            float a0 = u0 * Mathf.Tau, a1 = u1 * Mathf.Tau;
            void V(float u, float a, float y, float v)
            {
                st.SetNormal(new Vector3(MathF.Sin(a), 0, MathF.Cos(a)));
                st.SetUV(new Vector2(u, v));
                st.AddVertex(new Vector3(MathF.Sin(a) * r, y, MathF.Cos(a) * r));
            }
            V(u0, a0, -h / 2, 1); V(u0, a0, h / 2, 0); V(u1, a1, h / 2, 0);
            V(u0, a0, -h / 2, 1); V(u1, a1, h / 2, 0); V(u1, a1, -h / 2, 1);
        }
        return st.Commit();
    }
}
