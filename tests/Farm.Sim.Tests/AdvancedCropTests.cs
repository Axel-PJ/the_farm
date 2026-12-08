using Farm.Sim.Content;
using Farm.Sim.Farming;

namespace Farm.Sim.Tests;

public class AdvancedCropTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void StarCorn_LoadsWithExactFields_AndGrowthTicks()
    {
        var crop = Db.Crops["star_corn"];
        Assert.Equal("star_corn_seed", crop.Seed);
        Assert.Equal(5, crop.GrowthDays);
        Assert.Equal(4, crop.Stages);
        Assert.Equal("normal", crop.WaterNeed);
        Assert.Equal(["summer"], crop.Seasons);
        Assert.Equal("day", crop.GrowBand);
        Assert.Equal("any", crop.HarvestBand);
        Assert.Equal(["outdoor", "indoor"], crop.Environments);
        Assert.Equal("star_corn", crop.Yield.Item);
        Assert.Equal(3, crop.Yield.Min);
        Assert.Equal(4, crop.Yield.Max);
        Assert.Equal(70_000, FarmingSystem.RequiredGrowthTicks(crop));
    }

    [Fact]
    public void SnowLeek_LoadsWithExactFields_AndGrowthTicks()
    {
        var crop = Db.Crops["snow_leek"];
        Assert.Equal("snow_leek_seed", crop.Seed);
        Assert.Equal(4, crop.GrowthDays);
        Assert.Equal(4, crop.Stages);
        Assert.Equal("low", crop.WaterNeed);
        Assert.Equal(["autumn", "winter"], crop.Seasons);
        Assert.Equal("any", crop.GrowBand);
        Assert.Equal("any", crop.HarvestBand);
        Assert.Equal(["outdoor", "indoor"], crop.Environments);
        Assert.Equal("snow_leek", crop.Yield.Item);
        Assert.Equal(2, crop.Yield.Min);
        Assert.Equal(3, crop.Yield.Max);
        Assert.Equal(96_000, FarmingSystem.RequiredGrowthTicks(crop));
    }

    [Fact]
    public void Merchant_SellsAdvancedSeedsAtExpectedPrices()
    {
        var starCornSeed = Db.Merchant.Sells.Single(s => s.Item == "star_corn_seed");
        Assert.Equal(14, starCornSeed.Price);

        var snowLeekSeed = Db.Merchant.Sells.Single(s => s.Item == "snow_leek_seed");
        Assert.Equal(12, snowLeekSeed.Price);
    }
}
