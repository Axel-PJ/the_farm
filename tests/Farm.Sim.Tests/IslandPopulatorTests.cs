using Farm.Sim.Content;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>M3a §1: deterministic resource nodes of Île 1's regions (forest, quarry, mine).</summary>
public sealed class IslandPopulatorTests
{
    private const ulong Seed = 42;
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private static World Populated(ulong seed)
    {
        var world = new World();
        IslandGenerator.Generate(world, seed);
        IslandPopulator.Populate(world, Db, seed);
        return world;
    }

    private static bool InMine(Entity e, IslandLayout layout) =>
        e.X >= layout.MineX && e.X < layout.MineX + 48 && e.Y >= IslandGenerator.MineY && e.Y < IslandGenerator.MineY + 36;

    [Fact]
    public void Mine_Seed42_HasExactly48NodesOnCaveRock()
    {
        var world = Populated(Seed);
        var layout = IslandGenerator.Layout(Seed);
        var mine = ResourceNodes.All(world).Where(e => InMine(e, layout)).ToList();

        Assert.Equal(48, mine.Count);
        foreach (var e in mine)
        {
            var tile = world.GetTile(e.X, e.Y);
            Assert.Equal(TerrainKinds.Rock, tile.Kind);
            Assert.True(tile.Cave, $"node {e.Def} at ({e.X},{e.Y}) is not in a cave");
        }
    }

    [Fact]
    public void Nodes_Seed42_OnlyOnGrassOrRock_AndNotInVillageZone()
    {
        var world = Populated(Seed);

        foreach (var e in ResourceNodes.All(world))
        {
            var kind = world.GetTile(e.X, e.Y).Kind;
            Assert.True(kind is TerrainKinds.Grass or TerrainKinds.Rock, $"node {e.Def} at ({e.X},{e.Y}) on kind {kind}");
            Assert.False(e.X is >= 96 and <= 160 && e.Y is >= 96 and <= 160, $"node {e.Def} at ({e.X},{e.Y}) is in the village zone");
        }
    }

    [Fact]
    public void Populate_IsDeterministic_AndCountIsInExpectedRange()
    {
        static List<(string Def, int X, int Y)> Snapshot(World world) =>
            ResourceNodes.All(world).Select(e => (Def: e.Def!, e.X, e.Y)).OrderBy(t => t.X).ThenBy(t => t.Y).ThenBy(t => t.Def).ToList();

        var first = Snapshot(Populated(Seed));
        var second = Snapshot(Populated(Seed));

        Assert.Equal(first, second);
        Assert.InRange(first.Count, 100, 250);
    }

    [Fact]
    public void Populate_ReturnsNumberOfNodesCreated()
    {
        var world = new World();
        IslandGenerator.Generate(world, Seed);

        var created = IslandPopulator.Populate(world, Db, Seed);

        Assert.Equal(ResourceNodes.All(world).Count(), created);
    }
}
