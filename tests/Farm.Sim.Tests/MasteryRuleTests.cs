using System.Text.Json.Nodes;
using Farm.Protocol.Client;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class MasteryRuleTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void PureDerivation_LevelsBonusesAndUnlocks_MatchThresholdsAndMilestones()
    {
        var world = new World { Seed = 42 };
        var player = world.Spawn("player", null, 10, 10);

        Assert.Equal(1, PlayerMasteries.GetLevel(Db, player, MasteryIds.Farming));
        Assert.Equal(MasteryBonuses.None, PlayerMasteries.ComputeBonuses(Db, player));
        Assert.False(PlayerMasteries.HasUnlock(Db, player, "sprinkler_basic"));

        // Reach level 2 (100 XP): unlocks fence & scarecrow, +5% double harvest
        var r2 = PlayerMasteries.AddXp(Db, player, MasteryIds.Farming, 100);
        Assert.True(r2.Applied);
        Assert.Equal(1, r2.OldLevel);
        Assert.Equal(2, r2.NewLevel);
        Assert.True(r2.LeveledUp);
        Assert.True(PlayerMasteries.HasUnlock(Db, player, "fence"));
        Assert.True(PlayerMasteries.HasUnlock(Db, player, "scarecrow"));
        Assert.False(PlayerMasteries.HasUnlock(Db, player, "sprinkler_basic"));
        Assert.Equal(0.05, PlayerMasteries.ComputeBonuses(Db, player).DoubleHarvestChance, precision: 6);

        // Reach level 4 (450 XP total): unlocks sprinkler_basic & star_corn, +10% double harvest
        PlayerMasteries.AddXp(Db, player, MasteryIds.Farming, 350);
        Assert.Equal(4, PlayerMasteries.GetLevel(Db, player, MasteryIds.Farming));
        Assert.True(PlayerMasteries.HasUnlock(Db, player, "sprinkler_basic"));
        Assert.True(PlayerMasteries.HasUnlock(Db, player, "star_corn"));
        Assert.Equal(0.10, PlayerMasteries.ComputeBonuses(Db, player).DoubleHarvestChance, precision: 6);

        // Max level 10 (3200 XP): NextLevelXp is null
        PlayerMasteries.AddXp(Db, player, MasteryIds.Farming, 5000);
        Assert.Equal(10, PlayerMasteries.GetLevel(Db, player, MasteryIds.Farming));
        Assert.Null(PlayerMasteries.NextLevelXp(Db.Masteries[MasteryIds.Farming], PlayerMasteries.GetXp(player, MasteryIds.Farming)));
        Assert.Equal(0.30, PlayerMasteries.ComputeBonuses(Db, player).DoubleHarvestChance, precision: 6);

        // Only raw XP is stored on player.Data["masteries"] — never levels, bonuses or unlocks
        var map = Assert.IsType<JsonObject>(player.Data![PlayerMasteries.DataKey]);
        Assert.Single(map);
        Assert.Equal(5450, map[MasteryIds.Farming]!.GetValue<int>());
        Assert.Null(player.Data["levels"]);
        Assert.Null(player.Data["bonuses"]);
        Assert.Null(player.Data["unlocks"]);
    }

    [Fact]
    public void Workers_CanNeverGainXp_OrRollOrHoldBonuses()
    {
        var world = new World { Seed = 99 };
        var worker = Workers.Spawn(world, Db, "treant", 10, 10);

        var grant = PlayerMasteries.AddXp(Db, worker, MasteryIds.Farming, 500);
        Assert.False(grant.Applied);
        Assert.Equal(0, PlayerMasteries.GetXp(worker, MasteryIds.Farming));
        Assert.Equal(1, PlayerMasteries.GetLevel(Db, worker, MasteryIds.Farming));
        Assert.Equal(MasteryBonuses.None, PlayerMasteries.ComputeBonuses(Db, worker));
        Assert.Empty(PlayerMasteries.UnlockedPlans(Db, worker));
        Assert.False(PlayerMasteries.RollChance(world, worker, 1.0, MasteryRollSalts.DoubleOre));
        Assert.Equal(CookingQuality.Normal, PlayerMasteries.RollCookingQuality(world, Db, worker));
        Assert.Null(worker.Data?[PlayerMasteries.DataKey]);
        Assert.Null(worker.Data?[PlayerMasteries.RollCounterKey]);
    }

    [Fact]
    public void DeterministicRolls_AdvancePlayerCounter_AndReplayIdentically()
    {
        var w1 = new World { Seed = 123456789UL };
        var p1 = w1.Spawn("player", null, 5, 5);
        var w2 = new World { Seed = 123456789UL };
        var p2 = w2.Spawn("player", null, 5, 5);

        PlayerMasteries.AddXp(Db, p1, MasteryIds.Cooking, 3200);
        PlayerMasteries.AddXp(Db, p2, MasteryIds.Cooking, 3200);

        var seq1 = new List<CookingQuality>();
        var seq2 = new List<CookingQuality>();
        for (var i = 0; i < 30; i++)
        {
            seq1.Add(PlayerMasteries.RollCookingQuality(w1, Db, p1));
            seq2.Add(PlayerMasteries.RollCookingQuality(w2, Db, p2));
        }

        Assert.Equal(seq1, seq2);
        Assert.Equal(30UL, PlayerMasteries.GetRollCounter(p1));
        Assert.Contains(CookingQuality.Fine, seq1);
        Assert.Contains(CookingQuality.Masterwork, seq1);
        Assert.Contains(CookingQuality.Normal, seq1);
    }

    [Fact]
    public void ResourceNodes_AppliesLoggingChopPowerAndDeterministicDoubleYield()
    {
        var world = new World { Seed = 777UL };
        var player = world.Spawn("player", null, 10, 10);
        // Level 10 logging: +2 chop power bonus and 30% double wood chance
        PlayerMasteries.AddXp(Db, player, MasteryIds.Logging, 3200);

        var tree = ResourceNodes.Spawn(world, Db, "tree", 11, 10)!;
        var baseHp = ResourceNodes.Hp(tree);
        var inv = new Inventory(24);
        var hit = ResourceNodes.Hit(world, Db, player, inv, tree);
        Assert.True(hit.Ok);
        // Starter axe power = 1, +2 chop power bonus = 3 damage on first hit
        if (!hit.Broke) Assert.Equal(baseHp - 3, ResourceNodes.Hp(tree));

        // Break multiple iron/stone nodes at mining level 10 and verify deterministic doubling occurs at least once
        PlayerMasteries.AddXp(Db, player, MasteryIds.Mining, 3200);
        var counterBeforeRocks = PlayerMasteries.GetRollCounter(player);
        var doubledCount = 0;
        for (var i = 0; i < 20; i++)
        {
            var rock = ResourceNodes.Spawn(world, Db, "stone", 12 + i, 10)!;
            var bag = new Inventory(24);
            NodeResult r = default;
            for (var hits = 0; hits < 20 && !r.Broke; hits++)
                r = ResourceNodes.Hit(world, Db, player, bag, rock);
            Assert.True(r.Broke);
            var maxBase = Db.ResourceNodes["stone"].Yields.Sum(y => y.Max);
            if (bag.Total > maxBase) doubledCount++;
        }
        Assert.True(doubledCount > 0, "Expected at least one deterministic double-ore proc over 20 rocks at mining level 10.");
        Assert.Equal(counterBeforeRocks + 20UL, PlayerMasteries.GetRollCounter(player));
    }

    [Fact]
    public void ResourceNodes_DoubledTreeYield_DoesNotDestroyBaseSaplingsWhenSharingLastSlot()
    {
        // Find a world seed where the very first double-wood roll (counter 0) procs at logging level 10 (30%).
        var world = new World { Seed = 1UL };
        var player = world.Spawn("player", null, 10, 10);
        PlayerMasteries.AddXp(Db, player, MasteryIds.Logging, 3200);
        var procSeed = Enumerable.Range(1, 500)
            .Select(i => (ulong)i)
            .First(seed => PlayerMasteries.DeterministicUnit(seed, player.Id.Value, MasteryRollSalts.DoubleWood, 0) < 0.30);
        world.Seed = procSeed;

        // Spawn a tree with 1 HP left so one hit breaks it; probe base yield on an identical world with level 1 player.
        var probeWorld = new World { Seed = procSeed };
        var probePlayer = probeWorld.Spawn("player", null, 10, 10);
        var probeTree = ResourceNodes.Spawn(probeWorld, Db, "tree", 11, 10)!;
        probeTree.Data!["hp"] = 1;
        var probeBag = new Inventory(24);
        var probeRes = ResourceNodes.Hit(probeWorld, Db, probePlayer, probeBag, probeTree);
        Assert.True(probeRes.Ok && probeRes.Broke);
        var baseWood = probeBag.Count("wood");
        var baseSaplings = probeBag.Count("sapling");
        Assert.True(baseWood > 0 && baseSaplings > 0);

        // Build the exact tight inventory: 2 slots total, slot 1 has wood with room for EXACTLY baseWood,
        // slot 2 is empty (needed for saplings). Doubled wood would steal slot 2 and drop saplings if not checked together.
        var woodStackMax = Db.Items["wood"].Stack;
        var inv = new Inventory(maxSlots: 2);
        inv.Add(Db, "wood", woodStackMax - baseWood);

        var tree = ResourceNodes.Spawn(world, Db, "tree", 11, 10)!;
        tree.Data!["hp"] = 1;
        var hit = ResourceNodes.Hit(world, Db, player, inv, tree);

        Assert.True(hit.Ok && hit.Broke);
        Assert.Equal(1UL, PlayerMasteries.GetRollCounter(player)); // bonus roll did run
        Assert.Equal(woodStackMax, inv.Count("wood"));             // got full base wood
        Assert.Equal(baseSaplings, inv.Count("sapling"));          // got all base saplings, nothing lost
    }

    [Fact]
    public void LogisticsHaul_PreservesNormalFineMasterworkCountsFromHearthToStockpile()
    {
        var world = new World { Seed = 55UL };
        world.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
        var farming = new Farm.Sim.Farming.FarmingSystem(Db);
        var loop = new TickLoop(world);
        loop.AddSystem(farming);
        var engine = new LogisticsEngine(Db, farming);
        engine.Install(loop);

        var hearth = Workstations.Place(world, Db, "hearth", 10, 10)!;
        var st = Workstations.GetState(hearth);
        st.Output.Add(Db, "sunberry_tart", 1, null);
        st.Output.Add(Db, "sunberry_tart", 1, CookingQualities.FineTag);
        st.Output.Add(Db, "sunberry_tart", 1, CookingQualities.MasterworkTag);
        Workstations.SetState(hearth, st);

        var stockpile = Stockpiles.Create(world, Db, 14, 10, 3, 2)!;
        var porter = Workers.Spawn(world, Db, "cobble_golem", 12, 10);
        // Keep porter focused on hauling only
        foreach (var cap in Db.Species["cobble_golem"].Capabilities.Keys)
            Workers.SetPriority(porter, cap, cap == "haul" ? 4 : 0);

        for (var i = 0; i < 600; i++)
        {
            loop.Step();
            if (Workstations.GetState(hearth).Output.Total == 0 && Workers.GetState(porter).Carry is null)
                break;
        }

        Assert.Equal(0, Workstations.GetState(hearth).Output.Total);
        var stored = Stockpiles.GetState(stockpile).Items;
        Assert.Equal(3, stored.Count("sunberry_tart"));
        Assert.Equal(1, stored.Count("sunberry_tart", null));
        Assert.Equal(1, stored.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.Equal(1, stored.Count("sunberry_tart", CookingQualities.MasterworkTag));
    }

    [Fact]
    public void LogisticsHaul_OneFullForFineStockpile_KeepsFineTartAndLogsNoItemLost()
    {
        var (world, loop, hearth, porter) = SetupQualityHaulScenario(
            output: [("sunberry_tart", 1, CookingQualities.FineTag)],
            stockpiles: [(14, 10, 2, [("sunberry_tart", 1, null)])]);

        for (var i = 0; i < 1500; i++) loop.Step();

        Assert.Equal(1, Workstations.GetState(hearth).Output.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.DoesNotContain(world.Ledger, e => e.Kind == LedgerKinds.ItemLost);
        Assert.Null(Workers.GetState(porter).Carry);
    }

    [Fact]
    public void LogisticsHaul_LowerPriorityStockpileWithFreeSlot_ReceivesFineTart()
    {
        var (world, loop, hearth, porter) = SetupQualityHaulScenario(
            output: [("sunberry_tart", 1, CookingQualities.FineTag)],
            stockpiles:
            [
                (14, 10, 3, [("sunberry_tart", 1, null)]), // higher priority, full for fine
                (16, 10, 1, []),                           // lower priority, free slot
            ]);

        var zones = Stockpiles.All(world).OrderBy(z => z.X).ToList();
        for (var i = 0; i < 600; i++) loop.Step();

        Assert.Equal(0, Workstations.GetState(hearth).Output.Total);
        Assert.Equal(1, Stockpiles.GetState(zones[1]).Items.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.Null(Workers.GetState(porter).Carry);
    }

    [Fact]
    public void LogisticsHaul_TwoFullForFineStockpiles_PorterStaysIdleWithNoCarry()
    {
        var (world, loop, hearth, porter) = SetupQualityHaulScenario(
            output: [("sunberry_tart", 1, CookingQualities.FineTag)],
            stockpiles:
            [
                (14, 10, 2, [("sunberry_tart", 1, null)]),
                (16, 10, 2, [("sunberry_tart", 1, null)]),
            ]);

        for (var i = 0; i < 1500; i++) loop.Step();

        var ws = Workers.GetState(porter);
        Assert.Null(ws.Job);
        Assert.Null(ws.Carry);
        Assert.Equal(1, Workstations.GetState(hearth).Output.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.DoesNotContain(world.Ledger, e => e.Kind == LedgerKinds.ItemLost);
    }

    [Fact]
    public void LogisticsHaul_MixedOutputWithFullForFineStockpile_StoresNormalAndLeavesFine()
    {
        var (world, loop, hearth, porter) = SetupQualityHaulScenario(
            output:
            [
                ("sunberry_tart", 1, CookingQualities.FineTag),
                ("sunberry_tart", 1, null),
            ],
            stockpiles: [(14, 10, 2, [("sunberry_tart", 1, null)])]);

        var zone = Stockpiles.All(world).Single();
        for (var i = 0; i < 600; i++) loop.Step();

        var stored = Stockpiles.GetState(zone).Items;
        Assert.Equal(2, stored.Count("sunberry_tart", null));
        Assert.Equal(0, stored.Count("sunberry_tart", CookingQualities.FineTag));

        var remaining = Workstations.GetState(hearth).Output;
        Assert.Equal(0, remaining.Count("sunberry_tart", null));
        Assert.Equal(1, remaining.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.Null(Workers.GetState(porter).Carry);
    }

    private static (World World, TickLoop Loop, Entity Hearth, Entity Porter) SetupQualityHaulScenario(
        (string Item, int N, string? Quality)[] output,
        (int X, int Y, int Priority, (string Item, int N, string? Quality)[] Items)[] stockpiles)
    {
        var world = new World { Seed = 55UL };
        world.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
        var farming = new Farm.Sim.Farming.FarmingSystem(Db);
        var loop = new TickLoop(world);
        loop.AddSystem(farming);
        var engine = new LogisticsEngine(Db, farming);
        engine.Install(loop);

        var hearth = Workstations.Place(world, Db, "hearth", 10, 10)!;
        var st = Workstations.GetState(hearth);
        foreach (var (item, n, q) in output) st.Output.Add(Db, item, n, q);
        Workstations.SetState(hearth, st);

        foreach (var (x, y, prio, items) in stockpiles)
        {
            var z = Stockpiles.Create(world, Db, x, y, 1, 1, priority: prio)!;
            var zs = Stockpiles.GetState(z);
            foreach (var (item, n, q) in items) zs.Items.Add(Db, item, n, q);
            Stockpiles.SetState(z, zs);
        }

        var porter = Workers.Spawn(world, Db, "cobble_golem", 12, 10);
        foreach (var cap in Db.Species["cobble_golem"].Capabilities.Keys)
            Workers.SetPriority(porter, cap, cap == "haul" ? 4 : 0);

        return (world, loop, hearth, porter);
    }

    [Fact]
    public void InventoryQuality_StacksSeparately_RemovesLowestFirst_AndBoostsSellPrice()
    {
        var world = new World();
        var inv = new Inventory(24);
        inv.Add(Db, "sunberry_tart", 1);
        inv.Add(Db, "sunberry_tart", 1, CookingQualities.FineTag);
        inv.Add(Db, "sunberry_tart", 1, CookingQualities.MasterworkTag);

        Assert.Equal(3, inv.Count("sunberry_tart"));
        Assert.Equal(1, inv.Count("sunberry_tart", null));
        Assert.Equal(1, inv.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.Equal(1, inv.Count("sunberry_tart", CookingQualities.MasterworkTag));

        // Remove 1 consumes normal first, preserving fine and masterwork (zero malus)
        Assert.True(inv.Remove("sunberry_tart", 1));
        Assert.Equal(0, inv.Count("sunberry_tart", null));
        Assert.Equal(1, inv.Count("sunberry_tart", CookingQualities.FineTag));
        Assert.Equal(1, inv.Count("sunberry_tart", CookingQualities.MasterworkTag));

        var normalPrice = Merchant.SellPrice(Db, world, "sunberry_tart", null);
        var finePrice = Merchant.SellPrice(Db, world, "sunberry_tart", CookingQualities.FineTag);
        var mwPrice = Merchant.SellPrice(Db, world, "sunberry_tart", CookingQualities.MasterworkTag);
        Assert.True(finePrice > normalPrice);
        Assert.True(mwPrice > finePrice);
    }

    [Fact]
    public void MasteryView_AndMovementPredictor_ReflectDerivedMasteryState()
    {
        var xp = new Dictionary<string, int>
        {
            [MasteryIds.Exploration] = 450, // Lv 4: +8% walk speed, shortcut_fallen_log
            [MasteryIds.Cooking] = 3200,    // Lv 10 MAX
        };
        var text = MasteryView.RenderPanel(Db, xp);
        Assert.Contains("Masteries", text);
        Assert.Contains("Exploration  Lv 4/10", text);
        Assert.Contains("+8% walk speed", text);
        Assert.Contains("shortcut_fallen_log", text);
        Assert.Contains("Cooking  Lv 10/10  (3200 XP (MAX))", text);

        var pBase = new MovementPredictor(20);
        var pFast = new MovementPredictor(20);
        pFast.SetSpeedMultiplier(1.20);
        for (uint seq = 1; seq <= 20; seq++)
        {
            pBase.Apply(seq, 1, 0);
            pFast.Apply(seq, 1, 0);
        }
        Assert.True(pFast.X > pBase.X);
    }

    [Fact]
    public void FarmSim_ContainsZeroSystemRandomUsage()
    {
        var simDir = Path.Combine(TestPaths.RepoRoot, "src", "Farm.Sim");
        foreach (var file in Directory.GetFiles(simDir, "*.cs", SearchOption.AllDirectories))
        {
            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.TrimStart();
                if (line.StartsWith("//") || line.StartsWith("*")) continue;
                Assert.DoesNotContain("System.Random", line);
                Assert.DoesNotContain("new Random(", line);
                Assert.DoesNotContain("Random.Shared", line);
            }
        }
    }
}
