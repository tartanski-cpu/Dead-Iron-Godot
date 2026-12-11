using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// A TRACKED KIND'S RUNNING GEAR AS DRAWN: the web game's view/truck/tracks.ts (`TrackGear`), ported
/// line for line. Two draw calls for all of it, however many road wheels she has:
///  - her ROAD WHEELS, every one the same shape, as instances (each where the model's spring has
///    it, turning with its track);
///  - her TRACKS' PLATES, as instances: each side's plates laid at even spaces round that side's
///    run (round the idler, under each road wheel wherever its spring has it, round the sprocket
///    and back along the top), and moved along it by as far as the track has turned, so the track
///    is seen to go round and to follow the ground.
/// Her sprockets and idlers are in her body (they only turn on their axles in the web game too: not
/// drawn turning). Everything a kind needs is data: data/&lt;kind&gt;.tracks.json (her run) and
/// data/&lt;kind&gt;.tracks.glb (her road wheel), from tools/export/tracks.cjs. Works in her DESIGN
/// frame (x right, y up from the ground, -z forward), hung under her body at -COM.
/// </summary>
public sealed class TrackGear
{
    public readonly Node3D Root;
    readonly MultiMesh _wheels, _plates;
    readonly double[] _stations;
    readonly double _halfTrack, _width, _radius;
    readonly double _iz, _iy, _ir, _sz, _sy, _sr, _top, _long, _thick, _bar, _pitch;
    readonly int _count;
    readonly double[] _travel = new double[2];
    /// <summary>A side's run as points (z, y), and the length along it to each.</summary>
    readonly List<double> _run = new(), _along = new();
    readonly List<double> _ys = new();

    /// <summary>Whether a kind's running gear has been exported (data/&lt;kind&gt;.tracks.json).</summary>
    public static bool Exported(string kind) => Godot.FileAccess.FileExists($"res://data/{kind}.tracks.json") && ResourceLoader.Exists($"res://data/{kind}.tracks.glb");

