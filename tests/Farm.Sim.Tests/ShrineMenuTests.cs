using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim.Content;

namespace Farm.Sim.Tests;

/// <summary>M2 Grove Shrine menu model: which nearby workers can evolve and which Golems can take carried parts.</summary>
public sealed class ShrineMenuTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private static WorkerSnapshot Worker(ulong id, string species, string stage, int x = 124, int y = 129, string eligible = "",
        string branch = "", string name = "W", string[]? parts = null) => new()
    {
        Id = id, Species = species, Name = name, X = x, Y = y, Stage = stage, EligibleStage = eligible, LeadingBranch = branch,
        Parts = parts is null ? [] : [.. parts],
    };

    private static Dictionary<string, int> Inv(params (string Item, int N)[] items) => items.ToDictionary(i => i.Item, i => i.N);

    [Theory]
    [InlineData(127, 131, true)]
    [InlineData(128, 128, false)]
    [InlineData(124, 132, false)]
    [InlineData(121, 125, true)]
    [InlineData(124, 128, true)]
    public void InRange_uses_chebyshev_distance_from_the_shrine(int x, int y, bool expected)
    {
        Assert.Equal(expected, ShrineMenu.InRange(x, y));
    }

    [Fact]
    public void Treant_at_sapling_threshold_lists_one_option_and_tracks_the_treat()
    {
        var w = Worker(1, "treant", "sproutling", eligible: "sapling");

        var none = ShrineMenu.Evolutions(Db, [w], Inv());
        var option = Assert.Single(none);
        Assert.Equal("sapling", option.TargetStage);
        Assert.Equal("rich_mulch", option.TreatItem);
        Assert.False(option.HasTreat);
        Assert.Equal("W", option.Name);
        Assert.Equal(1UL, option.WorkerId);

        var withTreat = Assert.Single(ShrineMenu.Evolutions(Db, [w], Inv(("rich_mulch", 1))));
        Assert.True(withTreat.HasTreat);
    }

    [Fact]
    public void Branching_stage_targets_the_leading_branch()
    {
        var w = Worker(2, "treant", "sapling", eligible: "treant_mature", branch: "bonsai_treant");

        var option = Assert.Single(ShrineMenu.Evolutions(Db, [w], Inv()));
        Assert.Equal("bonsai_treant", option.TargetStage);
        Assert.Equal("heartwood_mulch", option.TreatItem);
    }

    [Fact]
    public void Branching_stage_without_a_known_leading_branch_targets_the_stage()
    {
        var w = Worker(3, "treant", "sapling", eligible: "treant_mature", branch: "");

        var option = Assert.Single(ShrineMenu.Evolutions(Db, [w], Inv()));
        Assert.Equal("treant_mature", option.TargetStage);
    }

    [Fact]
    public void Evolutions_exclude_non_eligible_far_and_unknown_species_workers()
    {
        var workers = new[]
        {
            Worker(1, "treant", "sproutling", eligible: ""),
            Worker(2, "treant", "sproutling", x: 140, y: 128, eligible: "sapling"),
            Worker(3, "unknown", "sproutling", eligible: "sapling"),
            Worker(4, "cobble_golem", "standard", eligible: "sapling"),
        };

        Assert.Empty(ShrineMenu.Evolutions(Db, workers, Inv()));
    }

    [Fact]
    public void Evolutions_are_ordered_by_worker_id()
    {
        var workers = new[]
        {
            Worker(9, "treant", "sproutling", eligible: "sapling", name: "Nine"),
            Worker(4, "treant", "sproutling", eligible: "sapling", name: "Four"),
        };

        var ids = ShrineMenu.Evolutions(Db, workers, Inv()).Select(o => o.WorkerId).ToArray();
        Assert.Equal([4UL, 9UL], ids);
    }

    [Fact]
    public void Golem_lists_padded_slots_and_sorted_carried_parts()
    {
        var golem = Worker(5, "cobble_golem", "standard", parts: ["brass_core"], name: "Gus");
        var inv = Inv(("rune_tank", 1), ("moss_treads", 1), ("wheat", 3));

        var option = Assert.Single(ShrineMenu.Golems(Db, [golem], inv));
        Assert.Equal(new[] { "brass_core", "" }, option.Slots);
        Assert.Equal(new[] { "moss_treads", "rune_tank" }, option.CarriedParts);
        Assert.Equal("Gus", option.Name);
        Assert.Equal(5UL, option.WorkerId);
    }

    [Fact]
    public void Golem_with_null_or_short_parts_gets_empty_slots_and_is_listed_without_carried_parts()
    {
        var golem = new WorkerSnapshot { Id = 6, Species = "cobble_golem", Name = "Bare", X = 124, Y = 129, Stage = "standard", Parts = null! };

        var option = Assert.Single(ShrineMenu.Golems(Db, [golem], Inv()));
        Assert.Equal(new[] { "", "" }, option.Slots);
        Assert.Empty(option.CarriedParts);
    }

    [Fact]
    public void Golems_exclude_organic_workers_far_workers_and_unknown_species()
    {
        var workers = new[]
        {
            Worker(1, "treant", "sproutling"),
            Worker(2, "cobble_golem", "standard", x: 140, y: 128),
            Worker(3, "unknown", "standard"),
        };

        Assert.Empty(ShrineMenu.Golems(Db, workers, Inv(("rune_tank", 1))));
    }
}
