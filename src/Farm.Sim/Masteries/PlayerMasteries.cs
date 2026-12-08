using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Masteries;

/// <summary>Well-known mastery identifiers shipped in M3a.</summary>
public static class MasteryIds
{
    public const string Exploration = "exploration";
    public const string Farming = "farming";
    public const string Logging = "logging";
    public const string Mining = "mining";
    public const string Cooking = "cooking";
    public const string Fishing = "fishing";
    public const string Taming = "taming";
    public const string Husbandry = "husbandry";

    public static readonly IReadOnlyList<string> CanonicalOrder =
        [Exploration, Farming, Logging, Mining, Cooking, Fishing, Taming, Husbandry];
}

/// <summary>Domain salts so independent rolls never collide even if called in different systems.</summary>
public static class MasteryRollSalts
{
    public const ulong DoubleHarvest = 0x4641524D5F485256UL; // "FARM_HRV"
    public const ulong DoubleWood = 0x4C4F47475F574F44UL;    // "LOGG_WOD"
    public const ulong DoubleOre = 0x4D494E455F4F5245UL;     // "MINE_ORE"
    public const ulong CookingQuality = 0x434F4F4B5F514C54UL; // "COOK_QLT"
    public const ulong FishingDraw = 0x464953485F445257UL;    // "FISH_DRW"
    public const ulong RareLivestock = 0x4C5653545F524152UL;  // "LVST_RAR"
    public const ulong LivestockYield = 0x4C5653545F594C44UL; // "LVST_YLD"
}

/// <summary>
/// Derived passive bonuses across all masteries for one player. Computed on demand from <c>masteries.json</c>
/// and persisted XP; never stored in saves (ADR-008 §6). All values are non-negative (zero malus).
/// </summary>
public readonly record struct MasteryBonuses(
    double WalkSpeedBonus,
    double DoubleHarvestChance,
    int ChopPowerBonus,
    double DoubleWoodChance,
    double DoubleOreChance,
    double FineQualityChance,
    double MasterworkQualityChance,
    double BiteWaitReduction = 0,
    double CaptureWindowBonus = 0,
    double RareLivestockChance = 0,
    double LivestockYieldBonus = 0,
    int PenCapacityBonus = 0)
{
    public static MasteryBonuses None => default;

    public double WalkSpeedMultiplier => 1.0 + Math.Max(0, WalkSpeedBonus);
}

public readonly record struct MasteryGrantResult(bool Applied, int OldLevel, int NewLevel, int TotalXp)
{
    public bool LeveledUp => Applied && NewLevel > OldLevel;
}

/// <summary>
/// Player-only mastery state and pure derivation (ADR-008 §6, M3a.5).
/// Persists <b>only</b> <c>masteries: { id: xp }</c> and <c>mastery_roll_counter: ulong</c> inside the player
/// entity's <see cref="Entity.Data"/>. Levels, passive bonuses and unlocked blueprints are always derived from
/// <see cref="ContentDatabase.Masteries"/>. Worker entities can never hold or gain XP.
/// </summary>
public static class PlayerMasteries
{
    public const string DataKey = "masteries";
    public const string RollCounterKey = "mastery_roll_counter";
    public const string PlayerEntityKind = "player";

    public static bool IsPlayer(Entity? entity) => entity is not null && entity.Kind == PlayerEntityKind;

    // ------------------------------------------------------------ persisted raw state

    public static int GetXp(Entity entity, string masteryId)
    {
        if (!IsPlayer(entity) || string.IsNullOrEmpty(masteryId)) return 0;
        var xp = (entity.Data?[DataKey] as JsonObject)?[masteryId]?.GetValue<int>() ?? 0;
        return Math.Max(0, xp);
    }

    public static ulong GetRollCounter(Entity entity)
    {
        if (!IsPlayer(entity)) return 0;
        return entity.Data?[RollCounterKey]?.GetValue<ulong>() ?? 0;
    }

    private static void SetXp(Entity player, string masteryId, int xp)
    {
        player.Data ??= new JsonObject();
        if (player.Data[DataKey] is not JsonObject map)
            player.Data[DataKey] = map = new JsonObject();
        if (xp <= 0) map.Remove(masteryId);
        else map[masteryId] = xp;
    }

    private static void SetRollCounter(Entity player, ulong counter)
    {
        player.Data ??= new JsonObject();
        player.Data[RollCounterKey] = counter;
    }

