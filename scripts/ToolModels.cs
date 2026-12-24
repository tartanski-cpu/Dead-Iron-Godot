using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Text.Json;
using Godot;

namespace DeadIron;

/// <summary>
/// A tool or a supply as drawn: the web game's own model of it (tools/export/tools.cjs, data/tools/tools.gzdata), held at
/// its grip (its origin), pointing along -z. One mesh, and one more for each piece that moves (a needle, a disc, a treadle).
/// </summary>
public sealed class ToolModel
{
    public string Kind;
    public Node3D Root;
    /// <summary>The moving pieces by name, and where each stands at rest.</summary>
    public readonly Dictionary<string, (MeshInstance3D m, Transform3D rest)> Parts = new();
    readonly List<MeshInstance3D> _all = new();
    bool _held;

    internal void Add(string name, MeshInstance3D m) { _all.Add(m); if (name != "") Parts[name] = (m, m.Transform); }

    /// <summary>A moving piece turned or shifted from where it rests.</summary>
    public void Move(string part, Transform3D by) { if (Parts.TryGetValue(part, out var p)) p.m.Transform = p.rest * by; }
    public void Turn(string part, Vector3 axis, double rad) => Move(part, new Transform3D(new Basis(axis, (float)rad), Vector3.Zero));
    public MeshInstance3D this[string part] => Parts.TryGetValue(part, out var p) ? p.m : null;

    /// <summary>Drawn over what it would poke into (held, on a flat screen).</summary>
    public void OnTop(bool on)
    {
        if (on == _held) return;
        _held = on;
        foreach (var m in _all) if (m.MaterialOverride != ToolModels.Tint) m.MaterialOverride = on ? ToolModels.Held : ToolModels.Plain;
    }
}

public static class ToolModels
{
    sealed class Piece { public string name { get; set; } public float[] at { get; set; } public float[] q { get; set; } public bool hidden { get; set; } public int start { get; set; } public int count { get; set; } }
    sealed class Tool { public string name { get; set; } public float[] tip { get; set; } public float bottom { get; set; } public List<Piece> parts { get; set; } }
    sealed class Head { public int vertices { get; set; } public Dictionary<string, Tool> tools { get; set; } }

    static Head _head;
    static Vector3[] _pos, _nrm;
    static Color[] _col;
    static readonly Dictionary<string, List<ArrayMesh>> _meshes = new();
    public static StandardMaterial3D Plain, Tint;
    public static ShaderMaterial Held;

    static void Load()
    {
        if (_head != null) return;
        using var zip = new GZipStream(new System.IO.MemoryStream(Godot.FileAccess.GetFileAsBytes("res://data/tools/tools.gzdata")), CompressionMode.Decompress);
        using var ms = new System.IO.MemoryStream();
        zip.CopyTo(ms);
        var b = ms.ToArray();
        int len = BitConverter.ToInt32(b, 0), at = 4 + len;
        _head = JsonSerializer.Deserialize<Head>(b.AsSpan(4, len));
        int n = _head.vertices;
        (_pos, _nrm, _col) = (new Vector3[n], new Vector3[n], new Color[n]);
        for (int i = 0; i < n; i++)
        {
            _pos[i] = new Vector3(BitConverter.ToSingle(b, at + i * 12), BitConverter.ToSingle(b, at + i * 12 + 4), BitConverter.ToSingle(b, at + i * 12 + 8));
            int k = at + n * 12 + i * 4, c = k + n * 4;
            _nrm[i] = new Vector3((sbyte)b[k], (sbyte)b[k + 1], (sbyte)b[k + 2]) / 127f;
            _col[i] = Color.Color8(b[c], b[c + 1], b[c + 2]);
        }
        Plain = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.75f };
        Tint = new StandardMaterial3D { Roughness = 0.6f };
        Held = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/held.gdshader") };
    }

    public static bool Has(string kind) { Load(); return _head.tools.ContainsKey(kind); }
    public static string NameOf(string kind) { Load(); return _head.tools.TryGetValue(kind, out var t) && t.name != null ? t.name : kind; }
    /// <summary>Its working end, from the hand that holds it (its jaws, its spout, its nozzle).</summary>
    public static Vector3 Tip(string kind) { Load(); return _head.tools.TryGetValue(kind, out var t) ? new Vector3(t.tip[0], t.tip[1], t.tip[2]) : new Vector3(0, 0, -0.1f); }
    /// <summary>How far below its grip its foot is (a negative number).</summary>
    public static float Bottom(string kind) { Load(); return _head.tools.TryGetValue(kind, out var t) ? t.bottom : 0; }

    static List<ArrayMesh> Meshes(string kind)
    {
        if (_meshes.TryGetValue(kind, out var l)) return l;
        l = new();
        foreach (var p in _head.tools[kind].parts)
        {
            var a = new Godot.Collections.Array();
            a.Resize((int)Mesh.ArrayType.Max);
            // (Godot's front faces wind the other way.)
            var (v, n, c) = (new Vector3[p.count], new Vector3[p.count], new Color[p.count]);
            for (int i = 0; i < p.count; i++)
            {
                int s = p.start + i - i % 3 + (3 - i % 3) % 3;
                (v[i], n[i], c[i]) = (_pos[s], _nrm[s], _col[s]);
            }
            a[(int)Mesh.ArrayType.Vertex] = v;
            a[(int)Mesh.ArrayType.Normal] = n;
            a[(int)Mesh.ArrayType.Color] = c;
            var m = new ArrayMesh();
            m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
            l.Add(m);
        }
        return _meshes[kind] = l;
    }

    public static ToolModel Make(string kind)
    {
        Load();
        var t = new ToolModel { Kind = kind, Root = new Node3D { Name = "Tool-" + kind } };
        var parts = _head.tools[kind].parts;
        var meshes = Meshes(kind);
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var m = new MeshInstance3D
            {
                Mesh = meshes[i], MaterialOverride = Plain, Visible = !p.hidden, VisibilityRangeEnd = 40, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(new Basis(new Quaternion(p.q[0], p.q[1], p.q[2], p.q[3])), new Vector3(p.at[0], p.at[1], p.at[2])),
            };
            t.Root.AddChild(m);
            t.Add(p.name, m);
        }
        return t;
    }
}
