using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public sealed class DrillRailContentTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static Dictionary<string, string> Fixture(string farmObjectsJson, string? workstationsJson = null)
    {
        var files = ContentLoader.KnownFiles
            .Where(f => File.Exists(Path.Combine(TestPaths.ContentDir, f)))
            .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        files[ContentLoader.FarmObjectsFile] = farmObjectsJson;
        if (workstationsJson is not null) files[ContentLoader.WorkstationsFile] = workstationsJson;
        return files;
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src, strict: true));

    [Fact]
    public void ShippedDrillAndRailObjects_MatchSpec()
    {
        var drill = Db.FarmObjects["slow_drill"];
        Assert.Equal("drill", drill.Kind);
        Assert.Equal([("steel_bar", 2), ("copper_bar", 2)], drill.Materials.Select(m => (m.Item, m.N)));

        var rail = Db.FarmObjects["rail"];
        Assert.Equal("rail", rail.Kind);
        Assert.Equal([("stone", 1), ("wood", 1)], rail.Materials.Select(m => (m.Item, m.N)));

        var stop = Db.FarmObjects["rail_stop"];
        Assert.Equal("rail_stop", stop.Kind);
        Assert.Equal([("plank", 4)], stop.Materials.Select(m => (m.Item, m.N)));

        var cart = Db.FarmObjects["minecart"];
        Assert.Equal("minecart", cart.Kind);
        Assert.Equal([("plank", 4), ("iron_bar", 2)], cart.Materials.Select(m => (m.Item, m.N)));

        var ws = Db.Workstations["slow_drill"];
        Assert.Equal("cave", ws.Environment);
        Assert.Equal("drilling", ws.WorkType);
        Assert.Equal(0, ws.WorkerSlots);
        Assert.Equal(10, ws.OutputBuffer);
    }

    [Fact]
    public void RejectsRailWithOutputs()
    {
        var src = Fixture("""[{"id":"rail","name":"Rail","kind":"rail","materials":[{"item":"stone","n":1}],"outputs":[{"item":"wood","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "rail.outputs");
    }

    [Fact]
    public void RejectsMinecartWithoutMaterials()
    {
        var src = Fixture("""[{"id":"minecart","name":"Minecart","kind":"minecart","materials":[]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "minecart.materials");
    }

    [Fact]
    public void RejectsDrillWithoutStation()
    {
        var src = Fixture("""[{"id":"ghost_drill","name":"Ghost Drill","kind":"drill","materials":[{"item":"steel_bar","n":1}]}]""");
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.FarmObjectsFile && i.Path == "ghost_drill" && i.Message.Contains("workstation"));
    }
}
