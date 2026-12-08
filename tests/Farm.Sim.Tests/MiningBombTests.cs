using Farm.Sim.Content;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class MiningBombTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static (World World, Entity Player, Inventory Inv) CaveWorld()
    {
        var w = new World(1);
        for (var y = 45; y <= 55; y++)
            for (var x = 45; x <= 55; x++)
                w.SetTile(x, y, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
        var p = w.Spawn("player", null, 50, 50);
        var inv = new Inventory(20);
        return (w, p, inv);
    }

    [Fact]
    public void SpecExample_WoodPickaxeBreaksCopperAndWall_LeavesIronIntact()
    {
        var (w, p, inv) = CaveWorld();
        inv.Add(Db, MiningBombs.BombItem, 2);
        var copper = ResourceNodes.Spawn(w, Db, "copper_ore", 49, 49)!;
        var iron = ResourceNodes.Spawn(w, Db, "iron_ore", 51, 50)!;
        w.SetTile(50, 51, new Tile(TerrainKinds.Wall, Tile.CaveFlag));

        var r = MiningBombs.Use(w, Db, p, inv, 50, 50);
        Assert.True(r.Ok);
        Assert.Equal(1, r.NodesBroken);
        Assert.Equal(1, r.WallsBroken);
        Assert.Equal(1, inv.Count(MiningBombs.BombItem));
        Assert.InRange(inv.Count("copper_ore"), 2, 3);
        Assert.Equal(0, inv.Count("iron_ore"));
        Assert.False(ResourceNodes.IsReady(w, copper));
        Assert.True(ResourceNodes.IsReady(w, iron));
        Assert.Equal(TerrainKinds.Rock, w.GetTile(50, 51).Kind);
        Assert.True(w.GetTile(50, 51).Cave);
    }

    [Fact]
    public void CopperPickaxe_BreaksBothCopperAndIronVeins()
    {
        var (w, p, inv) = CaveWorld();
        w.Tech.Add(PlayerTools.SmithyTech);
        w.Treasury = 500;
        inv.Add(Db, "copper_bar", 5);
        Assert.True(PlayerTools.Upgrade(w, Db, p, inv, "pickaxe").Ok);

        inv.Add(Db, MiningBombs.BombItem, 1);
        var copper = ResourceNodes.Spawn(w, Db, "copper_ore", 49, 49)!;
        var iron = ResourceNodes.Spawn(w, Db, "iron_ore", 51, 50)!;
        w.SetTile(50, 51, new Tile(TerrainKinds.Wall, Tile.CaveFlag));

        var r = MiningBombs.Use(w, Db, p, inv, 50, 50);
        Assert.True(r.Ok);
        Assert.Equal(2, r.NodesBroken);
        Assert.Equal(1, r.WallsBroken);
        Assert.Equal(0, inv.Count(MiningBombs.BombItem));
        Assert.False(ResourceNodes.IsReady(w, copper));
        Assert.False(ResourceNodes.IsReady(w, iron));
        Assert.True(inv.Count("copper_ore") > 0);
        Assert.True(inv.Count("iron_ore") > 0);
    }

    [Fact]
    public void AllBombErrors_LeaveWorldAndInventoryUnchanged()
    {
        var (w, p, inv) = CaveWorld();

        Assert.Equal(BombError.OutOfBounds, MiningBombs.Use(w, Db, p, inv, -1, 50).Error);

        w.SetTile(10, 10, new Tile(TerrainKinds.Grass, 0));
        Assert.Equal(BombError.NotInCave, MiningBombs.Use(w, Db, p, inv, 10, 10).Error);

        Assert.Equal(BombError.NoBomb, MiningBombs.Use(w, Db, p, inv, 50, 50).Error);

        inv.Add(Db, MiningBombs.BombItem, 2);
        Assert.Equal(BombError.NothingToBreak, MiningBombs.Use(w, Db, p, inv, 50, 50).Error);
        Assert.Equal(2, inv.Count(MiningBombs.BombItem));

        // Inventory full: fill every slot with stone, keep 2 bombs in the last slot so removing 1 does not free a slot.
        var fullInv = new Inventory(2);
        fullInv.Add(Db, "stone", 99);
        fullInv.Add(Db, MiningBombs.BombItem, 2);
        var copper = ResourceNodes.Spawn(w, Db, "copper_ore", 50, 50)!;
        w.SetTile(51, 50, new Tile(TerrainKinds.Wall, Tile.CaveFlag));

        Assert.Equal(BombError.InventoryFull, MiningBombs.Use(w, Db, p, fullInv, 50, 50).Error);
        Assert.Equal(2, fullInv.Count(MiningBombs.BombItem));
        Assert.True(ResourceNodes.IsReady(w, copper));
        Assert.Equal(TerrainKinds.Wall, w.GetTile(51, 50).Kind);
    }

    [Fact]
    public void OutsideThreeByThree_AndNonCaveNeighbor_AreUntouched()
    {
        var (w, p, inv) = CaveWorld();
        inv.Add(Db, MiningBombs.BombItem, 1);
        var inside = ResourceNodes.Spawn(w, Db, "copper_ore", 50, 50)!;
        var outside = ResourceNodes.Spawn(w, Db, "copper_ore", 52, 50)!;
        w.SetTile(51, 50, new Tile(TerrainKinds.Rock, 0)); // not cave
        var nonCave = ResourceNodes.Spawn(w, Db, "copper_ore", 51, 50)!;

        var r = MiningBombs.Use(w, Db, p, inv, 50, 50);
        Assert.True(r.Ok);
        Assert.Equal(1, r.NodesBroken);
        Assert.False(ResourceNodes.IsReady(w, inside));
        Assert.True(ResourceNodes.IsReady(w, outside));
        Assert.True(ResourceNodes.IsReady(w, nonCave));
    }

    [Fact]
    public void SameWorldAndTick_BombYieldMatchesPickaxeBreakYield()
    {
        var (w1, p1, inv1) = CaveWorld();
        var (w2, p2, inv2) = CaveWorld();
        w1.Clock.Advance(123);
        w2.Clock.Advance(123);
        ResourceNodes.Spawn(w1, Db, "copper_ore", 50, 50);
        var n2 = ResourceNodes.Spawn(w2, Db, "copper_ore", 50, 50)!;
        inv1.Add(Db, MiningBombs.BombItem, 1);

        var br = MiningBombs.Use(w1, Db, p1, inv1, 50, 50);
        Assert.True(br.Ok);

        NodeResult hr;
        do { hr = ResourceNodes.Hit(w2, Db, p2, inv2, n2); } while (hr.Ok && !hr.Broke);
        Assert.True(hr.Ok && hr.Broke);
        Assert.Equal(inv2.Count("copper_ore"), inv1.Count("copper_ore"));
    }
}
