using System.Text.Json;
using System.Text.Json.Serialization;

namespace Farm.Sim.Content;

/// <summary>Base for every content object; captures unknown JSON fields so the loader can flag them (ADR-003).</summary>
public abstract class ContentObject
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public sealed class ItemDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Stack { get; set; }
    public List<string> Tags { get; set; } = [];
    public int Value { get; set; }
}

public sealed class YieldDef : ContentObject
{
    public string Item { get; set; } = "";
    public int Min { get; set; }
    public int Max { get; set; }
}

public sealed class CropDef : ContentObject
{
    public string Id { get; set; } = "";
    public string? Seed { get; set; }
    public int GrowthDays { get; set; }
    public int Stages { get; set; }
    public string WaterNeed { get; set; } = "";
    /// <summary>Seasons the crop may grow outdoors (empty = all). Indoor tiles ignore windows.</summary>
    public List<string> Seasons { get; set; } = [];
    /// <summary><c>outdoor</c> / <c>indoor</c> tiles the crop may be planted on (empty = either).</summary>
    public List<string> Environments { get; set; } = [];
    public string GrowBand { get; set; } = "any";
    public string HarvestBand { get; set; } = "any";
    public YieldDef Yield { get; set; } = new();
}

public sealed class PowerDef : ContentObject
{
    public string Kind { get; set; } = "";
    public string? Item { get; set; }
    public double BurnPerHour { get; set; }
    public double Tank { get; set; }
}

public sealed class WorkstationDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int[] Size { get; set; } = [];
    public string WorkType { get; set; } = "";
    public int WorkerSlots { get; set; }
    public string Environment { get; set; } = "";
    /// <summary>Extra/alternative environments the station may stand in (M2, e.g. <c>["outdoor","indoor"]</c>). Empty = only <see cref="Environment"/>.</summary>
    public List<string> Environments { get; set; } = [];
    public PowerDef? Power { get; set; }
    public int InputBuffer { get; set; }
    public int OutputBuffer { get; set; }
    public List<string> Recipes { get; set; } = [];

    /// <summary>True when the station may stand on a tile of environment <paramref name="env"/> (<c>indoor</c>/<c>outdoor</c>).</summary>
    public bool AllowsEnvironment(string env) => Environments.Count > 0 ? Environments.Contains(env) || Environment == env : Environment == env;
}

public sealed class ItemStackDef : ContentObject
{
    public string Item { get; set; } = "";
    public int N { get; set; }
}

public sealed class RecipeDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Station { get; set; } = "";
    public string WorkType { get; set; } = "";
    public List<ItemStackDef> Inputs { get; set; } = [];
    public List<ItemStackDef> Outputs { get; set; } = [];
    public int WorkUnits { get; set; }
    /// <summary>Hand-crafted only (M2 treats / parts): bill creation and the worker job board reject it.</summary>
    public bool HandsOnOnly { get; set; }
}

public sealed class StatsDef : ContentObject
{
    public double WorkSpeed { get; set; }
    public double MoveSpeed { get; set; }
    public int Carry { get; set; }
}

public sealed class UpkeepDef : ContentObject
{
    public List<string> Food { get; set; } = [];
    public List<string> Habitat { get; set; } = [];
    public PowerDef? Power { get; set; }
}

/// <summary>Effects shared by evolution stages and Stage-3 branches (M2 Step 5). Stat mods are absolute overrides, applied in stage order.</summary>
public abstract class StageEffectsDef : ContentObject
{
    public string Id { get; set; } = "";
    /// <summary>Capabilities merged into the species' (an existing key is overwritten, e.g. <c>tend</c> 1.25 -> 1.5).</summary>
    public Dictionary<string, double> AddCapabilities { get; set; } = [];
    public List<string> AddEnvironments { get; set; } = [];
    /// <summary>Absolute stat overrides: any of <c>work_speed</c>, <c>move_speed</c>, <c>carry</c>.</summary>
    public Dictionary<string, double> StatMods { get; set; } = [];
    public string? Sprite { get; set; }
}

/// <summary>Branch condition: the environment the creature spent most ticks in during the eligibility season.</summary>
public sealed class BranchWhenDef : ContentObject
{
    public string Environment { get; set; } = "";
}

public sealed class BranchDef : StageEffectsDef
{
    public BranchWhenDef When { get; set; } = new();
}

