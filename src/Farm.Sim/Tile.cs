using Farm.Sim.Farming;

namespace Farm.Sim;

/// <summary>One tile cell: a content-agnostic kind id plus flag bits (indoor, tilled, fertilized).</summary>
public readonly record struct Tile(ushort Kind, byte Flags)
{
    public const byte IndoorFlag = 1;
    public const byte TilledFlag = 2;
    /// <summary>Compost applied to this tilled tile for the current crop cycle (chunk format v3); cleared on harvest.</summary>
    public const byte FertilizedFlag = 4;
    /// <summary>Cave floor marker (chunk format v4); cave wins over the indoor bit.</summary>
    public const byte CaveFlag = 8;
    /// <summary>Every flag bit chunk format v4 defines.</summary>
    public const byte KnownFlags = IndoorFlag | TilledFlag | FertilizedFlag | CaveFlag;
    public bool Fertilized => (Flags & FertilizedFlag) != 0;
    public Tile WithFertilized(bool fertilized) => new(Kind, (byte)(fertilized ? Flags | FertilizedFlag : Flags & ~FertilizedFlag));
    public bool Indoor => (Flags & IndoorFlag) != 0;
    public bool Tilled => (Flags & TilledFlag) != 0;
    public Tile WithTilled(bool tilled) => new(Kind, (byte)(tilled ? Flags | TilledFlag : Flags & ~TilledFlag));
    public Tile WithIndoor(bool indoor) => new(Kind, (byte)(indoor ? Flags | IndoorFlag : Flags & ~IndoorFlag));
    public bool Cave => (Flags & CaveFlag) != 0;
    public Tile WithCave(bool cave) => new(Kind, (byte)(cave ? Flags | CaveFlag : Flags & ~CaveFlag));
    /// <summary>"cave", "indoor" ou "outdoor". Cave wins over indoor.</summary>
    public string Environment => Cave ? "cave" : Indoor ? "indoor" : "outdoor";
}

/// <summary>Terrain kinds used by the tile <c>Kind</c> field.</summary>
public static class TerrainKinds
{
    public const ushort Grass = 0, Water = 1, River = 2, Rock = 3, Wall = 4, Dock = 5, Waterfall = 6, Bridge = 7;
}

public static class WorldConstants
{
    public const int ChunkSize = 16;
    public const int ChunkTiles = ChunkSize * ChunkSize;
    public const int WorldSizeTiles = 256;
    /// <summary>Fixed-point sub-tile units per tile for entity positions (independent of art size).</summary>
    public const int SubTile = 16;
    public const int WorldSizeSubTiles = WorldSizeTiles * SubTile;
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
    private readonly SortedDictionary<int, CropState> _crops = [];
    private static long s_revisionSource;

    /// <summary>Process-unique revision, bumped on every tile/crop mutation. Lets replication skip unchanged chunks cheaply.</summary>
    public long Revision { get; private set; } = Interlocked.Increment(ref s_revisionSource);
    private void Touch() => Revision = Interlocked.Increment(ref s_revisionSource);

    public Tile Get(int lx, int ly) => _tiles[Index(lx, ly)];
    public void Set(int lx, int ly, Tile tile) { _tiles[Index(lx, ly)] = tile; Touch(); }

    /// <summary>The crop on a local tile, if any. Crops live in the chunk, not as entities (ADR-004).</summary>
    public bool TryGetCrop(int lx, int ly, out CropState crop) => _crops.TryGetValue(Index(lx, ly), out crop);
    public void SetCrop(int lx, int ly, CropState crop) { _crops[Index(lx, ly)] = crop; Touch(); }
    public bool RemoveCrop(int lx, int ly) { var removed = _crops.Remove(Index(lx, ly)); if (removed) Touch(); return removed; }
    public int CropCount => _crops.Count;

    /// <summary>Crops as (local x, local y, state) in deterministic index order.</summary>
    public IEnumerable<(int Lx, int Ly, CropState Crop)> Crops =>
        _crops.Select(kv => (kv.Key % WorldConstants.ChunkSize, kv.Key / WorldConstants.ChunkSize, kv.Value));

    /// <summary>True when every tile is default and there are no crops; empty chunks are not persisted.</summary>
    public bool IsEmpty
    {
        get
        {
            if (_crops.Count > 0) return false;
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
