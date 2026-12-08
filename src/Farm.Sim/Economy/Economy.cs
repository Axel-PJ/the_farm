using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Economy;

public enum EconomyError { None, NotForSale, BadQuantity, InsufficientFunds, InventoryFull, AlreadyOwned, UnknownContract, ContractDone, ContractExpired, MissingItems, TooManyWorkers, MerchantAway, ContractUnavailable }

public readonly record struct EconomyResult(EconomyError Error)
{
    public bool Ok => Error == EconomyError.None;
    public static implicit operator EconomyResult(EconomyError e) => new(e);
}

/// <summary>Persisted contract progress. Active/expired status is derived from content + the world clock, so only completions are stored.</summary>
public sealed class ContractLog
{
    public SortedSet<string> Completed { get; } = new(StringComparer.Ordinal);
}

public enum ContractStatus { Active, Completed, Expired }

/// <summary>Well-known tech flags. <see cref="TownLedger"/> only gates the UI (ADR-004 #7): bills/stockpiles/priorities run from day 1.</summary>
public static class Tech
{
    public const string TownLedger = "town_ledger";
    // M2 landmark unlocks (flipped by Construction when the landmark site completes).
    public const string MarketBuilt = "market_built";
    public const string SmithyBuilt = "smithy_built";
    public const string BotanicalBuilt = "botanical_built";
    public const string FarmhouseRestored = "farmhouse_restored";
}

/// <summary>
/// Server-authoritative merchant (ADR-002/003): the shared <see cref="World.Treasury"/> is changed only here (and by contract
/// payouts). Every operation is all-or-nothing: on failure nothing is mutated.
/// </summary>
public static class Merchant
{
    public static MerchantSellDef? FindItem(ContentDatabase db, string item) => db.Merchant.Sells.FirstOrDefault(s => s.Item == item);
    public static MerchantSellDef? FindTech(ContentDatabase db, string tech) => db.Merchant.Sells.FirstOrDefault(s => s.Tech == tech);

    /// <summary>Buys <paramref name="n"/> of an item into <paramref name="into"/>. Requires full room so nothing is lost.</summary>
    public static EconomyResult BuyItem(World world, ContentDatabase db, Inventory into, string item, int n)
    {
        if (!MerchantSchedule.IsPresent(world.Clock, world.Tech, db.Merchant)) return EconomyError.MerchantAway;
        if (n < 1) return EconomyError.BadQuantity;
        if (FindItem(db, item) is not { } sale) return EconomyError.NotForSale;
        if (sale.RequiresTech is { } req && !world.Tech.Contains(req)) return EconomyError.NotForSale;
        var unit = SeasonPricing.Price(db, item, sale.Price, world.Clock.Season);
        var cost = checked(unit * n);
        // Seed favor discount applies to the line total, so 10 seeds at 0.9 cost 27g (not 10 x round(3 x 0.9) = 30g).
        if (db.Items.TryGetValue(item, out var def) && def.Tags.Contains("seed")) cost = Favors.Discount(cost, Favors.PriceMult(world, db, "seeds"));
        if (world.Treasury < cost) return EconomyError.InsufficientFunds;
        if (into.Room(db, item) < n) return EconomyError.InventoryFull;
        into.Add(db, item, n);
        world.Treasury -= cost;
        return EconomyError.None;
    }

    /// <summary>What the merchant pays for one <paramref name="item"/> this season (display helper; there is no sell command yet).</summary>
    public static long SellPrice(ContentDatabase db, World world, string item) => SeasonPricing.SellPrice(db, item, world.Clock.Season);

    /// <summary>What the merchant pays for one <paramref name="item"/> of culinary <paramref name="quality"/> this season (M3a Decision A).</summary>
    public static long SellPrice(ContentDatabase db, World world, string item, string? quality)
    {
        var basePrice = SeasonPricing.SellPrice(db, item, world.Clock.Season);
        var mult = CookingQualities.ValueMultiplier(quality);
        if (basePrice <= 0 || mult == 1.0) return basePrice;
        return Math.Max(basePrice, (long)Math.Round(basePrice * mult, MidpointRounding.AwayFromZero));
    }

