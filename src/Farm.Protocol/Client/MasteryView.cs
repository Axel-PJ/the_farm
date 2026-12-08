using System.Text;
using Farm.Sim.Content;
using Farm.Sim.Masteries;

namespace Farm.Protocol.Client;

/// <summary>Godot-free formatter for the HUD Masteries panel (M3a.5). Derives levels, passive bonuses and unlocks from content + XP.</summary>
public static class MasteryView
{
    public static string RenderPanel(ContentDatabase db, IReadOnlyDictionary<string, int> xpByMastery)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Masteries");
        var ids = PlayerMasteries.OrderedIds(db);
        if (ids.Count == 0)
        {
            sb.Append("No masteries loaded.");
            return sb.ToString();
        }

        foreach (var id in ids)
        {
            var def = db.Masteries[id];
            var xp = xpByMastery.TryGetValue(id, out var v) ? Math.Max(0, v) : 0;
            var level = PlayerMasteries.LevelForXp(def, xp);
            var nextXp = PlayerMasteries.NextLevelXp(def, xp);
            var progress = nextXp is { } n ? $"{xp}/{n} XP" : $"{xp} XP (MAX)";
            sb.AppendLine($"{def.Name}  Lv {level}/{def.XpThresholds.Count}  ({progress})");

            var bonusSummary = FormatBonuses(def, level);
            if (bonusSummary.Length > 0) sb.AppendLine($"  Bonus: {bonusSummary}");

            var unlocks = PlayerMasteries.UnlockedPlansFor(def, xp);
            if (unlocks.Count > 0) sb.AppendLine($"  Unlocks: {string.Join(", ", unlocks)}");
        }
        return sb.ToString().TrimEnd();
    }

    public static string FormatBonuses(MasteryDef def, int level)
    {
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var ms in def.Milestones)
        {
            if (ms.Level > level) continue;
            foreach (var (key, val) in ms.Bonuses)
            {
                if (val <= 0) continue;
                totals[key] = totals.GetValueOrDefault(key) + val;
            }
        }
        if (totals.Count == 0) return "";
        var parts = new List<string>();
        foreach (var (key, val) in totals.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            parts.Add(key switch
            {
                "walk_speed" => $"+{(int)Math.Round(val * 100)}% walk speed",
                "double_harvest_chance" => $"+{(int)Math.Round(val * 100)}% double harvest",
                "chop_power_bonus" => $"+{(int)Math.Round(val)} chop power",
                "double_wood_chance" => $"+{(int)Math.Round(val * 100)}% double wood",
                "double_ore_chance" => $"+{(int)Math.Round(val * 100)}% double ore",
                "fine_quality_chance" => $"{(int)Math.Round(val * 100)}% fine dish",
                "masterwork_quality_chance" => $"{(int)Math.Round(val * 100)}% masterwork dish",
                _ => $"{key} +{val:0.##}",
            });
        }
        return string.Join(", ", parts);
    }
}
