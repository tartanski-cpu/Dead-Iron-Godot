using System.Linq;
using Godot;
using Godot.Collections;

namespace DeadIron;

/// <summary>The detail level, chosen by the device (data/detail.json; docs/MAPS.md): "quest" on the
/// headset's own Android build, "pc" elsewhere, "ultra" only by choice (--detail=ultra, or a menu
/// setting "detail"). A level is a set of data/stage1.json keys laid over the file's own, drawing
/// settings only: nothing the truck's model reads goes in a level.</summary>
public static class Detail
{
    public static string Level { get; private set; } = "pc";

    /// <summary>Lays the chosen level's keys over `d` (data/stage1.json's numbers).</summary>
    public static void Apply(Dictionary d)
    {
        string level = OS.HasFeature("android") ? "quest" : "pc";
        if (d.ContainsKey("detail") && d["detail"].AsString() != "") level = d["detail"].AsString();
        if (MenuPrefs.Overrides.ContainsKey("detail") && MenuPrefs.Overrides["detail"].AsString() != "") level = MenuPrefs.Overrides["detail"].AsString();
        var arg = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--detail="));
        if (arg != null) level = arg.Substring(9);
        const string path = "res://data/detail.json";
        if (!FileAccess.FileExists(path)) return;
        var levels = Json.ParseString(FileAccess.GetFileAsString(path)).AsGodotDictionary()["levels"].AsGodotDictionary();
        if (!levels.ContainsKey(level)) { GD.PushWarning($"detail level {level} is not in {path}: pc instead"); level = "pc"; }
        Level = level;
        foreach (var kv in levels[level].AsGodotDictionary()) d[kv.Key] = kv.Value;
    }
}
