using Farm.Sim.Content;
using Farm.Sim.Economy;

namespace Farm.Sim.Tests;

/// <summary>#40 / #55: season price multipliers from merchant.season_price_mods (pure helper, no stored prices).</summary>
public sealed class SeasonPricingTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    [Fact]
    public void Wheat_Spring_CropMultiplier_Applies()
    {
        Assert.Equal(0.8, SeasonPricing.Multiplier(Db, "wheat", Season.Spring), 10);
        Assert.Equal(3, SeasonPricing.Price(Db, "wheat", 4, Season.Spring));
        Assert.Equal(3, SeasonPricing.SellPrice(Db, "wheat", Season.Spring));
    }

    [Fact]
    public void Wheat_Winter_CropInSeasonFalse_Unchanged()
    {
        Assert.Equal(1.0, SeasonPricing.Multiplier(Db, "wheat", Season.Winter), 10);
        Assert.Equal(4, SeasonPricing.Price(Db, "wheat", 4, Season.Winter));
        Assert.Equal(4, SeasonPricing.SellPrice(Db, "wheat", Season.Winter));
    }

    [Fact]
    public void Sunberry_Spring_RoundsAwayFromZero()
    {
        Assert.Equal(0.8, SeasonPricing.Multiplier(Db, "sunberry", Season.Spring), 10);
        Assert.Equal(5, SeasonPricing.Price(Db, "sunberry", 6, Season.Spring));
        Assert.Equal(5, SeasonPricing.SellPrice(Db, "sunberry", Season.Spring));
    }

    [Fact]
    public void Sunberry_Autumn_NotInSeason_Unchanged()
    {
        Assert.Equal(1.0, SeasonPricing.Multiplier(Db, "sunberry", Season.Autumn), 10);
        Assert.Equal(6, SeasonPricing.SellPrice(Db, "sunberry", Season.Autumn));
    }

    [Fact]
    public void SunberryJam_Winter_PreserveMultiplier_Applies()
    {
        Assert.Equal(1.3, SeasonPricing.Multiplier(Db, "sunberry_jam", Season.Winter), 10);
        Assert.Equal(21, SeasonPricing.Price(Db, "sunberry_jam", 16, Season.Winter));
        Assert.Equal(21, SeasonPricing.SellPrice(Db, "sunberry_jam", Season.Winter));
    }

    [Fact]
    public void SunberryJam_Summer_PreserveNotInSeason_Unchanged()
    {
        Assert.Equal(1.0, SeasonPricing.Multiplier(Db, "sunberry_jam", Season.Summer), 10);
        Assert.Equal(16, SeasonPricing.SellPrice(Db, "sunberry_jam", Season.Summer));
    }

    [Fact]
    public void WheatSeed_HasNoMatchingMod_AlwaysUnchanged()
    {
        foreach (var season in Enum.GetValues<Season>())
        {
            Assert.Equal(1.0, SeasonPricing.Multiplier(Db, "wheat_seed", season), 10);
            Assert.Equal(3, SeasonPricing.SellPrice(Db, "wheat_seed", season));
        }
    }

    [Fact]
    public void UnknownItem_MultiplierOne_SellPriceZero()
    {
        Assert.Equal(1.0, SeasonPricing.Multiplier(Db, "no_such_item", Season.Spring), 10);
        Assert.Equal(0, SeasonPricing.SellPrice(Db, "no_such_item", Season.Spring));
    }

    [Fact]
    public void MinimumPriceClamp_NeverBelowOne()
    {
        // base 1 * 0.8 rounds to 1 anyway; base 1 * 0.4 rounds to 0 and must clamp to 1.
        Assert.Equal(1, SeasonPricing.Price(Db, "wheat", 1, Season.Spring));

        var local = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        local.Merchant.SeasonPriceMods.Add(new SeasonPriceModDef { Tag = "crop", Mult = 0.5 });
        Assert.Equal(1, SeasonPricing.Price(local, "wheat", 1, Season.Spring));
    }

    [Fact]
    public void NonPositiveBasePrice_ReturnedUnchanged()
    {
        Assert.Equal(0, SeasonPricing.Price(Db, "wheat", 0, Season.Spring));
        Assert.Equal(-3, SeasonPricing.Price(Db, "wheat", -3, Season.Spring));
    }

    [Fact]
    public void StackedMods_Multiply()
    {
        // Real content: crop x0.8 (crop_in_season). Add a second crop x0.5 on top -> 0.4.
        var local = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        local.Merchant.SeasonPriceMods.Add(new SeasonPriceModDef { Tag = "crop", Mult = 0.5 });
        Assert.Equal(0.4, SeasonPricing.Multiplier(local, "wheat", Season.Spring), 10);
        Assert.Equal(0.8, SeasonPricing.Multiplier(Db, "wheat", Season.Spring), 10);
    }
}
