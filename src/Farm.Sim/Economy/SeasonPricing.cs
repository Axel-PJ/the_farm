using Farm.Sim.Content;
using Farm.Sim.Farming;

namespace Farm.Sim.Economy;

/// <summary>
/// Pure season price helpers (#40): applies <c>merchant.season_price_mods</c> to a base price.
/// Nothing is stored; callers compute prices at purchase and sell time.
/// </summary>
public static class SeasonPricing
{
    /// <summary>Product of every matching mod's Mult (1.0 if none, or if the item is unknown).</summary>
    public static double Multiplier(ContentDatabase db, string itemId, Season season)
    {
        if (!db.Items.TryGetValue(itemId, out var item)) return 1.0;
        var seasonName = season.ToString().ToLowerInvariant();
        var multiplier = 1.0;
        foreach (var mod in db.Merchant.SeasonPriceMods)
        {
            if (!item.Tags.Contains(mod.Tag)) continue;
            if (mod.Seasons.Count > 0 && !mod.Seasons.Contains(seasonName)) continue;
            if (mod.CropInSeason && !db.Crops.Values.Any(c => c.Yield.Item == itemId && FarmingSystem.InSeason(c, season))) continue;
            multiplier *= mod.Mult;
        }
        return multiplier;
    }

    /// <summary>
    /// Base price scaled by <see cref="Multiplier"/>, rounded half away from zero, never below 1.
    /// Returns <paramref name="basePrice"/> unchanged when it is &lt;= 0.
    /// </summary>
    public static long Price(ContentDatabase db, string itemId, long basePrice, Season season)
    {
        if (basePrice <= 0) return basePrice;
        var scaled = (long)Math.Round(basePrice * Multiplier(db, itemId, season), MidpointRounding.AwayFromZero);
        return Math.Max(1, scaled);
    }

    /// <summary>What the merchant pays for one item; 0 if the item is unknown.</summary>
    public static long SellPrice(ContentDatabase db, string itemId, Season season)
    {
        if (!db.Items.TryGetValue(itemId, out var item)) return 0;
        return Price(db, itemId, item.Value, season);
    }
}
