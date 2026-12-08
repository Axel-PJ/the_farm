using Farm.Sim.Content;
using Farm.Sim.Economy;

namespace Farm.Protocol.Client;

public enum ShopKind { None, Market, Smithy, Botanist }

/// <summary>Godot-free view rules for the Landmark NPCs (M2 favors spec §1): who stands where and which shop they keep.</summary>
public static class Townsfolk
{
    public static ShopKind ShopOf(string? npc) => npc switch
    {
        "traveling_merchant" => ShopKind.Market,
        "retired_blacksmith" => ShopKind.Smithy,
        "eccentric_botanist" => ShopKind.Botanist,
        _ => ShopKind.None,
    };

    /// <summary>The landmarks in interest that have an NPC standing at them.</summary>
    public static IEnumerable<(BuildingSnapshot Building, BuildingDef Def)> Present(GameClient c, ContentDatabase db)
    {
        foreach (var b in c.Buildings)
            if (db.Buildings.TryGetValue(b.Def, out var def) && def.Npc is not null) yield return (b, def);
    }

    /// <summary>Region-bound Port NPCs (<c>npc_fisher</c>, <c>npc_spinning_seal</c>) at their deterministic dock tiles.</summary>
    public static IEnumerable<(NpcDef Def, int X, int Y)> PortNpcs(GameClient c, ContentDatabase db)
    {
        foreach (var npc in db.Npcs.Values.OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            if (npc.Region != "port") continue;
            if (Farm.Sim.WorldGen.IslandGenerator.PortNpcSpot(c.WorldSeed, npc.Id) is { } spot)
                yield return (npc, spot.X, spot.Y);
        }
    }

    /// <summary>Returns the Port NPC whose 2-tile sprite covers <paramref name="x"/>,<paramref name="y"/>, if any.</summary>
    public static NpcDef? PortNpcAt(GameClient c, ContentDatabase db, int x, int y)
    {
        foreach (var (def, nx, ny) in PortNpcs(c, db))
            if (x == nx && (y == ny || y == ny - 1)) return def;
        return null;
    }

    /// <summary>The NPC whose sprite covers a clicked tile (it is two tiles tall), if any.</summary>
    public static InteractTarget? At(GameClient c, ContentDatabase db, int x, int y)
    {
        foreach (var (b, def) in Present(c, db))
        {
            var spot = Spot(def, b.X, b.Y);
            if (x == spot.X && (y == spot.Y || y == spot.Y - 1)) return new InteractTarget(TargetKind.Npc, b.Id);
        }
        return null;
    }

    /// <summary>Every completed favor in town, from the replicated chains.</summary>
    public static IReadOnlySet<string> CompletedFavors(IEnumerable<FavorSnapshot> favors) =>
        favors.SelectMany(f => f.Completed).ToHashSet(StringComparer.Ordinal);

    /// <summary>What one <paramref name="item"/> costs from the merchant now: season price, then the favor seed discount.</summary>
    public static long BuyPrice(ContentDatabase db, IReadOnlySet<string> completed, string item, long basePrice, Farm.Sim.Season season)
    {
        var price = SeasonPricing.Price(db, item, basePrice, season);
        return db.Items.TryGetValue(item, out var def) && def.Tags.Contains("seed")
            ? Favors.Discount(price, Favors.PriceMult(completed, db, "seeds")) : price;
    }

    /// <summary>Gold part of a tool upgrade after the favor discount.</summary>
    public static long UpgradeGold(ContentDatabase db, IReadOnlySet<string> completed, long gold) =>
        Favors.Discount(gold, Favors.PriceMult(completed, db, "tool_upgrades"));

    /// <summary>Unlock ids this NPC's favors have granted, in chain order: the fixed dressing of their landmark.</summary>
    public static IReadOnlyList<string> Dressing(ContentDatabase db, string npc, IReadOnlySet<string> tech) =>
        db.Contracts.Values.Where(c => c.Giver == npc && c.RewardUnlock is not null && tech.Contains(c.RewardUnlock))
            .OrderBy(c => c.Order ?? 0).ThenBy(c => c.Id, StringComparer.Ordinal).Select(c => c.RewardUnlock!).ToList();

    /// <summary>One-line summary of what finishing a favor pays.</summary>
    public static string Rewards(ContentDatabase db, ContractDef favor)
    {
        var parts = new List<string> { $"{favor.RewardGold}g" };
        parts.AddRange(favor.RewardItems.Select(r => $"{r.N}x {db.Items.GetValueOrDefault(r.Item)?.Name ?? r.Item}"));
        if (favor.RewardUnlock is { } unlock) parts.Add(Name(unlock));
        if (favor.RewardBackstory is not null) parts.Add("a story");
        if (favor.RewardModifier is { } m)
            parts.Add($"-{Math.Round((1 - m.Value) * 100)}% {(m.Scope == "seeds" ? "seed prices" : "tool upgrade gold")}");
        return string.Join(", ", parts);
    }

    /// <inheritdoc cref="NpcText.Name"/>
    public static string Name(string npc) => NpcText.Name(npc);

    /// <summary>The tile the NPC stands on: bottom middle of the landmark's footprint.</summary>
    public static (int X, int Y) Spot(BuildingDef def, int x, int y) => (x + def.Footprint[0] / 2, y + def.Footprint[1] - 1);

    /// <inheritdoc cref="NpcText.ArrivalLine"/>
    public static string ArrivalLine(BuildingDef def) => NpcText.ArrivalLine(def);
}

/// <summary>
/// Detects NPC arrivals during a session from the town-wide tech flags (not from buildings in interest, so walking up to an
/// old landmark is not an "arrival" and a far-away completion still is). The first observation is the baseline: whatever was
/// built before joining is reported by the Morning Ledger instead.
/// </summary>
public sealed class ArrivalTracker
{
    private HashSet<string>? _settled;

    /// <summary>Landmarks whose NPC arrived since the previous call, in id order. Call only once the tech flags are server state.</summary>
    public IReadOnlyList<BuildingDef> Observe(ContentDatabase db, IReadOnlySet<string> tech)
    {
        var now = db.Buildings.Values.Where(b => b.Npc is not null && b.GrantsTech.Count > 0 && b.GrantsTech.All(tech.Contains))
            .OrderBy(b => b.Id, StringComparer.Ordinal).ToList();
        if (_settled is null) { _settled = now.Select(b => b.Id).ToHashSet(StringComparer.Ordinal); return []; }
        return now.Where(b => _settled.Add(b.Id)).ToList();
    }
}