/// <summary>
/// One growth stage. Stage 0 is the M1 starting stage (<c>min_age_days</c> 0). Evolution stages (M2) set <c>min_age_seasons</c>:
/// reaching them needs the age, fed/housed ratios of the season just lived, the <c>treat_item</c> and a player ritual at the Grove
/// Shrine. A stage with <c>branches</c> resolves into exactly one branch instead of carrying effects itself.
/// </summary>
public sealed class StageDef : StageEffectsDef
{
    public int MinAgeDays { get; set; }
    public List<string> Requires { get; set; } = [];
    public int? MinAgeSeasons { get; set; }
    public double FedRatio { get; set; } = 0.8;
    public double HabitatRatio { get; set; } = 0.8;
    public string? TreatItem { get; set; }
    public List<BranchDef> Branches { get; set; } = [];

    /// <summary>True for M2 evolution stages (as opposed to the legacy day-based starting stage).</summary>
    public bool IsEvolution => MinAgeSeasons is not null;
}

/// <summary>
/// A species' favourite item (M2.5 keepsakes). Exactly one of <see cref="Item"/> (an item id) or <see cref="Tag"/> (an item tag) is set.
/// Holding it grants one stat bonus.
/// </summary>
public sealed class KeepsakeDef : ContentObject
{
    /// <summary>Largest multiplier a keepsake may grant (content budget, +15% on one stat).</summary>
    public const double MaxStatMult = 1.15;

    public string? Item { get; set; }
    public string? Tag { get; set; }
    /// <summary>Multiplicateur, contrairement aux StatMods des stades et des pièces.</summary>
    public Dictionary<string, double> StatMods { get; set; } = [];
}

public sealed class SpeciesDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public Dictionary<string, double> Capabilities { get; set; } = [];
    public string Schedule { get; set; } = "";
    public List<string> Environments { get; set; } = [];
    public StatsDef Stats { get; set; } = new();
    public UpkeepDef Upkeep { get; set; } = new();
    public List<StageDef> Stages { get; set; } = [];
    /// <summary>Optional favourite item the creature helps itself to (M2.5). Null = no keepsake.</summary>
    public KeepsakeDef? Keepsake { get; set; }
}

public sealed class HabitatDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int[] Size { get; set; } = [];
    public string Environment { get; set; } = "";
    public string ForSchedule { get; set; } = "";
    public int Capacity { get; set; }
}

public sealed class LureRuleDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Species { get; set; } = "";
    public string RequiresHabitat { get; set; } = "";
    public List<ItemStackDef> RequiresStocked { get; set; } = [];
    public string TimeBand { get; set; } = "any";
}

public sealed class ContractDef : ContentObject
{
    public string Id { get; set; } = "";
    public List<ItemStackDef> Wants { get; set; } = [];
    public long RewardGold { get; set; }
    public int? ExpiresDay { get; set; }
    /// <summary>
    /// NPC id (<c>npcs.json</c>) when this contract is one of that NPC's favors (M2 spec §2). A favor never expires and is
    /// never in a merchant contract pool. Null = ordinary contract.
    /// </summary>
    public string? Giver { get; set; }
    /// <summary>Position of a favor in its giver's chain, 1..3. Only valid alongside <see cref="Giver"/>.</summary>
    public int? Order { get; set; }
    /// <summary>Extra item stacks paid on completion (on top of <see cref="RewardGold"/>).</summary>
    public List<ItemStackDef> RewardItems { get; set; } = [];
    /// <summary>Decor or blueprint id unlocked on completion (fixed Landmark dressing id).</summary>
    public string? RewardUnlock { get; set; }
    /// <summary>Key into the giver's <see cref="NpcDef.BackstoryKeys"/>, revealed on completion.</summary>
    public string? RewardBackstory { get; set; }
    /// <summary>Permanent price modifier granted on completion.</summary>
    public RewardModifierDef? RewardModifier { get; set; }
}

/// <summary>A permanent price modifier granted as a favor reward, e.g. <c>{ "kind": "price_mult", "scope": "seeds", "value": 0.9 }</c>.</summary>
public sealed class RewardModifierDef : ContentObject
{
    public string Kind { get; set; } = "";
    /// <summary>What the multiplier applies to: <c>seeds</c> or <c>tool_upgrades</c>.</summary>
    public string Scope { get; set; } = "";
    public double Value { get; set; }
}

