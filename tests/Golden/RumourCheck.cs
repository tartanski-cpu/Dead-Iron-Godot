using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// The rumoured wrecks (sim/Rumours.cs) against the web game's own (tests/golden/rumours/&lt;place&gt;.json, from
/// tools/export/wrecks.test.ts): for five game numbers on every map, which wrecks there are, where, their
/// decay, whether shut in a shed or on their side, and each one's tip word for word with its wedge. Then the
/// rules on the proving ground: no tip with no radio on, the listening clock, finding, saving nothing twice.
/// Run: dotnet run -- --rumours
/// </summary>
public static class RumourCheck
{
    static int bad;
    static void Is(string what, object got, object want)
    {
        bool same = got is double a && want is double b ? Math.Abs(a - b) < 1e-6 : Equals(got, want);
        if (same) return;
        bad++;
        if (bad < 20) Console.WriteLine($"  OUT {what}: {got} where the web has {want}");
    }

    public static int Run(string root, Ground proving)
    {
        var cfg = RumourConfig.FromJson(File.ReadAllText(Path.Combine(root, "data/rumours.json")));
        int wrecks = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(root, "tests/golden/rumours"), "*.json").OrderBy(f => f))
        {
            string place = Path.GetFileNameWithoutExtension(f);
            var g = JsonDocument.Parse(File.ReadAllText(f)).RootElement;
            var R = new Rumours(cfg, File.ReadAllText(Path.Combine(root, $"data/places/{place}/wrecks.json")), g.GetProperty("barn")[0].GetDouble(), g.GetProperty("barn")[1].GetDouble());
            int i = 0;
            foreach (var gap in g.GetProperty("gaps").EnumerateArray()) Is($"{place} gap {++i}", R.Gap(i), gap.GetDouble());
            foreach (var game in g.GetProperty("games").EnumerateArray())
            {
                double seed = game.GetProperty("seed").GetDouble();
                var dealt = R.Deal(seed);
                var web = game.GetProperty("wrecks").EnumerateArray().ToArray();
                Is($"{place} {seed} count", dealt.Count, web.Length);
                for (int n = 0; n < Math.Min(web.Length, dealt.Count); n++)
                {
                    wrecks++;
                    var d = dealt[n];
                    var w = web[n];
                    string at = $"{place} {seed} {d.id}";
                    Is(at + " id", d.id, w.GetProperty("id").GetString());
                    Is(at + " what", d.what, w.GetProperty("what").GetString());
                    Is(at + " kind", d.kind, w.GetProperty("kind").GetString());
                    Is(at + " x", d.site.x, w.GetProperty("x").GetDouble());
                    Is(at + " z", d.site.z, w.GetProperty("z").GetDouble());
                    Is(at + " shed", d.shed, w.GetProperty("shed").GetBoolean());
                    Is(at + " rolled", d.rolled, w.GetProperty("rolled").GetBoolean());
                    var dec = w.GetProperty("decay");
                    Is(at + " age", d.decay.age, dec.GetProperty("age").GetDouble());
                    Is(at + " livery", d.decay.livery, dec.GetProperty("livery").GetInt32());
                    Is(at + " doors", string.Join(",", d.decay.missing.doors), string.Join(",", dec.GetProperty("missing").GetProperty("doors").EnumerateArray().Select(b => b.GetBoolean())));
                    Is(at + " parts", string.Join(",", d.decay.missing.parts), string.Join(",", dec.GetProperty("missing").GetProperty("parts").EnumerateArray().Select(b => b.GetString())));
                    Is(at + " tyres", string.Join(",", d.decay.tyres), string.Join(",", dec.GetProperty("tyres").EnumerateArray().Select(b => b.GetDouble())));
                    Is(at + " brakes", string.Join(",", d.decay.brakes), string.Join(",", dec.GetProperty("brakes").EnumerateArray().Select(b => b.GetBoolean())));
                    var t = new TruckState { id = d.id, spec = d.kind, wreck = d.what, wreckAt = d.shed ? "shed" : d.site.setting, quat = d.rolled ? new[] { 0, Math.Sqrt(0.5), Math.Sqrt(0.5), 0 } : new double[] { 0, 0, 0, 1 } };
                    var tip = R.TipFor(t, d.site.x, d.site.z, w.GetProperty("rise").GetDouble(), Decay.Stream(M.round(d.site.x * 31 + d.site.z * 17 + (n + 1) * 7919)));
                    var wt = w.GetProperty("tip");
                    Is(at + " text", tip.text, wt.GetProperty("text").GetString());
                    Is(at + " title", tip.title, wt.GetProperty("title").GetString());
                    Is(at + " x", tip.x, wt.GetProperty("x").GetDouble());
                    Is(at + " z", tip.z, wt.GetProperty("z").GetDouble());
                    var sec = wt.GetProperty("sector");
                    for (int e = 0; e < 2; e++)
                    {
                        Is(at + " bearing", tip.bearing[e], sec.GetProperty("bearing")[e].GetDouble());
                        Is(at + " dist", tip.dist[e], sec.GetProperty("dist")[e].GetDouble());
                    }
                }
            }
        }
        Console.WriteLine($"rumours: {wrecks} wrecks and tips on {Directory.GetFiles(Path.Combine(root, "tests/golden/rumours")).Length} maps against the web game: {(bad == 0 ? "ALL AGREE" : bad + " out")}");
        Rules(cfg, proving);
        return bad == 0 ? 0 : 1;
    }

    /// <summary>The rules, on the proving ground: a barn at the origin, five sites round it.</summary>
    static void Rules(RumourConfig cfg, Ground ground)
    {
        void Ok(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}"); }
        cfg = RumourConfig.FromJson(JsonSerializer.Serialize(cfg, new JsonSerializerOptions { IncludeFields = true }));
        cfg.apart = 20;
        var R = new Rumours(cfg, "{\"sites\":[[60,0,0,0,1],[-60,0,1,1,1],[0,60,2,2,1],[0,-60,3,2,1],[50,50,4,1,1]]}", 0, 0);
        var sim = new Simulation(ground);
        var me = sim.Add("truck-1", 0, 0, 0);
        R.NewGame(sim, 7);
        Ok("five wrecks in the world", Rumours.Wrecks(sim).Count() == 5);
        Ok("three projects and two donors, the donors' engines solid", Rumours.Wrecks(sim).Count(t => t.wreck == "donor" && Parts.FaultIn(t, "engine", "seized") == 1) == 2);
        var no = Array.Empty<Intent>();
        // `s` seconds of it, by the truck, in her seat or on foot at (x, z).
        void Go(double s, TruckState seat, double x = 0, double z = 0) { for (int i = 0; i < s * 60; i++) { sim.Step(no, 1.0 / 60); R.Step(sim, x, z, seat); } }
        Go(cfg.tipsFirst + 5, null);
        Ok("nothing heard with no radio on", R.S.list.Count == 0 && R.S.heard == 0);
        var moved = Rumours.Wrecks(sim).ToDictionary(t => t.id, t => (double[])t.pos.Clone());
        me.master = true;
        Go(cfg.tipsFirst - 2, me);
        Ok("nothing before the first gap is listened through", R.S.list.Count == 0);
        Go(4, me);
        Ok($"the first tip after {cfg.tipsFirst} s of the cab radio", R.S.list.Count == 1 && R.Came == R.S.list[0]);
        Console.WriteLine($"       \"{R.S.list[0].text}\"");
        me.cb = 4;
        double had = R.S.heard;
        Go(3, me);
        Ok("off channel 16 the clock stands still", R.S.heard == had);
        me.master = false;
        R.S.barnRadio = true;
        Go(R.S.next - R.S.heard + 2, null);
        Ok("the second over the barn's radio", R.S.list.Count == 2);
        Go(620, null);
        Ok("no third while two are out unfound", R.S.list.Count == 2);
        var first = sim.trucks[R.S.list[0].truck];
        Go(1, null, first.pos[0] + 20, first.pos[2]);
        Ok("the first found by coming to her", R.S.list[0].found && !R.S.list[1].found);
        Go(2, null);
        Ok("then the third comes at once (the clock waited)", R.S.list.Count == 3);
        var last = Rumours.Wrecks(sim).First(t => R.Of(t.id) == null);
        Go(1, null, last.pos[0], last.pos[2] + 10);
        Ok("one come upon with no tip is put down as found", R.Of(last.id) is { found: true, chance: true });
        Ok("every wreck still where she was left (within 0.6 m)", Rumours.Wrecks(sim).All(t => M.len2(t.pos[0] - moved[t.id][0], t.pos[2] - moved[t.id][2]) < 0.6));
        // Her handbrake is off while a hook is on her, on again after.
        me.winch.hook = "anchored"; me.winch.anchor = first.id + "/front";
        R.Step(sim, 0, 0, null);
        bool off = !first.handbrake;
        me.winch.hook = "home"; me.winch.anchor = null;
        R.Step(sim, 0, 0, null);
        Ok("a wreck's handbrake off while hooked on, and on again", off && first.handbrake);
        // The channel buttons go round 1 to 16.
        me.cb = null;
        void Press(string c) { sim.Step(new[] { new Intent { playerId = "me", targetId = "truck-1", control = c, value = 1 } }, 1.0 / 60); }
        Press("cbUp"); bool one = me.cb == 1; Press("cbDown"); bool sixteen = me.cb == 16; Press("cbDown"); bool fifteen = me.cb == 15; Press("cb16");
        Ok("channels go round: 16 up to 1, down to 16, 15; CH 16 back", one && sixteen && fifteen && me.cb == 16);
    }
}
