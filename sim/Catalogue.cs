using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>A part of the catalogue: `family:variant`, its tags the variant's words ("starter:heavy").</summary>
public sealed class CataloguePart { public string id, family, name; public string[] tags; public double mass, price; public List<string> faults; }

/// <summary>
/// The parts catalogue (the web game's sim/catalogue.ts): what fits what. A part fits a slot of its own family when
/// its tags include every tag the slot names, whatever kind of truck it came off: a starter off a Drover goes on a
/// Ranger because both are heavy.
/// </summary>
public static class Catalogue
{
    static readonly string[] SIZES = { "", "big", "bigger" }, WIDTHS = { "", "wide", "wider" };
    static List<CataloguePart> all;
    static Dictionary<string, CataloguePart> byId;
    static SimConfig from;

    static void Make()
    {
        if (from == Data.Config) return;
        all = new();
        foreach (var (family, f) in Data.Config.catalogue)
            foreach (var (variant, v) in f.variants)
            {
                void Put(string name, double mass, double price)
                {
                    var tags = name.Split('-');
                    all.Add(new CataloguePart { id = $"{family}:{name}", family = family, tags = tags, name = $"{f.name} ({string.Join(", ", tags)})", mass = mass, price = price, faults = f.faults });
                }
                if (family != "wheel") { Put(variant, v.mass, v.price); continue; }
                // (Each tread at every size and width, heavier by width times radius squared.)
                var T = Data.Config.tyres;
                for (int h = 0; h < 3; h++)
                    for (int w = 0; w < 3; w++)
                    {
                        double r = h == 0 ? 1 : T.sizes[SIZES[h]].radius, wd = w == 0 ? 1 : T.widths[WIDTHS[w]].width;
                        Put(string.Join("-", new[] { variant, SIZES[h], WIDTHS[w] }.Where(x => x != "")), M.round(v.mass * wd * r * r), M.round(v.price * (1 + h * T.priceStep.size + w * T.priceStep.width) / 5) * 5);
                    }
            }
        byId = all.ToDictionary(p => p.id);
        from = Data.Config;
    }

    public static CataloguePart PartOf(string id) { Make(); return id != null && byId.TryGetValue(id, out var p) ? p : null; }
    public static string FamilyName(string family) => Data.Config.catalogue.TryGetValue(family, out var f) ? f.name : family;
    public static SlotDef SlotOf(string kind, string id) => Data.Pack(kind).slots.Find(s => s.id == id);

    /// <summary>Whether a part goes in a slot: its family, and every tag the slot asks for.</summary>
    public static bool Fits(string part, SlotDef slot)
    {
        var p = PartOf(part);
        return p != null && slot != null && p.family == slot.family && slot.tags.TrueForAll(t => Array.IndexOf(p.tags, t) >= 0);
    }

    static readonly Dictionary<(string, string), string> own = new();
    /// <summary>The part a kind comes with in a slot: the catalogue's first that fits it.</summary>
    public static string OwnPart(string kind, string slot)
    {
        if (own.TryGetValue((kind, slot), out var id)) return id;
        Make();
        var s = SlotOf(kind, slot);
        return own[(kind, slot)] = s == null ? null : all.Find(p => Fits(p.id, s))?.id;
    }
}
