using System;
using Godot;
using Godot.Collections;

namespace DeadIron;

/// <summary>
/// What the start menu remembers on this machine (user://menu.json): the last map played and
/// when, your name, and your settings. The settings are overrides of data/stage1.json's keys
/// (Settings.Load lays them over it), so a setting is just a tuning number you chose.
/// </summary>
public static class MenuPrefs
{
    const string FilePath = "user://menu.json";
    static Dictionary _d;

    static Dictionary D
    {
        get
        {
            if (_d != null) return _d;
            _d = new Dictionary();
            if (FileAccess.FileExists(FilePath))
            {
                var v = Json.ParseString(FileAccess.GetFileAsString(FilePath));
                if (v.VariantType == Variant.Type.Dictionary) _d = v.AsGodotDictionary();
            }
            return _d;
        }
    }

    public static void Save()
    {
        using var f = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
        f?.StoreString(Json.Stringify(D, "  "));
    }

    /// <summary>The settings you have changed (keys of data/stage1.json, plus the menu's own: volume, snapTurn, readout).</summary>
    public static Dictionary Overrides
    {
        get
        {
            if (!D.ContainsKey("settings")) D["settings"] = new Dictionary();
            return D["settings"].AsGodotDictionary();
        }
    }

    public static Variant Get(string key, Variant fallback) => Overrides.ContainsKey(key) ? Overrides[key] : fallback;
    public static void Set(string key, Variant v) { Overrides[key] = v; Save(); }
    public static void ResetSettings() { D["settings"] = new Dictionary(); Save(); ApplyGlobal(); }

    public static string LastMap
    {
        get => D.ContainsKey("lastMap") ? D["lastMap"].AsString() : null;
        set { D["lastMap"] = value; D["lastPlayed"] = (long)Time.GetUnixTimeFromSystem(); Save(); }
    }

    /// <summary>When the last map was started (seconds since 1970), or 0.</summary>
    public static long LastPlayed => D.ContainsKey("lastPlayed") ? D["lastPlayed"].AsInt64() : 0;

    public static string Name
    {
        get => D.ContainsKey("name") ? D["name"].AsString() : "";
        set { D["name"] = value; Save(); }
    }

    /// <summary>The settings that are the whole game's, not one scene's: the sound's volume and the snap turn.</summary>
    public static void ApplyGlobal()
    {
        float vol = (float)Get("volume", 1.0).AsDouble();
        AudioServer.SetBusVolumeDb(0, vol <= 0.001f ? -80 : Mathf.LinearToDb(vol));
        Player.SnapDeg = (float)Get("snapTurn", 30.0).AsDouble();
    }

    /// <summary>"played yesterday", "played 3 hours ago"...</summary>
    public static string Ago(long then)
    {
        if (then <= 0) return "";
        double s = Time.GetUnixTimeFromSystem() - then;
        if (s < 120) return "played just now";
        if (s < 3600) return $"played {(int)(s / 60)} minutes ago";
        if (s < 2 * 3600) return "played an hour ago";
        if (s < 86400) return $"played {(int)(s / 3600)} hours ago";
        if (s < 2 * 86400) return "played yesterday";
        return $"played {(int)(s / 86400)} days ago";
    }
}

/// <summary>What the start menu chose for the game scene (scenes/main.tscn) to make.</summary>
public static class GameStart
{
    /// <summary>The map's id in data/maps.json, and its exported place's folder (null: data/stage1.json's own).</summary>
    public static string MapId, Place;
    /// <summary>The round-trip check (--menugo): the game goes back to the menu by itself after a few seconds, and the menu then quits.</summary>
    public static bool RoundTrip;
    /// <summary>Take the map's saved game back (the menu's Continue, a map's Carry on); false: a new game, in the barn.</summary>
    public static bool Resume;
}

/// <summary>One country of data/maps.json.</summary>
public sealed class MapInfo
{
    public string Id, Name, Region, Place, Thumb, Blurb, Size, Ground, Detail;
    public bool Test;
    public bool Ported => !string.IsNullOrEmpty(Place) && DeadIron.Place.Exists(Place);

    public static System.Collections.Generic.List<MapInfo> Load(string path = "res://data/maps.json")
    {
        var list = new System.Collections.Generic.List<MapInfo>();
        var root = Json.ParseString(FileAccess.GetFileAsString(path)).AsGodotDictionary();
        foreach (var v in root["maps"].AsGodotArray())
        {
            var m = v.AsGodotDictionary();
            string S(string k) => m.ContainsKey(k) && m[k].VariantType == Variant.Type.String ? m[k].AsString() : null;
            list.Add(new MapInfo
            {
                Id = S("id"), Name = S("name"), Region = S("region"), Place = S("place"), Thumb = S("thumb"),
                Blurb = S("blurb"), Size = S("size"), Ground = S("ground"), Detail = S("detail"),
                Test = m.ContainsKey("test") && m["test"].AsBool(),
            });
        }
        return list;
    }
}