    // ------------------------------------------------------------ pure derivation

    /// <summary>Pure level derivation (1..10) from a mastery definition and cumulative XP.</summary>
    public static int LevelForXp(MasteryDef def, int xp)
    {
        if (def.XpThresholds.Count == 0) return 1;
        var clamped = Math.Max(0, xp);
        var level = 1;
        for (var i = 0; i < def.XpThresholds.Count; i++)
        {
            if (clamped >= def.XpThresholds[i]) level = i + 1;
            else break;
        }
        return level;
    }

    /// <summary>Cumulative XP required for the next level, or <c>null</c> if already at max level.</summary>
    public static int? NextLevelXp(MasteryDef def, int xp)
    {
        var level = LevelForXp(def, xp);
        return level < def.XpThresholds.Count ? def.XpThresholds[level] : null;
    }

    public static int GetLevel(ContentDatabase db, Entity entity, string masteryId) =>
        db.Masteries.TryGetValue(masteryId, out var def) ? LevelForXp(def, GetXp(entity, masteryId)) : 1;

    /// <summary>Derives all passive bonuses for a player from their XP and <c>masteries.json</c>.</summary>
    public static MasteryBonuses ComputeBonuses(ContentDatabase db, Entity entity)
    {
        if (!IsPlayer(entity) || db.Masteries.Count == 0) return MasteryBonuses.None;
        double walk = 0, doubleHarvest = 0, doubleWood = 0, doubleOre = 0, fine = 0, masterwork = 0;
        double chopPower = 0, biteWait = 0, captureWindow = 0, rareLivestock = 0, livestockYield = 0, penCap = 0;
        foreach (var (id, def) in db.Masteries)
        {
            var level = LevelForXp(def, GetXp(entity, id));
            foreach (var ms in def.Milestones)
            {
                if (ms.Level > level) continue;
                foreach (var (key, val) in ms.Bonuses)
                {
                    if (val <= 0) continue;
                    switch (key)
                    {
                        case "walk_speed": walk += val; break;
                        case "double_harvest_chance": doubleHarvest += val; break;
                        case "chop_power_bonus": chopPower += val; break;
                        case "double_wood_chance": doubleWood += val; break;
                        case "double_ore_chance": doubleOre += val; break;
                        case "fine_quality_chance": fine += val; break;
                        case "masterwork_quality_chance": masterwork += val; break;
                        case "bite_wait_reduction": biteWait += val; break;
                        case "capture_window_bonus": captureWindow += val; break;
                        case "rare_livestock_chance": rareLivestock += val; break;
                        case "livestock_yield_bonus": livestockYield += val; break;
                        case "pen_capacity_bonus": penCap += val; break;
                    }
                }
            }
        }
        return new MasteryBonuses(
            WalkSpeedBonus: Math.Max(0, walk),
            DoubleHarvestChance: Math.Clamp(doubleHarvest, 0, 1),
            ChopPowerBonus: Math.Max(0, (int)Math.Round(chopPower)),
            DoubleWoodChance: Math.Clamp(doubleWood, 0, 1),
            DoubleOreChance: Math.Clamp(doubleOre, 0, 1),
            FineQualityChance: Math.Clamp(fine, 0, 1),
            MasterworkQualityChance: Math.Clamp(masterwork, 0, 1),
            BiteWaitReduction: Math.Clamp(biteWait, 0, 0.8),
            CaptureWindowBonus: Math.Max(0, captureWindow),
            RareLivestockChance: Math.Clamp(rareLivestock, 0, 1),
            LivestockYieldBonus: Math.Clamp(livestockYield, 0, 1),
            PenCapacityBonus: Math.Max(0, (int)Math.Round(penCap)));
    }

