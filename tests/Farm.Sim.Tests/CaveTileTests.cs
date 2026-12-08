using Farm.Sim;
using Farm.Sim.Save;

namespace Farm.Sim.Tests;

/// <summary>M3a (ADR-008): chunk format v4 — the Cave flag bit and the tile Environment.</summary>
public sealed class CaveTileTests
{
    [Fact]
    public void Environment_IsCaveIndoorOrOutdoor_CaveWins()
    {
        Assert.Equal("outdoor", new Tile(TerrainKinds.Grass, 0).Environment);
        Assert.Equal("indoor", new Tile(TerrainKinds.Grass, Tile.IndoorFlag).Environment);
        Assert.Equal("cave", new Tile(3, Tile.CaveFlag | Tile.IndoorFlag).Environment);
    }

    [Fact]
    public void WithCave_TogglesOnlyTheCaveBit_PreservingOtherBits()
    {
        var tilled = new Tile(TerrainKinds.Grass, Tile.TilledFlag | Tile.FertilizedFlag);
        var withCave = tilled.WithCave(true);
        Assert.True(withCave.Cave);
        Assert.True(withCave.Tilled);
        Assert.True(withCave.Fertilized);
        Assert.Equal(tilled.Flags | Tile.CaveFlag, withCave.Flags);
        Assert.Equal(tilled, withCave.WithCave(false));
    }

    [Fact]
    public void ChunkWithCaveTile_RoundTrips_AsFormat4()
    {
        var chunk = new Chunk();
        chunk.Set(0, 0, new Tile(TerrainKinds.Wall, Tile.CaveFlag));
        var bytes = ChunkCodec.Encode(new ChunkCoord(2, 3), chunk);
        Assert.Equal(4, bytes[4]);
        var (coord, back) = ChunkCodec.Decode(bytes);
        Assert.Equal(new ChunkCoord(2, 3), coord);
        Assert.Equal(new Tile(TerrainKinds.Wall, Tile.CaveFlag), back.Get(0, 0));
    }

    [Fact]
    public void Format3File_StillDecodes()
    {
        var chunk = new Chunk();
        chunk.Set(0, 0, new Tile(TerrainKinds.Wall, Tile.CaveFlag));
        var bytes = ChunkCodec.Encode(new ChunkCoord(0, 0), chunk);
        bytes[4] = ChunkCodec.FormatV3; // older tag, same layout
        var (_, back) = ChunkCodec.Decode(bytes);
        Assert.Equal(new Tile(TerrainKinds.Wall, Tile.CaveFlag), back.Get(0, 0));
    }
}
