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
}
