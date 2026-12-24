using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// A ROTATOR drawn (docs/ROTATOR.md): the boom in three box sections, twin rams, two winch drums on the
/// turntable, a tail winch and four legs, built in code from her numbers (`VehicleSpec.crane`, `lines`)
/// in place of the crane her model was exported with. No kind is named: any truck with `lines` and a crane
/// gets one. The shapes take the exported crane's mesh names (crn, jib, jbi, jbr, lgb, lgr; jbm the middle
/// section; rtw what stands still on her), so scripts/TruckParts.cs moves them as it moved those, and a
/// parked one is merged whole as any truck is.
/// `RotatorLines` draws her cables, hooks, tackle blocks and lifting slings in the world.
/// </summary>
public static class RotatorRig
{
    // Her paint, taken from her own crane as exported; the rest as the works of any truck here.
    static Color _paint = new(0.11f, 0.13f, 0.05f), _dark = new(0.07f, 0.085f, 0.035f);
    static readonly Color FRAME = Lin(0x2b, 0x2c, 0x2c), IRON = Lin(0x4a, 0x4a, 0x48), STEEL = Lin(0x9a, 0x9d, 0xa0), ROPE = Lin(0x5a, 0x5d, 0x60), YELLOW = Lin(0xc9, 0x98, 0x1c);
    static Color Lin(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f).SrgbToLinear();

    public static bool For(VehicleSpec T) => T?.lines != null && T.crane != null;

    /// <summary>The rams' feet either side of the middle, and their lugs along the boom and under its middle line (m).</summary>
    public const float RAM_X = 0.12f, RAM_ALONG = 1.5f, RAM_DROP = 0.3f;
    /// <summary>How far each boom section stays in the one before when run right out (m).</summary>
    const float LAP = 0.45f;
    /// <summary>The drums' tops (turntable's frame), left and right: where the boom lines start.</summary>
    public static readonly Vector3 DRUM_TOP = new(0.17f, 0.2f, -0.62f);
    /// <summary>The boom head sheaves' radius: a line comes off them this far ahead of the head's middle.</summary>
    public const float SHEAVE = 0.17f;

