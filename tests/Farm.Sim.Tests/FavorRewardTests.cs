using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>M2 Favors C (#86): favor rewards (gold, items, unlocks, backstory) and the derived price modifiers (M2 spec §3-4).</summary>
public sealed class FavorRewardTests
{
    private const string Smith = "retired_blacksmith";
    private const string Forge = "test_reward_forge";
    private const string Seeds = "test_reward_seeds";
    private const string Tools = "test_reward_tools";
    private const string Unlock = "test_reward_unlock";
    private static readonly ContentDatabase Db = WithRewards();

    /// <summary>Real content with this test's own three-step chain for the blacksmith, independent of the authored roster.</summary>
    private static ContentDatabase WithRewards()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var contracts = (Dictionary<string, ContractDef>)db.Contracts;
        foreach (var id in contracts.Values.Where(c => c.Giver == Smith).Select(c => c.Id).ToList()) contracts.Remove(id);
        contracts[Forge] = new ContractDef
        {
            Id = Forge, Giver = Smith, Order = 1, RewardGold = 100, RewardBackstory = "blacksmith_old_forge",
            Wants = [new() { Item = "stone", N = 2 }],
            RewardItems = [new() { Item = "moss_treads", N = 1 }],
        };
        contracts[Seeds] = new ContractDef
        {
            Id = Seeds, Giver = Smith, Order = 2, RewardGold = 50,
            Wants = [new() { Item = "stone", N = 1 }],
            RewardUnlock = Unlock,
            RewardModifier = new RewardModifierDef { Kind = "price_mult", Scope = "seeds", Value = 0.5 },
        };
        contracts[Tools] = new ContractDef
        {
            Id = Tools, Giver = Smith, Order = 3, RewardGold = 80,
            Wants = [new() { Item = "stone", N = 1 }],
            RewardModifier = new RewardModifierDef { Kind = "price_mult", Scope = "tool_upgrades", Value = 0.5 },
        };
        return db;
    }

    private static World NewWorld()
    {
        var w = new World();
        w.Spawn(Con.BuildingKind, Db.Buildings.Values.Single(b => b.Npc == Smith).Id, 20, 20);
        return w;
    }

    private static Inventory Inv(params (string, int)[] items)
    {
        var inv = new Inventory(24);
        foreach (var (i, n) in items) inv.Add(Db, i, n);
        return inv;
    }

    private static FavorResult Give(World w, Inventory inv, string favor, string who = "ada") =>
        Favors.Deliver(w, Db, favor, inv, who, false);

    [Fact]
    public void Completion_PaysGold_AndItemsToTheDeliverer()
    {
        var w = NewWorld();
        var inv = Inv(("stone", 2));
        var r = Give(w, inv, Forge);
        Assert.True(r.Completed);
        Assert.Equal(100, w.Treasury);
        Assert.Equal(1, inv.Count("moss_treads"));
        Assert.Equal(0, inv.Count("stone"));
        Assert.Contains("1 x Moss Treads to ada", Assert.Single(w.Ledger, l => l.Kind == LedgerKinds.FavorDone).Message);
    }

    [Fact]
    public void Completion_WithNoRoomForTheRewardItems_RefusesAndMutatesNothing()
    {
        var w = NewWorld();
        var inv = new Inventory(1);
        inv.Add(Db, "stone", 3); // one slot, still holding one stone after the favor takes two: the moss treads have nowhere to go
        Assert.Equal(FavorError.InventoryFull, Give(w, inv, Forge).Error);
        Assert.Equal(3, inv.Count("stone"));
        Assert.Equal(0, inv.Count("moss_treads"));
        Assert.Equal(0, w.Treasury);
        Assert.DoesNotContain(Forge, w.Contracts.Completed);
        Assert.Empty(w.Ledger);
    }

    [Fact]
    public void ItemRewards_AreNotPaidForPartialDeliveries()
    {
        var w = NewWorld();
        var inv = Inv(("stone", 1));
        var r = Give(w, inv, Forge);
        Assert.True(r.Ok);
        Assert.False(r.Completed);
        Assert.Equal(0, inv.Count("moss_treads"));
        Assert.Equal(0, w.Treasury);
    }

    [Fact]
    public void Unlock_IsAppliedToTech_OnCompletion()
    {
        var w = NewWorld();
        var inv = Inv(("stone", 2), ("stone", 1));
        Assert.True(Give(w, inv, Forge).Completed);
        Assert.DoesNotContain(Unlock, w.Tech);
        Assert.True(Give(w, inv, Seeds).Completed);
        Assert.Contains(Unlock, w.Tech);
        Assert.Equal(150, w.Treasury);
    }

    [Fact]
    public void Backstory_IsRevealedFromCompletedFavors_AndNotStored()
    {
        var w = NewWorld();
        Assert.Empty(Favors.RevealedBackstory(w, Db, Smith));
        Assert.True(Give(w, Inv(("stone", 2)), Forge).Completed);
        Assert.Equal("blacksmith_old_forge", Assert.Single(Favors.RevealedBackstory(w, Db, Smith)));
        Assert.Empty(Favors.RevealedBackstory(w, Db, "traveling_merchant"));
    }

    [Fact]
    public void SeedPrice_IsDiscounted_OnlyAfterTheModifierFavorIsDone()
    {
        var w = NewWorld();
        w.Tech.Add(Tech.MarketBuilt);
        var inv = Inv(("stone", 3));
        w.Treasury = 100;
        Assert.True(Merchant.BuyItem(w, Db, new Inventory(24), "sunberry_seed", 1).Ok);
        Assert.Equal(94, w.Treasury); // 6 before any favor

        Assert.True(Give(w, Inv(("stone", 2)), Forge).Completed);
        Assert.True(Give(w, inv, Seeds).Completed);
        var mid = w.Treasury;
        Assert.True(Merchant.BuyItem(w, Db, new Inventory(24), "sunberry_seed", 2).Ok);
        Assert.Equal(mid - 6, w.Treasury); // 6 -> 3 each
    }

    [Fact]
    public void SeedDiscount_DoesNotApplyToOtherItems()
    {
        var w = NewWorld();
        w.Tech.Add(Tech.MarketBuilt);
        Assert.True(Give(w, Inv(("stone", 2)), Forge).Completed);
        Assert.True(Give(w, Inv(("stone", 1)), Seeds).Completed);
        w.Treasury = 100;
        Assert.True(Merchant.BuyItem(w, Db, new Inventory(24), "stone", 1).Ok);
        Assert.Equal(96, w.Treasury); // stone is 4 with no discount
    }

    [Fact]
    public void ToolUpgradeGold_IsDiscounted_OnlyAfterTheModifierFavorIsDone()
    {
        var w = NewWorld();
        w.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
        w.Tech.Add(PlayerTools.SmithyTech);
        w.Treasury = 1000;
        var p = w.Spawn("player", null, 50, 50);
        p.Data = new JsonObject();
        var inv = Inv(("copper_bar", 5));
        Assert.True(PlayerTools.Upgrade(w, Db, p, inv, "hoe").Ok); // copper: 100g
        Assert.Equal(900, w.Treasury);

        Assert.True(Give(w, Inv(("stone", 2)), Forge).Completed);
        Assert.True(Give(w, Inv(("stone", 1)), Seeds).Completed);
        Assert.True(Give(w, Inv(("stone", 1)), Tools).Completed);
        var mid = w.Treasury;
        Assert.True(PlayerTools.Upgrade(w, Db, p, Inv(("iron_bar", 5)), "hoe").Ok); // iron: 250g -> 125g
        Assert.Equal(mid - 125, w.Treasury);
    }

    [Fact]
    public void PriceMult_IsTheProductOfCompletedFavorsOnly()
    {
        var w = NewWorld();
        Assert.Equal(1.0, Favors.PriceMult(w, Db, "seeds"));
        Assert.Equal(1.0, Favors.PriceMult(w, Db, "tool_upgrades"));
        Assert.True(Give(w, Inv(("stone", 2)), Forge).Completed);
        Assert.Equal(1.0, Favors.PriceMult(w, Db, "seeds"));
        Assert.True(Give(w, Inv(("stone", 1)), Seeds).Completed);
        Assert.Equal(0.5, Favors.PriceMult(w, Db, "seeds"));
        Assert.Equal(1.0, Favors.PriceMult(w, Db, "tool_upgrades"));
    }

    [Theory]
    [InlineData(6, 0.5, 3)]
    [InlineData(3, 0.5, 2)]   // 1.5 rounds half away from zero
    [InlineData(1, 0.5, 1)]   // never below 1
    [InlineData(100, 0.85, 85)]
    [InlineData(100, 1.0, 100)]
    [InlineData(0, 0.5, 0)]
    [InlineData(30, 0.9, 27)]  // spec value: 10 wheat_seed (3g each) at 0.9
    public void Discount_RoundsHalfAwayFromZero_AndNeverGoesBelowOne(long price, double mult, long expected) =>
        Assert.Equal(expected, Favors.Discount(price, mult));

    [Fact]
    public void WheatSeed_AtSpecValue0_9_DiscountsTheLineTotal()
    {
        var db = WithRewards();
        ((Dictionary<string, ContractDef>)db.Contracts)[Seeds].RewardModifier =
            new RewardModifierDef { Kind = "price_mult", Scope = "seeds", Value = 0.9 };
        var w = new World();
        w.Spawn(Con.BuildingKind, db.Buildings.Values.Single(b => b.Npc == Smith).Id, 20, 20);
        w.Tech.Add(Tech.MarketBuilt);
        Assert.True(Favors.Deliver(w, db, Forge, Inv(("stone", 2)), "ada", false).Completed);
        Assert.True(Favors.Deliver(w, db, Seeds, Inv(("stone", 1)), "ada", false).Completed);
        Assert.Equal(0.9, Favors.PriceMult(w, db, "seeds"));

        w.Treasury = 100;
        Assert.True(Merchant.BuyItem(w, db, new Inventory(24), "wheat_seed", 1).Ok);
        Assert.Equal(97, w.Treasury); // 1 x 3g: round(3 x 0.9) = 3g

        Assert.True(Merchant.BuyItem(w, db, new Inventory(24), "wheat_seed", 10).Ok);
        Assert.Equal(70, w.Treasury); // 10 x 3g = 30g line total, 0.9 -> 27g
    }
}
