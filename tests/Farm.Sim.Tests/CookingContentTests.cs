using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class CookingContentTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void HearthRecipes_LoadWithExpectedInputsOutputsAndWorkUnits()
    {
        var cake = Db.Recipes["cake_from_flour_honey"];
        Assert.Equal("hearth", cake.Station);
        Assert.Equal("cook", cake.WorkType);
        Assert.Equal(80, cake.WorkUnits);
        Assert.Equal([("flour", 1), ("honey", 1)], cake.Inputs.Select(i => (i.Item, i.N)));
        Assert.Equal([("honey_cake", 1)], cake.Outputs.Select(o => (o.Item, o.N)));

        var jam = Db.Recipes["seal_jam_with_wax"];
        Assert.Equal("hearth", jam.Station);
        Assert.Equal("cook", jam.WorkType);
        Assert.Equal(70, jam.WorkUnits);
        Assert.Equal([("sunberry_jam", 1), ("beeswax", 1)], jam.Inputs.Select(i => (i.Item, i.N)));
        Assert.Equal([("wax_sealed_jam", 1)], jam.Outputs.Select(o => (o.Item, o.N)));

        var hearth = Db.Workstations["hearth"];
        Assert.Contains("cake_from_flour_honey", hearth.Recipes);
        Assert.Contains("seal_jam_with_wax", hearth.Recipes);
    }

    [Theory]
    [InlineData("cake_from_flour_honey", "flour", "honey", "honey_cake")]
    [InlineData("seal_jam_with_wax", "sunberry_jam", "beeswax", "wax_sealed_jam")]
    public void Hearth_CraftsOneDish_FromLoadedInputs(string recipeId, string inputA, string inputB, string outputItem)
    {
        var world = new World();
        var s = new StationInteraction(Db);
        var hearth = Workstations.Place(world, Db, "hearth", 0, 0) ?? throw new InvalidOperationException("placement failed");
        var bag = new Inventory(10);
        Assert.Equal(1, bag.Add(Db, inputA, 1));
        Assert.Equal(1, bag.Add(Db, inputB, 1));

        Assert.Equal(1, s.LoadInput(hearth, bag, inputA, 1).Amount);
        Assert.Equal(1, s.LoadInput(hearth, bag, inputB, 1).Amount);
        Assert.True(s.Craft(hearth, recipeId).Ok);
        Assert.Equal(1, s.CollectOutput(hearth, bag).Amount);
        Assert.Equal(1, bag.Count(outputItem));
    }
}