    /// <summary>Derives all passive bonuses from a raw XP map (used by client HUD without an <see cref="Entity"/>).</summary>
    public static MasteryBonuses ComputeBonuses(ContentDatabase db, IReadOnlyDictionary<string, int> xpByMastery)
    {
        if (db.Masteries.Count == 0) return MasteryBonuses.None;
        double walk = 0, doubleHarvest = 0, doubleWood = 0, doubleOre = 0, fine = 0, masterwork = 0;
        double chopPower = 0, biteWait = 0, captureWindow = 0, rareLivestock = 0, livestockYield = 0, penCap = 0;
        foreach (var (id, def) in db.Masteries)
        {
            var xp = xpByMastery.TryGetValue(id, out var v) ? Math.Max(0, v) : 0;
            var level = LevelForXp(def, xp);
            foreach (var ms in def.Milestones)
            {
                if (ms.Level > level) continue;
                foreach (var (key, val) in ms.Bonuses)
                {
                    if (val <= 0) continue;
                    switch (key)
                    {
                        case "walk_speed": walk += val; break;
                        case "double_harvest_chance": doubleHarvest += val; break;
                        case "chop_power_bonus": chopPower += val; break;
                        case "double_wood_chance": doubleWood += val; break;
                        case "double_ore_chance": doubleOre += val; break;
                        case "fine_quality_chance": fine += val; break;
                        case "masterwork_quality_chance": masterwork += val; break;
                        case "bite_wait_reduction": biteWait += val; break;
                        case "capture_window_bonus": captureWindow += val; break;
                        case "rare_livestock_chance": rareLivestock += val; break;
                        case "livestock_yield_bonus": livestockYield += val; break;
                        case "pen_capacity_bonus": penCap += val; break;
                    }
                }
            }
        }
        return new MasteryBonuses(
            WalkSpeedBonus: Math.Max(0, walk),
            DoubleHarvestChance: Math.Clamp(doubleHarvest, 0, 1),
            ChopPowerBonus: Math.Max(0, (int)Math.Round(chopPower)),
            DoubleWoodChance: Math.Clamp(doubleWood, 0, 1),
            DoubleOreChance: Math.Clamp(doubleOre, 0, 1),
            FineQualityChance: Math.Clamp(fine, 0, 1),
            MasterworkQualityChance: Math.Clamp(masterwork, 0, 1),
            BiteWaitReduction: Math.Clamp(biteWait, 0, 0.8),
            CaptureWindowBonus: Math.Max(0, captureWindow),
            RareLivestockChance: Math.Clamp(rareLivestock, 0, 1),
            LivestockYieldBonus: Math.Clamp(livestockYield, 0, 1),
            PenCapacityBonus: Math.Max(0, (int)Math.Round(penCap)));
    }

    /// <summary>Returns all unlocked blueprint/recipe IDs derived from a mastery definition and XP.</summary>
    public static IReadOnlyList<string> UnlockedPlansFor(MasteryDef def, int xp)
    {
        var level = LevelForXp(def, xp);
        var list = new List<string>();
        foreach (var ms in def.Milestones.OrderBy(m => m.Level))
        {
            if (ms.Level <= level) list.AddRange(ms.Unlocks);
        }
        return list;
    }

    /// <summary>Returns all unlocked blueprint IDs for a player (optionally filtered to one mastery).</summary>
    public static IReadOnlyList<string> UnlockedPlans(ContentDatabase db, Entity entity, string? masteryId = null)
    {
        if (!IsPlayer(entity)) return [];
        if (masteryId is not null)
            return db.Masteries.TryGetValue(masteryId, out var def) ? UnlockedPlansFor(def, GetXp(entity, masteryId)) : [];
        var list = new List<string>();
        foreach (var id in OrderedIds(db))
            list.AddRange(UnlockedPlansFor(db.Masteries[id], GetXp(entity, id)));
        return list;
    }

    /// <summary>True if the player has unlocked <paramref name="planId"/> via any mastery milestone.</summary>
    public static bool HasUnlock(ContentDatabase db, Entity entity, string planId)
    {
        if (!IsPlayer(entity) || string.IsNullOrEmpty(planId)) return false;
        foreach (var (id, def) in db.Masteries)
        {
            var level = LevelForXp(def, GetXp(entity, id));
            foreach (var ms in def.Milestones)
            {
                if (ms.Level <= level && ms.Unlocks.Contains(planId)) return true;
            }
        }
        return false;
    }

    /// <summary>Returns mastery IDs in canonical M3a order followed by any extra IDs sorted ordinally.</summary>
    public static IReadOnlyList<string> OrderedIds(ContentDatabase db)
    {
        var list = new List<string>(db.Masteries.Count);
        foreach (var id in MasteryIds.CanonicalOrder)
            if (db.Masteries.ContainsKey(id)) list.Add(id);
        foreach (var id in db.Masteries.Keys.Order(StringComparer.Ordinal))
            if (!list.Contains(id)) list.Add(id);
        return list;
    }

