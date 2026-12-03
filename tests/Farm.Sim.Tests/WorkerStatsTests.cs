using Farm.Sim.Content;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 6 (#67): pure golem stat calculation from (species, stage, parts) and WorkerState.Parts.</summary>
public sealed class WorkerStatsTests
{
    private static readonly ContentDatabase Db = Town_.Db;
    private const string Golem = "cobble_golem";
    private const string Standard = "standard";

    private static WorkerStats Golem_(params string[] parts) => WorkerStatsCalc.Compute(Db, Golem, Standard, parts);

    [Fact]
    public void Golem_NoParts_ReturnsBaseStats()
    {
        var expected = new WorkerStats(0.7, 2.2, 10, 8, 0.5);
        Assert.Equal(expected, Golem_());
        Assert.Equal(expected, Golem_("", ""));
    }

    [Fact]
    public void Golem_BrassCoreOnly_OverridesWorkSpeed()
    {
        var r = Golem_("brass_core", "");
        Assert.Equal(0.85, r.WorkSpeed, 6);
        Assert.Equal(2.2, r.MoveSpeed, 6);
        Assert.Equal(10, r.Carry);
        Assert.Equal(8, r.Tank, 6);
        Assert.Equal(0.5, r.BurnPerHour, 6);
    }

    [Fact]
    public void Golem_MossTreadsOnlyInSecondSlot_OverridesMoveSpeed()
    {
        var r = Golem_("", "moss_treads");
        Assert.Equal(new WorkerStats(0.7, 2.6, 10, 8, 0.5), r);
    }

    [Fact]
    public void Golem_RuneTankOnly_OverridesTankAndBurn()
    {
        var r = Golem_("rune_tank", "");
        Assert.Equal(new WorkerStats(0.7, 2.2, 10, 12, 0.4), r);
    }

    [Fact]
    public void Golem_BrassCoreAndMossTreads_CombineAcrossStats()
    {
        Assert.Equal(new WorkerStats(0.85, 2.6, 10, 8, 0.5), Golem_("brass_core", "moss_treads"));
    }

    [Fact]
    public void Golem_RuneTankAndBrassCore_CombineAcrossStats()
    {
        Assert.Equal(new WorkerStats(0.85, 2.2, 10, 12, 0.4), Golem_("rune_tank", "brass_core"));
    }

    [Fact]
    public void Golem_DuplicatePart_DoesNotStack()
    {
        // Absolute overrides: the same part in both slots yields the same stats as in one slot.
        Assert.Equal(new WorkerStats(0.85, 2.2, 10, 8, 0.5), Golem_("brass_core", "brass_core"));
    }

    [Fact]
    public void Golem_UnknownPart_IsIgnored()
    {
        Assert.Equal(Golem_(), Golem_("nope", ""));
        Assert.Equal(Golem_("brass_core", ""), Golem_("brass_core", "nope"));
    }

    [Fact]
    public void Golem_NullParts_ReturnsBase()
    {
        Assert.Equal(Golem_(), WorkerStatsCalc.Compute(Db, Golem, Standard, null));
    }

    [Fact]
    public void Golem_OneEntryList_UsesOnlyThatSlot()
    {
        Assert.Equal(new WorkerStats(0.85, 2.2, 10, 8, 0.5), WorkerStatsCalc.Compute(Db, Golem, Standard, ["brass_core"]));
    }

    [Fact]
    public void Golem_ThreeEntryList_ThirdEntryIgnored()
    {
        var r = WorkerStatsCalc.Compute(Db, Golem, Standard, ["", "", "moss_treads"]);
        Assert.Equal(Golem_(), r);
        Assert.Equal(Golem_("brass_core", "moss_treads"), WorkerStatsCalc.Compute(Db, Golem, Standard, ["brass_core", "moss_treads", "rune_tank"]));
    }

    [Fact]
    public void Organic_IgnoresParts()
    {
        foreach (var organic in new[] { "treant", "lantern_moth" })
        {
            var stage = Db.Species[organic].Stages[0].Id;
            var none = WorkerStatsCalc.Compute(Db, organic, stage, []);
            var fitted = WorkerStatsCalc.Compute(Db, organic, stage, ["brass_core", "moss_treads"]);
            Assert.Equal(none, fitted);
            Assert.Equal(0, fitted.Tank);
            Assert.Equal(0, fitted.BurnPerHour);
        }
    }

    [Fact]
    public void EveryEvolutionStage_WithNoParts_MatchesEffectiveSpecies()
    {
        foreach (var speciesId in new[] { "treant", "lantern_moth" })
        {
            var species = Db.Species[speciesId];
            var stageIds = species.Stages.Select(s => s.Id)
                .Concat(species.Stages.SelectMany(s => s.Branches.Select(b => b.Id)))
                .ToList();
            Assert.NotEmpty(stageIds);

            foreach (var stageId in stageIds)
            {
                var eff = Db.EffectiveSpecies(speciesId, stageId);
                var r = WorkerStatsCalc.Compute(Db, speciesId, stageId, []);
                Assert.True(eff.Stats.WorkSpeed == r.WorkSpeed, $"{speciesId}/{stageId} work_speed");
                Assert.True(eff.Stats.MoveSpeed == r.MoveSpeed, $"{speciesId}/{stageId} move_speed");
                Assert.Equal(eff.Stats.Carry, r.Carry);
                Assert.Equal(eff.Upkeep.Power?.Tank ?? 0, r.Tank);
                Assert.Equal(eff.Upkeep.Power?.BurnPerHour ?? 0, r.BurnPerHour);
            }
        }
    }

    [Fact]
    public void Compute_IsDeterministic_AndDoesNotMutateInputs()
    {
        var parts = new[] { "brass_core", "moss_treads" };
        var a = WorkerStatsCalc.Compute(Db, Golem, Standard, parts);
        var b = WorkerStatsCalc.Compute(Db, Golem, Standard, parts);
        Assert.Equal(a, b);
        Assert.Equal(["brass_core", "moss_treads"], parts);
        Assert.Equal(0.7, Db.Species[Golem].Stats.WorkSpeed, 6);
    }

    [Fact]
    public void Spawned_Golem_HasTwoEmptyPartSlots()
    {
        var town = new Town_();
        var worker = town.Worker(Golem, 1, 1);
        Assert.Equal(2, Workers.GetState(worker).Parts.Length);
        Assert.Equal(["", ""], Workers.GetState(worker).Parts);
    }

    [Fact]
    public void Parts_SurviveWorkerStateRoundTrip()
    {
        var town = new Town_();
        var worker = town.Worker(Golem, 1, 1);
        var state = Workers.GetState(worker);
        state.Parts = ["brass_core", "moss_treads"];
        Workers.SetState(worker, state);
        Assert.Equal(["brass_core", "moss_treads"], Workers.GetState(worker).Parts);
    }

    [Fact]
    public void WorkerState_DefaultParts_AreTwoEmptySlots()
    {
        Assert.Equal(["", ""], new WorkerState().Parts);
    }
}
