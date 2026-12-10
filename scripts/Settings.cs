using Godot;
using Godot.Collections;

namespace DeadIron;

/// <summary>The tuning file data/stage1.json, read once. Numbers live there, not in the code.</summary>
public sealed class Settings
{
    readonly Dictionary _d;

    Settings(Dictionary d) { _d = d; }

    public static Settings Load(string path)
    {
        var text = FileAccess.GetFileAsString(path);
        var v = Json.ParseString(text);
        return new Settings(v.AsGodotDictionary());
    }

    public float F(string key, float fallback = 0) => _d.ContainsKey(key) ? (float)_d[key].AsDouble() : fallback;
    public int I(string key, int fallback = 0) => _d.ContainsKey(key) ? (int)_d[key].AsDouble() : fallback;
    public bool B(string key, bool fallback = false) => _d.ContainsKey(key) ? _d[key].AsBool() : fallback;
    public string S(string key, string fallback = "") => _d.ContainsKey(key) ? _d[key].AsString() : fallback;

    public float[] Floats(string key)
    {
        var a = _d[key].AsGodotArray();
        var o = new float[a.Count];
        for (int i = 0; i < a.Count; i++) o[i] = (float)a[i].AsDouble();
        return o;
    }
}
