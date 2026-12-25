using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>A used part as the breaker's yard has it: how worn, what is wrong with it, and what is said of it.</summary>
public sealed class UsedOffer { public FittedPart fit; public double age; public string note; }

/// <summary>
/// PARTS AND SUPPLIES BOUGHT (the web game's sim/shop.ts, its parts counter): any part of any truck, new, reconditioned
/// or used, delivered to the barn's pallets; rebuild kits, filler, jacks and so on off the shelves. Paid from the money in
/// hand (`Simulation.money`). A used part is cheap and, if it is a machine, has something wrong that one of the kits mends.
/// Not here: trucks for sale, and the web's days when the makers are out of stock.
/// </summary>
public static class Shop
{
    static ShopConfig S => Data.Config.shop;
    public static readonly string[] GRADES = { "new", "recon", "used" };
    /// <summary>The supplies sold by the piece, in the order the board lists them.</summary>
    public static readonly string[] SUPPLIES = { "patchKit", "kitStarter", "kitRadiator", "kitCarb", "kitDistributor", "kitEngine", "oilFilter", "spray", "link" };
    public static readonly Dictionary<string, string> NAMES = new()
    {
        ["patchKit"] = "Tin of body filler and patches", ["kitStarter"] = "Starter rebuild kit", ["kitCarb"] = "Carburettor rebuild kit", ["kitDistributor"] = "Distributor kit: points and a cap",
        ["kitRadiator"] = "Radiator core", ["kitEngine"] = "Engine rebuild kit", ["oilFilter"] = "Oil filter", ["spray"] = "Can of starting spray", ["link"] = "Pair of spare track links",
    };
    static readonly Dictionary<string, string> SAYS = new()
    {
        ["starter:seized"] = "Seized solid", ["starter:weak"] = "Drags: the brushes are done", ["radiator:leak"] = "Weeps at the bottom tank", ["engine:compression"] = "Low on compression",
        ["engine:seized"] = "Seized: will not turn by hand", ["carburettor:gummed"] = "Gummed up from standing", ["distributor:points"] = "The points are burnt", ["distributor:cap"] = "The cap is cracked",
    };

    public static string LabelOf(string kind, string place) => Catalogue.PartOf(Catalogue.OwnPart(kind, place))?.name ?? Loose.PlaceOf(kind, place)?.label ?? place;

    /// <summary>What a part costs (£), by its grade.</summary>
    public static double PartPrice(string kind, string place, string grade)
    {
        var own = Catalogue.PartOf(Catalogue.OwnPart(kind, place));
        double full = own?.price ?? Math.Max(S.part.least, M.round((Loose.PlaceOf(kind, place)?.mass ?? 10) * S.part.perKg));
        return grade == "new" ? full : Math.Max(1, M.round(full * (grade == "recon" ? S.part.recon : S.used.price)));
    }
    public static double SupplyPrice(string kind) => S.kit.TryGetValue(kind, out var p) ? p : 0;

    /// <summary>What is sold for a kind of truck: every place of hers that comes off, but for what the game leaves off every truck. (One wheel stands for all of hers.)</summary>
    public static IEnumerable<Place> Stock(string kind)
    {
        bool wheel = false;
        foreach (var p in Data.Pack(kind).places)
        {
            if (Data.Config.parts.leftOff.Contains(p.id) || p.addon) continue;
            if (p.wheel != null) { if (wheel) continue; wheel = true; }
            yield return p;
        }
    }

