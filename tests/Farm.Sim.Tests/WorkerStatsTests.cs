using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 6 (#67): pure golem stat calculation from (species, stage, parts) and WorkerState.Parts.</summary>
public sealed class WorkerStatsTests
{
    private static readonly ContentDatabase Db = Town_.Db;
    private const string Golem = "cobble_golem";
    private const string Standard = "standard";
    private const string Treant = "treant";
    private const string ElderOak = "elder_oak_treant"; // evolution branch: work_speed 1.4, carry 8
    private const string Item = "copper_bar";

    /// <summary>The real content set, as file name to JSON text (the repo's content is never modified).</summary>
    private static Dictionary<string, string> RealSources()
    {
        var src = new Dictionary<string, string>();
        foreach (var f in ContentLoader.KnownFiles)
        {
            var p = Path.Combine(TestPaths.ContentDir, f);
            if (File.Exists(p)) src[f] = File.ReadAllText(p);
        }
        return src;
    }

    /// <summary>
    /// The real content with a keepsake added to <paramref name="speciesId"/> in memory. <paramref name="editSpecies"/>
    /// may change the species first (e.g. a higher base carry for the rounding cases).
    /// </summary>
    private static ContentDatabase WithKeepsake(string speciesId, string keepsakeJson, Action<JsonObject>? editSpecies = null)
    {
        var src = RealSources();
        var species = JsonNode.Parse(src[ContentLoader.SpeciesFile])!.AsArray();
        var sp = species.Single(n => n!["id"]!.GetValue<string>() == speciesId)!.AsObject();
        editSpecies?.Invoke(sp);
        sp["keepsake"] = JsonNode.Parse(keepsakeJson);
        src[ContentLoader.SpeciesFile] = species.ToJsonString();
        return ContentLoader.Load(src);
    }

    // Item is "copper_bar" (see Item above). Each database is the real content plus one in-memory keepsake.
    private static readonly ContentDatabase TreantWorkKeepsake = WithKeepsake(Treant, """{"item":"copper_bar","stat_mods":{"work_speed":1.1}}""");
    private static readonly ContentDatabase GolemWorkKeepsake = WithKeepsake(Golem, """{"item":"copper_bar","stat_mods":{"work_speed":1.1}}""");
    private static readonly ContentDatabase GolemMoveKeepsake = WithKeepsake(Golem, """{"item":"copper_bar","stat_mods":{"move_speed":1.1}}""");
    private static readonly ContentDatabase GolemCarryKeepsake = WithKeepsake(Golem, """{"item":"copper_bar","stat_mods":{"carry":1.1}}""");
    private static readonly ContentDatabase GolemCarry20Keepsake = WithKeepsake(Golem, """{"item":"copper_bar","stat_mods":{"carry":1.15}}""",
        sp => sp["stats"]!.AsObject()["carry"] = 20);

    /// <summary>Every stage id of a species, branches included.</summary>
    private static IEnumerable<string> AllStageIds(SpeciesDef species) =>
        species.Stages.Select(s => s.Id).Concat(species.Stages.SelectMany(s => s.Branches.Select(b => b.Id)));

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

    // ---- M2.5 keepsakes (ticket B): bonus after stage and parts, rounding, and no-keepsake invariants ----

    [Fact]
    public void NoKeepsake_EverySpeciesAndStage_KeepsStatsAndCachedInstance()
    {
        foreach (var (speciesId, species) in Db.Species)
            foreach (var stageId in AllStageIds(species))
            {
                // Real content has no keepsake for any species, so a held item changes nothing.
                Assert.Equal(WorkerStatsCalc.Compute(Db, speciesId, stageId, null), WorkerStatsCalc.Compute(Db, speciesId, stageId, null, Item));
                var state = new WorkerState { Species = speciesId, StageId = stageId, KeepsakeItem = Item };
                Assert.Same(Db.EffectiveSpecies(speciesId, stageId), WorkerStatsCalc.EffectiveSpecies(Db, state));
            }
    }

    [Fact]
    public void Keepsake_OrganicEvolvedStage_BoostsOnlyItsStat()
    {
        // Passing null parts exercises the early return for non-constructs: the keepsake must still apply.
        var none = WorkerStatsCalc.Compute(TreantWorkKeepsake, Treant, ElderOak, null);
        var held = WorkerStatsCalc.Compute(TreantWorkKeepsake, Treant, ElderOak, null, Item);
        Assert.Equal(1.4 * 1.1, held.WorkSpeed, 6);
        Assert.Equal(none.MoveSpeed, held.MoveSpeed);
        Assert.Equal(none.Carry, held.Carry);
        Assert.Equal(none.Tank, held.Tank);
        Assert.Equal(none.BurnPerHour, held.BurnPerHour);
        Assert.Equal(none, WorkerStatsCalc.Compute(TreantWorkKeepsake, Treant, ElderOak, [], null));
    }

    [Fact]
    public void Keepsake_AfterGolemPart_MultipliesThePartStat()
    {
        var r = WorkerStatsCalc.Compute(GolemWorkKeepsake, Golem, Standard, ["brass_core", ""], Item);
        Assert.Equal(0.85 * 1.1, r.WorkSpeed, 6);
        Assert.Equal(2.2, r.MoveSpeed, 6);
        Assert.Equal(10, r.Carry);
        Assert.Equal(8, r.Tank, 6);
        Assert.Equal(0.5, r.BurnPerHour, 6);

        var moved = WorkerStatsCalc.Compute(GolemMoveKeepsake, Golem, Standard, ["", "moss_treads"], Item);
        Assert.Equal(2.6 * 1.1, moved.MoveSpeed, 6);
        Assert.Equal(0.7, moved.WorkSpeed, 6);
    }

    [Fact]
    public void Keepsake_CarryRounding_TenTimesOnePointOneIsEleven()
    {
        Assert.Equal(11, WorkerStatsCalc.Compute(GolemCarryKeepsake, Golem, Standard, null, Item).Carry);
    }

    [Fact]
    public void Keepsake_CarryRounding_TwentyTimesOnePointFifteenIsTwentyThree()
    {
        // Carry 20 is not in the real content, so the base is raised in memory. The epsilon keeps 20 * 1.15 at 23, not 22.
        Assert.Equal(23, WorkerStatsCalc.Compute(GolemCarry20Keepsake, Golem, Standard, null, Item).Carry);
    }

    [Fact]
    public void Keepsake_ItemNoLongerMatching_GivesNoBonus()
    {
        var none = WorkerStatsCalc.Compute(TreantWorkKeepsake, Treant, ElderOak, null);
        Assert.Equal(none, WorkerStatsCalc.Compute(TreantWorkKeepsake, Treant, ElderOak, null, "wheat"));
        Assert.Equal(none, WorkerStatsCalc.Compute(TreantWorkKeepsake, Treant, ElderOak, null, null));

        var stale = new WorkerState { Species = Treant, StageId = ElderOak, KeepsakeItem = "wheat" };
        Assert.Same(TreantWorkKeepsake.EffectiveSpecies(Treant, ElderOak), WorkerStatsCalc.EffectiveSpecies(TreantWorkKeepsake, stale));
    }

    [Fact]
    public void EffectiveSpecies_WithActiveKeepsake_CopiesKeepsakeAndBoostedStats()
    {
        var state = new WorkerState { Species = Treant, StageId = ElderOak, KeepsakeItem = Item };
        var eff = WorkerStatsCalc.EffectiveSpecies(TreantWorkKeepsake, state);
        Assert.NotSame(TreantWorkKeepsake.EffectiveSpecies(Treant, ElderOak), eff);
        Assert.Same(TreantWorkKeepsake.EffectiveSpecies(Treant, ElderOak).Keepsake, eff.Keepsake);
        Assert.Equal(1.4 * 1.1, eff.Stats.WorkSpeed, 6);
        Assert.Equal(8, eff.Stats.Carry);
    }

    [Fact]
    public void Keepsake_HeldThroughEvolution_BoostsEachStageItReaches()
    {
        var state = new WorkerState { Species = Treant, StageId = "sproutling", KeepsakeItem = Item };
        var sprout = WorkerStatsCalc.EffectiveSpecies(TreantWorkKeepsake, state);
        Assert.Equal(1.2 * 1.1, sprout.Stats.WorkSpeed, 6);
        state.StageId = ElderOak;
        Assert.Equal(1.4 * 1.1, WorkerStatsCalc.EffectiveSpecies(TreantWorkKeepsake, state).Stats.WorkSpeed, 6);
    }
}
