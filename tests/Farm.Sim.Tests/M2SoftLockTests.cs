using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>
/// M2 QA (#93, ADR-006 open item): the copper/iron soft-lock path. Iron ore needs a Copper Pickaxe, the Copper Pickaxe needs the
/// Smithy, and the Smithy needs copper ore. The Market's daily stone/copper bar stock is the safety net, so these tests prove the
/// Market is buildable and sells its stock without the Smithy, and that the whole path unblocks from starter tools.
/// </summary>
public sealed class M2SoftLockTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private static (World World, Entity Player, Inventory Inv) Setup(long gold)
    {
        var w = new World { Treasury = gold };
        var p = w.Spawn("player", null, 50, 50);
        p.Data = new JsonObject();
        return (w, p, new Inventory(24));
    }

    private static Inventory Bag(params (string Item, int N)[] items)
    {
        var inv = new Inventory(24);
        foreach (var (item, n) in items) inv.Add(Db, item, n);
        return inv;
    }

    /// <summary>Places a landmark, pays its charter, hands over the whole bill and finishes the build in one go.</summary>
    private static void BuildLandmark(World w, string id, int x, int y, Inventory stock)
    {
        var site = Con.Place(w, Db, id, x, y).Entity!;
        Assert.True(Con.Start(w, Db, site).Ok);
        Assert.True(Con.Deliver(Db, site, stock).Ok);
        Assert.True(Con.AddWork(w, Db, site, 10_000).Completed);
    }

    /// <summary>Hits a node with the player's current tools until it breaks. Fails the test if it never does.</summary>
    private static void MineUntilBroke(World w, Entity p, Inventory inv, Entity node)
    {
        for (var i = 0; i < 10; i++)
        {
            var r = ResourceNodes.Hit(w, Db, p, inv, node);
            Assert.True(r.Ok, r.Error.ToString());
            if (r.Broke) return;
        }
        Assert.Fail("node never broke");
    }

    // ---------------------------------------------------------------- content: the Market has no Smithy dependency

    [Fact]
    public void Content_MarketHasNoSmithyDependency_AndSmithyDependsOnCopper()
    {
        var market = Db.Buildings["landmark_market"];
        Assert.Null(market.Unlock);                                       // placeable from day 1, no tech prerequisite
        Assert.DoesNotContain("smithy_built", market.GrantsTech.Concat(market.Materials.Keys));
        Assert.Equal(["stone", "wood"], market.Materials.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(market.Materials.Keys, k => k.Contains("copper") || k.Contains("iron"));

        var smithy = Db.Buildings["landmark_smithy"];
        Assert.Equal(15, smithy.Materials["copper_ore"]);                 // the Smithy is the copper consumer, not the reverse

        Assert.Equal("market_built", Db.Merchant.Sells.Single(s => s.Item == "stone").RequiresTech);
        Assert.Equal("market_built", Db.Merchant.Sells.Single(s => s.Item == "copper_bar").RequiresTech);
        Assert.Equal(["copper_bar"], Db.Tools["pickaxe"].Tiers[1].Upgrade!.Items.Select(i => i.Item));
    }

    // ---------------------------------------------------------------- Market completes without the Smithy

    [Fact]
    public void Market_CompletesOnStarterMaterials_WithoutSmithy()
    {
        var (w, _, _) = Setup(gold: 200);
        BuildLandmark(w, "landmark_market", 40, 40, Bag(("wood", 30), ("stone", 20)));

        Assert.Contains("market_built", w.Tech);
        Assert.DoesNotContain(PlayerTools.SmithyTech, w.Tech);
        Assert.DoesNotContain(w.Entities, e => e.Def == "landmark_smithy");
        Assert.Equal(100, w.Treasury);                                    // only the Market's 100 charter was paid
    }

    [Fact]
    public void Market_SellsStoneAndCopperBars_WhileTheSmithyIsStillUnbuilt()
    {
        var (w, _, _) = Setup(gold: 1000);
        var buyer = Bag();
        Assert.Equal(EconomyError.NotForSale, Merchant.BuyItem(w, Db, buyer, "copper_bar", 5).Error); // locked before the Market

        BuildLandmark(w, "landmark_market", 40, 40, Bag(("wood", 30), ("stone", 20)));
        Assert.DoesNotContain(PlayerTools.SmithyTech, w.Tech);

        Assert.True(Merchant.BuyItem(w, Db, buyer, "stone", 5).Ok);
        Assert.True(Merchant.BuyItem(w, Db, buyer, "copper_bar", 5).Ok);  // 5 x 25 gold, no Smithy needed
        Assert.Equal(5, buyer.Count("stone"));
        Assert.Equal(5, buyer.Count("copper_bar"));
        Assert.Equal(1000 - 100 - 5 * 4 - 5 * 25, w.Treasury);
        Assert.DoesNotContain(PlayerTools.SmithyTech, w.Tech);
    }

    // ---------------------------------------------------------------- the copper path from starter tools

    [Fact]
    public void Smithy_IsBuiltFromCopperOre_MinedWithTheStarterPickaxe()
    {
        var (w, p, inv) = Setup(gold: 1000);
        // Eight veins at 2-3 ore each: enough for the Smithy's 15 copper ore, with the wood pickaxe alone.
        for (var i = 0; i < 8; i++) MineUntilBroke(w, p, inv, ResourceNodes.Spawn(w, Db, "copper_ore", 50 + i, 60)!);
        Assert.True(inv.Count("copper_ore") >= 15);
        Assert.Equal(0, PlayerTools.TierIndex(Db, p, "pickaxe"));        // starter pickaxe is all the mining needed

        inv.Add(Db, "wood", 40);
        inv.Add(Db, "stone", 40);
        var oreBefore = inv.Count("copper_ore");
        BuildLandmark(w, "landmark_smithy", 60, 60, inv);

        Assert.Contains(PlayerTools.SmithyTech, w.Tech);
        Assert.Equal(oreBefore - 15, inv.Count("copper_ore"));          // the Smithy took exactly its 15-ore bill
    }

    [Fact]
    public void PickaxeUpgrade_IsRefusedWithoutSmithy_EvenWhenMarketBarsAreInHand()
    {
        var (w, p, _) = Setup(gold: 1000);
        var inv = Bag();
        BuildLandmark(w, "landmark_market", 40, 40, Bag(("wood", 30), ("stone", 20)));
        Assert.True(Merchant.BuyItem(w, Db, inv, "copper_bar", 5).Ok);

        var r = PlayerTools.Upgrade(w, Db, p, inv, "pickaxe");

        Assert.Equal(ToolError.SmithyNotBuilt, r.Error);                  // the Market is a bar source, not a Smithy bypass
        Assert.Equal(5, inv.Count("copper_bar"));
        Assert.Equal(0, PlayerTools.TierIndex(Db, p, "pickaxe"));
    }

    [Fact]
    public void SoftLock_CopperPickaxeAndIron_UnblockFromMarketBars_AfterSmithy()
    {
        var (w, p, inv) = Setup(gold: 1000);

        // Starter state: iron is locked behind the copper tier.
        var iron = ResourceNodes.Spawn(w, Db, "iron_ore", 70, 70)!;
        Assert.Equal(NodeError.TierTooLow, ResourceNodes.Hit(w, Db, p, inv, iron).Error);

        // Step 1: the Market, from starter materials only. Then buy the five bars the copper tier needs.
        BuildLandmark(w, "landmark_market", 40, 40, Bag(("wood", 30), ("stone", 20)));
        Assert.True(Merchant.BuyItem(w, Db, inv, "copper_bar", 5).Ok);
        Assert.Equal(0, inv.Count("copper_ore"));                          // no ore in hand: the bars came from the Market

        // Step 2: the Smithy, fed by copper ore from the starter pickaxe.
        var mined = new Inventory(24);
        for (var i = 0; i < 8; i++) MineUntilBroke(w, p, mined, ResourceNodes.Spawn(w, Db, "copper_ore", 50 + i, 60)!);
        Assert.True(mined.Count("copper_ore") >= 15);
        mined.Add(Db, "wood", 40);
        mined.Add(Db, "stone", 40);
        BuildLandmark(w, "landmark_smithy", 60, 60, mined);
        Assert.Contains(PlayerTools.SmithyTech, w.Tech);

        // Step 3: the copper pickaxe, paid with the Market's bars plus 100 gold.
        Assert.Equal(ToolError.None, PlayerTools.Upgrade(w, Db, p, inv, "pickaxe").Error);
        Assert.Equal("copper", PlayerTools.Tier(Db, p, "pickaxe")!.Id);
        Assert.Equal(0, inv.Count("copper_bar"));

        // Step 4: iron ore is minable now and breaks in the copper pickaxe's hit count (hp 6, power 2 -> 3 hits).
        Assert.False(ResourceNodes.Hit(w, Db, p, inv, iron).Broke);
        Assert.False(ResourceNodes.Hit(w, Db, p, inv, iron).Broke);
        var last = ResourceNodes.Hit(w, Db, p, inv, iron);
        Assert.True(last.Ok && last.Broke);
        Assert.InRange(inv.Count("iron_ore"), 2, 3);

        // Gold ledger: 1000 - 100 (Market) - 125 (bars) - 250 (Smithy) - 100 (copper pickaxe).
        Assert.Equal(425, w.Treasury);
    }
}
