using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class ErrandContentTests
{
    private static Dictionary<string, string> RealSources()
    {
        var sources = new Dictionary<string, string>();
        foreach (var name in ContentLoader.KnownFiles)
        {
            var path = Path.Combine(TestPaths.ContentDir, name);
            if (File.Exists(path)) sources[name] = File.ReadAllText(path);
        }
        return sources;
    }

    private static Dictionary<string, string> WithErrandLoot(string json)
    {
        var s = RealSources();
        s[ContentLoader.ErrandLootFile] = json;
        return s;
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));

    [Fact]
    public void ShippedErrandLoot_LoadsElevenEntriesAndTrinkets()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

        Assert.Equal(11, db.ErrandLoot.Count);
        var wheatSeed = Assert.Single(db.ErrandLoot, e => e.Item == "wheat_seed");
        Assert.Equal(20, wheatSeed.Weight);
        Assert.Equal(1, wheatSeed.Min);
        Assert.Equal(3, wheatSeed.Max);

        Assert.True(db.Items.TryGetValue("shiny_pebble", out var pebble));
        Assert.Contains("trinket", pebble.Tags);
        Assert.Equal(6, pebble.Value);

        Assert.True(db.Items.TryGetValue("small_fossil", out var fossil));
        Assert.Contains("trinket", fossil.Tags);
        Assert.Contains("fossil", fossil.Tags);
        Assert.Equal(15, fossil.Value);
    }

    [Fact]
    public void MissingErrandLootFile_LoadsEmptyWithoutError()
    {
        var src = RealSources();
        src.Remove(ContentLoader.ErrandLootFile);

        var db = ContentLoader.Load(src);

        Assert.Empty(db.ErrandLoot);
    }

    [Theory]
    [InlineData("wood")]
    [InlineData("stone")]
    [InlineData("copper_ore")]
    public void DisallowedBulkResource_FailsValidation(string item)
    {
        var ex = Fails(WithErrandLoot($$"""[{"item":"{{item}}","weight":10,"min":1,"max":1,"seasons":[]}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile && i.Path == $"{item}.item");
    }

    [Fact]
    public void DuplicateItem_FailsValidation()
    {
        var ex = Fails(WithErrandLoot("""
            [
              {"item":"shiny_pebble","weight":10,"min":1,"max":1,"seasons":[]},
              {"item":"shiny_pebble","weight":5,"min":1,"max":1,"seasons":[]}
            ]
            """));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile && i.Message.Contains("duplicate"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void WeightOutOfRange_FailsValidation(int weight)
    {
        var ex = Fails(WithErrandLoot($$"""[{"item":"shiny_pebble","weight":{{weight}},"min":1,"max":1,"seasons":[]}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile && i.Path == "shiny_pebble.weight");
    }

    [Fact]
    public void MaxGreaterThanThree_FailsValidation()
    {
        var ex = Fails(WithErrandLoot("""[{"item":"shiny_pebble","weight":10,"min":1,"max":4,"seasons":[]}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile);
    }

    [Fact]
    public void MinGreaterThanMax_FailsValidation()
    {
        var ex = Fails(WithErrandLoot("""[{"item":"shiny_pebble","weight":10,"min":2,"max":1,"seasons":[]}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile);
    }

    [Fact]
    public void UnknownSeason_FailsValidation()
    {
        var ex = Fails(WithErrandLoot("""
            [
              {"item":"shiny_pebble","weight":10,"min":1,"max":1,"seasons":[]},
              {"item":"small_fossil","weight":10,"min":1,"max":1,"seasons":["monsoon"]}
            ]
            """));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile && i.Path == "small_fossil.seasons");
    }

    [Fact]
    public void TableLimitedToOneSeason_FailsValidation()
    {
        var ex = Fails(WithErrandLoot("""[{"item":"clover_herb_seed","weight":10,"min":1,"max":1,"seasons":["spring"]}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.ErrandLootFile && i.Path == "seasons");
    }
}
