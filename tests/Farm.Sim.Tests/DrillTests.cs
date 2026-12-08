using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class DrillTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static World CaveWorld()
    {
        var w = new World(1);
        for (var y = 45; y <= 55; y++)
            for (var x = 45; x <= 55; x++)
                w.SetTile(x, y, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
        return w;
    }

    private static Inventory DrillMats()
    {
        var inv = new Inventory(10);
        inv.Add(Db, "steel_bar", 2);
        inv.Add(Db, "copper_bar", 2);
        return inv;
    }

    [Fact]
    public void SpecExample_CopperAndIronVeins_ProduceTwoOrePerMorningUpToBuffer()
    {
        var w = CaveWorld();
        var farming = new FarmingSystem(Db);
        var copperVein = ResourceNodes.Spawn(w, Db, "copper_ore", 50, 50)!;
        var ironVein = ResourceNodes.Spawn(w, Db, "iron_ore", 52, 50)!;

        var inv = DrillMats();
        var r1 = FarmObjects.Place(w, Db, inv, "slow_drill", 50, 50);
        Assert.True(r1.Ok);
        Assert.Equal(0, inv.Total);

        var inv2 = DrillMats();
        var r2 = FarmObjects.Place(w, Db, inv2, "slow_drill", 52, 50);
        Assert.True(r2.Ok);

        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(2, Workstations.GetState(r1.Entity!).Output.Count("copper_ore"));
        Assert.Equal(2, Workstations.GetState(r2.Entity!).Output.Count("iron_ore"));
        Assert.True(ResourceNodes.IsReady(w, copperVein));
        Assert.True(ResourceNodes.IsReady(w, ironVein));

        for (var i = 0; i < 4; i++) FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(10, Workstations.GetState(r1.Entity!).Output.Count("copper_ore"));

        // 6th morning: buffer full at 10.
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(10, Workstations.GetState(r1.Entity!).Output.Count("copper_ore"));

        // Cannot remove while non-empty; once emptied, refunds materials.
        var refund = new Inventory(10);
        Assert.Equal(FarmObjectError.NotEmpty, FarmObjects.Remove(w, Db, refund, r1.Entity!).Error);
        var st = Workstations.GetState(r1.Entity!);
        st.Output.Remove("copper_ore", 10);
        Workstations.SetState(r1.Entity!, st);
        Assert.True(FarmObjects.Remove(w, Db, refund, r1.Entity!).Ok);
        Assert.Equal(2, refund.Count("steel_bar"));
        Assert.Equal(2, refund.Count("copper_bar"));
    }

    [Fact]
    public void PlacementErrors_NoVein_BadTerrain_Occupied()
    {
        var w = CaveWorld();
        var inv = DrillMats();

        // Bare cave floor -> NoVein.
        Assert.Equal(FarmObjectError.NoVein, FarmObjects.Place(w, Db, inv, "slow_drill", 50, 50).Error);

        // Stone node -> NoVein (not tagged "ore").
        ResourceNodes.Spawn(w, Db, "stone", 50, 50);
        Assert.Equal(FarmObjectError.NoVein, FarmObjects.Place(w, Db, inv, "slow_drill", 50, 50).Error);

        // Outside cave -> BadTerrain.
        w.SetTile(10, 10, new Tile(TerrainKinds.Rock, 0));
        ResourceNodes.Spawn(w, Db, "copper_ore", 10, 10);
        Assert.Equal(FarmObjectError.BadTerrain, FarmObjects.Place(w, Db, inv, "slow_drill", 10, 10).Error);

        // Already has a drill -> Occupied.
        ResourceNodes.Spawn(w, Db, "copper_ore", 51, 50);
        Assert.True(FarmObjects.Place(w, Db, inv, "slow_drill", 51, 50).Ok);
        var inv2 = DrillMats();
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Db, inv2, "slow_drill", 51, 50).Error);

        // Rail objects are refused by FarmObjects.Place.
        Assert.Equal(FarmObjectError.Unknown, FarmObjects.Place(w, Db, inv2, "rail", 52, 50).Error);
        Assert.Equal(FarmObjectError.Unknown, FarmObjects.Place(w, Db, inv2, "rail_stop", 52, 50).Error);
        Assert.Equal(FarmObjectError.Unknown, FarmObjects.Place(w, Db, inv2, "minecart", 52, 50).Error);
    }

    [Fact]
    public void CobbleGolem_HaulsDrillOutputToStockpile()
    {
        var t = new Town_();
        for (var y = 45; y <= 55; y++)
            for (var x = 45; x <= 55; x++)
                t.World.SetTile(x, y, new Tile(TerrainKinds.Rock, Tile.CaveFlag));

        ResourceNodes.Spawn(t.World, Db, "copper_ore", 50, 50);
        var inv = DrillMats();
        var drill = FarmObjects.Place(t.World, Db, inv, "slow_drill", 50, 50).Entity!;
        var st = Workstations.GetState(drill);
        st.Output.Add(Db, "copper_ore", 2);
        Workstations.SetState(drill, st);

        var stock = t.Stock(53, 50, 2, 2);
        Lights.Place(t.World, Db, "cave_lantern", 51, 50);
        t.Worker("cobble_golem", 52, 50);

        t.Run(200);
        Assert.Equal(0, Workstations.GetState(drill).Output.Count("copper_ore"));
        Assert.Equal(2, Stockpiles.GetState(stock).Items.Count("copper_ore"));
    }
}