    /// <summary>Buys a one-off tech unlock (e.g. <see cref="Tech.TownLedger"/>).</summary>
    public static EconomyResult BuyTech(World world, ContentDatabase db, string tech)
    {
        if (!MerchantSchedule.IsPresent(world.Clock, world.Tech, db.Merchant)) return EconomyError.MerchantAway;
        if (FindTech(db, tech) is not { } sale) return EconomyError.NotForSale;
        if (world.Tech.Contains(tech)) return EconomyError.AlreadyOwned;
        if (world.Treasury < sale.Price) return EconomyError.InsufficientFunds;
        world.Treasury -= sale.Price;
        world.Tech.Add(tech);
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, "tech", $"Unlocked {tech}."));
        return EconomyError.None;
    }

    /// <summary>Buys a species (spawns a worker next to the given tile). <paramref name="worker"/> is set on success.</summary>
    public static EconomyResult BuySpecies(World world, ContentDatabase db, string species, int x, int y, out Entity? worker)
    {
        worker = null;
        if (!MerchantSchedule.IsPresent(world.Clock, world.Tech, db.Merchant)) return EconomyError.MerchantAway;
        worker = Workers.Purchase(world, db, species, x, y);
        if (worker is not null) return EconomyError.None;
        var sale = db.Merchant.Sells.FirstOrDefault(s => s.Species == species);
        return sale is null ? EconomyError.NotForSale : world.Treasury < sale.Price ? EconomyError.InsufficientFunds : EconomyError.BadQuantity;
    }
}

public static class Contracts
{
    public static ContractStatus StatusOf(World world, ContractDef c) =>
        world.Contracts.Completed.Contains(c.Id) ? ContractStatus.Completed
        : c.Giver is null && c.ExpiresDay is { } d && world.Clock.Day > d ? ContractStatus.Expired
        : ContractStatus.Active;

    public static IEnumerable<ContractDef> Active(World world, ContentDatabase db) =>
        db.Contracts.Values.Where(c => c.Giver is null && StatusOf(world, c) == ContractStatus.Active && ContractPools.IsAvailable(world, db, c)).OrderBy(c => c.Id, StringComparer.Ordinal);

    /// <summary>
    /// Delivers the wanted items for <paramref name="contractId"/>, taking from the player's inventory first and then (when
    /// <paramref name="useStockpiles"/>) from shared stockpiles, and pays the reward into the treasury. All-or-nothing.
    /// </summary>
    public static EconomyResult Fulfill(World world, ContentDatabase db, string contractId, Inventory player, bool useStockpiles)
    {
        // Favors are not on the contract board: they are delivered through Favors.Deliver (sequenced, partial).
        if (!db.Contracts.TryGetValue(contractId, out var c) || c.Giver is not null) return EconomyError.UnknownContract;
        if (!MerchantSchedule.IsPresent(world.Clock, world.Tech, db.Merchant)) return EconomyError.MerchantAway;
        if (!ContractPools.IsAvailable(world, db, c)) return EconomyError.ContractUnavailable;
        switch (StatusOf(world, c))
        {
            case ContractStatus.Completed: return EconomyError.ContractDone;
            case ContractStatus.Expired: return EconomyError.ContractExpired;
        }
        var needs = c.Wants.GroupBy(w => w.Item).Select(g => (Item: g.Key, N: g.Sum(w => w.N))).ToList();
        foreach (var (item, n) in needs)
            if (player.Count(item) + (useStockpiles ? Town.Count(world, item) : 0) < n) return EconomyError.MissingItems;
        foreach (var (item, n) in needs)
        {
            var fromPlayer = Math.Min(n, player.Count(item));
            player.Remove(item, fromPlayer);
            if (n > fromPlayer) Town.Take(world, item, n - fromPlayer);
        }
        world.Treasury += c.RewardGold;
        world.Contracts.Completed.Add(c.Id);
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, "contract", $"Contract {c.Id} fulfilled for {c.RewardGold}g."));
        return EconomyError.None;
    }
}
