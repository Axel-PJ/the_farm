using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;

namespace Farm.Protocol;

/// <summary>
/// The replicated view of a chunk (tiles + display-level crop state). The server keeps one per client per chunk in
/// interest as the "last sent" baseline and diffs against the world; the client applies full/delta messages to it.
/// Crop growth counters are deliberately not replicated (they change every tick); only stage/dry/ripe are.
/// </summary>
public sealed class ReplicatedChunk
{
    public const int TileCount = WorldConstants.ChunkTiles;

    public Tile[] Cells { get; } = new Tile[TileCount];
    public SortedDictionary<int, CropEntry> Crops { get; } = [];
    /// <summary>Last applied version (client) / last sent version (server baseline).</summary>
    public uint Version { get; set; }
    /// <summary>Server only: <see cref="Chunk.Revision"/> this baseline was built from (0 = chunk absent).</summary>
    public long SourceRevision { get; set; }

    public static ReplicatedChunk From(Chunk? chunk, ContentDatabase db)
    {
        var r = new ReplicatedChunk();
        if (chunk is null) return r;
        r.SourceRevision = chunk.Revision;
        for (var ly = 0; ly < WorldConstants.ChunkSize; ly++)
            for (var lx = 0; lx < WorldConstants.ChunkSize; lx++)
                r.Cells[ly * WorldConstants.ChunkSize + lx] = chunk.Get(lx, ly);
        foreach (var (lx, ly, crop) in chunk.Crops)
        {
            var index = ly * WorldConstants.ChunkSize + lx;
            var e = new CropEntry { Index = (ushort)index, CropId = crop.CropId, Dry = FarmingSystem.NeedsWater(crop) };
            if (db.Crops.TryGetValue(crop.CropId, out var def))
            {
                var fert = chunk.Get(lx, ly).Fertilized;
                e.Stage = (byte)Math.Clamp(FarmingSystem.Stage(def, crop, fert), 0, 255);
                e.Ripe = FarmingSystem.IsRipe(def, crop, fert);
            }
            r.Crops[index] = e;
        }
        return r;
    }

    public ChunkFull ToFull(ChunkCoord c, long tick)
    {
        var bytes = new byte[TileCount * 3];
        for (var i = 0; i < TileCount; i++)
        {
            bytes[i * 3] = (byte)(Cells[i].Kind & 0xFF);
            bytes[i * 3 + 1] = (byte)(Cells[i].Kind >> 8);
            bytes[i * 3 + 2] = Cells[i].Flags;
        }
        return new ChunkFull { ChunkX = c.X, ChunkY = c.Y, Version = Version, Tick = tick, Tiles = bytes, Crops = Crops.Values.Select(Copy).ToList() };
    }

    /// <summary>Builds from a received full snapshot; returns null if it is malformed.</summary>
    public static ReplicatedChunk? FromFull(ChunkFull m)
    {
        if (m.Tiles is null || m.Tiles.Length != TileCount * 3 || m.Crops is null) return null;
        var r = new ReplicatedChunk { Version = m.Version };
        for (var i = 0; i < TileCount; i++)
            r.Cells[i] = new Tile((ushort)(m.Tiles[i * 3] | (m.Tiles[i * 3 + 1] << 8)), m.Tiles[i * 3 + 2]);
        foreach (var c in m.Crops)
        {
            if (c is null || c.Index >= TileCount || string.IsNullOrEmpty(c.CropId)) return null;
            r.Crops[c.Index] = Copy(c);
        }
        return r;
    }

    /// <summary>Applies a delta in place. Returns false (state untouched) if any index is out of range.</summary>
    public bool TryApply(ChunkDelta d)
    {
        if (d.Tiles is null || d.Crops is null) return false;
        if (d.Tiles.Any(t => t is null || t.Index >= TileCount)) return false;
        if (d.Crops.Any(c => c is null || c.Index >= TileCount || (c.Crop is not null && (string.IsNullOrEmpty(c.Crop.CropId) || c.Crop.Index != c.Index)))) return false;
        foreach (var t in d.Tiles) Cells[t.Index] = new Tile(t.Kind, t.Flags);
        foreach (var c in d.Crops)
        {
            if (c.Crop is null) Crops.Remove(c.Index);
            else Crops[c.Index] = Copy(c.Crop);
        }
        Version = d.Version;
        return true;
    }

    /// <summary>Changes needed to turn this baseline into <paramref name="newer"/>; empty lists = identical.</summary>
    public (List<TileChange> Tiles, List<CropChange> Crops) Diff(ReplicatedChunk newer)
    {
        var tiles = new List<TileChange>();
        for (var i = 0; i < TileCount; i++)
            if (Cells[i] != newer.Cells[i]) tiles.Add(new TileChange { Index = (ushort)i, Kind = newer.Cells[i].Kind, Flags = newer.Cells[i].Flags });
        var crops = new List<CropChange>();
        foreach (var (i, c) in newer.Crops)
            if (!Crops.TryGetValue(i, out var old) || !Same(old, c)) crops.Add(new CropChange { Index = (ushort)i, Crop = Copy(c) });
        foreach (var i in Crops.Keys)
            if (!newer.Crops.ContainsKey(i)) crops.Add(new CropChange { Index = (ushort)i, Crop = null });
        return (tiles, crops);
    }

    /// <summary>True if tiles and crops match exactly (versions ignored).</summary>
    public bool ContentEquals(ReplicatedChunk other)
    {
        var (t, c) = Diff(other);
        return t.Count == 0 && c.Count == 0;
    }

    private static bool Same(CropEntry a, CropEntry b) => a.CropId == b.CropId && a.Stage == b.Stage && a.Dry == b.Dry && a.Ripe == b.Ripe;
    private static CropEntry Copy(CropEntry c) => new() { Index = c.Index, CropId = c.CropId, Stage = c.Stage, Dry = c.Dry, Ripe = c.Ripe };
}
