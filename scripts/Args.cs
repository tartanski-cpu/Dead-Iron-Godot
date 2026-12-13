using Godot;
using System.Collections.Generic;

namespace DeadIron;

/// <summary>
/// The game's switches (--place=, --diag...): the command line's, and in the headset also those left for one start by a
/// test over the cable. (The Quest starts a game a second time itself and drops the launch's own extras, so
/// `am start ... --esa command_line_params` never reaches the game there.) Two ways in, each good for one start only:
/// - a file, `args.txt` in the game's own folder on the headset (/sdcard/Android/data/com.tartanski.deadiron/files/;
///   user:// on a desktop), deleted as soon as it is read;
/// - the system property `debug.deadiron.args` (adb shell setprop).
/// Each holds the device's clock (seconds, `date +%s`) and then the switches, space apart:
///   1765660000 --place=rubicon --diag
/// and is taken only within five minutes of that time, so a leftover can never change a game started by hand later.
/// </summary>
public static class Args
{
    const string Prop = "debug.deadiron.args";
    const double Fresh = 300;
    static string[] _user;

    public static string[] User => _user ??= Read();

    static string[] Read()
    {
        var all = new List<string>(OS.GetCmdlineUserArgs());
        bool android = OS.GetName() == "Android";
        string file = android ? "/sdcard/Android/data/com.tartanski.deadiron/files/args.txt" : OS.GetUserDataDir() + "/args.txt";
        try
        {
            if (FileAccess.FileExists(file))
            {
                var text = FileAccess.GetFileAsString(file);
                var gone = DirAccess.RemoveAbsolute(file);
                Take(all, text, "file " + file + " (deleted: " + gone + ")");
            }
        }
        catch (System.Exception e) { Diag.Out("args: file " + file + " not read: " + e.Message); }
        if (android)
        {
            try
            {
                var output = new Godot.Collections.Array();
                int code = OS.Execute("/system/bin/getprop", new[] { Prop }, output);
                var text = output.Count > 0 ? output[0].AsString().Trim() : "";
                if (text != "") Take(all, text, "property " + Prop);
                else if (code != 0) Diag.Out("args: getprop gave " + code);
            }
            catch (System.Exception e) { Diag.Out("args: property not read: " + e.Message); }
        }
        return all.ToArray();
    }

    /// <summary>"time switch switch...": the switches added if the time is fresh.</summary>
    static void Take(List<string> all, string text, string from)
    {
        var parts = text.Split(new[] { ' ', '\n', '\r', '\t', ',' }, System.StringSplitOptions.RemoveEmptyEntries);
        double now = Time.GetUnixTimeFromSystem();
        if (parts.Length == 0 || !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double at))
        {
            Diag.Out("args: " + from + " ignored (no time first): " + text);
            return;
        }
        if (now - at > Fresh || at - now > Fresh)
        {
            Diag.Out($"args: {from} ignored (written {now - at:0} s ago): {text}");
            return;
        }
        for (int i = 1; i < parts.Length; i++)
        {
            var a = parts[i];
            if (a == "--") continue;
            if (!all.Contains(a)) all.Add(a);
        }
        Diag.Out($"args: from {from}, {now - at:0} s old: [{string.Join(" ", all)}]");
    }
}
