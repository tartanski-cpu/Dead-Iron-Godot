using System;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The tumbledown byres some of the rumoured trucks were shut away in (the web game's view/shedsView.ts and
/// useSheds; docs/RUMOURS.md): 5.6 by 9.6 m, boarded back and sides with a gap along each side, open in front,
/// a post at each front corner, two slabs of tin over. Its foot goes down into uneven ground. One mesh, one draw
/// call a shed, drawn within `range`; its walls are posts to the trucks, solid.
/// </summary>
public static class Sheds
{
    const float W = 5.6f, D = 9.6f;

    public static MeshInstance3D Build(double[] at, Sim.Ground g, float range)
    {
        float x = (float)at[0], z = (float)at[1], yaw = (float)at[2];
        var place = new Transform3D(new Basis(Vector3.Up, yaw), new Vector3(x, 0, z));
        float low = float.MaxValue;
        foreach (var (lx, lz) in new[] { (0f, 0f), (-W / 2, -D / 2), (W / 2, -D / 2), (-W / 2, D / 2), (W / 2, D / 2) })
        {
            var p = place * new Vector3(lx, 0, lz);
            low = Math.Min(low, (float)g.Height(p.X, p.Z));
        }
        float ground = (float)g.Height(x, z), tall = ground + 3.3f - low + 0.6f;
        place.Origin = new Vector3(x, low - 0.6f, z);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var rnd = Decay.Stream(Math.Abs(x * 31 + z * 17));
        rnd();
        Color wood = Place.Hex(0x6b5a44), tin = Place.Hex(0x8a5a3c), post = Place.Hex(0x4a3a2a);
        Color Vary(Color c, double by) { float k = (float)(1 + (rnd() * 2 - 1) * by); return new Color(c.R * k, c.G * k, c.B * k); }
        // Boards, each its own shade and a little gapped, some slipped down.
        void Boards(Vector3 from, Vector3 to, float y0, float y1, float thick, bool along)
        {
            float len = from.DistanceTo(to);
            int n = (int)MathF.Round(len / 0.24f);
            for (int i = 0; i < n; i++)
            {
                var c = from.Lerp(to, (i + 0.5f) / n);
                float slip = rnd() < 0.12 ? (float)rnd() * 0.22f : (float)rnd() * 0.03f;
                float w = len / n - 0.012f, h = y1 - y0;
                Box(st, new Transform3D(new Basis(along ? Vector3.Right : Vector3.Back, (float)(rnd() - 0.5) * 0.012f), new Vector3(c.X, (y0 + y1) / 2 - slip, c.Z)), along ? new Vector3(thick, h, w) : new Vector3(w, h, thick), Vary(wood, 0.16));
            }
        }
        Boards(new(-W / 2, 0, D / 2), new(W / 2, 0, D / 2), 0, tall, 0.06f, false);
        foreach (var s in new[] { -1f, 1f })
        {
            float sx = s * W / 2;
            Boards(new(sx, 0, D * 0.08f), new(sx, 0, D * 0.5f), 0, tall, 0.06f, true);
            Boards(new(sx, 0, -D * 0.44f), new(sx, 0, D * 0.06f), 0, tall * 0.55f, 0.06f, true);
            Box(st, new Transform3D(Basis.Identity, new Vector3(sx, tall * 0.91f, -D * 0.19f)), new Vector3(0.1f, tall * 0.18f, D * 0.5f), Vary(wood, 0.1));
            Box(st, new Transform3D(Basis.Identity, new Vector3(sx, tall / 2, -D / 2)), new Vector3(0.22f, tall, 0.22f), post);
        }
        Box(st, new Transform3D(new Basis(Vector3.Back, 0.02f), new Vector3(0, tall - 0.05f, -D / 2)), new Vector3(W + 0.3f, 0.22f, 0.22f), post);
        // The roof: sheets of tin side by side, rusted differently, each lapped a hair over the next.
        const float rise = 0.9f;
        float half = W / 2 + 0.4f, slope = MathF.Sqrt(half * half + rise * rise), pitch = MathF.Atan2(rise, half);
        int sheets = 10;
        float each = (D + 0.6f) / sheets;
        foreach (var s in new[] { -1f, 1f })
            for (int i = 0; i < sheets; i++)
                Box(st, new Transform3D(new Basis(Vector3.Back, -s * pitch), new Vector3(s * half / 2, tall + rise / 2 + (i % 2) * 0.012f, -(D + 0.6f) / 2 + (i + 0.5f) * each)), new Vector3(slope, 0.03f, each + 0.04f), Vary(tin, 0.2));
        var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f };
        var m = new MeshInstance3D { Name = "Shed", Mesh = st.Commit(), MaterialOverride = mat, Transform = place, VisibilityRangeEnd = range };
        Posts(at, g);
        return m;
    }

    /// <summary>Its back and sides as posts, 0.8 m apart, to the trucks; the front (its -z) open.</summary>
    static void Posts(double[] at, Sim.Ground g)
    {
        double c = Math.Cos(at[2]), s = Math.Sin(at[2]);
        void Put(double lx, double lz) => g.AddObstacle(new Obstacle { x = at[0] + lx * c + lz * s, z = at[1] - lx * s + lz * c, r = 0.45 });
        for (double x = -W / 2; x <= W / 2 + 1e-6; x += 0.8) Put(x, D / 2);
        for (double z = -D / 2; z <= D / 2 + 1e-6; z += 0.8) { Put(-W / 2, z); Put(W / 2, z); }
    }

    static void Box(SurfaceTool st, Transform3D at, Vector3 size, Color col)
    {
        st.SetColor(col);
        var h = size / 2;
        for (int a = 0; a < 3; a++)
            foreach (var s in new[] { -1f, 1f })
            {
                Vector3 n = Vector3.Zero, u = Vector3.Zero, v = Vector3.Zero;
                n[a] = s; u[(a + 1) % 3] = 1; v[(a + 2) % 3] = s;
                st.SetNormal((at.Basis * n).Normalized());
                Vector3 P(float p, float q) => at * ((n + u * p + v * q) * h);
                // (Godot's front faces wind clockwise as seen from outside.)
                st.AddVertex(P(-1, -1)); st.AddVertex(P(1, 1)); st.AddVertex(P(1, -1));
                st.AddVertex(P(-1, -1)); st.AddVertex(P(-1, 1)); st.AddVertex(P(1, 1));
            }
    }
}
