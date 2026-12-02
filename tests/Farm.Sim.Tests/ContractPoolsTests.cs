using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Economy;

namespace Farm.Sim.Tests;

/// <summary>#56 (part of #40): seasonal contract pools — availability gating by season + Market, and the per-season reset.</summary>
public sealed class ContractPoolsTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    // Day 1 = spring, 29 = summer, 57 = autumn, 85 = winter (28 days per season).
    private const int SpringDay = 1;
    private const int SummerDay = 29;
    private const int WinterDay = 85;

    private static World WorldOn(int day, bool market)
    {
        var world = new World();
        world.Clock.Restore(day, 6000, 0);
        if (market) world.Tech.Add(Tech.MarketBuilt);
        return world;
    }

    private static ContractDef Contract(string id) => Db.Contracts[id];

    // ---------------------------------------------------------------- IsPooled

    [Fact]
    public void IsPooled_TrueForContractInAPool()
    {
        Assert.True(ContractPools.IsPooled(Db, "contract_melon_fair"));
        Assert.True(ContractPools.IsPooled(Db, "contract_hearth_feast"));
    }

    [Fact]
    public void IsPooled_FalseForContractInNoPool()
    {
        Assert.False(ContractPools.IsPooled(Db, "contract_flour_starter"));
        Assert.False(ContractPools.IsPooled(Db, "contract_does_not_exist"));
    }

    // ---------------------------------------------------------------- IsAvailable

    [Theory]
    [InlineData(SpringDay, false)]
    [InlineData(SummerDay, false)]
    [InlineData(WinterDay, false)]
    public void IsAvailable_UnpooledContract_AlwaysAvailable(int day, bool market)
    {
        Assert.True(ContractPools.IsAvailable(WorldOn(day, market), Db, Contract("contract_flour_starter")));
    }

    [Theory]
    [InlineData(SpringDay)]
    [InlineData(SummerDay)]
    [InlineData(WinterDay)]
    public void IsAvailable_PooledContract_FalseWithoutMarket(int day)
    {
        Assert.False(ContractPools.IsAvailable(WorldOn(day, market: false), Db, Contract("contract_melon_fair")));
    }

    [Fact]
    public void IsAvailable_PooledContract_TrueInItsSeasonWithMarket()
    {
        Assert.True(ContractPools.IsAvailable(WorldOn(SummerDay, market: true), Db, Contract("contract_melon_fair")));
    }

    [Fact]
    public void IsAvailable_PooledContract_FalseOutOfItsSeasonWithMarket()
    {
        Assert.False(ContractPools.IsAvailable(WorldOn(SpringDay, market: true), Db, Contract("contract_melon_fair")));
    }

    [Fact]
    public void IsAvailable_WinterContract_TrueWithMarketInWinter()
    {
        Assert.True(ContractPools.IsAvailable(WorldOn(WinterDay, market: true), Db, Contract("contract_hearth_feast")));
    }

    // ---------------------------------------------------------------- ResetForSeason

    [Fact]
    public void ResetForSeason_RemovesOnlyThatSeasonsPooledCompletions()
    {
        var world = WorldOn(SummerDay, market: true);
        world.Contracts.Completed.Add("contract_melon_fair");
        world.Contracts.Completed.Add("contract_hearth_feast");
        world.Contracts.Completed.Add("contract_flour_starter");

        var removed = ContractPools.ResetForSeason(world, Db, Season.Summer);

        Assert.Equal(1, removed);
        Assert.DoesNotContain("contract_melon_fair", world.Contracts.Completed);
        Assert.Contains("contract_hearth_feast", world.Contracts.Completed);
        Assert.Contains("contract_flour_starter", world.Contracts.Completed);
    }

    [Fact]
    public void ResetForSeason_ReturnsZeroWhenNothingToReset()
    {
        var world = WorldOn(SummerDay, market: true);
        world.Contracts.Completed.Add("contract_flour_starter");

        Assert.Equal(0, ContractPools.ResetForSeason(world, Db, Season.Summer));
        Assert.Contains("contract_flour_starter", world.Contracts.Completed);
    }
}