    /// <summary>Deterministic snapshot of raw XP per mastery for wire sync (no derived fields).</summary>
    public static IEnumerable<(string MasteryId, int Xp)> SnapshotXp(ContentDatabase db, Entity player) =>
        OrderedIds(db).Select(id => (id, GetXp(player, id)));

    // ------------------------------------------------------------ XP granting (server-only, player-only)

    /// <summary>
    /// Grants positive XP to a player's mastery. Strictly ignored for non-player entities (workers never gain XP),
    /// unknown mastery IDs, or non-positive amounts (zero malus).
    /// </summary>
    public static MasteryGrantResult AddXp(ContentDatabase db, Entity entity, string masteryId, int amount)
    {
        if (!IsPlayer(entity) || amount <= 0 || !db.Masteries.TryGetValue(masteryId, out var def))
            return new(false, 1, 1, IsPlayer(entity) ? GetXp(entity, masteryId) : 0);
        var before = GetXp(entity, masteryId);
        var oldLevel = LevelForXp(def, before);
        var after = (int)Math.Min(int.MaxValue, (long)before + amount);
        SetXp(entity, masteryId, after);
        var newLevel = LevelForXp(def, after);
        return new(true, oldLevel, newLevel, after);
    }

    /// <summary>Grants XP defined by <c>xp_actions[actionKey]</c> (multiplied by <paramref name="count"/>).</summary>
    public static MasteryGrantResult GrantAction(ContentDatabase db, Entity entity, string masteryId, string actionKey, int count = 1)
    {
        if (!IsPlayer(entity) || count <= 0 || !db.Masteries.TryGetValue(masteryId, out var def))
            return new(false, 1, 1, IsPlayer(entity) ? GetXp(entity, masteryId) : 0);
        if (!def.XpActions.TryGetValue(actionKey, out var unitXp) || unitXp <= 0)
            return new(false, LevelForXp(def, GetXp(entity, masteryId)), LevelForXp(def, GetXp(entity, masteryId)), GetXp(entity, masteryId));
        var total = (int)Math.Min(int.MaxValue, (long)unitXp * count);
        return AddXp(db, entity, masteryId, total);
    }

    // ------------------------------------------------------------ deterministic rolls (SeedHash only)

    /// <summary>Pure uniform double in [0, 1) derived from <see cref="SeedHash"/>.</summary>
    public static double DeterministicUnit(ulong worldSeed, ulong playerId, ulong domainSalt, ulong counter)
    {
        var hash = SeedHash.Hash(worldSeed, playerId ^ domainSalt, counter);
        return (hash >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>
    /// Deterministic Bernoulli roll using <see cref="SeedHash"/> and the player's persisted roll counter.
    /// Does not advance the counter when <paramref name="chance"/> is &lt;= 0 or for non-player entities.
    /// </summary>
    public static bool RollChance(World world, Entity entity, double chance, ulong domainSalt)
    {
        if (!IsPlayer(entity) || chance <= 0) return false;
        var counter = GetRollCounter(entity);
        SetRollCounter(entity, counter + 1);
        if (chance >= 1.0) return true;
        return DeterministicUnit(world.Seed, entity.Id.Value, domainSalt, counter) < chance;
    }

    /// <summary>
    /// Deterministic culinary quality roll (<c>normal</c> / <c>fine</c> / <c>masterwork</c>) for a player-cooked dish.
    /// Uses the player's persisted roll counter when any quality bonus is active.
    /// </summary>
    public static CookingQuality RollCookingQuality(World world, ContentDatabase db, Entity entity)
    {
        if (!IsPlayer(entity)) return CookingQuality.Normal;
        var bonuses = ComputeBonuses(db, entity);
        if (bonuses.FineQualityChance <= 0 && bonuses.MasterworkQualityChance <= 0)
            return CookingQuality.Normal;
        var counter = GetRollCounter(entity);
        SetRollCounter(entity, counter + 1);
        var u = DeterministicUnit(world.Seed, entity.Id.Value, MasteryRollSalts.CookingQuality, counter);
        if (u < bonuses.MasterworkQualityChance) return CookingQuality.Masterwork;
        if (u < bonuses.MasterworkQualityChance + bonuses.FineQualityChance) return CookingQuality.Fine;
        return CookingQuality.Normal;
    }
}
