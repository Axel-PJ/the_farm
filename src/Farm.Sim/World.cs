using Farm.Sim.Farming;
using System.Text.Json.Nodes;

namespace Farm.Sim;

/// <summary>A non-tile world object (worker, station, stockpile...). Kind-specific payload lives in <see cref="Data"/>.</summary>
public sealed class Entity(EntityId id, string kind, string? def, int x, int y)
{
    public EntityId Id { get; } = id;
    public string Kind { get; } = kind;
    public string? Def { get; } = def;
    public int X { get; set; } = x;
    public int Y { get; set; } = y;
    public JsonObject? Data { get; set; }
}

/// <summary>
/// One Ledger event (ADR-004 <c>LedgerLog</c>). <see cref="Subject"/>/<see cref="Amount"/> carry the structured payload used by the
/// Morning Town Ledger roll-up (item id, species or bill key); <see cref="Message"/> is the human-readable line.
/// </summary>
public sealed record LedgerEntry(long Tick, string Kind, string Message, string? Subject = null, double Amount = 0);

/// <summary>Ledger entry kinds the Morning Town Ledger understands.</summary>
public static class LedgerKinds
{
    public const string Produced = "produced";
    public const string FuelBurned = "fuel_burned";
    public const string Lure = "lure";
    public const string BillBlocked = "bill_blocked";
    public const string ItemLost = "item_lost";
    public const string Withered = "withered";
    /// <summary>A creature became eligible for its next stage (listed on the Morning Ledger's Season Turned card).</summary>
    public const string EvolutionReady = "evolution_ready";
    public const string Evolved = "evolved";
    /// <summary>One per season turn: the pre-rendered Morning Ledger Season Turned card (Message is the card text).</summary>
    public const string SeasonTurned = "season_turned";
    /// <summary>A landmark finished and its NPC settled in (Message is the Morning Ledger "NPC arrived" line).</summary>
    public const string NpcSettled = "npc_settled";
    /// <summary>One partial or final delivery to a favor, crediting the deliverer (Subject = favor id, Amount = units).</summary>
    public const string FavorDelivery = "favor_delivery";
    /// <summary>A favor was completed, crediting everyone who delivered to it (Subject = favor id).</summary>
    public const string FavorDone = "favor_done";
    /// <summary>A creature helped itself to its keepsake (Subject = item id, Amount = 1).</summary>
    public const string Keepsake = "keepsake";
    /// <summary>A creature returned from an overnight errand (Subject = item id, Amount = quantity).</summary>
    public const string Errand = "errand";
}

/// <summary>
/// Authoritative world state: sparse chunked tiles, entities, clock, treasury.
/// Mutated only by systems/commands (ADR-005 review gate).
/// </summary>
public sealed class World
{
    private readonly Dictionary<ChunkCoord, Chunk> _chunks = [];
    private readonly Dictionary<EntityId, Entity> _entities = [];

    public World(int daysPerSeason = WorldClock.DefaultDaysPerSeason) => Clock = new WorldClock(daysPerSeason);

    public WorldClock Clock { get; }

    /// <summary>Raised when a landmark is finished and its NPC settles in (tech flags are already flipped).</summary>
    public event Action<Construction.NpcSettled>? NpcSettled;
    internal void RaiseNpcSettled(Construction.NpcSettled e) => NpcSettled?.Invoke(e);
    /// <summary>Seed of the deterministic world generation and draws (ADR-008), persisted as <c>world_seed</c>.</summary>
    public ulong Seed { get; set; }
    public EntityIdAllocator Ids { get; } = new();
    public long Treasury { get; set; }
    public SortedSet<string> Tech { get; } = new(StringComparer.Ordinal);
    public Economy.ContractLog Contracts { get; } = new();
    /// <summary>Partial progress on favors (completions live in <see cref="Contracts"/>).</summary>
    public Economy.FavorLog Favors { get; } = new();
    /// <summary>Shared Spinning Seal sardine counter and claimed milestones (M3b, ADR-009).</summary>
    public Fishing.SealState Seal { get; } = new();
    /// <summary>Shared Museum donated item IDs and claimed rewards (M3b, ADR-009).</summary>
    public Museum.MuseumState Museum { get; } = new();
    /// <summary>Livestock species unlocked for purchase via non-violent repatriation (M3b, ADR-009).</summary>
    public SortedSet<string> UnlockedLivestock { get; } = new(StringComparer.Ordinal);
    /// <summary>Transient insect spawns in memory only; NEVER persisted in saves (M3b, ADR-009).</summary>
    public List<Museum.TransientInsect> TransientInsects { get; } = [];
    private ulong _nextTransientInsectId = 1;
    public ulong NextTransientInsectId() => _nextTransientInsectId++;
    public List<LedgerEntry> Ledger { get; } = [];
    /// <summary>Index of the first Ledger entry not yet reported in a Morning Town Ledger (advanced while players are online and on report).</summary>
    public int LedgerCursor { get; set; }

