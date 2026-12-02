using Farm.Sim.Content;

namespace Farm.Sim.Economy;

/// <summary>
/// Seasonal contract pools (#40). A contract listed in a season's pool in <c>merchant.json</c> is only available while that
/// season is current and the Market is built; a contract in no pool is always available. Pool keys are lowercase season
/// names; a missing key means an empty pool.
/// </summary>
public static class ContractPools
{
    /// <summary>True if the contract id appears in any season's pool.</summary>
    public static bool IsPooled(ContentDatabase db, string contractId) =>
        db.Merchant.ContractPools.Values.Any(ids => ids.Contains(contractId));

    /// <summary>Unpooled contracts are always available. Pooled ones need the Market and the current season's pool.</summary>
    public static bool IsAvailable(World world, ContentDatabase db, ContractDef c)
    {
        if (!IsPooled(db, c.Id)) return true;
        return world.Tech.Contains(Tech.MarketBuilt) && PoolFor(db, world.Clock.Season).Contains(c.Id);
    }

    /// <summary>
    /// Clears the given season's pooled contracts from <see cref="ContractLog.Completed"/> so the pool can be completed again
    /// next year. Returns how many were removed.
    /// </summary>
    public static int ResetForSeason(World world, ContentDatabase db, Season season)
    {
        var removed = 0;
        foreach (var id in PoolFor(db, season))
            if (world.Contracts.Completed.Remove(id)) removed++;
        return removed;
    }

    private static List<string> PoolFor(ContentDatabase db, Season season) =>
        db.Merchant.ContractPools.TryGetValue(season.ToString().ToLowerInvariant(), out var ids) ? ids : [];
}
