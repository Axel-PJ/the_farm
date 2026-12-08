using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class BridgeTests
{
    private const int Side = WorldConstants.WorldSizeTiles;
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static World WorldWithRiver()
    {
        var w = new World();
        for (var y = 0; y < Side; y++)
            for (var x = 10; x <= 12; x++)
                w.SetTile(x, y, new Tile(TerrainKinds.River, 0));
        return w;
    }

    [Fact]
    public void PlaceBridge_SpansRiver_EnablesPathfindingWithoutRebuild_AndConsumesPlanks()
    {
        var w = WorldWithRiver();
        var pf = new Pathfinder();
        pf.Sync(w, Db);
        var rebuildsBefore = pf.CacheRebuilds;

        Assert.Null(pf.FindPath(8, 8, new GoalRect(14, 8, 1, 1)));

        var bag = new Inventory(10);
        bag.Add(Db, "plank", 6);

        for (var x = 10; x <= 12; x++)
        {
            var res = FarmObjects.Place(w, Db, bag, "bridge", x, 8);
            Assert.True(res.Ok);
            Assert.Null(res.Entity);
            Assert.Equal(TerrainKinds.Bridge, w.GetTile(x, 8).Kind);
        }

        Assert.Equal(0, bag.Count("plank"));

        var path = pf.FindPath(8, 8, new GoalRect(14, 8, 1, 1));
        Assert.NotNull(path);
        Assert.Contains(8 * Side + 10, path);
        Assert.Contains(8 * Side + 11, path);
        Assert.Contains(8 * Side + 12, path);
        Assert.Equal(rebuildsBefore, pf.CacheRebuilds);

        var fourth = FarmObjects.Place(w, Db, bag, "bridge", 10, 9);
        Assert.Equal(FarmObjectError.MissingMaterials, fourth.Error);
        Assert.Equal(TerrainKinds.River, w.GetTile(10, 9).Kind);
    }

    [Fact]
    public void PlayerMovementAndPredictor_BlockedByRiverBefore_CrossBridgeAfter()
    {
        var w = WorldWithRiver();
        bool Passable(int tx, int ty) => World.InBounds(tx, ty) && Db.IsWalkable(w.GetTile(tx, ty).Kind);

        var px = 8 * WorldConstants.SubTile + 8;
        var py = 8 * WorldConstants.SubTile + 8;
        for (var i = 0; i < 40; i++)
            (px, py) = PlayerMovement.Step(px, py, 4, 0, Passable);
        Assert.True(px < 10 * WorldConstants.SubTile);

        var predBefore = new MovementPredictor(20, passable: Passable);
        predBefore.Reset(8 * WorldConstants.SubTile + 8, 8 * WorldConstants.SubTile + 8);
        for (uint i = 1; i <= 40; i++)
            predBefore.Apply(i, 1, 0);
        Assert.True(predBefore.X < 10 * WorldConstants.SubTile);

        var bag = new Inventory(10);
        bag.Add(Db, "plank", 6);
        for (var x = 10; x <= 12; x++)
            Assert.True(FarmObjects.Place(w, Db, bag, "bridge", x, 8).Ok);

        for (var i = 0; i < 40; i++)
            (px, py) = PlayerMovement.Step(px, py, 4, 0, Passable);
        Assert.True(px > 13 * WorldConstants.SubTile);

        var predAfter = new MovementPredictor(20, passable: Passable);
        predAfter.Reset(8 * WorldConstants.SubTile + 8, 8 * WorldConstants.SubTile + 8);
        for (uint i = 1; i <= 60; i++)
            predAfter.Apply(i, 1, 0);
        Assert.True(predAfter.X > 13 * WorldConstants.SubTile);
    }

    [Theory]
    [InlineData(TerrainKinds.Grass)]
    [InlineData(TerrainKinds.Water)]
    [InlineData(TerrainKinds.Waterfall)]
    [InlineData(TerrainKinds.Bridge)]
    public void PlaceBridge_RefusedOnNonRiverTerrain(ushort kind)
    {
        var w = new World();
        w.SetTile(5, 5, new Tile(kind, 0));
        var bag = new Inventory(10);
        bag.Add(Db, "plank", 4);

        var res = FarmObjects.Place(w, Db, bag, "bridge", 5, 5);
        Assert.Equal(FarmObjectError.BadTerrain, res.Error);
        Assert.Equal(kind, w.GetTile(5, 5).Kind);
        Assert.Equal(4, bag.Count("plank"));
    }

    [Fact]
    public void BridgeTiles_PersistAcrossSaveAndLoad()
    {
        var dir = TestPaths.NewTempDir();
        try
        {
            var w = WorldWithRiver();
            var bag = new Inventory(10);
            bag.Add(Db, "plank", 6);
            for (var x = 10; x <= 12; x++)
                Assert.True(FarmObjects.Place(w, Db, bag, "bridge", x, 8).Ok);

            var store = new SaveStore(Path.Combine(dir, "save"));
            store.Save(w, Db.Hash);
            var loaded = store.Load().World;

            for (var x = 10; x <= 12; x++)
                Assert.Equal(TerrainKinds.Bridge, loaded.GetTile(x, 8).Kind);
            Assert.Equal(TerrainKinds.River, loaded.GetTile(10, 9).Kind);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
