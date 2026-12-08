using Farm.Sim;

namespace Farm.Sim.Content;

public sealed record ContentIssue(string File, string Path, string Message)
{
    public override string ToString() => string.IsNullOrEmpty(Path) ? $"{File}: {Message}" : $"{File} [{Path}]: {Message}";
}

public sealed class ContentValidationException(IReadOnlyList<ContentIssue> issues)
    : Exception("Content validation failed:" + Environment.NewLine + string.Join(Environment.NewLine, issues.Select(i => " - " + i)))
{
    public IReadOnlyList<ContentIssue> Issues { get; } = issues;
}

/// <summary>Validated, immutable-by-convention content set plus its deterministic hash (sent in the handshake, ADR-002).</summary>
public sealed class ContentDatabase
{
    /// <summary>Item a withered crop leaves behind (M2 calendar rule); required whenever any crop has a season window.</summary>
    public const string CompostItem = "compost";

    public required IReadOnlyDictionary<string, ItemDef> Items { get; init; }
    public required IReadOnlyDictionary<string, CropDef> Crops { get; init; }
    public required IReadOnlyDictionary<string, WorkstationDef> Workstations { get; init; }
    public required IReadOnlyDictionary<string, RecipeDef> Recipes { get; init; }
    public required IReadOnlyDictionary<string, SpeciesDef> Species { get; init; }
    public required IReadOnlyDictionary<string, HabitatDef> Habitats { get; init; }
    public required IReadOnlyDictionary<string, LureRuleDef> LureRules { get; init; }
    public required IReadOnlyDictionary<string, ContractDef> Contracts { get; init; }
    /// <summary>Personal tools and their tiers (M2 Step 4). Empty when <c>tools.json</c> is absent.</summary>
    public IReadOnlyDictionary<string, ToolDef> Tools { get; init; } = new Dictionary<string, ToolDef>();
    public IReadOnlyDictionary<string, ResourceNodeDef> ResourceNodes { get; init; } = new Dictionary<string, ResourceNodeDef>();
    public IReadOnlyDictionary<string, BuildingDef> Buildings { get; init; } = new Dictionary<string, BuildingDef>();
    public IReadOnlyDictionary<string, NpcDef> Npcs { get; init; } = new Dictionary<string, NpcDef>();
    /// <summary>Golem parts (<c>parts.json</c>). Empty when the file is absent.</summary>
    public IReadOnlyDictionary<string, PartDef> Parts { get; init; } = new Dictionary<string, PartDef>();
    /// <summary>Terrain types (<c>terrain.json</c>, M3a), keyed by id. Empty when the file is absent.</summary>
    public IReadOnlyDictionary<string, TerrainDef> Terrain { get; init; } = new Dictionary<string, TerrainDef>();
    /// <summary>Cave light sources (<c>lights.json</c>, M3a), keyed by id. Empty when the file is absent.</summary>
    public IReadOnlyDictionary<string, LightDef> Lights { get; init; } = new Dictionary<string, LightDef>();
    /// <summary>Overnight errand loot entries (<c>errand_loot.json</c>, M3a). Empty when the file is absent.</summary>
    public IReadOnlyList<ErrandLootDef> ErrandLoot { get; init; } = [];
    /// <summary>Player-only mastery definitions (<c>masteries.json</c>, M3a), keyed by id. Empty when the file is absent.</summary>
    public IReadOnlyDictionary<string, MasteryDef> Masteries { get; init; } = new Dictionary<string, MasteryDef>();
    /// <summary>Placeable farm objects (<c>farm_objects.json</c>), keyed by id. Empty when the file is absent.</summary>
    public IReadOnlyDictionary<string, FarmObjectDef> FarmObjects { get; init; } = new Dictionary<string, FarmObjectDef>();
    /// <summary>Fishable species (<c>fish.json</c>, M3b), keyed by id.</summary>
    public IReadOnlyDictionary<string, FishDef> Fish { get; init; } = new Dictionary<string, FishDef>();
    /// <summary>Museum wings and transient insect spawns (<c>museum.json</c>, M3b).</summary>
    public MuseumDef Museum { get; init; } = new();
    /// <summary>Farm livestock species (<c>livestock.json</c>, M3b), keyed by id.</summary>
    public IReadOnlyDictionary<string, LivestockSpeciesDef> Livestock { get; init; } = new Dictionary<string, LivestockSpeciesDef>();
    /// <summary>Rideable mounts (<c>mounts.json</c>, M3b), keyed by id.</summary>
    public IReadOnlyDictionary<string, MountDef> Mounts { get; init; } = new Dictionary<string, MountDef>();
    public required MerchantDef Merchant { get; init; }
    public required ConfigDef Config { get; init; }
    /// <summary>Lowercase hex SHA-256 over canonicalised content files.</summary>
    public required string Hash { get; init; }
    /// <summary>Non-fatal findings (unknown fields in non-strict mode).</summary>
    public required IReadOnlyList<ContentIssue> Warnings { get; init; }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Species, string Stage), SpeciesDef> _effective = new();

    /// <summary>The species as it behaves at <paramref name="stageId"/> (stage capabilities and stats merged in); cached.</summary>
    public SpeciesDef EffectiveSpecies(string speciesId, string stageId) =>
        _effective.GetOrAdd((speciesId, stageId), k => SpeciesEvolution.Effective(Species[k.Species], k.Stage));

    /// <summary><see cref="Terrain"/> indexed by <c>Tile.Kind</c>, built once on first use (no LINQ on the pathfinding path).</summary>
    private readonly Lazy<TerrainDef?[]> _terrainByKind;

    public ContentDatabase() => _terrainByKind = new(() => IndexTerrain(Terrain));

    /// <summary>Walkable unless the kind is a known non-walkable terrain. Unknown kinds (or no <c>terrain.json</c>) are walkable.</summary>
    public bool IsWalkable(ushort kind) => TerrainAt(kind) is not { } t || t.Walkable;

    /// <summary>Fishable only when the kind is a known terrain marked fishable. Unknown kinds are not fishable.</summary>
    public bool IsFishable(ushort kind) => TerrainAt(kind) is { } t && t.Fishable;

    /// <summary>Buildable unless the kind is a known non-buildable terrain. Unknown kinds (or no <c>terrain.json</c>) are buildable.</summary>
    public bool IsBuildable(ushort kind) => TerrainAt(kind) is not { } t || t.Buildable;

    /// <summary>True when every tile of the w×h footprint anchored at (x, y) is buildable terrain. Callers check bounds first.</summary>
    public bool CanBuildOn(World world, int x, int y, int w, int h)
    {
        for (var ty = y; ty < y + h; ty++)
            for (var tx = x; tx < x + w; tx++)
                if (!IsBuildable(world.GetTile(tx, ty).Kind)) return false;
        return true;
    }

    private TerrainDef? TerrainAt(ushort kind)
    {
        var table = _terrainByKind.Value;
        return kind < table.Length ? table[kind] : null;
    }

    private static TerrainDef?[] IndexTerrain(IReadOnlyDictionary<string, TerrainDef> terrain)
    {
        var kinds = terrain.Values.Where(t => t.Kind is >= 0 and <= ushort.MaxValue).ToList();
        if (kinds.Count == 0) return [];
        var table = new TerrainDef?[kinds.Max(t => t.Kind) + 1];
        foreach (var t in kinds) table[t.Kind] ??= t;
        return table;
    }
}
