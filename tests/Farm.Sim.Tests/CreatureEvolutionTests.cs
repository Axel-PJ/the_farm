using System.Text.RegularExpressions;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 5 (ADR-006): season counters, eligibility, Stage-3 branching, the Grove Shrine and the atomic EvolveCommand.</summary>
public sealed class CreatureEvolutionTests : IDisposable
{
    private static readonly ContentDatabase Db = Town_.Db;
    private const int SeasonDays = 2;
    private const int Step = 20;
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static Town_ Farmstead() => new(new World(SeasonDays));

    /// <summary>A treant living in a claimed loam patch beside a stocked stockpile (so it stays fed and housed).</summary>
    private static (Entity Worker, Entity Home) Settle(Town_ t, string species = "treant", bool housed = true, bool fed = true)
    {
        if (fed) { t.Stock(20, 20); t.Store("wheat", 40); t.Store("sunberry_jam", 40); }
        var w = t.Worker(species, 10, 10);
        var home = t.Habitat(species == "treant" ? "loam_patch" : "lantern_roost", 12, 10);
        if (housed)
        {
            var hs = Habitats.GetState(home); hs.Occupant = w.Id; Habitats.SetState(home, hs);
            var ws = Workers.GetState(w); ws.Home = home.Id; Workers.SetState(w, ws);
        }
        return (w, home);
    }

    private static void StepUntilDay(Town_ t, int day, TimeFlags flags = TimeFlags.All)
    {
        while (t.World.Clock.Day < day) t.Loop.Step(Step, flags);
    }

    /// <summary>Roofs the whole farmstead (worker, habitat and stockpile) so every tick it spends there counts as indoor.</summary>
    private static void Roof(World w)
    {
        for (var x = 8; x <= 24; x++) for (var y = 8; y <= 24; y++) w.SetTile(x, y, new Tile(1, Tile.IndoorFlag));
    }

    private static WorkerState Edit(Entity w, Action<WorkerState> f)
    {
        var s = Workers.GetState(w); f(s); Workers.SetState(w, s); return s;
    }

    // ------------------------------------------------------------------ content

    [Fact]
    public void Content_DefinesTreantBranchesAndLinearMoth()
    {
        var treant = Db.Species["treant"].Stages;
        Assert.Equal(["sproutling", "sapling", "treant_mature"], treant.Select(s => s.Id));
        Assert.Equal(["elder_oak_treant", "bonsai_treant"], treant[2].Branches.Select(b => b.Id));
        Assert.Equal(["outdoor", "indoor"], treant[2].Branches.Select(b => b.When.Environment));
        Assert.Equal(["mothling", "lantern_moth", "luna_weaver"], Db.Species["lantern_moth"].Stages.Select(s => s.Id));
        Assert.All(Db.Species["lantern_moth"].Stages.Skip(1), s => Assert.Empty(s.Branches));
        Assert.Single(Db.Species["cobble_golem"].Stages);
    }

    [Fact]
    public void Effective_MergesStagesInOrder()
    {
        var sapling = Db.EffectiveSpecies("treant", "sapling");
        Assert.Equal(0.8, sapling.Capabilities["mill"]);
        Assert.Equal(6, sapling.Stats.Carry);
        Assert.Equal(1.2, sapling.Stats.WorkSpeed);

        var oak = Db.EffectiveSpecies("treant", "elder_oak_treant");
        Assert.Equal(0.8, oak.Capabilities["mill"]);          // keeps stage-2 jobs
        Assert.True(oak.Capabilities.ContainsKey("haul_heavy"));
        Assert.Equal(1.4, oak.Stats.WorkSpeed);
        Assert.Equal(8, oak.Stats.Carry);

        var bonsai = Db.EffectiveSpecies("treant", "bonsai_treant");
        Assert.Equal(1.5, bonsai.Capabilities["tend"]);       // overwrites 1.25
        Assert.True(bonsai.Capabilities.ContainsKey("prune"));
        Assert.False(bonsai.Capabilities.ContainsKey("haul_heavy"));
        Assert.Contains("indoor", bonsai.Environments);
        Assert.Equal(6, bonsai.Stats.Carry);

        Assert.Equal(4.3, Db.EffectiveSpecies("lantern_moth", "lantern_moth").Stats.MoveSpeed);
        var luna = Db.EffectiveSpecies("lantern_moth", "luna_weaver");
        Assert.True(luna.Capabilities.ContainsKey("brew") && luna.Capabilities.ContainsKey("weave"));
        Assert.Equal(1.4, luna.Stats.WorkSpeed);
        Assert.Equal(4.3, luna.Stats.MoveSpeed);

        Assert.Same(Db.Species["treant"], Db.EffectiveSpecies("treant", "sproutling"));
        // The base species is never mutated by merging.
        Assert.False(Db.Species["treant"].Capabilities.ContainsKey("mill"));
        Assert.Equal(4, Db.Species["treant"].Stats.Carry);
    }

