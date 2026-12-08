using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class FarmObjectContentTests
{
    private static Dictionary<string, string> Fixture(string farmObjectsJson, bool includeBeehiveStation = true)
    {
        var stations = includeBeehiveStation
            ? """[{"id":"beehive","name":"Beehive","size":[1,1],"work_type":"apiary","worker_slots":0,"environment":"outdoor","power":null,"input_buffer":0,"output_buffer":10,"recipes":[]}]"""
            : "[]";
        return new()
        {
            [ContentLoader.ItemsFile] = """
                [
                  {"id":"wood","name":"Wood","stack":99,"tags":["material"],"value":1},
                  {"id":"copper_bar","name":"Copper Bar","stack":99,"tags":["material"],"value":20},
                  {"id":"honey","name":"Honey","stack":99,"tags":["food_ingredient"],"value":12},
                  {"id":"beeswax","name":"Beeswax","stack":99,"tags":["material"],"value":8}
                ]
                """,
            [ContentLoader.WorkstationsFile] = stations,
            [ContentLoader.FarmObjectsFile] = farmObjectsJson,
        };
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src, strict: true));

    [Fact]
    public void ShippedFarmObjects_LoadInStrictMode()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        Assert.Equal(13, db.FarmObjects.Count);
        Assert.Equal("cross4", db.FarmObjects["sprinkler_basic"].Pattern);
        var beehive = db.FarmObjects["beehive"];
        Assert.Equal([("honey", 1), ("beeswax", 1)], beehive.Outputs.Select(o => (o.Item, o.N)));
    }

    [Fact]
    public void RejectsUnknownKind()
    {
        var src = Fixture("""[{"id":"t1","name":"T","kind":"turret","materials":[{"item":"wood","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "t1.kind");
    }

    [Fact]
    public void RejectsSprinklerWithoutPattern()
    {
        var src = Fixture("""[{"id":"s1","name":"S","kind":"sprinkler","materials":[{"item":"copper_bar","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "s1.pattern");
    }

    [Fact]
    public void RejectsDecorWithPattern()
    {
        var src = Fixture("""[{"id":"d1","name":"D","kind":"decor","pattern":"cross4","materials":[{"item":"wood","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "d1.pattern");
    }

    [Fact]
    public void RejectsEmptyMaterials()
    {
        var src = Fixture("""[{"id":"d1","name":"D","kind":"decor","materials":[]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "d1.materials");
    }

    [Fact]
    public void RejectsUnknownMaterialItem()
    {
        var src = Fixture("""[{"id":"d1","name":"D","kind":"decor","materials":[{"item":"unobtainium","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Message.Contains("unknown item 'unobtainium'"));
    }

    [Fact]
    public void RejectsHiveWithoutOutputs()
    {
        var src = Fixture("""[{"id":"beehive","name":"Beehive","kind":"hive","materials":[{"item":"wood","n":5}],"outputs":[]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "beehive.outputs");
    }

    [Fact]
    public void RejectsNonHiveWithOutputs()
    {
        var src = Fixture("""[{"id":"d1","name":"D","kind":"decor","materials":[{"item":"wood","n":1}],"outputs":[{"item":"honey","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "d1.outputs");
    }

    [Fact]
    public void RejectsHiveWithoutMatchingWorkstation()
    {
        var src = Fixture("""[{"id":"beehive","name":"Beehive","kind":"hive","materials":[{"item":"wood","n":5}],"outputs":[{"item":"honey","n":1}]}]""",
            includeBeehiveStation: false);
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Message.Contains("unknown workstation 'beehive'"));
    }

    [Fact]
    public void RejectsUnknownSeason()
    {
        var src = Fixture("""[{"id":"beehive","name":"Beehive","kind":"hive","materials":[{"item":"wood","n":5}],"outputs":[{"item":"honey","n":1}],"seasons":["monsoon"]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "beehive.seasons");
    }
}