/// <summary>
/// A character NPC (<c>npcs.json</c>, M2 spec §4). The NPC settles in at its <see cref="Landmark"/> when that landmark is built
/// and offers its favor chain as contracts whose <c>giver</c> is this id.
/// </summary>
public sealed class NpcDef : ContentObject
{
    public string Id { get; set; } = "";
    /// <summary>Landmark building id (<c>buildings.json</c>) the NPC moves into. Empty when native to a world region (e.g. Port).</summary>
    public string Landmark { get; set; } = "";
    /// <summary>Optional native world region (e.g. <c>port</c>) when the NPC is present without a landmark ruin (M3b).</summary>
    public string? Region { get; set; }
    /// <summary>2–3 arrival vignette lines.</summary>
    public List<string> IntroLines { get; set; } = [];
    /// <summary>Backstory line keys that favor rewards may reveal.</summary>
    public List<string> BackstoryKeys { get; set; } = [];
}

/// <summary>A merchant entry sells exactly one of: an item, a species (spawns a worker), or a tech unlock.</summary>
public sealed class MerchantSellDef : ContentObject
{
    public string? Item { get; set; }
    public string? Species { get; set; }
    public string? Tech { get; set; }
    public long Price { get; set; }
    /// <summary>Tech that must be unlocked before this entry is sold; null = always sold.</summary>
    public string? RequiresTech { get; set; }
}

/// <summary>Seasonal price multiplier applied to items carrying <see cref="Tag"/>.</summary>
public sealed class SeasonPriceModDef : ContentObject
{
    /// <summary>Item tag the mod applies to.</summary>
    public string Tag { get; set; } = "";
    /// <summary>Price multiplier, must be &gt; 0.</summary>
    public double Mult { get; set; } = 1.0;
    /// <summary>Lowercase season names; empty = every season.</summary>
    public List<string> Seasons { get; set; } = [];
    /// <summary>true: only applies if some crop with Yield.Item == item is in season now.</summary>
    public bool CropInSeason { get; set; }
}

public sealed class MerchantDef : ContentObject
{
    public List<MerchantSellDef> Sells { get; set; } = [];
    /// <summary>Merchant visits the farm every N days.</summary>
    public int VisitEveryDays { get; set; } = 3;
    /// <summary>[startHour inclusive, endHour exclusive], within 0..24.</summary>
    public List<int> VisitHours { get; set; } = [6, 20];
    public List<SeasonPriceModDef> SeasonPriceMods { get; set; } = [];
    /// <summary>Key = lowercase season, value = contract ids.</summary>
    public Dictionary<string, List<string>> ContractPools { get; set; } = [];
}

/// <summary>World-level tunables from <c>config.json</c>.</summary>
public sealed class ConfigDef : ContentObject
{
    public int DaysPerSeason { get; set; } = WorldClock.DefaultDaysPerSeason;
    /// <summary>Days a mature out-of-season outdoor crop stays harvestable after the season turn before it withers to compost.</summary>
    public int SeasonGraceDays { get; set; } = 1;
    /// <summary>Season names in calendar order. The clock's order is fixed (spring, summer, autumn, winter); the validator enforces it.</summary>
    public List<string> SeasonOrder { get; set; } = ["spring", "summer", "autumn", "winter"];
    /// <summary>Organic food need lost per in-game hour (0.06 ≈ 2 meals/day from a 0.3 threshold).</summary>
    public double FoodDecayPerHour { get; set; } = 0.06;
    /// <summary>Organic workers eat between jobs when <c>need.food</c> drops below this.</summary>
    public double EatThreshold { get; set; } = 0.3;
    /// <summary>Golems self-refuel between jobs when the tank fraction drops below this.</summary>
    public double RefuelThreshold { get; set; } = 0.25;
    /// <summary>Speed multiplier for a napping (hungry, nothing to eat) organic worker.</summary>
    public double NappingSpeedMult { get; set; } = 0.5;
    /// <summary>In-game hours a habitat + lure items must stay valid before the creature arrives.</summary>
    public int LureDwellHours { get; set; } = 1;
    /// <summary>A* requests the logistics engine may start per tick.</summary>
    public int PathRequestsPerTick { get; set; } = 16;
}

/// <summary>A structure a finished building leaves behind, positioned relative to the building's anchor.</summary>
public sealed class BuildingSpawnDef : ContentObject
{
    /// <summary><c>stockpile</c> (storage zone) or <c>bed</c>.</summary>
    public string Kind { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; } = 1;
    public int H { get; set; } = 1;
}

