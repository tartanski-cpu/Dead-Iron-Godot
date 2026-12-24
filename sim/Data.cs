using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeadIron.Sim;

/// <summary>
/// The data the model runs on: the world's numbers (config.json) and every vehicle pack
/// (vehicles/*.json). Loaded once from a folder (data/sim). A new kind of vehicle is a new file
/// in that folder: no code.
/// </summary>
public static class Data
{
    public static SimConfig Config { get; private set; }
    static readonly Dictionary<string, VehiclePack> packs = new();

    static readonly JsonSerializerOptions Options = new() { IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip };

    /// <summary>Reads config.json and vehicles/*.json from `folder`. `read` lets Godot hand over its own files (res://); by default the disk.</summary>
    public static void Load(string folder, Func<string, string> read = null, IEnumerable<string> kinds = null, IReadOnlyDictionary<string, string> refits = null, Func<string, byte[]> bytes = null)
    {
        skins = folder.EndsWith("sim") ? folder[..^3] + "skins" : folder + "/skins";
        Data.bytes = bytes ?? (f => File.Exists(f) ? File.ReadAllBytes(f) : null);
        read ??= File.ReadAllText;
        Config = JsonSerializer.Deserialize<SimConfig>(read(folder + "/config.json"), Options);
        packs.Clear();
        kinds ??= KindsIn(folder);
        foreach (var k in kinds)
        {
            var text = read(folder + "/vehicles/" + k + ".json");
            if (refits != null && refits.TryGetValue(k, out var refit))
            {
                var pack = JsonNode.Parse(text).AsObject();
                Lay(pack, JsonNode.Parse(refit).AsObject());
                text = pack.ToJsonString();
            }
            packs[k] = JsonSerializer.Deserialize<VehiclePack>(text, Options);
        }
        Loose.Forget();
        Restore.Forget();
    }

    /// <summary>A refit laid over a pack: its objects merged key by key, anything else in its place (a key the refit does not name stays).</summary>
    static void Lay(JsonObject onto, JsonObject refit)
    {
        foreach (var (key, v) in refit)
        {
            if (key.StartsWith("_")) continue;
            if (v is JsonObject o && onto[key] is JsonObject under) Lay(under, o);
            else onto[key] = v?.DeepClone();
        }
    }

    static string skins;
    static Func<string, byte[]> bytes;
    /// <summary>A kind's skin file (data/skins/&lt;kind&gt;.gzdata, beside data/sim), or null for none.</summary>
    public static byte[] Skin(string kind) => bytes?.Invoke(skins + "/" + kind + ".gzdata") is { Length: > 0 } b ? b : null;

    static IEnumerable<string> KindsIn(string folder)
    {
        foreach (var f in Directory.GetFiles(Path.Combine(folder, "vehicles"), "*.json")) yield return Path.GetFileNameWithoutExtension(f);
    }

    public static VehiclePack Pack(string kind) => packs.TryGetValue(kind, out var p) ? p : throw new ArgumentException($"no vehicle pack '{kind}'");
    /// <summary>Her description (the web's `specOf`; no fitted engine of another design, no accessories laid over yet).</summary>
    public static VehicleSpec SpecOf(TruckState t) => Pack(t.spec).spec;
    public static IEnumerable<string> Kinds => packs.Keys;
}
