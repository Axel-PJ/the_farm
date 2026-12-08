using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class TerrainContentTests
{
    /// <summary>The shipped content set as in-memory sources (file name → JSON text).</summary>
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

    private static Dictionary<string, string> WithTerrain(string json)
    {
        var s = RealSources();
        s[ContentLoader.TerrainFile] = json;
        return s;
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));

    [Fact]
    public void ShippedTerrain_LoadsWithExpectedFlags()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

        Assert.Equal(8, db.Terrain.Count);
        Assert.True(db.IsWalkable(0));
        Assert.False(db.IsWalkable(1));
        Assert.False(db.IsWalkable(4));
        Assert.True(db.IsWalkable(3));
        Assert.True(db.IsFishable(2));
        Assert.False(db.IsBuildable(5));
        Assert.True(db.IsBuildable(0));
    }

    [Fact]
    public void UnknownKind_IsWalkableAndBuildableButNotFishable()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

        Assert.True(db.IsWalkable(999));
        Assert.True(db.IsBuildable(999));
        Assert.False(db.IsFishable(999));
    }

    [Fact]
    public void MissingTerrainFile_LoadsEmptyAndFallsBackToDefaults()
    {
        var src = RealSources();
        src.Remove(ContentLoader.TerrainFile);

        var db = ContentLoader.Load(src);

        Assert.Empty(db.Terrain);
        Assert.True(db.IsWalkable(1));
        Assert.True(db.IsBuildable(1));
        Assert.False(db.IsFishable(1));
    }

    [Fact]
    public void DuplicateKind_FailsValidation()
    {
        var ex = Fails(WithTerrain("""
            [
              {"id":"grass","kind":0,"name":"G","walkable":true,"fishable":false,"buildable":true},
              {"id":"meadow","kind":0,"name":"M","walkable":true,"fishable":false,"buildable":true}
            ]
            """));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.TerrainFile && i.Message.Contains("shared by several"));
    }

    [Fact]
    public void MissingKindZero_FailsValidation()
    {
        var ex = Fails(WithTerrain("""[{"id":"water","kind":1,"name":"W","walkable":false,"fishable":true,"buildable":false}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.TerrainFile && i.Message.Contains("default ground"));
    }

    [Fact]
    public void KindZeroNotWalkableOrBuildable_FailsValidation()
    {
        var ex = Fails(WithTerrain("""[{"id":"grass","kind":0,"name":"G","walkable":false,"fishable":false,"buildable":true}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.TerrainFile && i.Message.Contains("walkable and buildable"));
    }

    [Fact]
    public void InvalidId_FailsValidation()
    {
        var ex = Fails(WithTerrain("""[{"id":"Grass","kind":0,"name":"G","walkable":true,"fishable":false,"buildable":true}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.TerrainFile && i.Message.Contains("snake_case"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void KindOutOfRange_FailsValidation(int kind)
    {
        var ex = Fails(WithTerrain($$"""[{"id":"grass","kind":0,"name":"G","walkable":true,"fishable":false,"buildable":true},{"id":"odd","kind":{{kind}},"name":"O","walkable":true,"fishable":false,"buildable":true}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.TerrainFile && i.Path == "odd.kind");
    }
}
