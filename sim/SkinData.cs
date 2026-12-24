using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace DeadIron.Sim;

/// <summary>
/// A kind's SKIN (docs/RESTORE.md, tools/export/skin.cjs): every painted piece of her in one mesh, in her design
/// frame, shut and at rest, each point knowing which PLACE of the parts register it belongs to (0 her shell, 1..n
/// the register's in order, n + 1 all the rest) and which hinge it turns on. Read here, in plain numbers, because
/// the rules need it as well as the drawing: where a part's metal is, and where on it rust starts (sim/Restore.cs).
/// </summary>
public sealed class SkinData
{
    public sealed class Hinge { public string id, mesh, place; public bool cab; }
    /// <summary>A run of triangles (in `index`): of one place; drawn on her ("truck"), as a loose part ("loose"), or both.</summary>
    public sealed class Group { public int place, start, count; public string mode; public bool glass; public bool OnHer => mode != "loose"; public bool Off => mode != "truck"; }
    sealed class Header { public string kind; public List<string> places, off; public List<Hinge> hinges; public List<Group> groups; public int vertices, indices; }

    public string kind;
    public List<string> places;
    public List<Hinge> hinges;
    public List<Group> groups;
    public int vertices;
    /// <summary>x y z (m) a point; nx ny nz (-127..127) and its hinge; r g b (sRGB) and its paint (+128: a sheet that may rust through); its rust box; its place.</summary>
    public float[] pos, rustBox;
    public sbyte[] normal;
    public byte[] hinge, colour, paint, place;
    public int[] index;

    /// <summary>The paints that are metal which tools can work (view/pixelPaint.ts PAINTS): her painted sheet, and her frame's.</summary>
    public const int ARMY = 1, CHASSIS = 2, CHEQUER = 6;
    public static bool IsMetal(int paint) => paint % 128 is ARMY or CHASSIS or CHEQUER;

    static readonly Dictionary<string, SkinData> made = new();
    /// <summary>A kind's skin, read once (null: a kind with none). Safe from any thread.</summary>
    public static SkinData Of(string kind)
    {
        lock (made)
        {
            if (made.TryGetValue(kind, out var s)) return s;
            var bytes = Data.Skin(kind);
            return made[kind] = bytes == null ? null : new SkinData(bytes);
        }
    }

    SkinData(byte[] gz)
    {
        using var un = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        un.CopyTo(ms);
        var b = ms.ToArray();
        int n = BitConverter.ToInt32(b, 0);
        var h = JsonSerializer.Deserialize<Header>(b.AsSpan(4, n), new JsonSerializerOptions { IncludeFields = true });
        (kind, places, hinges, groups, vertices) = (h.kind, h.places, h.hinges, h.groups, h.vertices);
        int at = 4 + n;
        void Take(Array into, int size) { Buffer.BlockCopy(b, at, into, 0, size); at += size; }
        pos = new float[3 * vertices]; Take(pos, 12 * vertices);
        var nh = new sbyte[4 * vertices]; Take(nh, 4 * vertices);
        var cp = new byte[4 * vertices]; Take(cp, 4 * vertices);
        rustBox = new float[4 * vertices]; Take(rustBox, 16 * vertices);
        index = new int[h.indices]; Take(index, 4 * h.indices);
        place = new byte[vertices]; Take(place, vertices);
        normal = new sbyte[3 * vertices]; hinge = new byte[vertices]; colour = new byte[3 * vertices]; paint = new byte[vertices];
        for (int i = 0; i < vertices; i++)
        {
            for (int k = 0; k < 3; k++) { normal[3 * i + k] = nh[4 * i + k]; colour[3 * i + k] = cp[4 * i + k]; }
            hinge[i] = (byte)nh[4 * i + 3];
            paint[i] = cp[4 * i + 3];
        }
        foreach (var g in groups) if (g.mode == "loose" && IdOf(g.place)?.StartsWith("wheel") == true) Wheel = g.place;
    }

    /// <summary>The number of the one wheel that is drawn for all of hers (a right-hand one; a left one is the same turned round), or -1.</summary>
    public int Wheel { get; private set; } = -1;
    /// <summary>A place's number (0 the shell), or -1.</summary>
    public int NumberOf(string id) { if (id == Restore.SHELL) return 0; int i = places.IndexOf(id); return i < 0 ? -1 : i + 1; }
    /// <summary>A number's place: her shell, a place of the register, or null (what never comes off and is not worked).</summary>
    public string IdOf(int n) => n == 0 ? Restore.SHELL : n <= places.Count ? places[n - 1] : null;
}