    public TrackGear(string kind, VehicleSpec T)
    {
        var d = Json.ParseString(Godot.FileAccess.GetFileAsString($"res://data/{kind}.tracks.json")).AsGodotDictionary();
        var run = d["run"].AsGodotDictionary();
        var I = run["idler"].AsGodotDictionary();
        var S = run["sprocket"].AsGodotDictionary();
        var P = run["plate"].AsGodotDictionary();
        _iz = I["z"].AsDouble(); _iy = I["y"].AsDouble(); _ir = I["r"].AsDouble();
        _sz = S["z"].AsDouble(); _sy = S["y"].AsDouble(); _sr = S["r"].AsDouble();
        _top = run["top"].AsDouble();
        _long = P["long"].AsDouble(); _thick = P["thick"].AsDouble(); _bar = P["bar"].AsDouble();
        _pitch = run["pitch"].AsDouble();
        // (The model's numbers are the truth for where the wheels are; the file's are what they were drawn from.)
        _stations = T.track.stations;
        _halfTrack = T.track.halfTrack;
        _width = T.track.width;
        _radius = T.wheel.radius;
        var c = d["plateColour"].AsGodotArray();
        var plateColour = new Color((float)c[0].AsDouble(), (float)c[1].AsDouble(), (float)c[2].AsDouble()).LinearToSrgb();

        Root = new Node3D { Name = "TrackGear", Position = new Vector3(-(float)T.com[0], -(float)T.com[1], -(float)T.com[2]) };
        int n = _stations.Length * 2;
        // Her road wheel's shape, as the web game draws it (merged into one surface with its colours).
        var src = GD.Load<PackedScene>($"res://data/{kind}.tracks.glb").Instantiate<Node3D>();
        var wheel = TruckMerge.Merge(src);
        src.Free();
        _wheels = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = wheel.Mesh, InstanceCount = n };
        wheel.Free();
        // A plate: flat steel the track's width across, with a bar across its outer face (its outer face is its -y), and a guide horn on its inner.
        var plate = Boxes(new[]
        {
            (new Vector3((float)_width, (float)_thick, (float)_long), Vector3.Zero),
            (new Vector3((float)_width, (float)_bar, (float)(_long * 0.28)), new Vector3(0, -(float)((_thick + _bar) / 2), 0)),
            (new Vector3(0.05f, 0.08f, (float)(_long * 0.5)), new Vector3(0, (float)(_thick / 2 + 0.04), 0)),
        });
        plate.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = plateColour, Roughness = 0.85f });
        // (The run's length standing, for how many plates go round it.)
        var rest = new List<double>();
        foreach (var _ in _stations) rest.Add(_radius);
        Lay(rest);
        _count = Math.Max(8, (int)Math.Round(_along[^1] / _pitch));
        _plates = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = plate, InstanceCount = _count * 2 };
        // (They move every frame and reach well beyond their first place: a box round all of her, so never wrongly culled.)
        var box = new Aabb(new Vector3(-2, -1, -4), new Vector3(4, 3, 8));
        Root.AddChild(new MultiMeshInstance3D { Name = "roadWheels", Multimesh = _wheels, CustomAabb = box });
        Root.AddChild(new MultiMeshInstance3D { Name = "trackPlates", Multimesh = _plates, CustomAabb = box });
    }

    /// <summary>Boxes (size, centre) merged into one mesh: positions and normals, flat faces.</summary>
    static ArrayMesh Boxes((Vector3 size, Vector3 at)[] boxes)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (size, at) in boxes)
        {
            var b = new BoxMesh { Size = size };
            var a = b.GetMeshArrays();
            var v = (Vector3[])a[(int)Mesh.ArrayType.Vertex];
            var nn = (Vector3[])a[(int)Mesh.ArrayType.Normal];
            var ix = (int[])a[(int)Mesh.ArrayType.Index];
            foreach (int i in ix) { st.SetNormal(nn[i]); st.AddVertex(v[i] + at); }
        }
        return st.Commit();
    }

    /// <summary>One side's run as it is now, from the heights of that side's road wheels' middles (front first): fills `_run` and `_along`.</summary>
    void Lay(List<double> wheelY)
    {
        var r = _run;
        r.Clear();
        void Add(double z, double y) { r.Add(z); r.Add(y); }
        // Round the idler: from its top, forward and down to where the track leaves for the first road wheel.
        for (int k = 0; k <= 6; k++)
        {
            double a = Math.PI / 2 + k / 6.0 * Math.PI * 0.9;
            Add(_iz + _ir * Math.Cos(a), _iy + _ir * Math.Sin(a));
        }
        // Under each road wheel (the plate's middle line is half a plate above the wheel's foot).
        double foot = _radius - _thick / 2;
        for (int i = 0; i < _stations.Length; i++) Add(_stations[i], wheelY[i] - foot);
        // Round the sprocket: up its back to its top.
        for (int k = 0; k <= 6; k++)
        {
            double a = -Math.PI * 0.4 + k / 6.0 * Math.PI * 0.9;
            Add(_sz + _sr * Math.Cos(a), _sy + _sr * Math.Sin(a));
        }
        // Back along the top to the idler's top.
        Add((_sz + _iz) / 2 + 1.2, _top);
        Add((_sz + _iz) / 2 - 1.2, _top);
        // The lengths along the run to each of its points.
        _along.Clear();
        double s = 0;
        int n = r.Count / 2;
        for (int i = 0; i <= n; i++)
        {
            _along.Add(s);
            int j = (i + 1) % n, k = i % n;
            s += M.len2(r[j * 2] - r[k * 2], r[j * 2 + 1] - r[k * 2 + 1]);
        }
    }

    /// <summary>
    /// Draws the running gear: `wheelAt` each road wheel's middle (her body's frame, centred on her
    /// centre of mass: left, right, from the front back), `spin` how far each has turned (rad),
    /// `omegaL`/`omegaR` each track's speed (rad/s at the road wheels).
    /// </summary>
    public void Update(IReadOnlyList<Node3D> wheelAt, IReadOnlyList<double> spin, double omegaL, double omegaR, double dt)
    {
        var off = Root.Position;
        for (int i = 0; i < wheelAt.Count && i < _wheels.InstanceCount; i++)
        {
            // (A wheel's outer face is its +x: the left-hand ones are turned round. Rolling forward, a wheel's top goes forward.)
            var q = new Basis(Vector3.Right, (float)(i % 2 == 0 ? spin[i] : -spin[i]));
            if (i % 2 == 0) q = new Basis(Vector3.Up, Mathf.Pi) * q;
            _wheels.SetInstanceTransform(i, new Transform3D(q, wheelAt[i].Position - off));
        }
        for (int side = 0; side < 2; side++)
        {
            _ys.Clear();
            for (int i = side; i < wheelAt.Count; i += 2) _ys.Add(wheelAt[i].Position.Y - off.Y);
            Lay(_ys);
            double total = _along[^1];
            double gap = total / _count;
            // (Going forward, the plates on the ground go back under her: the way the run is laid.)
            double omega = side == 0 ? omegaL : omegaR;
            _travel[side] = ((_travel[side] + omega * _radius * dt) % gap + gap) % gap;
            float x = (float)((side == 0 ? -1 : 1) * _halfTrack);
            int n = _run.Count / 2;
            int seg = 0;
            for (int k = 0; k < _count; k++)
            {
                double s = k * gap + _travel[side];
                while (seg < n - 1 && _along[seg + 1] < s) seg++;
                int a = seg, b = (seg + 1) % n;
                double len = _along[seg + 1] - _along[seg];
                if (len == 0) len = 1;
                double f = (s - _along[seg]) / len;
                double z0 = _run[a * 2], y0 = _run[a * 2 + 1];
                double tz = (_run[b * 2] - z0) / len, ty = (_run[b * 2 + 1] - y0) / len;
                var p = new Vector3(x, (float)(y0 + ty * len * f), (float)(z0 + tz * len * f));
                // (A plate's length lies along the run; its outer face looks away from the wheels.)
                _plates.SetInstanceTransform(side * _count + k, new Transform3D(new Basis(Vector3.Right, (float)Math.Atan2(-ty, tz)), p));
            }
        }
    }

    /// <summary>
    /// Her road wheels and track standing at rest, as one plain mesh in her body's frame (centred on
    /// her centre of mass), two meshes with their materials: for a parked truck merged whole (scripts/Main.cs).
    /// </summary>
    public static Node3D AtRest(string kind, VehicleSpec T)
    {
        var g = new TrackGear(kind, T);
        var K = Kit.Of(T);
        var holders = new List<Node3D>();
        var spin = new List<double>();
        for (int i = 0; i < K.MOUNTS.Count; i++)
        {
            var m = K.MOUNTS[i].p;
            holders.Add(new Node3D { Position = new Vector3((float)m.x, (float)(m.y - Kit.RestLength(T, K.MOUNTS[i].front)), (float)m.z) });
            spin.Add(0);
        }
        g.Update(holders, spin, 0, 0, 0);
        foreach (var h in holders) h.Free();
        var at = new Node3D { Name = "trackRest" };
        foreach (var mm in new[] { g._wheels, g._plates })
        {
            var mesh = new ArrayMesh();
            for (int s = 0; s < mm.Mesh.GetSurfaceCount(); s++)
            {
                var st = new SurfaceTool();
                st.Begin(Mesh.PrimitiveType.Triangles);
                for (int i = 0; i < mm.InstanceCount; i++) st.AppendFrom(mm.Mesh, s, g.Root.Transform * mm.GetInstanceTransform(i));
                st.Commit(mesh);
                mesh.SurfaceSetMaterial(s, mm.Mesh.SurfaceGetMaterial(s));
            }
            at.AddChild(new MeshInstance3D { Mesh = mesh });
        }
        g.Root.Free();
        return at;
    }
}