/// <summary>
/// An M2 building or town landmark (<c>buildings.json</c>). Built via a construction site: <see cref="Materials"/> are hauled in,
/// then <see cref="BuildWorkUnits"/> of work are applied. <c>kind: landmark</c> sites are pre-placed ruins that charge
/// <see cref="CharterFee"/> from the treasury when started and settle <see cref="Npc"/> on completion.
/// </summary>
public sealed class BuildingDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary><c>building</c> (player-placed blueprint) or <c>landmark</c> (pre-placed ruin).</summary>
    public string Kind { get; set; } = "building";
    /// <summary>Footprint <c>[w, h]</c> in tiles.</summary>
    public int[] Footprint { get; set; } = [];
    /// <summary>Roof-off interior <c>[x, y, w, h]</c> relative to the anchor; those tiles become <c>indoor</c> on completion. Empty = none.</summary>
    public int[] Interior { get; set; } = [];
    public Dictionary<string, int> Materials { get; set; } = [];
    public int BuildWorkUnits { get; set; }
    /// <summary>Tech flag required before the blueprint can be placed.</summary>
    public string? Unlock { get; set; }
    /// <summary>Gold taken from the treasury when a landmark site is started (refunded on cancel).</summary>
    public long CharterFee { get; set; }
    /// <summary>Tech flags set on completion.</summary>
    public List<string> GrantsTech { get; set; } = [];
    /// <summary>NPC that settles in when a landmark is finished (fires <c>NpcSettled</c>).</summary>
    public string? Npc { get; set; }
    public List<BuildingSpawnDef> Spawns { get; set; } = [];
    /// <summary>Optional livestock housing type (<c>coop</c> or <c>barn</c>, M3b).</summary>
    public string? LivestockHousing { get; set; }
    /// <summary>Base livestock capacity for this pen building (0 = not a livestock pen).</summary>
    public int LivestockCapacity { get; set; }

    public bool IsLandmark => Kind == "landmark";
}

/// <summary>
/// A terrain type (<c>terrain.json</c>, M3a). <see cref="Kind"/> is the value stored in <c>Tile.Kind</c>; the flags drive
/// pathing (<see cref="Walkable"/>), fishing (<see cref="Fishable"/>) and construction (<see cref="Buildable"/>).
/// </summary>
public sealed class TerrainDef : ContentObject
{
    public string Id { get; set; } = "";
    public int Kind { get; set; }
    public string Name { get; set; } = "";
    public bool Walkable { get; set; }
    public bool Fishable { get; set; }
    public bool Buildable { get; set; }
}

/// <summary>A cave light source (<c>lights.json</c>, M3a): radius, burn duration, tend threshold and tend work units.</summary>
public sealed class LightDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Radius { get; set; }
    public int BurnTicks { get; set; }
    public double TendThreshold { get; set; }
    public double WorkUnits { get; set; }
}

/// <summary>An entry in the overnight errand loot table (<c>errand_loot.json</c>, M3a).</summary>
public sealed class ErrandLootDef : ContentObject
{
    public string Item { get; set; } = "";
    public int Weight { get; set; }
    public int Min { get; set; }
    public int Max { get; set; }
    /// <summary>Lowercase season names; empty = every season.</summary>
    public List<string> Seasons { get; set; } = [];
}

/// <summary>One even-level milestone (2, 4, 6, 8, 10) inside a player mastery (<c>masteries.json</c>, M3a).</summary>
public sealed class MasteryMilestoneDef : ContentObject
{
    public int Level { get; set; }
    /// <summary>Additive passive bonuses unlocked at this milestone (non-negative; zero malus).</summary>
    public Dictionary<string, double> Bonuses { get; set; } = [];
    /// <summary>Declarative blueprint / recipe / shortcut IDs unlocked at this milestone.</summary>
    public List<string> Unlocks { get; set; } = [];
}

/// <summary>A player-only mastery track (<c>masteries.json</c>, M3a): levels 1..10, XP thresholds, action XP and milestones.</summary>
public sealed class MasteryDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Cumulative XP required for levels 1..10 (<c>XpThresholds[0] == 0</c>, strictly increasing).</summary>
    public List<int> XpThresholds { get; set; } = [];
    /// <summary>XP granted per successful server action key.</summary>
    public Dictionary<string, int> XpActions { get; set; } = [];
    /// <summary>Milestones at even levels (2, 4, 6, 8, 10).</summary>
    public List<MasteryMilestoneDef> Milestones { get; set; } = [];
}

/// <summary>Placeable farm object (<c>farm_objects.json</c>): sprinklers, decor, and beehives.</summary>
public sealed class FarmObjectDef : ContentObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";        // "sprinkler" | "decor" | "hive"
    public string Pattern { get; set; } = "";     // "cross4" | "ring8" for sprinkler, "" otherwise
    public List<ItemStackDef> Materials { get; set; } = [];
    public List<ItemStackDef> Outputs { get; set; } = [];
    public List<string> Seasons { get; set; } = [];
}
