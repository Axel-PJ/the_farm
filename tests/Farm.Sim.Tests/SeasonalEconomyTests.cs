using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Farming;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>#40 acceptance: merchant presence, price mods, tech-gated stock and contract pools are enforced by Merchant/Contracts.</summary>
public sealed class SeasonalEconomyTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private const int Hour = WorldClock.TicksPerHour;
    private const int WinterDay = 3 * WorldClock.DefaultDaysPerSeason + 1;

    private static World At(int day, int hour, long treasury = 1000, bool market = false)
    {
        var w = new World { Treasury = treasury };
        w.Clock.Restore(day, hour * Hour, 0);
        if (market) w.Tech.Add(Tech.MarketBuilt);
        return w;
    }

    private static Inventory Inv(params (string, int)[] items)
    {
        var inv = new Inventory(24);
        foreach (var (i, n) in items) inv.Add(Db, i, n);
        return inv;
    }

    [Fact]
    public void BuyItem_OnAwayDay_IsRejectedWithoutMutation()
    {
        var w = At(2, 12);
        var inv = Inv();
        Assert.Equal(EconomyError.MerchantAway, Merchant.BuyItem(w, Db, inv, "wheat_seed", 1).Error);
        Assert.Equal(1000, w.Treasury);
        Assert.Equal(0, inv.Total);
    }

    [Fact]
    public void BuyItem_VisitDayWindow_Day4NoonOkEveningAway()
    {
        Assert.True(Merchant.BuyItem(At(4, 12), Db, Inv(), "wheat_seed", 1).Ok);
        var w = At(4, 20);
        Assert.Equal(EconomyError.MerchantAway, Merchant.BuyItem(w, Db, Inv(), "wheat_seed", 1).Error);
        Assert.Equal(1000, w.Treasury);
    }

    [Fact]
    public void BuyTechAndSpecies_WhenAway_AreRejectedWithoutMutation()
    {
        var w = At(2, 12);
        Assert.Equal(EconomyError.MerchantAway, Merchant.BuyTech(w, Db, Tech.TownLedger).Error);
        Assert.Equal(EconomyError.MerchantAway, Merchant.BuySpecies(w, Db, "cobble_golem", 10, 10, out var worker).Error);
        Assert.Null(worker);
        Assert.Equal(1000, w.Treasury);
        Assert.DoesNotContain(Tech.TownLedger, w.Tech);
    }

    [Fact]
    public void StoneAndCopper_AreGatedByMarket_ThenSoldAnyTime()
    {
        var w = At(1, 12);
        var inv = Inv();
        Assert.Equal(EconomyError.NotForSale, Merchant.BuyItem(w, Db, inv, "stone", 1).Error);
        Assert.Equal(1000, w.Treasury);

        var m = At(2, 3, market: true); // away day, middle of the night: market keeps the merchant on site
        Assert.True(Merchant.BuyItem(m, Db, inv, "stone", 5).Ok);
        Assert.Equal(1000 - 20, m.Treasury);
        Assert.True(Merchant.BuyItem(m, Db, inv, "copper_bar", 2).Ok);
        Assert.Equal(1000 - 20 - 50, m.Treasury);
        Assert.Equal(5, inv.Count("stone"));
    }

    [Fact]
    public void Fulfill_WhenMerchantAway_IsRejected()
    {
        var w = At(2, 12);
        var inv = Inv(("sunberry_tart", 5));
        var anyContract = Db.Contracts.Values.First(c => !ContractPools.IsPooled(Db, c.Id));
        Assert.Equal(EconomyError.MerchantAway, Contracts.Fulfill(w, Db, anyContract.Id, inv, false).Error);
        Assert.Empty(w.Contracts.Completed);
        Assert.Equal(1000, w.Treasury);
    }

    [Fact]
    public void PoolContract_UnavailableBeforeMarketAndOutOfSeason_FulfillableInWinterWithMarket()
    {
        const string id = "contract_hearth_feast";
        var tarts = ("sunberry_tart", 5);

        var noMarket = At(WinterDay, 12, 0);
        var inv = Inv(tarts);
        Assert.Equal(EconomyError.ContractUnavailable, Contracts.Fulfill(noMarket, Db, id, inv, false).Error);
        Assert.DoesNotContain(Contracts.Active(noMarket, Db), c => c.Id == id);
        Assert.Equal(5, inv.Count("sunberry_tart"));

        var summer = At(WorldClock.DefaultDaysPerSeason + 1, 12, 0, market: true);
        Assert.Equal(EconomyError.ContractUnavailable, Contracts.Fulfill(summer, Db, id, inv, false).Error);

        var winter = At(WinterDay, 12, 0, market: true);
        Assert.Contains(Contracts.Active(winter, Db), c => c.Id == id);
        Assert.True(Contracts.Fulfill(winter, Db, id, inv, false).Ok);
        Assert.Equal(320, winter.Treasury);
        Assert.Equal(0, inv.Count("sunberry_tart"));
    }

    [Fact]
    public void SeasonTurn_ReopensCompletedPoolContract()
    {
        const string id = "contract_hearth_feast";
        var w = At(WinterDay - 1, 12, 0, market: true); // last autumn day
        var loop = new TickLoop(w);
        loop.AddSystem(new SeasonalEconomySystem(Db));
        w.Contracts.Completed.Add(id);
        loop.Step(WorldClock.TicksPerDay); // into winter
        Assert.Equal(Season.Winter, w.Clock.Season);
        Assert.DoesNotContain(id, w.Contracts.Completed);
        Assert.Contains(Contracts.Active(w, Db), c => c.Id == id);
    }

    [Fact]
    public void BuyItem_AppliesSeasonPricing()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        db.Merchant.SeasonPriceMods.Add(new SeasonPriceModDef { Tag = "seed", Mult = 2.0 });
        Assert.Contains("seed", db.Items["wheat_seed"].Tags);
        var w = At(1, 12);
        Assert.True(Merchant.BuyItem(w, db, Inv(), "wheat_seed", 3).Ok);
        Assert.Equal(1000 - 3 * 6, w.Treasury); // list 3g * 2.0
        Assert.Equal(SeasonPricing.SellPrice(db, "wheat", Season.Spring), Merchant.SellPrice(db, w, "wheat"));
    }

    [Fact]
    public void Presence_IsIdenticalForLiveCoarseAndOfflineSteps()
    {
        const int sample = 500;
        const int total = 4 * WorldClock.TicksPerDay;

        List<bool> Run(int step, TimeFlags flags, int ticks)
        {
            var w = At(1, 0);
            var loop = new TickLoop(w);
            var seen = new List<bool> { MerchantSchedule.IsPresent(w.Clock, w.Tech, Db.Merchant) };
            for (var t = 0; t < ticks; t += step)
            {
                loop.Step(step, flags);
                if ((t + step) % sample == 0) seen.Add(MerchantSchedule.IsPresent(w.Clock, w.Tech, Db.Merchant));
            }
            return seen;
        }

        // Live (1-tick) is sampled every `sample` ticks; coarse steps equal the sample size.
        var live = Run(1, TimeFlags.All, total);
        var coarse = Run(sample, TimeFlags.All, total);
        Assert.Equal(live.Count, coarse.Count);
        Assert.Equal(live, coarse);
        Assert.Contains(true, live);
        Assert.Contains(false, live);

        // Offline: time of day only, calendar frozen on day 1 (a visit day) -> matches day 1 of the live run.
        var offline = Run(sample, TimeFlags.TimeOfDay, WorldClock.TicksPerDay - sample);
        Assert.Equal(live.Take(offline.Count), offline);
    }
}
