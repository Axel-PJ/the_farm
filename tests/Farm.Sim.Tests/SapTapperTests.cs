using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public class SapTapperTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void SapTapper_ProducesBySeason_CapsAtBuffer_StopsWithoutTree_AndLeavesTreeIntact()
    {
        var w = new World();
        var farming = new FarmingSystem(Db);
        var tree = ResourceNodes.Spawn(w, Db, "tree", 11, 10)
            ?? throw new InvalidOperationException("tree spawn failed");

        var bag = new Inventory(10);
        bag.Add(Db, "plank", 4);
        bag.Add(Db, "copper_bar", 1);

        var placed = FarmObjects.Place(w, Db, bag, "sap_tapper", 10, 10);
        Assert.True(placed.Ok);
        Assert.NotNull(placed.Entity);
        Assert.Equal(0, bag.Count("plank"));
        Assert.Equal(0, bag.Count("copper_bar"));

        // Spring (day 1): 1 morning -> 1 sap
        w.Clock.Restore(1, 0, 0);
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(1, Workstations.GetState(placed.Entity!).Output.Count("sap"));

        // 10 mornings total -> 10 sap; 11th -> stays capped at 10
        for (var i = 0; i < 10; i++)
            FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(10, Workstations.GetState(placed.Entity!).Output.Count("sap"));

        // Drain output, then test summer -> no sap produced
        var st = Workstations.GetState(placed.Entity!);
        st.Output.Remove("sap", 10);
        Workstations.SetState(placed.Entity!, st);

        var summerDay = 1 + w.Clock.DaysPerSeason;
        w.Clock.Restore(summerDay, 0, 0);
        Assert.Equal(Season.Summer, w.Clock.Season);
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(0, Workstations.GetState(placed.Entity!).Output.Count("sap"));

        // Autumn -> produces 1 sap
        var autumnDay = 1 + 2 * w.Clock.DaysPerSeason;
        w.Clock.Restore(autumnDay, 0, 0);
        Assert.Equal(Season.Autumn, w.Clock.Season);
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(1, Workstations.GetState(placed.Entity!).Output.Count("sap"));

        // Tree is untouched
        Assert.True(ResourceNodes.IsReady(w, tree));

        // Remove tree -> tapper stays, produces nothing more
        w.RemoveEntity(tree.Id);
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(1, Workstations.GetState(placed.Entity!).Output.Count("sap"));

        // Re-spawn adjacent ready tree -> production resumes
        Assert.NotNull(ResourceNodes.Spawn(w, Db, "tree", 11, 10));
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(2, Workstations.GetState(placed.Entity!).Output.Count("sap"));
    }

    [Fact]
    public void SapTapper_RequiresAdjacentReadyTree()
    {
        var w = new World();
        var bag = new Inventory(10);
        bag.Add(Db, "plank", 8);
        bag.Add(Db, "copper_bar", 2);

        // No tree
        Assert.Equal(FarmObjectError.NoTree, FarmObjects.Place(w, Db, bag, "sap_tapper", 10, 10).Error);

        // Diagonal tree only
        Assert.NotNull(ResourceNodes.Spawn(w, Db, "tree", 11, 11));
        Assert.Equal(FarmObjectError.NoTree, FarmObjects.Place(w, Db, bag, "sap_tapper", 10, 10).Error);

        // Growing sapling (not ready yet)
        var saplingBag = new Inventory(4);
        saplingBag.Add(Db, "sapling", 1);
        Assert.True(ResourceNodes.Plant(w, Db, saplingBag, "tree", 11, 10).Ok);
        Assert.Equal(FarmObjectError.NoTree, FarmObjects.Place(w, Db, bag, "sap_tapper", 10, 10).Error);

        // Materials were never consumed on failure
        Assert.Equal(8, bag.Count("plank"));
        Assert.Equal(2, bag.Count("copper_bar"));
    }

    [Fact]
    public void SapTapper_Remove_ChecksOutputEmpty_AndRefundsMaterials()
    {
        var w = new World();
        var farming = new FarmingSystem(Db);
        Assert.NotNull(ResourceNodes.Spawn(w, Db, "tree", 11, 10));

        var bag = new Inventory(10);
        bag.Add(Db, "plank", 4);
        bag.Add(Db, "copper_bar", 1);

        var placed = FarmObjects.Place(w, Db, bag, "sap_tapper", 10, 10);
        Assert.True(placed.Ok);

        w.Clock.Restore(1, 0, 0);
        FarmObjects.ApplyMorning(w, Db, farming);
        Assert.Equal(FarmObjectError.NotEmpty, FarmObjects.Remove(w, Db, bag, placed.Entity!).Error);

        var st = Workstations.GetState(placed.Entity!);
        st.Output.Remove("sap", 1);
        Workstations.SetState(placed.Entity!, st);

        Assert.True(FarmObjects.Remove(w, Db, bag, placed.Entity!).Ok);
        Assert.Equal(4, bag.Count("plank"));
        Assert.Equal(1, bag.Count("copper_bar"));
    }

    [Fact]
    public void Beehive_StillProducesAsBefore()
    {
        var w = new World();
        var farming = new FarmingSystem(Db);
        var bag = new Inventory(10);
        bag.Add(Db, "wood", 10);
        bag.Add(Db, "clover_herb", 3);

        var hive = FarmObjects.Place(w, Db, bag, "beehive", 5, 5);
        Assert.True(hive.Ok);

        w.Clock.Restore(1, 0, 0);
        FarmObjects.ApplyMorning(w, Db, farming);
        var output = Workstations.GetState(hive.Entity!).Output;
        Assert.Equal(1, output.Count("honey"));
        Assert.Equal(1, output.Count("beeswax"));
    }
}