    /// <summary>The used part of this sort there is today: the same whenever it is asked, another once it is bought.</summary>
    public static UsedOffer Offer(Simulation s, string kind, string place)
    {
        s.sold.TryGetValue($"{kind}|{place}", out int n);
        uint h = 2166136261;
        foreach (char ch in $"{s.shopSeed}|{kind}|{place}|{n}") h = unchecked((h ^ ch) * 16777619);
        var r = Decay.Stream(h % 1000003);
        r();
        double age = S.used.wear[0] + (S.used.wear[1] - S.used.wear[0]) * r();
        string from = Data.Pack(kind).spec.name ?? kind, own = Catalogue.OwnPart(kind, place);
        if (own == null) return new UsedOffer { age = age, note = $"Off a {from}. Tired, but it is all there." };
        var fit = new FittedPart { part = own, wear = age, grime = S.used.grime };
        string family = Catalogue.PartOf(own).family;
        var pool = (from k in Data.Config.restore.kits where k.Value.family == family from f in k.Value.fixes where SAYS.ContainsKey($"{family}:{f}") select (kit: k.Key, fault: f)).ToList();
        int count = Math.Min(pool.Count, r() < S.used.second ? 2 : 1);
        var said = new List<string>();
        var wants = new HashSet<string>();
        for (int i = 0; i < count && !fit.faults.ContainsKey("seized"); i++)
        {
            var one = pool[(int)Math.Floor(r() * pool.Count)];
            pool.Remove(one);
            if (one.fault == "seized" && fit.faults.Count > 0) continue;
            fit.faults[one.fault] = one.fault == "seized" ? 1 : 0.75 + 0.25 * r();
            said.Add(SAYS[$"{family}:{one.fault}"]);
            string want = NAMES[one.kit].ToLowerInvariant();
            wants.Add(("aeiou".Contains(want[0]) ? "an " : "a ") + want);
        }
        return new UsedOffer { age = age, fit = fit, note = said.Count > 0 ? $"Off a {from}. {string.Join(". ", said)}. Wants {string.Join(" and ", wants)}." : $"Off a {from}. Tired, but it works." };
    }

    /// <summary>A part ordered: paid for, and lying in the barn. Null: not sold, or not enough money.</summary>
    public static LoosePart Order(Simulation s, string kind, string place, string grade)
    {
        if (s.workshop == null || !Stock(kind).Any(p => p.id == place) || Array.IndexOf(GRADES, grade) < 0) return null;
        if (!s.Pay($"Ordered: {LabelOf(kind, place).ToLowerInvariant()}", PartPrice(kind, place, grade))) return null;
        var offer = grade == "used" ? Offer(s, kind, place) : null;
        if (offer != null) s.sold[$"{kind}|{place}"] = s.sold.GetValueOrDefault($"{kind}|{place}") + 1;
        double age = offer?.age ?? (grade == "recon" ? S.part.reconAge : 0);
        var own = Catalogue.PartOf(Catalogue.OwnPart(kind, place));
        var (x, z, yaw) = s.workshop.DeliveryAt(s.parts, (own?.mass ?? Loose.PlaceOf(kind, place).mass) > Data.Config.parts.handMost);
        // (A reconditioned panel is sound, only worn; a used one is as rusty as its age.)
        var o = Loose.NewPart(s.parts, kind, place, x, z, yaw, age, new PartLook { age = age, holes = grade == "recon" ? 0 : null, kept = grade == "new" });
        o.from = "shop";
        if (offer != null) { o.note = offer.note; if (offer.fit != null) o.fit = offer.fit; }
        return o;
    }

    /// <summary>A supply bought off the shelves, into a hand. Its id, or null.</summary>
    public static string Buy(Simulation s, string kind, string player, int hand)
    {
        if (Array.IndexOf(SUPPLIES, kind) < 0) return null;
        if (!s.Pay($"From the shelves: {NAMES[kind].ToLowerInvariant()}", SupplyPrice(kind))) return null;
        int n = 1;
        while (s.items.ContainsKey($"{kind}#{n}")) n++;
        string id = $"{kind}#{n}";
        s.items[id] = new ItemState { id = id, kind = kind, amount = Items.FullOf(kind), shelf = true };
        Items.TakeItem(s.items, s.trucks, null, id, player, hand);
        return id;
    }
}
