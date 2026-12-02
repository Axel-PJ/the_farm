namespace Farm.Sim;

/// <summary>One tile cell: a content-agnostic kind id plus flag bits (M1: just the indoor flag).</summary>
public readonly record struct Tile(ushort Kind, byte Flags)
{
    public const byte IndoorFlag = 1;
    public bool Indoor => (Flags & IndoorFlag) != 0;
    public Tile WithIndoor(bool indoor) => new(Kind, (byte)(indoor ? Flags | IndoorFlag : Flags & ~IndoorFlag));
}

public static class WorldConstants
{
    public const int ChunkSize = 16;
    public const int ChunkTiles = ChunkSize * ChunkSize;
    public const int WorldSizeTiles = 256;
    public const int ChunksPerSide = WorldSizeTiles / ChunkSize;
}

public readonly record struct ChunkCoord(int X, int Y)
{
    public static ChunkCoord FromTile(int tx, int ty) => new(tx / WorldConstants.ChunkSize, ty / WorldConstants.ChunkSize);
    public bool InBounds => X >= 0 && Y >= 0 && X < WorldConstants.ChunksPerSide && Y < WorldConstants.ChunksPerSide;
    public override string ToString() => $"{X}_{Y}";
}

/// <summary>A 16x16 block of tiles.</summary>
public sealed class Chunk
{
    private readonly Tile[] _tiles = new Tile[WorldConstants.ChunkTiles];

    public Tile Get(int lx, int ly) => _tiles[Index(lx, ly)];
    public void Set(int lx, int ly, Tile tile) => _tiles[Index(lx, ly)] = tile;

    /// <summary>True when every tile is default; empty chunks are not persisted.</summary>
    public bool IsEmpty
    {
        get
        {
            foreach (var t in _tiles) if (t != default) return false;
            return true;
        }
    }

    private static int Index(int lx, int ly)
    {
        if ((uint)lx >= WorldConstants.ChunkSize || (uint)ly >= WorldConstants.ChunkSize)
            throw new ArgumentOutOfRangeException(nameof(lx), $"Local tile ({lx},{ly}) outside chunk.");
        return ly * WorldConstants.ChunkSize + lx;
    }
}
