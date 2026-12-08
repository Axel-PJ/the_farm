using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class AnvilTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void Content_FourToolsHaveFourTiersAndAnvilRequiresSmithy()
    {
        foreach (var id in new[] { "hoe", "watering_can", "axe", "pickaxe" })
            Assert.Equal(4, Db.Tools[id].Tiers.Count);

        var anvil = Db.Buildings["anvil"];
        Assert.Equal("smithy_built", anvil.Unlock);
        Assert.Equal([1, 1], anvil.Footprint);
        Assert.Equal(["anvil_installed"], anvil.GrantsTech);
    }

    [Fact]
    public void UpgradeToSteel_RequiresAnvilTech_AndIsAtomic()
    {
        var w = new World(1) { Treasury = 1000 };
        w.Tech.Add(PlayerTools.SmithyTech);
        var p = w.Spawn("player", null, 10, 10);
        var inv = new Inventory();

        // Advance hoe to iron first.
        inv.Add(Db, "copper_bar", 5);
        inv.Add(Db, "iron_bar", 5);
        Assert.True(PlayerTools.Upgrade(w, Db, p, inv, "hoe").Ok);
        Assert.True(PlayerTools.Upgrade(w, Db, p, inv, "hoe").Ok);
        w.Treasury = 1000;

        inv.Add(Db, "steel_bar", 5);
        var refused = PlayerTools.Upgrade(w, Db, p, inv, "hoe");
        Assert.Equal(ToolError.AnvilNotBuilt, refused.Error);
        Assert.Equal(5, inv.Count("steel_bar"));
        Assert.Equal(1000L, w.Treasury);

        w.Tech.Add("anvil_installed");
        var ok = PlayerTools.Upgrade(w, Db, p, inv, "hoe");
        Assert.True(ok.Ok);
        Assert.Equal("steel", ok.NewTier);
        Assert.Equal(0, inv.Count("steel_bar"));
        Assert.Equal(400L, w.Treasury);

        Assert.Equal(ToolError.MaxTier, PlayerTools.Upgrade(w, Db, p, inv, "hoe").Error);
    }

    [Fact]
    public void PlaceAnvil_RefusedWithoutSmithyBuilt()
    {
        var w = new World(1);
        Assert.Equal(ConstructionStatus.Locked, Construction.Construction.Place(w, Db, "anvil", 10, 10).Status);
        w.Tech.Add("smithy_built");
        Assert.True(Construction.Construction.Place(w, Db, "anvil", 10, 10).Ok);
    }
}
