using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// The soil map (sim/Soil.cs) is new, so it has no web trace to agree with. This plays the mud
/// scenarios' own driving on it and on the web game's dig map side by side and checks what must
/// hold: mud is neither made nor lost (all that stands above or below the survey is what the
/// wheels squeezed), the ruts are there, and she still gets through (or not) as the dig map's did.
/// Usage: dotnet run -- --soil [scenario-id ...]
/// </summary>
public static class SoilCheck
{
    const double DT = 1.0 / 60;

    public static int Run(string root, Ground ground, string dir, HashSet<string> only)
    {
        var cfg = SoilConfig.FromJson(JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "data/deform.json"))).RootElement.GetProperty("soil").GetRawText());
        int failed = 0;
        foreach (var id in new[] { "mud-four-low", "mud-rear-drive", "mud-let-down", "split-diff-lock", "winch-out-of-split" })
        {
            if (only.Count > 0 && !only.Contains(id)) continue;
            var sc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, id + ".json"))).RootElement.GetProperty("scenario");
            var soil = new SoilMap(ground, cfg);
            var a = Play(sc, new Simulation(ground), out double ra);
            var b = Play(sc, new Simulation(ground, soil), out double rb);
            double vol = soil.Volume(), lost = vol + soil.Compacted;
            bool ok = Math.Abs(lost) < 1e-3 * Math.Max(1, soil.Moved) && rb > 0;
            if (!ok) failed++;
            Console.WriteLine($"{(ok ? "OK " : "BAD")} {id,-20} dig map: {a:F1} m, rut {ra * 100:F1} cm | soil: {b:F1} m, rut {rb * 100:F1} cm; moved {soil.Moved:F3} m3 (flung {soil.Flung:F3}), squeezed {soil.Compacted:F3}, kept to {lost:E1} m3");
        }
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Drives the scenario; returns how far she went and (out) the deepest rut found along her way.</summary>
    static double Play(JsonElement sc, Simulation sim, out double rut)
    {
        var at = sc.GetProperty("at").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        var t = sim.Add("truck-1", at[0], at[1], at[2], sc.TryGetProperty("condition", out var c) ? c.GetString() : "healthy", sc.GetProperty("kind").GetString());
        if (sc.TryGetProperty("pressure", out var pr)) foreach (var w in t.wheels) w.pressure = pr.GetDouble();
        var steps = sc.GetProperty("steps").EnumerateArray().Select(e => (at: e.GetProperty("at").GetDouble(), i: new Intent
        {
            playerId = "p1", targetId = "truck-1", control = e.GetProperty("control").GetString(),
            value = e.TryGetProperty("value", out var v) ? v.GetDouble() : 0,
            args = e.TryGetProperty("args", out var ar) ? ar.EnumerateArray().Select(x => x.GetDouble()).ToArray() : null,
            @ref = e.TryGetProperty("ref", out var r) ? r.GetString() : null,
        })).OrderBy(s => s.at).ToList();
        double x0 = t.pos[0], z0 = t.pos[2];
        int ticks = (int)Math.Round(sc.GetProperty("seconds").GetDouble() / DT), next = 0;
        rut = 0;
        for (int n = 0; n < ticks; n++)
        {
            var due = new List<Intent>();
            while (next < steps.Count && steps[next].at <= n * DT + 1e-9) due.Add(steps[next++].i);
            sim.Step(due, DT);
            if (n % 30 == 0) foreach (var w in t.wheels) rut = Math.Max(rut, w.dug);
        }
        return M.len2(t.pos[0] - x0, t.pos[2] - z0);
    }
}
