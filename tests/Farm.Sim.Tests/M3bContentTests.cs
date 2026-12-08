using Farm.Sim.Content;
using Farm.Sim.Masteries;

namespace Farm.Sim.Tests;

public sealed class M3bContentTests
{
    [Fact]
    public void ShippedM3bContent_LoadsInStrictMode_WithAllExpectedDefinitions()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        Assert.Empty(db.Warnings);

        // Fish (6 species)
        Assert.Equal(6, db.Fish.Count);
        foreach (var id in new[] { "sardine", "pond_trout", "river_carp", "waterfall_salmon", "port_mackerel", "glow_eel" })
            Assert.True(db.Fish.ContainsKey(id), $"Missing fish '{id}'.");
        Assert.True(db.Fish["sardine"].IsSardine);
        Assert.All(db.Fish.Values.Where(f => f.Id != "sardine"), f => Assert.False(f.IsSardine));
        Assert.All(db.Fish.Values, f => Assert.InRange(f.Difficulty, 1, 100));

        // Museum (4 wings, 5 insects)
        Assert.Equal(4, db.Museum.Wings.Count);
        Assert.Equal(["fossils", "insects", "fish", "relics_botanical"], db.Museum.Wings.Select(w => w.Id).ToArray());
        foreach (var wing in db.Museum.Wings)
        {
            Assert.NotEmpty(wing.Items);
            Assert.Equal([10, 25, 50, 75, 100], wing.Milestones.Select(m => m.Percent).OrderBy(p => p).ToArray());
        }
        Assert.Equal(5, db.Museum.Insects.Count);
        Assert.Equal(
            ["meadow_butterfly", "forest_beetle", "firefly", "lunar_moth", "amber_dragonfly"],
            db.Museum.Insects.Select(i => i.Id).ToArray());

        // Livestock (4 species)
        Assert.Equal(4, db.Livestock.Count);
        Assert.Equal("coop", db.Livestock["chicken"].Housing);
        Assert.Equal("cage", db.Livestock["chicken"].TameMethod);
        Assert.Equal("caged_chicken", db.Livestock["chicken"].CagedItem);
        Assert.Equal("coop", db.Livestock["rabbit"].Housing);
        Assert.Equal("cage", db.Livestock["rabbit"].TameMethod);
        Assert.Equal("caged_rabbit", db.Livestock["rabbit"].CagedItem);
        Assert.Equal("barn", db.Livestock["goat"].Housing);
        Assert.Equal("leash", db.Livestock["goat"].TameMethod);
        Assert.Equal("barn", db.Livestock["cow"].Housing);
        Assert.Equal("leash", db.Livestock["cow"].TameMethod);

        // Mounts (3 mounts)
        Assert.Equal(3, db.Mounts.Count);
        foreach (var id in new[] { "mountain_goat", "moss_deer", "lantern_beetle" })
            Assert.True(db.Mounts.TryGetValue(id, out var mount) && mount.SpeedMultiplier is >= 1.6 and <= 2.0);
        Assert.True(db.Mounts["lantern_beetle"].CaveLightRadius > 0);
        Assert.Equal(0, db.Mounts["mountain_goat"].CaveLightRadius);
        Assert.Equal(0, db.Mounts["moss_deer"].CaveLightRadius);

        // Masteries (8 tracks)
        Assert.Equal(8, db.Masteries.Count);
        foreach (var id in MasteryIds.CanonicalOrder)
            Assert.True(db.Masteries.ContainsKey(id), $"Missing mastery '{id}'.");

        // Port NPCs
        Assert.True(db.Npcs.TryGetValue("npc_fisher", out var fisher));
        Assert.Equal("port", fisher.Region);
        Assert.Equal("", fisher.Landmark);
        Assert.True(db.Npcs.TryGetValue("npc_spinning_seal", out var seal));
        Assert.Equal("port", seal.Region);
        Assert.Equal("", seal.Landmark);

