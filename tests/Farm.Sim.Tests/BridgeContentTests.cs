using Farm.Sim;
using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class BridgeContentTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static Dictionary<string, string> Fixture(string farmObjectsJson, bool includeTapperStation = true)
    {
        var stations = includeTapperStation
            ? """[{"id":"sap_tapper","name":"Sap Tapper","size":[1,1],"work_type":"tapping","worker_slots":0,"environment":"outdoor","power":null,"input_buffer":0,"output_buffer":10,"recipes":[]}]"""
            : "[]";
        return new()
        {
            [ContentLoader.ItemsFile] = """
                [
                  {"id":"plank","name":"Fine Plank","stack":99,"tags":["material"],"value":8},
                  {"id":"copper_bar","name":"Copper Bar","stack":99,"tags":["material"],"value":20},
                  {"id":"sap","name":"Tree Sap","stack":99,"tags":["food_ingredient"],"value":4}
                ]
                """,
            [ContentLoader.WorkstationsFile] = stations,
            [ContentLoader.FarmObjectsFile] = farmObjectsJson,
        };
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src, strict: true));

    [Fact]
    public void ShippedBridgeAndTapper_LoadWithExpectedProperties()
    {
        Assert.True(Db.IsWalkable(TerrainKinds.Bridge));
        Assert.False(Db.IsBuildable(TerrainKinds.Bridge));
        Assert.False(Db.IsFishable(TerrainKinds.Bridge));

        var bridge = Db.FarmObjects["bridge"];
        Assert.Equal("bridge", bridge.Kind);
        Assert.Equal([("plank", 2)], bridge.Materials.Select(m => (m.Item, m.N)));
        Assert.Empty(bridge.Outputs);
        Assert.Empty(bridge.Seasons);

        var tapper = Db.FarmObjects["sap_tapper"];
        Assert.Equal("tapper", tapper.Kind);
        Assert.Equal([("plank", 4), ("copper_bar", 1)], tapper.Materials.Select(m => (m.Item, m.N)));
        Assert.Equal([("sap", 1)], tapper.Outputs.Select(o => (o.Item, o.N)));
        Assert.Equal(["spring", "autumn", "winter"], tapper.Seasons);
    }

    [Fact]
    public void RejectsBridgeWithOutputs()
    {
        var src = Fixture("""[{"id":"bridge","name":"Bridge","kind":"bridge","materials":[{"item":"plank","n":2}],"outputs":[{"item":"sap","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "bridge.outputs");
    }

    [Fact]
    public void RejectsBridgeWithSeasons()
    {
        var src = Fixture("""[{"id":"bridge","name":"Bridge","kind":"bridge","materials":[{"item":"plank","n":2}],"seasons":["spring"]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "bridge.seasons");
    }

    [Fact]
    public void RejectsTapperWithoutOutputs()
    {
        var src = Fixture("""[{"id":"sap_tapper","name":"Sap Tapper","kind":"tapper","materials":[{"item":"plank","n":4}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "sap_tapper.outputs");
    }

    [Fact]
    public void RejectsTapperWithoutMatchingStation()
    {
        var src = Fixture(
            """[{"id":"sap_tapper","name":"Sap Tapper","kind":"tapper","materials":[{"item":"plank","n":4}],"outputs":[{"item":"sap","n":1}]}]""",
            includeTapperStation: false);
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "sap_tapper" && i.Message.Contains("workstation"));
    }
}
