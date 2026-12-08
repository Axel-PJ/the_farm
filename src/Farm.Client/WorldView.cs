using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Content;
using Godot;

namespace Farm.Client;

/// <summary>
/// Renders the replicated chunks through two <see cref="TileMapLayer"/>s (ground + crops). A chunk is re-blitted only
/// when its replicated object or version changed (or when one of its 4 cardinal neighbour chunks changed, so autotiling
/// borders across chunk edges stay accurate); unloaded chunks are erased.
/// </summary>
public partial class WorldView : Node2D
{
    private readonly TileMapLayer _ground = new() { TextureFilter = TextureFilterEnum.Nearest };
    private readonly TileMapLayer _crops = new() { ZIndex = 1, TextureFilter = TextureFilterEnum.Nearest };
    private readonly Dictionary<ChunkCoord, (ReplicatedChunk Ref, uint Version)> _drawn = [];
    private Dictionary<string, int> _cropIndex = [];

    /// <summary>The season whose ground palette is showing.</summary>
    public Season CurrentSeason { get; private set; } = Season.Spring;

    public void Init(ContentDatabase db, SpriteStore? sprites = null)
    {
        _ground.TileSet = Atlas.BuildGround(CurrentSeason);
        _crops.TileSet = Atlas.BuildCrops(db, sprites?.Atlas);
        _cropIndex = Atlas.CropIndex(db);
        AddChild(_ground);
        AddChild(_crops);
    }

    /// <summary>Swaps the ground palette. Painted cells stay: every season has the same atlas layout.</summary>
    public void SetSeason(Season season)
    {
        if (season == CurrentSeason) return;
        CurrentSeason = season;
        _ground.TileSet = Atlas.BuildGround(season);
    }

    public void Sync(GameClient client)
    {
        var dirty = new List<ChunkCoord>();

        foreach (var gone in _drawn.Keys.Where(k => !client.Chunks.ContainsKey(k)).ToList())
        {
            Erase(gone);
            _drawn.Remove(gone);
            dirty.Add(gone);
        }

        foreach (var (coord, chunk) in client.Chunks)
        {
            if (_drawn.TryGetValue(coord, out var d) && ReferenceEquals(d.Ref, chunk) && d.Version == chunk.Version) continue;
            dirty.Add(coord);
        }

        if (dirty.Count == 0) return;

        var toRepaint = new HashSet<ChunkCoord>();
        foreach (var coord in dirty)
        {
            if (client.Chunks.ContainsKey(coord)) toRepaint.Add(coord);
            AddLoadedNeighbour(client.Chunks, toRepaint, new ChunkCoord(coord.X, coord.Y - 1));
            AddLoadedNeighbour(client.Chunks, toRepaint, new ChunkCoord(coord.X + 1, coord.Y));
            AddLoadedNeighbour(client.Chunks, toRepaint, new ChunkCoord(coord.X, coord.Y + 1));
            AddLoadedNeighbour(client.Chunks, toRepaint, new ChunkCoord(coord.X - 1, coord.Y));
        }

        foreach (var coord in toRepaint)
        {
            var chunk = client.Chunks[coord];
            Blit(coord, chunk, client.Chunks);
            _drawn[coord] = (chunk, chunk.Version);
        }
    }

    private static void AddLoadedNeighbour(Dictionary<ChunkCoord, ReplicatedChunk> chunks, HashSet<ChunkCoord> set, ChunkCoord coord)
    {
        if (chunks.ContainsKey(coord)) set.Add(coord);
    }

    private void Blit(ChunkCoord coord, ReplicatedChunk chunk, Dictionary<ChunkCoord, ReplicatedChunk> chunks)
    {
        var baseX = coord.X * WorldConstants.ChunkSize;
        var baseY = coord.Y * WorldConstants.ChunkSize;
        for (var i = 0; i < ReplicatedChunk.TileCount; i++)
        {
            var lx = i % WorldConstants.ChunkSize;
            var ly = i / WorldConstants.ChunkSize;
            var wx = baseX + lx;
            var wy = baseY + ly;

            var tile = chunk.Cells[i];
            var hasCrop = chunk.Crops.TryGetValue(i, out var crop);
            var wet = hasCrop && !crop!.Dry;
            var visual = TerrainAutotile.Classify(tile, wet);
            var mask = TerrainAutotile.Mask(
                visual,
                VisualAt(chunks, wx, wy - 1),
                VisualAt(chunks, wx + 1, wy),
                VisualAt(chunks, wx, wy + 1),
                VisualAt(chunks, wx - 1, wy));
            var variant = (wx + wy) & 1;

            _ground.SetCell(new Vector2I(wx, wy), 0, Atlas.GroundCoords(visual, mask, variant));

            if (hasCrop && _cropIndex.TryGetValue(crop!.CropId, out var ci))
            {
                var row = crop.Ripe ? 2 : crop.Dry ? 1 : 0;
                _crops.SetCell(new Vector2I(wx, wy), 0, new Vector2I(ci * Atlas.CropStages + Math.Clamp((int)crop.Stage, 0, Atlas.CropStages - 1), row));
            }
            else _crops.EraseCell(new Vector2I(wx, wy));
        }
    }

    private static TerrainVisual? VisualAt(Dictionary<ChunkCoord, ReplicatedChunk> chunks, int wx, int wy)
    {
        if (wx < 0 || wy < 0) return null;
        var coord = ChunkCoord.FromTile(wx, wy);
        if (!chunks.TryGetValue(coord, out var chunk)) return null;
        var idx = (wy % WorldConstants.ChunkSize) * WorldConstants.ChunkSize + (wx % WorldConstants.ChunkSize);
        var wet = chunk.Crops.TryGetValue(idx, out var crop) && !crop.Dry;
        return TerrainAutotile.Classify(chunk.Cells[idx], wet);
    }

    private void Erase(ChunkCoord coord)
    {
        var baseX = coord.X * WorldConstants.ChunkSize;
        var baseY = coord.Y * WorldConstants.ChunkSize;
        for (var ly = 0; ly < WorldConstants.ChunkSize; ly++)
            for (var lx = 0; lx < WorldConstants.ChunkSize; lx++)
            {
                _ground.EraseCell(new Vector2I(baseX + lx, baseY + ly));
                _crops.EraseCell(new Vector2I(baseX + lx, baseY + ly));
            }
    }
}