    static StandardMaterial3D _plain;
    /// <summary>One plain material, its colours in the vertices (linear, as an exported model's are).</summary>
    public static StandardMaterial3D Plain => _plain ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.8f };

    /// <summary>Boxes, drums and bars gathered into one mesh, flat-faced, with their colours.</summary>
    public sealed class Shape
    {
        readonly List<Vector3> _v = new(), _n = new();
        readonly List<Color> _c = new();

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Color col)
        {
            // (Godot's front faces go clockwise.)
            if ((b - a).Cross(c - a).Dot(n) > 0) (b, d) = (d, b);
            foreach (var p in new[] { a, b, c, a, c, d }) { _v.Add(p); _n.Add(n); _c.Add(col); }
        }

        public Shape Box(float x0, float x1, float y0, float y1, float z0, float z1, Color c)
        {
            Vector3 P(int i, int j, int k) => new(i == 0 ? x0 : x1, j == 0 ? y0 : y1, k == 0 ? z0 : z1);
            for (int s = 0; s < 2; s++)
            {
                float f = s * 2 - 1;
                Quad(P(s, 0, 0), P(s, 1, 0), P(s, 1, 1), P(s, 0, 1), new Vector3(f, 0, 0), c);
                Quad(P(0, s, 0), P(1, s, 0), P(1, s, 1), P(0, s, 1), new Vector3(0, f, 0), c);
                Quad(P(0, 0, s), P(1, 0, s), P(1, 1, s), P(0, 1, s), new Vector3(0, 0, f), c);
            }
            return this;
        }

        /// <summary>A round bar from `a` to `b`, `r` m in radius, its ends closed.</summary>
        public Shape Bar(Vector3 a, Vector3 b, float r, Color c, int sides = 12)
        {
            var d = (b - a).Normalized();
            var u = (Mathf.Abs(d.Y) < 0.9f ? Vector3.Up : Vector3.Right).Cross(d).Normalized();
            var w = d.Cross(u);
            Vector3 At(int i) { float g = i * Mathf.Tau / sides; return u * Mathf.Cos(g) + w * Mathf.Sin(g); }
            for (int i = 0; i < sides; i++)
            {
                Vector3 p = At(i), q = At(i + 1);
                Quad(a + p * r, a + q * r, b + q * r, b + p * r, ((p + q) / 2).Normalized(), c);
                Quad(a, a + p * r, a + q * r, a, -d, c);
                Quad(b, b + p * r, b + q * r, b, d, c);
            }
            return this;
        }

        /// <summary>A winch drum across (its axle along x): two flanges and the cable wound between them.</summary>
        public Shape Drum(Vector3 at, float half, float r, Color flange, Color wound)
        {
            Bar(at - new Vector3(half, 0, 0), at + new Vector3(half, 0, 0), r * 0.72f, wound, 14);
            foreach (var s in new[] { -1f, 1f }) Bar(at + new Vector3(s * half, 0, 0), at + new Vector3(s * (half + 0.02f), 0, 0), r, flange, 14);
            return this;
        }

        public MeshInstance3D Done(string name)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _v.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = _n.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = _c.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(0, Plain);
            return new MeshInstance3D { Name = name, Mesh = mesh };
        }
    }

    /// <summary>The commonest two colours of a mesh of hers: her paint and its darker shade.</summary>
    static void PaintOf(Node3D src)
    {
        foreach (var n in src.FindChildren("crn_*", "", true, false))
        {
            if (n is not MeshInstance3D m || m.Mesh == null) continue;
            var col = m.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Color];
            if (col.VariantType == Variant.Type.Nil) return;
            var count = new Dictionary<Color, int>();
            foreach (var c in col.AsColorArray()) if (c.G > c.R && c.G > c.B * 1.3f) count[c] = count.TryGetValue(c, out int k) ? k + 1 : 1;
            var by = new List<KeyValuePair<Color, int>>(count);
            by.Sort((a, b) => b.Value - a.Value);
            if (by.Count > 0) { _paint = by[0].Key; _dark = _paint * 0.72f; _dark.A = 1; }
            return;
        }
    }

    /// <summary>
    /// Her exported crane's jib, rams and legs taken out of a freshly loaded model, and the rotator's put in under
    /// the same names. `d2b`: her design frame's origin in her body's.
    /// </summary>
    public static void Dress(Node3D src, VehicleSpec T, Vector3 d2b)
    {
        if (!For(T) || src.FindChild("jbm_0", true, false) != null) return;
        PaintOf(src);
        foreach (var pre in new[] { "jib", "jbi", "jbc", "jbr", "lgb0", "lgb1", "lgr0", "lgr1" })
            foreach (var n in src.FindChildren(pre + "_*", "", true, false)) { n.GetParent().RemoveChild(n); n.Free(); }
        void Put(Shape s, string name) => src.AddChild(s.Done(name));
        var C = T.crane;
        float L = (float)C.length, most = (float)(C.extend?.most ?? 0), hx = (float)Math.Abs(C.headX);

        // The turntable's: a shelf behind the boom's foot with her two drums on it, and the rams' feet.
        var turn = new Shape().Box(-0.42f, 0.42f, -0.36f, -0.28f, -0.88f, -0.3f, _dark);
        foreach (var s in new[] { -1f, 1f })
        {
            turn.Drum(new Vector3(s * DRUM_TOP.X * 1.12f, -0.02f, DRUM_TOP.Z), 0.13f, 0.22f, FRAME, ROPE);
            turn.Box(s > 0 ? 0.36f : -0.4f, s > 0 ? 0.4f : -0.36f, -0.3f, 0.06f, -0.74f, -0.5f, _paint);
            turn.Box(s * RAM_X - 0.05f, s * RAM_X + 0.05f, -0.9f, -0.7f, 0.3f, 0.52f, FRAME);
        }
        Put(turn, "crn_9");

        // The boom, each section in the boom's frame with it run in: the foot at the origin, along +z.
        var outer = new Shape().Box(-0.19f, 0.19f, -0.24f, 0.2f, -0.28f, L - 0.42f, _paint)
            .Box(-0.205f, 0.205f, -0.255f, 0.215f, L - 0.58f, L - 0.4f, _dark)
            .Box(-0.205f, 0.205f, -0.255f, 0.215f, 1.0f, 1.12f, _dark)
            .Box(-0.17f, 0.17f, -RAM_DROP - 0.06f, -0.24f, RAM_ALONG - 0.12f, RAM_ALONG + 0.12f, FRAME);
        Put(outer, "jib_0");
        float each = most / 2;
        var middle = new Shape().Box(-0.155f, 0.155f, -0.2f, 0.165f, L - 0.4f - each - LAP, L - 0.26f, _paint)
            .Box(-0.167f, 0.167f, -0.212f, 0.177f, L - 0.38f, L - 0.26f, _dark);
        Put(middle, "jbm_0");
        var inner = new Shape().Box(-0.12f, 0.12f, -0.16f, 0.13f, L - 0.26f - each - LAP, L - 0.05f, _paint)
            // The head: a cross box with a sheave at each end, in its cheeks.
            .Box(-hx - 0.09f, hx + 0.09f, -0.13f, 0.1f, L - 0.24f, L - 0.12f, YELLOW);
        foreach (var s in new[] { -1f, 1f })
        {
            inner.Bar(new Vector3(s * hx - 0.035f, 0, L), new Vector3(s * hx + 0.035f, 0, L), SHEAVE, IRON, 14);
            foreach (var k in new[] { -1f, 1f }) inner.Box(s * hx + k * 0.06f - 0.012f, s * hx + k * 0.06f + 0.012f, -0.2f, 0.2f, L - 0.24f, L + 0.1f, _dark);
        }
        Put(inner, "jbi_0");
        // The rams, one m long from the foot up: TruckParts stretches them to where the boom is.
        var ram = new Shape();
        foreach (var s in new[] { -1f, 1f })
            ram.Bar(new Vector3(s * RAM_X, 0, 0), new Vector3(s * RAM_X, 0.55f, 0), 0.075f, _dark, 10).Bar(new Vector3(s * RAM_X, 0.55f, 0), new Vector3(s * RAM_X, 1, 0), 0.045f, STEEL, 10);
        Put(ram, "jbr_0");

        // A leg (her right one, about its foot's stowed place; the left is it turned round): the beam that slides out with
        // the jack's barrel on its end, and the jack's leg and foot.
        var G = C.legs;
        float reach = (float)G.reach, drop = (float)G.drop, up = 1.24f - (float)G.at[1];
        for (int k = 0; k < (G.frontZ != null ? 4 : 2); k++)
        {
            float s = k % 2 == 0 ? -1 : 1;
            float In(float x) => s * x;
            Shape B(Shape sh, float x0, float x1, float y0, float y1, float z, Color c) => sh.Box(Math.Min(In(x0), In(x1)), Math.Max(In(x0), In(x1)), y0, y1, -z, z, c);
            var beam = new Shape();
            B(beam, -Math.Min(reach + 0.35f, 2 * (float)G.at[0] - 0.1f), 0.02f, up - 0.09f, up + 0.09f, 0.07f, _dark);
            B(beam, -0.09f, 0.09f, 0.08f, up + 0.2f, 0.09f, YELLOW);
            Put(beam, $"lgb{k}_0");
            var jack = new Shape();
            B(jack, -0.055f, 0.055f, 0.02f, 0.02f + drop + 0.1f, 0.055f, STEEL);
            B(jack, -0.2f, 0.2f, -0.03f, 0.02f, 0.2f, FRAME);
            Put(jack, $"lgr{k}_0");
        }

        // What stands still on her: a box across under her deck for each pair of legs, and the tail winch with its rollers.
        var still = new Shape();
        void Fixed(float x0, float x1, float y0, float y1, float z0, float z1, Color c) => still.Box(x0 + d2b.X, x1 + d2b.X, y0 + d2b.Y, y1 + d2b.Y, z0 + d2b.Z, z1 + d2b.Z, c);
        foreach (var z in G.frontZ != null ? new[] { (float)G.at[2], (float)G.frontZ.Value } : new[] { (float)G.at[2] })
            Fixed(-(float)G.at[0] + 0.1f, (float)G.at[0] - 0.1f, 1.24f - 0.125f, 1.24f + 0.125f, z - 0.105f, z + 0.105f, FRAME);
        foreach (var w in T.lines)
        {
            if (w.fairlead == null || w.boomX != null) continue;
            var f = new Vector3((float)w.fairlead[0], (float)w.fairlead[1], (float)w.fairlead[2]);
            Fixed(f.X - 0.34f, f.X + 0.34f, f.Y + 0.1f, f.Y + 0.16f, f.Z - 0.3f, f.Z, _dark);
            Fixed(f.X - 0.34f, f.X + 0.34f, f.Y - 0.18f, f.Y - 0.12f, f.Z - 0.3f, f.Z, _dark);
            foreach (var s in new[] { -1f, 1f })
            {
                Fixed(f.X + s * 0.32f - 0.025f, f.X + s * 0.32f + 0.025f, f.Y - 0.13f, f.Y + 0.11f, f.Z - 0.3f, f.Z, _dark);
                var r = f + d2b + new Vector3(s * 0.1f, 0, -0.04f);
                still.Bar(r + new Vector3(0, -0.12f, 0), r + new Vector3(0, 0.1f, 0), 0.03f, STEEL, 8);
            }
            still.Drum(f + d2b + new Vector3(0, -0.01f, -0.19f), 0.26f, 0.1f, FRAME, ROPE);
        }
        Put(still, "rtw_0");
    }
}