    // ---- tiles ----
    public static bool InBounds(int x, int y) => (uint)x < WorldConstants.WorldSizeTiles && (uint)y < WorldConstants.WorldSizeTiles;

    /// <summary>Reads a tile; unallocated chunks read as default without allocating.</summary>
    public Tile GetTile(int x, int y)
    {
        RequireInBounds(x, y);
        return _chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var c)
            ? c.Get(x % WorldConstants.ChunkSize, y % WorldConstants.ChunkSize)
            : default;
    }

    public void SetTile(int x, int y, Tile tile)
    {
        RequireInBounds(x, y);
        var coord = ChunkCoord.FromTile(x, y);
        if (!_chunks.TryGetValue(coord, out var chunk))
        {
            if (tile == default) return; // keep storage sparse
            chunk = _chunks[coord] = new Chunk();
        }
        chunk.Set(x % WorldConstants.ChunkSize, y % WorldConstants.ChunkSize, tile);
    }

    // ---- crops (per-tile, stored in chunks) ----
    public bool TryGetCrop(int x, int y, out CropState crop)
    {
        RequireInBounds(x, y);
        crop = default;
        return _chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var c)
            && c.TryGetCrop(x % WorldConstants.ChunkSize, y % WorldConstants.ChunkSize, out crop);
    }

    public void SetCrop(int x, int y, CropState crop)
    {
        RequireInBounds(x, y);
        var coord = ChunkCoord.FromTile(x, y);
        if (!_chunks.TryGetValue(coord, out var chunk)) chunk = _chunks[coord] = new Chunk();
        chunk.SetCrop(x % WorldConstants.ChunkSize, y % WorldConstants.ChunkSize, crop);
    }

    public bool RemoveCrop(int x, int y)
    {
        RequireInBounds(x, y);
        return _chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var c) && c.RemoveCrop(x % WorldConstants.ChunkSize, y % WorldConstants.ChunkSize);
    }

    /// <summary>All crops with world tile coordinates, in deterministic (chunk y, chunk x, tile index) order.</summary>
    public IEnumerable<(int X, int Y, CropState Crop)> AllCrops() =>
        _chunks.OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.X)
            .SelectMany(kv => kv.Value.Crops.Select(c => (kv.Key.X * WorldConstants.ChunkSize + c.Lx, kv.Key.Y * WorldConstants.ChunkSize + c.Ly, c.Crop)));

    public int ChunkCount => _chunks.Count;
    public bool TryGetChunk(ChunkCoord c, out Chunk chunk) => _chunks.TryGetValue(c, out chunk!);

    /// <summary>Non-empty chunks in deterministic (y, x) order.</summary>
    public IEnumerable<KeyValuePair<ChunkCoord, Chunk>> NonEmptyChunks() =>
        _chunks.Where(kv => !kv.Value.IsEmpty).OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.X);

    /// <summary>Installs a whole chunk (load path). Replaces any existing chunk at that coordinate.</summary>
    public void SetChunk(ChunkCoord coord, Chunk chunk)
    {
        if (!coord.InBounds) throw new ArgumentOutOfRangeException(nameof(coord), $"Chunk {coord} outside world.");
        _chunks[coord] = chunk;
    }

    // ---- entities ----
    public int EntityCount => _entities.Count;

    public Entity Spawn(string kind, string? def, int x, int y)
    {
        RequireInBounds(x, y);
        var e = new Entity(Ids.Allocate(), kind, def, x, y);
        _entities.Add(e.Id, e);
        return e;
    }

    /// <summary>Re-inserts an entity with a known id (load path). Caller restores <see cref="Ids"/>.</summary>
    public void AddRestored(Entity e)
    {
        if (!e.Id.IsValid) throw new ArgumentException("Invalid entity id.", nameof(e));
        if (!_entities.TryAdd(e.Id, e)) throw new InvalidOperationException($"Duplicate entity id {e.Id}.");
    }

    public bool TryGetEntity(EntityId id, out Entity e) => _entities.TryGetValue(id, out e!);
    public bool RemoveEntity(EntityId id) => _entities.Remove(id);
    public IEnumerable<Entity> Entities => _entities.Values.OrderBy(e => e.Id.Value);

    private static void RequireInBounds(int x, int y)
    {
        if (!InBounds(x, y)) throw new ArgumentOutOfRangeException(nameof(x), $"Tile ({x},{y}) outside {WorldConstants.WorldSizeTiles}x{WorldConstants.WorldSizeTiles} world.");
    }
}
