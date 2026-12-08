using Farm.Sim;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>M3a (ADR-008 §2): the deterministic 256×256 generator of Île 1.</summary>
public sealed class IslandGeneratorTests
{
    private const ulong Seed = 42;
    private const int Size = WorldConstants.WorldSizeTiles;

    private static World Generated(ulong seed)
    {
        var world = new World();
        IslandGenerator.Generate(world, seed);
        return world;
    }

    [Fact]
    public void Layout_Seed42_MatchesSpecExample()
    {
        Assert.Equal(new IslandLayout(169, 16, 89, 76, 42, 44, 124, 8, 137, 111), IslandGenerator.Layout(Seed));
    }

    [Theory]
    [InlineData(100, 10, IslandRegion.Mountains)]
    [InlineData(100, 100, IslandRegion.Village)]
    [InlineData(10, 10, IslandRegion.Forest)]
    [InlineData(10, 200, IslandRegion.Port)]
    [InlineData(100, 200, IslandRegion.Port)] // Port wins over the other regions
    [InlineData(79, 10, IslandRegion.Forest)] // x < 80 comes before y < 80
    public void RegionAt_FollowsSpecOrder(int x, int y, IslandRegion expected)
    {
        Assert.Equal(expected, IslandGenerator.RegionAt(x, y));
    }

    [Theory]
    [InlineData(0, 0, TerrainKinds.Water)]
    [InlineData(128, 128, TerrainKinds.Grass)]
    [InlineData(89, 15, TerrainKinds.Waterfall)]
    [InlineData(89, 30, TerrainKinds.River)]
    [InlineData(42, 124, TerrainKinds.Rock)]
    [InlineData(26, 137, TerrainKinds.Water)]
    [InlineData(111, 251, TerrainKinds.Dock)]
    public void Kinds_Seed42_AtKnownPoints(int x, int y, ushort expected)
    {
        Assert.Equal(expected, Generated(Seed).GetTile(x, y).Kind);
    }

    [Fact]
    public void MineWall_Seed42_IsWallInCave()
    {
        var tile = Generated(Seed).GetTile(169, 20);
        Assert.Equal(TerrainKinds.Wall, tile.Kind);
        Assert.True(tile.Cave);
    }

    [Fact]
    public void MineEntrance_Seed42_IsRockInCave()
    {
        var tile = Generated(Seed).GetTile(185, 55);
        Assert.Equal(TerrainKinds.Rock, tile.Kind);
        Assert.True(tile.Cave);
    }

    [Fact]
    public void VillageZone_Seed42_IsAllDefault()
    {
        var world = Generated(Seed);
        for (var y = 96; y <= 160; y++)
        for (var x = 96; x <= 160; x++)
            Assert.Equal(default, world.GetTile(x, y));
    }

    [Fact]
    public void Generate_SameSeed_IsIdenticalTileByTile()
    {
        var a = Generated(Seed);
        var b = Generated(Seed);
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            Assert.Equal(a.GetTile(x, y), b.GetTile(x, y));
    }

    [Fact]
    public void Generate_DifferentSeeds_Differ()
    {
        var a = Generated(42);
        var b = Generated(43);
        var differs = false;
        for (var y = 0; y < Size && !differs; y++)
        for (var x = 0; x < Size && !differs; x++)
            differs = a.GetTile(x, y) != b.GetTile(x, y);
        Assert.True(differs);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(42UL)]
    [InlineData(12345UL)]
    public void Walkable_IsConnectedFromVillageCentre(ulong seed)
    {
        var world = Generated(seed);
        var walkable = new HashSet<ushort> { TerrainKinds.Grass, TerrainKinds.Rock, TerrainKinds.Dock };
        var seen = new bool[Size * Size];
        var queue = new Queue<(int X, int Y)>();
        seen[128 * Size + 128] = true;
        queue.Enqueue((128, 128));
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
            {
                if (!World.InBounds(nx, ny) || seen[ny * Size + nx]) continue;
                if (!walkable.Contains(world.GetTile(nx, ny).Kind)) continue;
                seen[ny * Size + nx] = true;
                queue.Enqueue((nx, ny));
            }
        }

        var unreached = new List<(int X, int Y)>();
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            if (walkable.Contains(world.GetTile(x, y).Kind) && !seen[y * Size + x]) unreached.Add((x, y));
        Assert.Empty(unreached);
    }
}