    [Theory]
    [InlineData("\"min_age_seasons\": 3, \"fed_ratio\": 0.8, \"habitat_ratio\": 0.8, \"treat_item\": \"heartwood_mulch\"", "\"min_age_seasons\": 3, \"fed_ratio\": 1.5, \"habitat_ratio\": 0.8, \"treat_item\": \"heartwood_mulch\"")]
    [InlineData("\"treat_item\": \"heartwood_mulch\"", "\"treat_item\": \"nope\"")]
    [InlineData("\"environment\": \"indoor\"", "\"environment\": \"outdoor\"")]
    [InlineData("\"carry\": 6 }, \"sprite\": \"treant_sapling\"", "\"flying\": 6 }, \"sprite\": \"treant_sapling\"")]
    public void Validator_RejectsBadEvolutionStages(string from, string to)
    {
        var src = ContentLoader.KnownFiles.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        Assert.Contains(from, src[ContentLoader.SpeciesFile]);
        src[ContentLoader.SpeciesFile] = src[ContentLoader.SpeciesFile].Replace(from, to);
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));
    }

    // ------------------------------------------------------------------ counters + eligibility

    [Fact]
    public void FullSeasonFedAndHoused_BecomesEligibleForSapling_AndResetsCounters()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        StepUntilDay(t, SeasonDays + 1);

        var s = t.State(w);
        Assert.Equal(1, s.AgeSeasons);
        Assert.Equal("sapling", s.EligibleStage);
        Assert.Equal("sproutling", s.StageId); // eligible, not evolved: the ritual is the player's call
        Assert.Equal(0, s.DaysTrackedThisSeason);
        Assert.Equal(0, s.DaysFedThisSeason);
        Assert.Equal(0, s.DaysHousedThisSeason);
        Assert.Contains(t.World.Ledger, l => l.Kind == LedgerKinds.EvolutionReady && l.Subject == "sapling");
    }

    [Fact]
    public void SeasonCounters_FreezeWhileTheCalendarIsFrozen()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        var steps = 3 * WorldClock.TicksPerDay / Step;
        for (var i = 0; i < steps; i++) t.Loop.Step(Step, TimeFlags.TimeOfDay); // offline: time of day only
        var s = t.State(w);
        Assert.Equal(1, t.World.Clock.Day);
        Assert.Equal(0, s.AgeSeasons);
        Assert.Equal(0, s.DaysTrackedThisSeason);
        Assert.Empty(s.EnvTicksThisSeason);
        Assert.Equal("", s.EligibleStage);

        // ...and they resume once the calendar moves again.
        t.Loop.Step(Step);
        Assert.Equal(Step, t.State(w).EnvTicksThisSeason.Values.Sum());
    }

    [Fact]
    public void OfflineSeasonSpan_DoesNotAgeCreatures()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        StepUntilDay(t, SeasonDays + 1, TimeFlags.All); // one real season
        var before = t.State(w).AgeSeasons;
        for (var i = 0; i < 5 * WorldClock.TicksPerDay / Step; i++) t.Loop.Step(Step, TimeFlags.TimeOfDay);
        Assert.Equal(before, t.State(w).AgeSeasons);
    }

    [Fact]
    public void BelowEightyPercentHoused_StaysPending_ButStillAges()
    {
        var t = Farmstead();
        var (w, _) = Settle(t, housed: false);
        StepUntilDay(t, SeasonDays + 1);
        var s = t.State(w);
        Assert.Equal(1, s.AgeSeasons);
        Assert.Equal("", s.EligibleStage);
    }

    [Fact]
    public void BelowEightyPercentFed_StaysPending()
    {
        var t = Farmstead();
        var (w, _) = Settle(t, fed: false); // no food anywhere: napping all season
        StepUntilDay(t, SeasonDays + 1);
        Assert.Equal("", t.State(w).EligibleStage);
    }

    [Fact]
    public void EligibilityRatiosAreInclusiveAtEightyPercent()
    {
        // The final day of a season is folded in at the turn: 4 of 5 fed days (0.8) qualifies, 3 of 5 (0.6) does not.
        foreach (var (fedBefore, expected) in new[] { (3, "sapling"), (2, "") })
        {
            var t = Farmstead();
            var (w, _) = Settle(t);
            t.World.Clock.Restore(SeasonDays, WorldClock.TicksPerDay - 10, 0);
            Edit(w, s => { s.EvoLastDay = SeasonDays; s.DaysTrackedThisSeason = 4; s.DaysFedThisSeason = fedBefore; s.DaysHousedThisSeason = 4; });
            t.Loop.Step(Step);
            Assert.Equal(SeasonDays + 1, t.World.Clock.Day);
            Assert.Equal(expected, t.State(w).EligibleStage);
        }
    }

    [Fact]
    public void MidSeasonArrival_DoesNotGetAgeUntilAFullSeason()
    {
        var t = Farmstead();
        Settle(t);
        StepUntilDay(t, 2); // arrive on the second day of a two-day season
        var late = t.Worker("treant", 14, 10);
        StepUntilDay(t, SeasonDays + 1);
        Assert.Equal(0, t.State(late).AgeSeasons);
        Assert.Equal("", t.State(late).EligibleStage);
    }

    [Fact]
    public void SecondStage_NeedsThreeSeasonsOfAge()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        Edit(w, s => { s.StageId = "sapling"; s.AgeSeasons = 1; });
        StepUntilDay(t, SeasonDays + 1);       // age 2 -> still short of 3
        Assert.Equal("", t.State(w).EligibleStage);
        StepUntilDay(t, 2 * SeasonDays + 1);   // age 3
        Assert.Equal(3, t.State(w).AgeSeasons);
        Assert.Equal("treant_mature", t.State(w).EligibleStage);
    }

    // ------------------------------------------------------------------ branching

    [Fact]
    public void LeadingBranch_MajorityWins_TieGoesToOutdoor()
    {
        var stage3 = Db.Species["treant"].Stages[2];
        string Lead(int outdoor, int indoor) =>
            SpeciesEvolution.LeadingBranch(stage3, new Dictionary<string, int> { ["outdoor"] = outdoor, ["indoor"] = indoor })!.Id;
        Assert.Equal("elder_oak_treant", Lead(10, 9));
        Assert.Equal("bonsai_treant", Lead(9, 10));
        Assert.Equal("elder_oak_treant", Lead(7, 7));
        Assert.Equal("elder_oak_treant", Lead(0, 0));
        Assert.Equal("bonsai_treant", Lead(0, 1));
        // Declaration order must not matter for the tie-break.
        var reversed = new StageDef { Branches = [.. stage3.Branches.AsEnumerable().Reverse()] };
        Assert.Equal("elder_oak_treant", SpeciesEvolution.LeadingBranch(reversed, new Dictionary<string, int> { ["outdoor"] = 4, ["indoor"] = 4 })!.Id);
    }

    [Fact]
    public void IndoorSapling_LeadsTowardBonsai_OutdoorTowardOak()
    {
        foreach (var (indoor, expected) in new[] { (true, "bonsai_treant"), (false, "elder_oak_treant") })
        {
            var t = Farmstead();
            var (w, _) = Settle(t);
            Edit(w, s => { s.StageId = "sapling"; s.AgeSeasons = 2; });
            if (indoor)
                Roof(t.World);
            // Keep it awake and in place for the whole season (no home pull at night).
            Edit(w, s => s.Home = default);
            StepUntilDay(t, SeasonDays + 1);
            Assert.Equal(expected, t.State(w).LeadingBranch);
        }
    }

    [Fact]
    public void BranchPreview_ReportsGrowingTowardWhenEligibleCreatureShiftsEnvironment()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        Edit(w, s => { s.StageId = "sapling"; s.AgeSeasons = 2; });
        StepUntilDay(t, SeasonDays + 1);
        Assert.Equal("treant_mature", t.State(w).EligibleStage);
        Assert.Equal("elder_oak_treant", t.State(w).LeadingBranch);
        Assert.Contains(t.World.Ledger, l => l.Message.Contains("elder_oak_treant"));

        // Next season it stays eligible but the leading branch follows where it actually lived.
        Roof(t.World);
        Edit(w, s => s.Home = default);
        StepUntilDay(t, 2 * SeasonDays + 1);
        Assert.Equal("treant_mature", t.State(w).EligibleStage);
        Assert.Equal("bonsai_treant", t.State(w).LeadingBranch);
        Assert.Contains(t.World.Ledger, l => l.Message.Contains("growing toward bonsai_treant"));
    }

    // ------------------------------------------------------------------ shrine

    [Fact]
    public void GroveShrine_IsPlacedOnceAndSurvivesSaves()
    {
        var w = new World();
        var shrine = Landmarks.EnsureGroveShrine(w);
        Assert.Same(shrine, Landmarks.EnsureGroveShrine(w));
        Assert.Single(w.Entities, Landmarks.IsGroveShrine);

        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(w, "h");
        var loaded = new SaveStore(Path.Combine(_dir, "save")).Load().World;
        var back = Assert.Single(loaded.Entities, Landmarks.IsGroveShrine);
        Assert.Equal((shrine.X, shrine.Y, shrine.Id), (back.X, back.Y, back.Id));
        Assert.Same(back, Landmarks.EnsureGroveShrine(loaded)); // an existing shrine is never duplicated
    }

    [Fact]
    public void GroveShrine_CannotBeBuiltOverAndBlocksPaths()
    {
        var t = Farmstead();
        var shrine = Landmarks.EnsureGroveShrine(t.World);
        Assert.Null(Workstations.Place(t.World, Db, "mill", shrine.X, shrine.Y));
        Assert.Null(Stockpiles.Create(t.World, Db, shrine.X - 1, shrine.Y, 3, 1));
        Assert.Null(Habitats.Place(t.World, Db, "loam_patch", shrine.X, shrine.Y));
        t.Engine.Paths.Sync(t.World, Db);
        Assert.False(t.Engine.Paths.Walkable(shrine.X, shrine.Y));
    }

    [Fact]
    public void GameServer_PlacesTheShrineForNewAndLegacyWorlds_AndReplicatesFlags()
    {
        var world = new World(Db.Config.DaysPerSeason);
        var opt = new ServerOptions { StartingTreasury = 500 };
        using var h = new SoloHost(world, Db, "client-secret-number-0001-abcdef", "tester", opt);
        for (var i = 0; i < 10 && h.Client.State != ClientState.Connected; i++) h.Step();
        Assert.Single(world.Entities, Landmarks.IsGroveShrine);

        var worker = Workers.Spawn(world, Db, "treant", 129, 129);
        Edit(worker, s => { s.EligibleStage = "sapling"; s.StageId = "sproutling"; });
        for (var i = 0; i < 12; i++) h.Step();
        var snap = Assert.Single(h.Client.Workers);
        Assert.Equal("sproutling", snap.Stage);
        Assert.Equal("sapling", snap.EligibleStage);
        Assert.Equal("", snap.LeadingBranch);

        Edit(worker, s => { s.StageId = "sapling"; s.EligibleStage = "treant_mature"; s.LeadingBranch = "bonsai_treant"; });
        for (var i = 0; i < 12; i++) h.Step();
        snap = Assert.Single(h.Client.Workers);
        Assert.Equal(("sapling", "treant_mature", "bonsai_treant"), (snap.Stage, snap.EligibleStage, snap.LeadingBranch));
    }

    // ------------------------------------------------------------------ EvolveCommand

    private sealed class Ritual
    {
        public Town_ Town { get; } = Farmstead();
        public Entity Shrine { get; }
        public Entity Player { get; }
        public Entity Worker { get; }
        public Inventory Pack { get; } = new(8);

        public Ritual(string species = "treant", string eligibleFor = "sapling", string stage = "sproutling", string leading = "")
        {
            Shrine = Landmarks.EnsureGroveShrine(Town.World);
            Player = Town.World.Spawn("player", null, Shrine.X + 1, Shrine.Y);
            Worker = Town.Worker(species, Shrine.X, Shrine.Y + 2);
            Edit(Worker, s => { s.StageId = stage; s.EligibleStage = eligibleFor; s.LeadingBranch = leading; });
        }

        public EvolveResult Run(Entity? worker = null, Inventory? pack = null, Entity? player = null)
        {
            EvolveResult? result = null;
            Town.Loop.Enqueue(new EvolveCommand(Db, (player ?? Player).Id, (worker ?? Worker).Id, Shrine.Id, pack ?? Pack, "Axel", r => result = r));
            Town.Loop.Step();
            return result!.Value;
        }
    }

    [Fact]
    public void Evolve_ConsumesTheTreat_AdvancesStage_AndLogsToTheLedger()
    {
        var r = new Ritual();
        r.Pack.Add(Db, "rich_mulch", 2);
        var res = r.Run();
        Assert.Equal(new EvolveResult(EvolveStatus.Ok, "sapling"), res);
        Assert.Equal(1, r.Pack.Count("rich_mulch"));
        var s = Workers.GetState(r.Worker);
        Assert.Equal("sapling", s.StageId);
        Assert.Equal("", s.EligibleStage);
        var entry = Assert.Single(r.Town.World.Ledger, l => l.Kind == LedgerKinds.Evolved);
        Assert.Contains("by Axel", entry.Message);
        Assert.Equal("sapling", entry.Subject);
        Assert.True(Db.EffectiveSpecies("treant", s.StageId).Capabilities.ContainsKey("mill"));
        Assert.Equal(EvolveStatus.NotEligible, r.Run().Status); // can't evolve twice from one eligibility
    }

    [Fact]
    public void Evolve_Stage3UsesTheLeadingBranch_AndTheStage3Treat()
    {
        var r = new Ritual(eligibleFor: "treant_mature", stage: "sapling", leading: "bonsai_treant");
        r.Pack.Add(Db, "rich_mulch", 1);
        Assert.Equal(EvolveStatus.MissingTreat, r.Run().Status); // the stage-2 treat is not the stage-3 treat
        r.Pack.Add(Db, "heartwood_mulch", 1);
        var res = r.Run();
        Assert.Equal(new EvolveResult(EvolveStatus.Ok, "bonsai_treant"), res);
        Assert.Equal(0, r.Pack.Count("heartwood_mulch"));
        Assert.Equal(1, r.Pack.Count("rich_mulch"));
        Assert.Equal("bonsai_treant", Workers.GetState(r.Worker).StageId);
        Assert.True(Db.EffectiveSpecies("treant", "bonsai_treant").Capabilities.ContainsKey("prune"));
    }

    [Fact]
    public void Evolve_LinearMothChain()
    {
        var r = new Ritual("lantern_moth", "lantern_moth", "mothling");
        r.Pack.Add(Db, "moon_nectar", 1);
        Assert.True(r.Run().Ok);
        Edit(r.Worker, s => s.EligibleStage = "luna_weaver");
        r.Pack.Add(Db, "starlight_nectar", 1);
        Assert.Equal("luna_weaver", r.Run().NewStage);
        Edit(r.Worker, s => s.EligibleStage = "luna_weaver");
        Assert.Equal(EvolveStatus.NotEligible, r.Run().Status); // end of the line
    }

    [Fact]
    public void Evolve_OutOfRange_ConsumesNothing()
    {
        var r = new Ritual();
        r.Pack.Add(Db, "rich_mulch", 1);
        r.Player.X = r.Shrine.X + 4;
        Assert.Equal(EvolveStatus.OutOfRange, r.Run().Status);
        r.Player.X = r.Shrine.X + 3; // exactly at range is fine for the player...
        r.Worker.Y = r.Shrine.Y + 4; // ...but not for the creature
        Assert.Equal(EvolveStatus.OutOfRange, r.Run().Status);
        Assert.Equal(1, r.Pack.Count("rich_mulch"));
        Assert.Equal("sproutling", Workers.GetState(r.Worker).StageId);
        r.Worker.Y = r.Shrine.Y + 3;
        Assert.True(r.Run().Ok);
    }

    [Fact]
    public void Evolve_Rejections_ConsumeNothingAndChangeNothing()
    {
        var r = new Ritual();
        r.Pack.Add(Db, "rich_mulch", 1);

        Assert.Equal(EvolveStatus.NoPlayer, Run(r, new Entity(new EntityId(9999), "player", null, 0, 0)));
        var bystander = r.Town.World.Spawn("stockpile", null, r.Shrine.X, r.Shrine.Y + 1);
        Assert.Equal(EvolveStatus.NotAWorker, r.Run(worker: bystander).Status);

        EvolveResult? res = null;
        r.Town.Loop.Enqueue(new EvolveCommand(Db, r.Player.Id, r.Worker.Id, bystander.Id, r.Pack, null, x => res = x));
        r.Town.Loop.Step();
        Assert.Equal(EvolveStatus.NotAShrine, res!.Value.Status);

        Edit(r.Worker, s => s.EligibleStage = "");
        Assert.Equal(EvolveStatus.NotEligible, r.Run().Status);
        Edit(r.Worker, s => s.EligibleStage = "treant_mature"); // eligible for the wrong stage
        Assert.Equal(EvolveStatus.NotEligible, r.Run().Status);

        Assert.Equal(1, r.Pack.Count("rich_mulch"));
        Assert.DoesNotContain(r.Town.World.Ledger, l => l.Kind == LedgerKinds.Evolved);
        Assert.Equal("sproutling", Workers.GetState(r.Worker).StageId);

        static EvolveStatus Run(Ritual r, Entity player)
        {
            EvolveResult? res = null;
            r.Town.Loop.Enqueue(new EvolveCommand(Db, player.Id, r.Worker.Id, r.Shrine.Id, r.Pack, null, x => res = x));
            r.Town.Loop.Step();
            return res!.Value.Status;
        }
    }

    [Fact]
    public void Evolve_SingleTreat_CannotBeSpentByTwoCommandsInOneTick()
    {
        var r = new Ritual();
        var second = r.Town.Worker("treant", r.Shrine.X - 1, r.Shrine.Y + 1);
        Edit(second, s => s.EligibleStage = "sapling");
        r.Pack.Add(Db, "rich_mulch", 1);

        var results = new List<EvolveStatus>();
        foreach (var w in new[] { r.Worker, second })
            r.Town.Loop.Enqueue(new EvolveCommand(Db, r.Player.Id, w.Id, r.Shrine.Id, r.Pack, null, x => results.Add(x.Status)));
        r.Town.Loop.Step(); // both apply in the same ApplyCommands phase

        Assert.Equal([EvolveStatus.Ok, EvolveStatus.MissingTreat], results);
        Assert.Equal(0, r.Pack.Count("rich_mulch"));
        Assert.Equal("sapling", Workers.GetState(r.Worker).StageId);
        Assert.Equal("sproutling", Workers.GetState(second).StageId);
        Assert.Equal("sapling", Workers.GetState(second).EligibleStage); // still pending, nothing lost
    }

    [Fact]
    public void Evolve_TreatCannotBeBorrowedFromOtherInventories()
    {
        var r = new Ritual();
        var other = new Inventory(8);
        other.Add(Db, "rich_mulch", 1);
        Assert.Equal(EvolveStatus.MissingTreat, r.Run().Status); // the pack is empty
        Assert.Equal(1, other.Count("rich_mulch"));
        Assert.True(r.Run(pack: other).Ok);
        Assert.Equal(0, other.Count("rich_mulch"));
    }

    // ------------------------------------------------------------------ save / load

    [Fact]
    public void EvolutionState_RoundTripsThroughSaveAndLoad()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        Landmarks.EnsureGroveShrine(t.World);
        Edit(w, s => { s.StageId = "sapling"; s.AgeSeasons = 2; });
        StepUntilDay(t, SeasonDays + 1);
        for (var i = 0; i < 100; i++) t.Loop.Step(Step); // some env ticks into the next season
        Edit(w, s => { s.DaysFedThisSeason = 1; s.DaysHousedThisSeason = 1; s.DaysTrackedThisSeason = 1; });
        var before = t.State(w);
        Assert.Equal("treant_mature", before.EligibleStage);
        Assert.NotEmpty(before.EnvTicksThisSeason);

        var path = Path.Combine(_dir, "evo");
        new SaveStore(path).Save(t.World, Db.Hash);
        var loaded = new SaveStore(path).Load(SeasonDays).World;
        var after = Workers.GetState(Assert.Single(loaded.Entities, Workers.IsWorker));

        Assert.Equal(before.StageId, after.StageId);
        Assert.Equal(before.AgeSeasons, after.AgeSeasons);
        Assert.Equal(before.EvoLastDay, after.EvoLastDay);
        Assert.Equal(before.DaysTrackedThisSeason, after.DaysTrackedThisSeason);
        Assert.Equal(before.DaysFedThisSeason, after.DaysFedThisSeason);
        Assert.Equal(before.DaysHousedThisSeason, after.DaysHousedThisSeason);
        Assert.Equal(before.EligibleStage, after.EligibleStage);
        Assert.Equal(before.LeadingBranch, after.LeadingBranch);
        Assert.Equal(before.EnvTicksThisSeason, after.EnvTicksThisSeason);
        Assert.Single(loaded.Entities, Landmarks.IsGroveShrine);
        Assert.Equal(t.World.Ledger.Count, loaded.Ledger.Count);
    }

    [Fact]
    public void LoadedSave_ContinuesTheSeasonWhereItLeftOff()
    {
        var t = Farmstead();
        var (w, _) = Settle(t);
        StepUntilDay(t, 2); // mid-season: one tracked day
        var path = Path.Combine(_dir, "mid");
        new SaveStore(path).Save(t.World, Db.Hash);
        var t2 = new Town_(new SaveStore(path).Load(SeasonDays).World);
        var w2 = Assert.Single(t2.World.Entities, Workers.IsWorker);
        Assert.Equal(t.State(w).DaysTrackedThisSeason, t2.State(w2).DaysTrackedThisSeason);
        StepUntilDay(t2, SeasonDays + 1);
        Assert.Equal(1, t2.State(w2).AgeSeasons);
    }

    [Fact]
    public void M1WorkerState_LoadsWithEvolutionDefaults()
    {
        var e = new Entity(new EntityId(5), "worker", "treant", 1, 1)
        {
            Data = System.Text.Json.Nodes.JsonNode.Parse("{\"species\":\"treant\",\"name\":\"Moss\",\"age_days\":4,\"stage_id\":\"sproutling\"}")!.AsObject(),
        };
        var s = Workers.GetState(e);
        Assert.Equal(0, s.AgeSeasons);
        Assert.Equal(0, s.EvoLastDay);
        Assert.Equal("", s.EligibleStage);
        Assert.Empty(s.EnvTicksThisSeason);
    }

    [Fact]
    public void Constructs_NeverEvolve_AndKeepM1Staging()
    {
        var t = Farmstead();
        var golem = t.Worker("cobble_golem", 10, 10);
        StepUntilDay(t, 2 * SeasonDays + 1);
        var s = t.State(golem);
        Assert.Equal("standard", s.StageId);
        Assert.Equal(0, s.AgeSeasons);
        Assert.Equal("", s.EligibleStage);
    }
}
