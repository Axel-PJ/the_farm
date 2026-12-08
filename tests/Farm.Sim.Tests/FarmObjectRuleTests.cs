using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class FarmObjectRuleTests
{
    private static readonly ContentDatabase Content = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly FarmingSystem _farm = new(Content);

    private static Inventory StockedInventory(params (string Item, int N)[] items)
    {
        var inv = new Inventory();
        foreach (var (item, n) in items) inv.Add(Content, item, n);
        return inv;
    }

    [Fact]
    public void WateredTiles_Cross4_Ring8_And_Decor()
    {
        Assert.Equal(
            [(10, 9), (9, 10), (11, 10), (10, 11)],
            FarmObjects.WateredTiles(Content.FarmObjects["sprinkler_basic"], 10, 10));

        Assert.Equal(
            [(1, 0), (0, 1), (1, 1)],
            FarmObjects.WateredTiles(Content.FarmObjects["sprinkler_advanced"], 0, 0));

        Assert.Empty(FarmObjects.WateredTiles(Content.FarmObjects["scarecrow"], 10, 10));
    }

    [Fact]
    public void ApplyMorning_SprinklerCross4_WatersOnlyCrossNeighbors()
    {
        var w = new World();
        var inv = StockedInventory(("copper_bar", 2));
        Assert.True(FarmObjects.Place(w, Content, inv, "sprinkler_basic", 10, 10).Ok);

        Assert.True(_farm.Till(w, 11, 10).Ok);
        Assert.True(_farm.Plant(w, 11, 10, "wheat").Ok);
        Assert.True(_farm.Till(w, 11, 11).Ok);
        Assert.True(_farm.Plant(w, 11, 11, "wheat").Ok);

        FarmObjects.ApplyMorning(w, Content, _farm);

        Assert.True(w.TryGetCrop(11, 10, out var watered));
        Assert.Equal(WaterNeeds.MoistureTicks(WaterNeed.Low), watered.Moisture);

        Assert.True(w.TryGetCrop(11, 11, out var dry));
        Assert.Equal(0, dry.Moisture);
    }

    [Fact]
    public void ApplyMorning_Beehive_ProducesUpToBuffer_AndSkipsWinter()
    {
        var w = new World();
        var inv = StockedInventory(("wood", 10), ("clover_herb", 3));
        var placed = FarmObjects.Place(w, Content, inv, "beehive", 20, 20);
        Assert.True(placed.Ok);
        var hive = placed.Entity!;

        FarmObjects.ApplyMorning(w, Content, _farm);
        var st = Workstations.GetState(hive);
        Assert.Equal(1, st.Output.Count("honey"));
        Assert.Equal(1, st.Output.Count("beeswax"));

        for (var i = 0; i < 4; i++)
            FarmObjects.ApplyMorning(w, Content, _farm);

        st = Workstations.GetState(hive);
        Assert.Equal(5, st.Output.Count("honey"));
        Assert.Equal(5, st.Output.Count("beeswax"));
        Assert.Equal(10, st.Output.Total);

        // 6th morning: buffer (10) is full, unchanged
        FarmObjects.ApplyMorning(w, Content, _farm);
        st = Workstations.GetState(hive);
        Assert.Equal(5, st.Output.Count("honey"));
        Assert.Equal(5, st.Output.Count("beeswax"));

        // Empty beehive in winter: day 85 is Winter with 28 days/season
        st.Output.Stacks.Clear();
        Workstations.SetState(hive, st);
        w.Clock.Restore(85, WorldClock.DayBandStartTick, 0);
        Assert.Equal(Season.Winter, w.Clock.Season);

        FarmObjects.ApplyMorning(w, Content, _farm);
        st = Workstations.GetState(hive);
        Assert.Equal(0, st.Output.Total);
    }

    [Fact]
    public void Place_Unknown()
    {
        var w = new World();
        var inv = new Inventory();
        Assert.Equal(FarmObjectError.Unknown, FarmObjects.Place(w, Content, inv, "nonexistent", 10, 10).Error);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(256, 0)]
    [InlineData(0, 256)]
    public void Place_OutOfBounds(int x, int y)
    {
        var w = new World();
        var inv = StockedInventory(("wood", 10));
        Assert.Equal(FarmObjectError.OutOfBounds, FarmObjects.Place(w, Content, inv, "fence", x, y).Error);
        Assert.Equal(10, inv.Count("wood"));
    }

    [Fact]
    public void Place_BadTerrain_CaveAndWater()
    {
        var w = new World();
        var inv = StockedInventory(("wood", 10));
        w.SetTile(5, 5, new Tile(TerrainKinds.Grass, Tile.CaveFlag));
        w.SetTile(6, 6, new Tile(TerrainKinds.Water, 0));

        Assert.Equal(FarmObjectError.BadTerrain, FarmObjects.Place(w, Content, inv, "fence", 5, 5).Error);
        Assert.Equal(FarmObjectError.BadTerrain, FarmObjects.Place(w, Content, inv, "fence", 6, 6).Error);
        Assert.Equal(10, inv.Count("wood"));
    }

    [Fact]
    public void Place_Occupied_ByEachBlockerKind()
    {
        var w = new World();
        var inv = StockedInventory(("wood", 10));

        // 1. Crop
        Assert.True(_farm.Till(w, 10, 10).Ok);
        Assert.True(_farm.Plant(w, 10, 10, "wheat").Ok);
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 10, 10).Error);

        // 2. Another farm_object
        Assert.True(FarmObjects.Place(w, Content, inv, "fence", 12, 12).Ok);
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 12, 12).Error);

        // 3. Workstation
        Assert.NotNull(Workstations.Place(w, Content, "mill", 20, 20));
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 21, 21).Error);

        // 4. Stockpile
        Assert.NotNull(Stockpiles.Create(w, Content, 30, 30, 2, 2));
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 31, 31).Error);

        // 5. Habitat
        Assert.NotNull(Habitats.Place(w, Content, "loam_patch", 40, 40));
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 40, 40).Error);

        // 6. Construction site
        Assert.True(Farm.Sim.Construction.Construction.Place(w, Content, "farmhouse_repair", 50, 50).Ok);
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 52, 52).Error);

        // 7. Landmark
        Landmarks.EnsureGroveShrine(w);
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", Landmarks.GroveShrineX, Landmarks.GroveShrineY).Error);

        // 8. Resource node
        Assert.NotNull(ResourceNodes.Spawn(w, Content, "stone", 70, 70));
        Assert.Equal(FarmObjectError.Occupied, FarmObjects.Place(w, Content, inv, "fence", 70, 70).Error);
    }

    [Fact]
    public void Place_MissingMaterials()
    {
        var w = new World();
        var inv = StockedInventory(("copper_bar", 1)); // needs 2
        Assert.Equal(FarmObjectError.MissingMaterials, FarmObjects.Place(w, Content, inv, "sprinkler_basic", 10, 10).Error);
        Assert.Equal(1, inv.Count("copper_bar"));
        Assert.Equal(0, w.EntityCount);
    }

    [Fact]
    public void Remove_NotAFarmObject()
    {
        var w = new World();
        var inv = new Inventory();
        var mill = Workstations.Place(w, Content, "mill", 10, 10)!;
        Assert.Equal(FarmObjectError.NotAFarmObject, FarmObjects.Remove(w, Content, inv, mill).Error);

        var other = w.Spawn("worker", "treant", 5, 5);
        Assert.Equal(FarmObjectError.NotAFarmObject, FarmObjects.Remove(w, Content, inv, other).Error);
    }

    [Fact]
    public void Remove_NotEmpty_ForHiveWithOutput()
    {
        var w = new World();
        var inv = StockedInventory(("wood", 10), ("clover_herb", 3));
        var hive = FarmObjects.Place(w, Content, inv, "beehive", 10, 10).Entity!;
        FarmObjects.ApplyMorning(w, Content, _farm);

        Assert.Equal(FarmObjectError.NotEmpty, FarmObjects.Remove(w, Content, inv, hive).Error);
        Assert.True(w.TryGetEntity(hive.Id, out _));
        Assert.Equal(0, inv.Count("wood"));
    }

    [Fact]
    public void Remove_InventoryFull_IsAtomic()
    {
        var w = new World();
        var inv = StockedInventory(("wood", 10), ("clover_herb", 3));
        var hive = FarmObjects.Place(w, Content, inv, "beehive", 10, 10).Entity!;

        // 1 slot filled with stone -> no room for 2 distinct refund stacks (wood + clover_herb)
        var fullInv = new Inventory(1);
        fullInv.Add(Content, "stone", 1);

        Assert.Equal(FarmObjectError.InventoryFull, FarmObjects.Remove(w, Content, fullInv, hive).Error);
        Assert.True(w.TryGetEntity(hive.Id, out _));
        Assert.Equal(1, fullInv.Count("stone"));
        Assert.Equal(0, fullInv.Count("wood"));

        // Partial fit (1 free slot, 2 materials needed): must still fail atomically without adding wood
        var oneSlotInv = new Inventory(1);
        Assert.Equal(FarmObjectError.InventoryFull, FarmObjects.Remove(w, Content, oneSlotInv, hive).Error);
        Assert.True(w.TryGetEntity(hive.Id, out _));
        Assert.Equal(0, oneSlotInv.Total);
    }

    [Fact]
    public void PlaceThenRemove_RefundsExactMaterials_ForFarmObjectAndHive()
    {
        var w = new World();
        var inv = StockedInventory(("copper_bar", 2), ("wood", 10), ("clover_herb", 3));

        var sprinkler = FarmObjects.Place(w, Content, inv, "sprinkler_basic", 10, 10);
        Assert.True(sprinkler.Ok);
        Assert.Equal(0, inv.Count("copper_bar"));

        var hive = FarmObjects.Place(w, Content, inv, "beehive", 15, 15);
        Assert.True(hive.Ok);
        Assert.Equal(0, inv.Count("wood"));
        Assert.Equal(0, inv.Count("clover_herb"));

        Assert.True(FarmObjects.Remove(w, Content, inv, sprinkler.Entity!).Ok);
        Assert.Equal(2, inv.Count("copper_bar"));
        Assert.False(w.TryGetEntity(sprinkler.Entity!.Id, out _));

        Assert.True(FarmObjects.Remove(w, Content, inv, hive.Entity!).Ok);
        Assert.Equal(10, inv.Count("wood"));
        Assert.Equal(3, inv.Count("clover_herb"));
        Assert.False(w.TryGetEntity(hive.Entity!.Id, out _));
    }
}
