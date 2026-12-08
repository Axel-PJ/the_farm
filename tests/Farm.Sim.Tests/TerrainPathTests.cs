using Farm.Sim;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

public class TerrainPathTests
{
    private const int Side = WorldConstants.WorldSizeTiles;

    private static Pathfinder Synced(World w)
    {
        var p = new Pathfinder();
        p.Sync(w, Town_.Db);
        return p;
    }

    private static void Column(World w, int x, ushort kind, int gapY = -1)
    {
        for (var y = 0; y < Side; y++)
            if (y != gapY) w.SetTile(x, y, new Tile(kind, 0));
    }

    [Fact]
    public void Path_GoesThroughTheGapInAWaterColumn()
    {
        var w = new World();
        Column(w, 10, TerrainKinds.Water, gapY: 5);
        var path = Synced(w).FindPath(8, 8, new GoalRect(12, 8, 1, 1))!;
        Assert.Contains(5 * Side + 10, path);
    }

    [Theory]
    [InlineData(TerrainKinds.Water)]
    [InlineData(TerrainKinds.River)]
    [InlineData(TerrainKinds.Wall)]
    [InlineData(TerrainKinds.Waterfall)]
    public void FullBlockingColumn_IsUnreachable(ushort kind)
    {
        var w = new World();
        Column(w, 10, kind);
        Assert.Null(Synced(w).FindPath(8, 8, new GoalRect(12, 8, 1, 1)));
    }

    [Fact]
    public void WorldWithoutTerrain_PathsAreUnchanged()
    {
        var goal = new GoalRect(40, 25, 2, 2);
        var withoutTerrainTest = new Pathfinder().FindPath(3, 7, goal); // never synced: bounds and footprints only
        Assert.Equal(withoutTerrainTest, Synced(new World()).FindPath(3, 7, goal));
    }

    [Fact]
    public void TerrainChanges_AreSeenWithoutARebuild()
    {
        var w = new World();
        var p = Synced(w);
        var rebuilds = p.CacheRebuilds;
        w.SetTile(10, 10, new Tile(TerrainKinds.Water, 0));
        Assert.False(p.Walkable(10, 10));
        w.SetTile(10, 10, new Tile(TerrainKinds.Dock, 0));
        Assert.True(p.Walkable(10, 10));
        p.Sync(w, Town_.Db);
        Assert.Equal(rebuilds, p.CacheRebuilds);
    }

    [Theory]
    [InlineData(10, 10)]   // sea along the western edge: first dry tile
    [InlineData(Side, 20)] // no walkable tile on the row: falls back to the habitat
    public void LuredCreature_NeverSpawnsInTheSea(int waterTiles, int expectedX)
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 3);
        t.Habitat("loam_patch", 20, 20);
        for (var x = 0; x < waterTiles; x++) t.World.SetTile(x, 20, new Tile(TerrainKinds.Water, 0));

        Assert.True(t.RunUntil(() => Workers.All(t.World).Any(), 3 * WorldClock.TicksPerHour) >= 0);
        var treant = Workers.All(t.World).Single();
        Assert.Equal((expectedX, 20), (treant.X, treant.Y));
    }
}
