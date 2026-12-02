using Farm.Sim;

namespace Farm.Sim.Tests;

public class WorldTests
{
    [Fact]
    public void UnwrittenWorld_IsSparse_AndReadsDefault()
    {
        var w = new World();
        Assert.Equal(default, w.GetTile(255, 255));
        Assert.Equal(0, w.ChunkCount);
    }

    [Fact]
    public void SetTile_AllocatesOnlyTouchedChunk_WithIndoorFlag()
    {
        var w = new World();
        w.SetTile(17, 33, new Tile(5, 0).WithIndoor(true));
        Assert.Equal(1, w.ChunkCount);
        Assert.True(w.TryGetChunk(new ChunkCoord(1, 2), out _));
        var t = w.GetTile(17, 33);
        Assert.Equal(5, t.Kind);
        Assert.True(t.Indoor);
        Assert.False(w.GetTile(16, 33).Indoor);
    }

    [Fact]
    public void SettingDefaultInMissingChunk_DoesNotAllocate()
    {
        var w = new World();
        w.SetTile(3, 3, default);
        Assert.Equal(0, w.ChunkCount);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(256, 0)]
    [InlineData(0, 256)]
    public void OutOfBounds_Throws(int x, int y)
    {
        var w = new World();
        Assert.Throws<ArgumentOutOfRangeException>(() => w.GetTile(x, y));
        Assert.Throws<ArgumentOutOfRangeException>(() => w.SetTile(x, y, new Tile(1, 0)));
    }

    [Fact]
    public void CornerTiles_MapToCorrectChunks()
    {
        var w = new World();
        w.SetTile(0, 0, new Tile(1, 0));
        w.SetTile(255, 255, new Tile(2, 0));
        Assert.Equal(1, w.GetTile(0, 0).Kind);
        Assert.Equal(2, w.GetTile(255, 255).Kind);
        Assert.True(w.TryGetChunk(new ChunkCoord(15, 15), out _));
        Assert.Equal(2, w.ChunkCount);
    }

    [Fact]
    public void NonEmptyChunks_SkipsClearedChunks_InStableOrder()
    {
        var w = new World();
        w.SetTile(100, 0, new Tile(1, 0));
        w.SetTile(0, 0, new Tile(1, 0));
        w.SetTile(0, 20, new Tile(1, 0));
        w.SetTile(100, 0, default); // chunk now empty
        Assert.Equal([new ChunkCoord(0, 0), new ChunkCoord(0, 1)], w.NonEmptyChunks().Select(kv => kv.Key).ToArray());
    }

    [Fact]
    public void EntityIds_AreUniqueMonotonic_AndNeverReused()
    {
        var w = new World();
        var a = w.Spawn("worker", "treant", 1, 1);
        var b = w.Spawn("worker", "treant", 2, 2);
        Assert.True(a.Id.IsValid);
        Assert.True(b.Id.Value > a.Id.Value);
        w.RemoveEntity(b.Id);
        var c = w.Spawn("station", "mill", 3, 3);
        Assert.True(c.Id.Value > b.Id.Value);
        Assert.False(w.TryGetEntity(b.Id, out _));
        Assert.Equal(2, w.EntityCount);
    }

    [Fact]
    public void Ids_RestoreRejectsZero() => Assert.Throws<ArgumentOutOfRangeException>(() => new World().Ids.Restore(0));
}
