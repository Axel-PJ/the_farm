using Farm.Sim.Content;
using Farm.Sim.Masteries;

namespace Farm.Sim.Tests;

public sealed class MasteryContentTests
{
    [Fact]
    public void ShippedMasteries_LoadInStrictMode_WithEightTracksAndEvenMilestones()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        Assert.Equal(8, db.Masteries.Count);
        Assert.Equal(
            ["exploration", "farming", "logging", "mining", "cooking", "fishing", "taming", "husbandry"],
            MasteryIds.CanonicalOrder);
        foreach (var id in MasteryIds.CanonicalOrder)
        {
            Assert.True(db.Masteries.TryGetValue(id, out var def), $"Missing mastery '{id}'.");
            Assert.Equal(10, def.XpThresholds.Count);
            Assert.Equal(0, def.XpThresholds[0]);
            Assert.Equal([2, 4, 6, 8, 10], def.Milestones.Select(m => m.Level).OrderBy(l => l).ToArray());
            Assert.All(def.XpActions.Values, xp => Assert.True(xp > 0));
            Assert.All(def.Milestones.SelectMany(m => m.Bonuses.Values), v => Assert.True(v >= 0));
        }

        // Exploration max walk speed bonus is +20% (M3a.5).
        var maxBonuses = PlayerMasteries.ComputeBonuses(db, new Dictionary<string, int>
        {
            [MasteryIds.Exploration] = db.Masteries[MasteryIds.Exploration].XpThresholds[^1],
        });
        Assert.Equal(0.20, maxBonuses.WalkSpeedBonus, precision: 6);
    }

    [Fact]
    public void Validator_RejectsNegativeBonus_ZeroMalusRule()
    {
        var sources = LoadRealSources();
        sources[ContentLoader.MasteriesFile] = """
            [
              {
                "id": "exploration",
                "name": "Exploration",
                "xp_thresholds": [0, 10, 20, 30, 40, 50, 60, 70, 80, 90],
                "xp_actions": { "walk_10_tiles": 5 },
                "milestones": [
                  { "level": 2, "bonuses": { "walk_speed": -0.05 }, "unlocks": [] },
                  { "level": 4, "bonuses": {}, "unlocks": [] },
                  { "level": 6, "bonuses": {}, "unlocks": [] },
                  { "level": 8, "bonuses": {}, "unlocks": [] },
                  { "level": 10, "bonuses": {}, "unlocks": [] }
                ]
              }
            ]
            """;
        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.Message.Contains("zero malus"));
    }

    [Fact]
    public void Validator_RejectsOddMilestoneAndNonIncreasingThresholds()
    {
        var sources = LoadRealSources();
        sources[ContentLoader.MasteriesFile] = """
            [
              {
                "id": "mining",
                "name": "Mining",
                "xp_thresholds": [0, 50, 50, 100, 150, 200, 250, 300, 350, 400],
                "xp_actions": { "mine_hit": 3 },
                "milestones": [
                  { "level": 3, "bonuses": { "double_ore_chance": 0.1 }, "unlocks": [] },
                  { "level": 4, "bonuses": {}, "unlocks": [] },
                  { "level": 6, "bonuses": {}, "unlocks": [] },
                  { "level": 8, "bonuses": {}, "unlocks": [] },
                  { "level": 10, "bonuses": {}, "unlocks": [] }
                ]
              }
            ]
            """;
        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.Path.Contains("xp_thresholds"));
        Assert.Contains(ex.Issues, i => i.Message.Contains("2, 4, 6, 8, 10"));
    }

    [Fact]
    public void Validator_RejectsCookingQualityChanceAboveOne()
    {
        var sources = LoadRealSources();
        sources[ContentLoader.MasteriesFile] = """
            [
              {
                "id": "cooking",
                "name": "Cooking",
                "xp_thresholds": [0, 10, 20, 30, 40, 50, 60, 70, 80, 90],
                "xp_actions": { "cook": 10 },
                "milestones": [
                  { "level": 2, "bonuses": { "fine_quality_chance": 0.6 }, "unlocks": [] },
                  { "level": 4, "bonuses": { "masterwork_quality_chance": 0.5 }, "unlocks": [] },
                  { "level": 6, "bonuses": {}, "unlocks": [] },
                  { "level": 8, "bonuses": {}, "unlocks": [] },
                  { "level": 10, "bonuses": {}, "unlocks": [] }
                ]
              }
            ]
            """;
        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.Message.Contains("fine + masterwork"));
    }

    private static Dictionary<string, string> LoadRealSources()
    {
        var sources = new Dictionary<string, string>();
        foreach (var file in ContentLoader.KnownFiles)
        {
            var path = Path.Combine(TestPaths.ContentDir, file);
            if (File.Exists(path)) sources[file] = File.ReadAllText(path);
        }
        return sources;
    }
}