        // Buildings: museum, coop, barn, silo
        Assert.True(db.Buildings.TryGetValue("museum", out var museumBld));
        Assert.Contains("museum_built", museumBld.GrantsTech);
        Assert.True(db.Buildings.TryGetValue("coop", out var coopBld));
        Assert.Equal("coop", coopBld.LivestockHousing);
        Assert.True(coopBld.LivestockCapacity > 0);
        Assert.True(db.Buildings.TryGetValue("barn", out var barnBld));
        Assert.Equal("barn", barnBld.LivestockHousing);
        Assert.True(barnBld.LivestockCapacity > 0);
        Assert.True(db.Buildings.TryGetValue("silo", out var siloBld));
        Assert.Contains(siloBld.Spawns, s => s.Kind == "stockpile");

        // Workstations: smoker, fish_pond, cheese_press, spinning_wheel
        foreach (var wsId in new[] { "smoker", "fish_pond", "cheese_press", "spinning_wheel" })
            Assert.True(db.Workstations.ContainsKey(wsId), $"Missing workstation '{wsId}'.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Validator_RejectsInvalidFishDifficulty(int badDifficulty)
    {
        var sources = LoadRealSources();
        sources[ContentLoader.FishFile] = $$"""
            [
              {
                "id": "sardine",
                "name": "Sardine",
                "zones": ["port"],
                "seasons": [],
                "bands": ["any"],
                "difficulty": {{badDifficulty}},
                "weight": 10,
                "is_sardine": true
              }
            ]
            """;

        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.FishFile && i.Path.Contains("difficulty"));
    }

    [Fact]
    public void Validator_RejectsDuplicateMuseumItems_AndBadMilestonePercent()
    {
        var sources = LoadRealSources();
        sources[ContentLoader.MuseumFile] = """
            {
              "wings": [
                {
                  "id": "fossils",
                  "name": "Fossil Wing",
                  "items": ["ammonite_fossil"],
                  "milestones": [{ "percent": 30, "reward_items": [], "unlocks": [] }]
                },
                {
                  "id": "fish",
                  "name": "Fish Wing",
                  "items": ["ammonite_fossil"],
                  "milestones": []
                }
              ],
              "insects": [
                { "id": "meadow_butterfly", "name": "B1", "regions": ["village"], "seasons": [], "bands": ["day"], "weight": 10 },
                { "id": "meadow_butterfly", "name": "B2", "regions": ["village"], "seasons": [], "bands": ["day"], "weight": 10 }
              ]
            }
            """;

        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.MuseumFile && i.Message.Contains("more than one museum slot"));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.MuseumFile && i.Message.Contains("10, 25, 50, 75, 100"));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.MuseumFile && i.Message.Contains("duplicate insect id"));
    }

    [Theory]
    [InlineData(1.59)]
    [InlineData(2.01)]
    public void Validator_RejectsMountSpeedOutsideRange(double badSpeed)
    {
        var sources = LoadRealSources();
        sources[ContentLoader.MountsFile] = $$"""
            [
              {
                "id": "mountain_goat",
                "name": "Mountain Goat",
                "speed_multiplier": {{badSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
                "trail_bonus": 0.1,
                "offroad_bonus": 0.0,
                "cave_light_radius": 0,
                "unlock_mastery": "taming",
                "unlock_level": 2,
                "unlock_tech": null,
                "buy_price": 250
              }
            ]
            """;

        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.MountsFile && i.Message.Contains("[1.6, 2.0]"));
    }

    [Fact]
    public void Validator_RejectsInvalidLivestockCageConfigAndHousing()
    {
        var sources = LoadRealSources();
        sources[ContentLoader.LivestockFile] = """
            [
              {
                "id": "chicken",
                "name": "Chicken",
                "housing": "palace",
                "wild_regions": ["forest"],
                "tame_method": "cage",
                "tame_bait": "wheat",
                "caged_item": null,
                "feed_item": "hay",
                "feed_duration_ticks": 24000,
                "produce_item": "egg",
                "produce_interval_ticks": 12000,
                "max_stored_produce": 3,
                "buy_price": 120,
                "breed_cooldown_ticks": 48000,
                "rare_produce_bonus": 1
              }
            ]
            """;

        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(sources, strict: true));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LivestockFile && i.Path.Contains("housing"));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.LivestockFile && i.Message.Contains("caged_item"));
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