/// <summary>
/// A rotator's lines in the world: each cable from its drum over the boom's head (or from her tail) down to its
/// hook, in as many parts as it is rove; the hooks; the tackle blocks; and the lifting slings round a truck on a
/// hook. Three draw calls: the wires, the hooks and the blocks, each a multimesh.
/// </summary>
public sealed class RotatorLines
{
    readonly MultiMeshInstance3D _wires, _hooks, _blocks;
    readonly VehicleSpec _T;
    int _n, _b;
    static readonly Color ROPE = new Color(0x5a / 255f, 0x5d / 255f, 0x60 / 255f).SrgbToLinear(), SLING = new Color(0x2f / 255f, 0x6f / 255f, 0xb0 / 255f).SrgbToLinear(), BAR = new Color(0xc9 / 255f, 0x98 / 255f, 0x1c / 255f).SrgbToLinear();
    /// <summary>A hook's own height, and its tackle block's above it (m).</summary>
    const float HOOK = 0.29f, BLOCK = 0.3f;

    public RotatorLines(Node parent, VehicleSpec T, Mesh hook)
    {
        _T = T;
        int lines = 1 + T.lines.Length;
        MultiMeshInstance3D M(string name, Mesh mesh, int count, bool colours)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colours, Mesh = mesh, InstanceCount = count, VisibleInstanceCount = 0 };
            var i = new MultiMeshInstance3D { Name = name, Multimesh = mm, TopLevel = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            parent.AddChild(i);
            return i;
        }
        var unit = new CylinderMesh { TopRadius = 1, BottomRadius = 1, Height = 1, RadialSegments = 6, Rings = 1, CapTop = false, CapBottom = false, Material = RotatorRig.Plain };
        _wires = M("RotatorWires", unit, lines * 12, true);
        _hooks = M("RotatorHooks", hook, lines, false);
        var iron = new Color(0.07f, 0.07f, 0.065f);
        var block = new RotatorRig.Shape().Box(-0.1f, -0.085f, 0, 0.26f, -0.1f, 0.1f, BAR).Box(0.085f, 0.1f, 0, 0.26f, -0.1f, 0.1f, BAR).Box(-0.02f, 0.02f, -0.04f, 0.05f, -0.03f, 0.03f, iron)
            .Bar(new Vector3(-0.07f, 0.15f, 0), new Vector3(-0.01f, 0.15f, 0), 0.12f, iron).Bar(new Vector3(0.01f, 0.15f, 0), new Vector3(0.07f, 0.15f, 0), 0.12f, iron).Done("block");
        _blocks = M("RotatorBlocks", block.Mesh, lines, false);
        block.Free();
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    void Wire(Vector3 a, Vector3 b, float r, Color c)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 0.02f || _n >= _wires.Multimesh.InstanceCount) return;
        _wires.Multimesh.SetInstanceTransform(_n, new Transform3D(new Basis(Turn(d / len)) * Basis.FromScale(new Vector3(r, len, r)), (a + b) / 2));
        _wires.Multimesh.SetInstanceColor(_n++, c);
    }

    static Quaternion Turn(Vector3 up) => up.Y < -0.9999f ? new Quaternion(Vector3.Right, Mathf.Pi) : new Quaternion(Vector3.Up, up);

    /// <summary>Each frame, after her boom is placed: `turn` and `inner` its turntable and last section as drawn.</summary>
    public void Update(Simulation sim, TruckState t, Node3D turn, Node3D inner)
    {
        _n = _b = 0;
        float L = (float)_T.crane.length;
        for (int k = 0; k < t.LineCount(); k++)
        {
            var w = t.Line(k);
            bool boom = Winch.OnBoom(t, k);
            var from = V(sim.Fairlead(t, k));
            var at = V(w.hook == "home" || w.hookPos == null ? sim.HookHome(t, k) : w.hookPos);
            if (boom && turn != null && inner != null)
            {
                // Along the boom: from the top of its drum to the top of its sheave, and off the sheave's front.
                double x = k == 0 ? _T.crane.headX : Winch.SpecOf(t, k).boomX.Value;
                var g = inner.GlobalTransform;
                Wire(turn.GlobalTransform * (RotatorRig.DRUM_TOP * new Vector3(Math.Sign(x), 1, 1)), g * new Vector3((float)x, RotatorRig.SHEAVE, L), 0.012f, ROPE);
                from = g * new Vector3((float)x, 0, L) + (at - g * new Vector3((float)x, 0, L)).Cross(g.Basis.X).Cross(at - from).Normalized() * 0.02f;
            }
            // (Home on her tail, it lies in its bracket; else its eye is toward where its cable comes from.)
            var via = w.via?.at;
            var to = via != null ? V(via) : from;
            var dir = (to - at).LengthSquared() > 1e-6f ? (to - at).Normalized() : Vector3.Up;
            _hooks.Multimesh.SetInstanceTransform(k, new Transform3D(new Basis(Turn(dir)), at));
            int parts = Math.Max(1, w.falls);
            var top = at + dir * HOOK;
            if (parts > 1)
            {
                var basis = new Basis(Turn(dir));
                _blocks.Multimesh.SetInstanceTransform(_b++, new Transform3D(basis, top));
                top += dir * BLOCK * 0.5f;
                for (int p = 0; p < parts; p++)
                {
                    var side = basis * new Vector3(p == 2 ? 0.05f : -0.05f, 0, (p % 2 == 0 ? -1 : 1) * 0.12f);
                    Wire(top + side, to + side * 0.6f, 0.012f, ROPE);
                }
            }
            else Wire(top, to, 0.012f, ROPE);
            if (via != null) Wire(to, from, 0.012f, ROPE);
            // Lifting slings: from the hook to a spreader bar over her, and down each side round her frame.
            if (w.hook == "anchored" && w.anchor != null && Kit.SlingOf(sim.trucks, w.anchor) is var (o, feet) && o != null)
            {
                Vector3 l = V(feet[0]), r = V(feet[1]), lt = V(feet[2]), rt = V(feet[3]);
                Wire(at, lt, 0.03f, SLING); Wire(at, rt, 0.03f, SLING);
                Wire(lt, rt, 0.045f, BAR);
                Wire(lt, l, 0.03f, SLING); Wire(rt, r, 0.03f, SLING);
            }
        }
        // (They reach far past her, and lie in the world's places, not hers: the box that says if they are in view goes with her.)
        var box = new Aabb(V(t.pos) - Vector3.One * 120, Vector3.One * 240);
        _wires.CustomAabb = _hooks.CustomAabb = _blocks.CustomAabb = box;
        _wires.Multimesh.VisibleInstanceCount = _n;
        _hooks.Multimesh.VisibleInstanceCount = t.LineCount();
        _blocks.Multimesh.VisibleInstanceCount = _b;
    }
}
