namespace Farm.Sim.Content;

/// <summary>One fishable species (<c>content/fish.json</c>, ADR-009). <see cref="Id"/> must exist in <c>items.json</c>.</summary>
public sealed class FishDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Aquatic zones where this fish can bite: <c>pond</c>, <c>river</c>, <c>waterfall</c>, <c>port</c>.</summary>
    public List<string> Zones { get; set; } = [];
    /// <summary>Seasons in which this fish bites (empty = all seasons).</summary>
    public List<string> Seasons { get; set; } = [];
    /// <summary>Time bands: <c>day</c>, <c>night</c>, <c>any</c> (empty = any).</summary>
    public List<string> Bands { get; set; } = [];
    /// <summary>Gauge difficulty in 1..100.</summary>
    public int Difficulty { get; set; } = 30;
    /// <summary>Relative selection weight (&gt;= 1).</summary>
    public int Weight { get; set; } = 10;
    /// <summary>True when this fish counts as a sardine for the Spinning Seal.</summary>
    public bool IsSardine { get; set; }
    /// <summary>Optional bait item id that boosts or is required for this fish.</summary>
    public string? PreferredBait { get; set; }
}

/// <summary>One milestone reward on a Museum wing (10, 25, 50, 75, 100 %).</summary>
public sealed class MuseumMilestoneDef : ContentObject
{
    public int Percent { get; set; }
    public List<ItemStackDef> RewardItems { get; set; } = [];
    public List<string> Unlocks { get; set; } = [];
    public string? TrophyId { get; set; }
}

/// <summary>One visitable wing of the Museum (<c>fossils</c>, <c>insects</c>, <c>fish</c>, <c>relics_botanical</c>).</summary>
public sealed class MuseumWingDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = [];
    public List<MuseumMilestoneDef> Milestones { get; set; } = [];
}

/// <summary>One catchable insect species (transient world spawn, never saved; ADR-009).</summary>
public sealed class InsectDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Regions where this insect spawns: <c>village</c>, <c>forest</c>, <c>mountains</c>, <c>port</c>.</summary>
    public List<string> Regions { get; set; } = [];
    public List<string> Seasons { get; set; } = [];
    public List<string> Bands { get; set; } = [];
    public int Weight { get; set; } = 10;
}

/// <summary>Root object of <c>content/museum.json</c> (ADR-009).</summary>
public sealed class MuseumDef : ContentObject
{
    public List<MuseumWingDef> Wings { get; set; } = [];
    public List<InsectDef> Insects { get; set; } = [];
}

/// <summary>One farm livestock species (<c>content/livestock.json</c>, ADR-009).</summary>
public sealed class LivestockSpeciesDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Required housing type: <c>coop</c> or <c>barn</c>.</summary>
    public string Housing { get; set; } = "";
    /// <summary>Island regions where wild individuals spawn: <c>forest</c>, <c>mountains</c>, <c>wildlands</c>.</summary>
    public List<string> WildRegions { get; set; } = [];
    /// <summary>Repatriation method: <c>leash</c> or <c>cage</c>.</summary>
    public string TameMethod { get; set; } = "";
    /// <summary>Item id used as non-violent bait during repatriation.</summary>
    public string TameBait { get; set; } = "";
    /// <summary>Item id representing a caged animal (required when <see cref="TameMethod"/> is <c>cage</c>).</summary>
    public string? CagedItem { get; set; }
    /// <summary>Feed item consumed from troughs/silos/hand.</summary>
    public string FeedItem { get; set; } = "";
    /// <summary>Ticks one feed unit keeps the animal fed.</summary>
    public int FeedDurationTicks { get; set; } = 24000;
    /// <summary>Item produced periodically while fed.</summary>
    public string ProduceItem { get; set; } = "";
    /// <summary>Ticks between each produced unit while fed.</summary>
    public int ProduceIntervalTicks { get; set; } = 12000;
    /// <summary>Hard cap on uncollected produce per animal (ADR-009).</summary>
    public int MaxStoredProduce { get; set; } = 3;
    /// <summary>Merchant price once the species is unlocked via repatriation.</summary>
    public long BuyPrice { get; set; } = 150;
    /// <summary>Minimum ticks between births for one parent.</summary>
    public int BreedCooldownTicks { get; set; } = 48000;
    /// <summary>Extra produce units yielded by a rare wild variant.</summary>
    public int RareProduceBonus { get; set; } = 1;
}

/// <summary>One rideable mount (<c>content/mounts.json</c>, ADR-009). Player state, never a simulated entity.</summary>
public sealed class MountDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Base movement speed multiplier while mounted (1.6..2.0 per M3b spec).</summary>
    public double SpeedMultiplier { get; set; } = 1.6;
    /// <summary>Optional additive speed multiplier bonus on trails/docks/bridges.</summary>
    public double TrailBonus { get; set; }
    /// <summary>Optional additive speed multiplier bonus off-road.</summary>
    public double OffroadBonus { get; set; }
    /// <summary>Cave light radius in tiles emitted around the mounted player (0 = none; &gt; 0 for Lantern-Beetle).</summary>
    public int CaveLightRadius { get; set; }
    /// <summary>Optional mastery id required to unlock/buy this mount.</summary>
    public string? UnlockMastery { get; set; }
    /// <summary>Minimum level in <see cref="UnlockMastery"/> (0 = none).</summary>
    public int UnlockLevel { get; set; }
    /// <summary>Optional tech flag required to unlock/buy this mount.</summary>
    public string? UnlockTech { get; set; }
    /// <summary>Gold price to acquire this mount.</summary>
    public long BuyPrice { get; set; } = 300;
}
