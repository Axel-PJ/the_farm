using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Content;
using Godot;

namespace Farm.Client;

/// <summary>
/// Renders the replicated chunks through two <see cref="TileMapLayer"/>s (ground + crops). A chunk is re-blitted only
/// when its replicated object or version changed; unloaded chunks are erased.
/// </summary>
public partial class WorldView : Node2D
{
    private readonly TileMapLayer _ground = new();
    private readonly TileMapLayer _crops = new() { ZIndex = 1 };
    private readonly Dictionary<ChunkCoord, (ReplicatedChunk Ref, uint Version)> _drawn = [];
    private Dictionary<string, int> _cropIndex = [];

    /// <summary>The season whose ground palette is showing.</summary>
    public Season CurrentSeason { get; private set; } = Season.Spring;

    public void Init(ContentDatabase db)
    {
        _ground.TileSet = Atlas.BuildGround(CurrentSeason);
        _crops.TileSet = Atlas.BuildCrops(db.Crops.Count);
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
        foreach (var gone in _drawn.Keys.Where(k => !client.Chunks.ContainsKey(k)).ToList())
        {
            Erase(gone);
            _drawn.Remove(gone);
        }
        foreach (var (coord, chunk) in client.Chunks)
        {
            if (_drawn.TryGetValue(coord, out var d) && ReferenceEquals(d.Ref, chunk) && d.Version == chunk.Version) continue;
            Blit(coord, chunk);
            _drawn[coord] = (chunk, chunk.Version);
        }
    }

    private void Blit(ChunkCoord coord, ReplicatedChunk chunk)
    {
        var baseX = coord.X * WorldConstants.ChunkSize; var baseY = coord.Y * WorldConstants.ChunkSize;
        for (var i = 0; i < ReplicatedChunk.TileCount; i++)
        {
            var lx = i % WorldConstants.ChunkSize; var ly = i / WorldConstants.ChunkSize;
            var wx = baseX + lx; var wy = baseY + ly;
            var t = chunk.Cells[i];
            var variant = (wx + wy) & 1;
            var col = t.Tilled ? 2 : t.Indoor ? 4 : 0;
            _ground.SetCell(new Vector2I(wx, wy), 0, new Vector2I(col + variant, 0));
            if (chunk.Crops.TryGetValue(i, out var crop) && _cropIndex.TryGetValue(crop.CropId, out var ci))
            {
                var row = crop.Ripe ? 2 : crop.Dry ? 1 : 0;
                _crops.SetCell(new Vector2I(wx, wy), 0, new Vector2I(ci * Atlas.CropStages + Math.Clamp((int)crop.Stage, 0, Atlas.CropStages - 1), row));
            }
            else _crops.EraseCell(new Vector2I(wx, wy));
        }
    }

    private void Erase(ChunkCoord coord)
    {
        var baseX = coord.X * WorldConstants.ChunkSize; var baseY = coord.Y * WorldConstants.ChunkSize;
        for (var ly = 0; ly < WorldConstants.ChunkSize; ly++)
            for (var lx = 0; lx < WorldConstants.ChunkSize; lx++)
            {
                _ground.EraseCell(new Vector2I(baseX + lx, baseY + ly));
                _crops.EraseCell(new Vector2I(baseX + lx, baseY + ly));
            }
    }
}
