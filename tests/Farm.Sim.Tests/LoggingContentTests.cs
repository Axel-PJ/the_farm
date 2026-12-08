using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class LoggingContentTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void LoggingRecipesAndStations_LoadWithExpectedInputsOutputsAndWorkUnits()
    {
        var saw = Db.Recipes["saw_plank"];
        Assert.Equal("sawmill", saw.Station);
        Assert.Equal("mill", saw.WorkType);
        Assert.Equal(40, saw.WorkUnits);
        Assert.Equal([("wood", 4)], saw.Inputs.Select(i => (i.Item, i.N)));
        Assert.Equal([("plank", 1)], saw.Outputs.Select(o => (o.Item, o.N)));
        Assert.Contains("saw_plank", Db.Workstations["sawmill"].Recipes);

        var coal = Db.Recipes["burn_coal"];
        Assert.Equal("charcoal_kiln", coal.Station);
        Assert.Equal("smelt", coal.WorkType);
        Assert.Equal(60, coal.WorkUnits);
        Assert.Equal([("wood", 5)], coal.Inputs.Select(i => (i.Item, i.N)));
        Assert.Equal([("coal", 2)], coal.Outputs.Select(o => (o.Item, o.N)));
        Assert.Contains("burn_coal", Db.Workstations["charcoal_kiln"].Recipes);

        var syrup = Db.Recipes["boil_syrup"];
        Assert.Equal("hearth", syrup.Station);
        Assert.Equal("cook", syrup.WorkType);
        Assert.Equal(70, syrup.WorkUnits);
        Assert.Equal([("sap", 3)], syrup.Inputs.Select(i => (i.Item, i.N)));
        Assert.Equal([("syrup", 1)], syrup.Outputs.Select(o => (o.Item, o.N)));
        Assert.Contains("boil_syrup", Db.Workstations["hearth"].Recipes);
    }

    [Theory]
    [InlineData("sawmill", "saw_plank", "wood", 4, "plank", 1)]
    [InlineData("charcoal_kiln", "burn_coal", "wood", 5, "coal", 2)]
    [InlineData("hearth", "boil_syrup", "sap", 3, "syrup", 1)]
    public void Station_CraftsExpectedOutput_FromLoadedInputs(
        string stationId, string recipeId, string inputItem, int inputCount, string outputItem, int outputCount)
    {
        var world = new World();
        var interaction = new StationInteraction(Db);
        var station = Workstations.Place(world, Db, stationId, 0, 0)
            ?? throw new InvalidOperationException($"placement failed for {stationId}");
        var bag = new Inventory(10);
        Assert.Equal(inputCount, bag.Add(Db, inputItem, inputCount));

        Assert.Equal(inputCount, interaction.LoadInput(station, bag, inputItem, inputCount).Amount);
        Assert.True(interaction.Craft(station, recipeId).Ok);
        Assert.Equal(outputCount, interaction.CollectOutput(station, bag).Amount);
        Assert.Equal(outputCount, bag.Count(outputItem));
    }
}
