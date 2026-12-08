using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class MiningContentTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void ShippedMiningItemsAndStation_MatchSpec()
    {
        var steel = Db.Items["steel_bar"];
        Assert.Equal("Steel Bar", steel.Name);
        Assert.Equal(99, steel.Stack);
        Assert.Equal(["material"], steel.Tags);
        Assert.Equal(100, steel.Value);

        var bomb = Db.Items["mining_bomb"];
        Assert.Equal("Mining Bomb", bomb.Name);
        Assert.Equal(20, bomb.Stack);
        Assert.Equal(["material"], bomb.Tags);
        Assert.Equal(18, bomb.Value);

        var furnace = Db.Workstations["advanced_furnace"];
        Assert.Equal("Rune Furnace", furnace.Name);
        Assert.Equal([2, 2], furnace.Size);
        Assert.Equal("smelt", furnace.WorkType);
        Assert.Equal(1, furnace.WorkerSlots);
        Assert.Equal("outdoor", furnace.Environment);
        Assert.Equal(["outdoor", "indoor"], furnace.Environments);
        Assert.Null(furnace.Power);
        Assert.Equal(20, furnace.InputBuffer);
        Assert.Equal(20, furnace.OutputBuffer);
        Assert.Equal(["fast_copper_bar", "fast_iron_bar", "alloy_steel_bar", "craft_mining_bomb"], furnace.Recipes);
    }

    [Theory]
    [InlineData("fast_copper_bar", 35, false, "copper_bar", 1)]
    [InlineData("fast_iron_bar", 45, false, "iron_bar", 1)]
    [InlineData("alloy_steel_bar", 100, false, "steel_bar", 1)]
    [InlineData("craft_mining_bomb", 50, true, "mining_bomb", 2)]
    public void AdvancedFurnaceRecipes_CraftOutputs(string recipeId, double workUnits, bool handsOnOnly, string outputItem, int outputCount)
    {
        var r = Db.Recipes[recipeId];
        Assert.Equal("advanced_furnace", r.Station);
        Assert.Equal("smelt", r.WorkType);
        Assert.Equal(workUnits, r.WorkUnits);
        Assert.Equal(handsOnOnly, r.HandsOnOnly);

        var w = new World(1);
        var station = Workstations.Place(w, Db, "advanced_furnace", 10, 10)!;
        var inv = new Inventory();
        foreach (var inp in r.Inputs) inv.Add(Db, inp.Item, inp.N);

        var inter = new StationInteraction(Db);
        foreach (var inp in r.Inputs) Assert.True(inter.LoadInput(station, inv, inp.Item, inp.N).Ok);
        Assert.True(inter.Craft(station, recipeId).Ok);
        Assert.True(inter.CollectOutput(station, inv).Ok);
        Assert.Equal(outputCount, inv.Count(outputItem));
    }
}
