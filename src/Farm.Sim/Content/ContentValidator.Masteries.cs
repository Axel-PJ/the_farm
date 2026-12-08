namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    public const int MasteryMaxLevel = 10;

    private static readonly int[] ExpectedMilestoneLevels = [2, 4, 6, 8, 10];
    private static readonly HashSet<int> AllowedMilestoneLevels = [.. ExpectedMilestoneLevels];

    private static readonly HashSet<string> KnownMasteryBonuses =
    [
        "walk_speed",
        "double_harvest_chance",
        "chop_power_bonus",
        "double_wood_chance",
        "double_ore_chance",
        "fine_quality_chance",
        "masterwork_quality_chance",
        "bite_wait_reduction",
        "capture_window_bonus",
        "rare_livestock_chance",
        "livestock_yield_bonus",
        "pen_capacity_bonus",
    ];

    private static readonly HashSet<string> ChanceMasteryBonuses =
    [
        "double_harvest_chance",
        "double_wood_chance",
        "double_ore_chance",
        "fine_quality_chance",
        "masterwork_quality_chance",
        "bite_wait_reduction",
        "rare_livestock_chance",
        "livestock_yield_bonus",
    ];

    private static void ValidateMasteries(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.MasteriesFile;
        foreach (var m in db.Masteries.Values)
        {
            var p = m.Id;
            CheckId(f, m.Id, e);
            if (string.IsNullOrWhiteSpace(m.Name))
                e.Add(new(f, $"{p}.name", "name must not be empty."));

            if (m.XpThresholds.Count != MasteryMaxLevel)
            {
                e.Add(new(f, $"{p}.xp_thresholds", $"must have exactly {MasteryMaxLevel} entries (levels 1..{MasteryMaxLevel})."));
            }
            else
            {
                if (m.XpThresholds[0] != 0)
                    e.Add(new(f, $"{p}.xp_thresholds[0]", "level 1 threshold must be 0."));
                for (var i = 1; i < m.XpThresholds.Count; i++)
                {
                    if (m.XpThresholds[i] <= m.XpThresholds[i - 1])
                        e.Add(new(f, $"{p}.xp_thresholds[{i}]", "thresholds must be strictly increasing."));
                }
            }

            if (m.XpActions.Count == 0)
                e.Add(new(f, $"{p}.xp_actions", "must declare at least one XP action."));
            foreach (var (action, xp) in m.XpActions)
            {
                CheckId(f, action, e, $"{p}.xp_actions.{action}");
                if (xp <= 0)
                    e.Add(new(f, $"{p}.xp_actions.{action}", "XP amount must be > 0."));
            }

            var seenLevels = new HashSet<int>();
            var seenUnlocks = new HashSet<string>(StringComparer.Ordinal);
            var cumulativeBonuses = new Dictionary<string, double>(StringComparer.Ordinal);

            foreach (var ms in m.Milestones)
            {
                var mp = $"{p}.milestones[level={ms.Level}]";
                if (!AllowedMilestoneLevels.Contains(ms.Level))
                    e.Add(new(f, mp, "milestone level must be one of 2, 4, 6, 8, 10."));
                if (!seenLevels.Add(ms.Level))
                    e.Add(new(f, mp, "duplicate milestone level."));

                foreach (var (key, val) in ms.Bonuses)
                {
                    if (!KnownMasteryBonuses.Contains(key))
                        e.Add(new(f, $"{mp}.bonuses.{key}", $"unknown mastery bonus '{key}'."));
                    if (double.IsNaN(val) || double.IsInfinity(val) || val < 0)
                        e.Add(new(f, $"{mp}.bonuses.{key}", "bonus must be a finite number >= 0 (zero malus)."));
                    else
                        cumulativeBonuses[key] = cumulativeBonuses.GetValueOrDefault(key) + val;
                }

                foreach (var unlock in ms.Unlocks)
                {
                    CheckId(f, unlock, e, $"{mp}.unlocks");
                    if (!seenUnlocks.Add(unlock))
                        e.Add(new(f, $"{mp}.unlocks", $"duplicate unlock '{unlock}'."));
                }
            }

            foreach (var level in ExpectedMilestoneLevels)
            {
                if (!seenLevels.Contains(level))
                    e.Add(new(f, $"{p}.milestones", $"missing milestone for level {level}."));
            }

            foreach (var key in ChanceMasteryBonuses)
            {
                if (cumulativeBonuses.TryGetValue(key, out var total) && total > 1.0 + 1e-9)
                    e.Add(new(f, $"{p}.milestones", $"cumulative '{key}' ({total:0.###}) must be <= 1.0."));
            }

            var cookingSum = cumulativeBonuses.GetValueOrDefault("fine_quality_chance")
                           + cumulativeBonuses.GetValueOrDefault("masterwork_quality_chance");
            if (cookingSum > 1.0 + 1e-9)
                e.Add(new(f, $"{p}.milestones", $"cumulative fine + masterwork quality chance ({cookingSum:0.###}) must be <= 1.0."));
        }
    }
}
