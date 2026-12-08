using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

public class IslandShortcutTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static World GenerateIsland(ulong seed)
    {
        var w = new World { Seed = seed };
        IslandGenerator.Generate(w, seed);
        return w;
    }

    [Fact]
    public void Seed42_HasExpectedPositions_ClosedInitially_AndOpensPreservingFlags()
    {
        var w = GenerateIsland(42);
        var list = IslandShortcuts.For(42);
        Assert.Equal(2, list.Count);
        Assert.Equal(IslandShortcuts.FallenLog, list[0].Id);
        Assert.Equal(IslandShortcuts.MineGallery, list[1].Id);

        Assert.Equal([(42, 170), (43, 170), (44, 170)], list[0].Tiles);
        Assert.Equal([(169, 37), (169, 38), (169, 39)], list[1].Tiles);

        Assert.False(IslandShortcuts.IsOpen(w, list[0]));
        Assert.False(IslandShortcuts.IsOpen(w, list[1]));

        Assert.Equal(ShortcutError.None, IslandShortcuts.Open(w, IslandShortcuts.FallenLog));
        Assert.True(IslandShortcuts.IsOpen(w, list[0]));
        Assert.Equal(ShortcutError.AlreadyOpen, IslandShortcuts.Open(w, IslandShortcuts.FallenLog));

        Assert.Equal(ShortcutError.None, IslandShortcuts.Open(w, IslandShortcuts.MineGallery));
        Assert.True(IslandShortcuts.IsOpen(w, list[1]));
        var galleryTile = w.GetTile(169, 38);
        Assert.Equal(TerrainKinds.Rock, galleryTile.Kind);
        Assert.True(galleryTile.Cave);
    }

    [Fact]
    public void Open_ReturnsExpectedErrors_WithoutModifyingWorld()
    {
        var island = GenerateIsland(42);
        Assert.Equal(ShortcutError.Unknown, IslandShortcuts.Open(island, "x"));

        var grass = new World { Seed = 42 };
        Assert.Equal(ShortcutError.NotFound, IslandShortcuts.Open(grass, IslandShortcuts.FallenLog));
        Assert.Equal(ShortcutError.NotFound, IslandShortcuts.Open(grass, IslandShortcuts.MineGallery));
        Assert.Equal(TerrainKinds.Grass, grass.GetTile(42, 170).Kind);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(42UL)]
    [InlineData(12345UL)]
    public void MultipleSeeds_ShortcutsStartClosed_OpenCleanly_AndBanksAreWalkable(ulong seed)
    {
        var w = GenerateIsland(seed);
        var layout = IslandGenerator.Layout(seed);
        var shortcuts = IslandShortcuts.For(seed);

        Assert.True(Db.IsWalkable(w.GetTile(layout.RiverX2 - 1, IslandShortcuts.FallenLogY).Kind));
        Assert.True(Db.IsWalkable(w.GetTile(layout.RiverX2 + 3, IslandShortcuts.FallenLogY).Kind));

        foreach (var s in shortcuts)
        {
            Assert.False(IslandShortcuts.IsOpen(w, s));
            Assert.Equal(ShortcutError.None, IslandShortcuts.Open(w, s.Id));
            Assert.True(IslandShortcuts.IsOpen(w, s));
        }
    }

    [Fact]
    public void OpeningFallenLog_ShortensPathAcrossRiverAtY170()
    {
        var w = GenerateIsland(42);
        var layout = IslandGenerator.Layout(42);
        var pf = new Pathfinder();
        pf.Sync(w, Db);

        var westX = layout.RiverX2 - 1;
        var eastX = layout.RiverX2 + 3;
        var y = IslandShortcuts.FallenLogY;

        var before = pf.FindPath(westX, y, new GoalRect(eastX, y, 1, 1));
        Assert.NotNull(before);

        Assert.Equal(ShortcutError.None, IslandShortcuts.Open(w, IslandShortcuts.FallenLog));

        var after = pf.FindPath(westX, y, new GoalRect(eastX, y, 1, 1));
        Assert.NotNull(after);
        Assert.True(after.Length < before.Length, $"Expected shorter path after opening FallenLog ({after.Length} < {before.Length}).");
    }
}
