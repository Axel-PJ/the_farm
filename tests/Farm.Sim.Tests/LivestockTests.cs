using Farm.Sim.Content;
using Farm.Sim.Livestock;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class LivestockTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void Livestock_IsDistinctFromWorkers_NeverAppearsInWorkersAll()
    {
        var world = new World();
        var coop = world.Spawn(Construction.Construction.BuildingKind, "coop", 118, 128);
        var wild = LivestockSystem.SpawnWild(world, Db, "chicken", 100, 100);
        var tame = LivestockSystem.SpawnDomesticated(world, Db, "chicken", coop);
        var worker = Workers.Spawn(world, Db, "treant", 120, 128);

        Assert.Equal(LivestockSystem.EntityKind, wild.Kind);
        Assert.Equal(LivestockSystem.EntityKind, tame.Kind);
        Assert.False(Workers.IsWorker(wild));
        Assert.False(Workers.IsWorker(tame));

        var workers = Workers.All(world).ToList();
        Assert.Single(workers);
        Assert.Equal(worker.Id, workers[0].Id);

        var livestock = LivestockSystem.All(world).ToList();
        Assert.Equal(2, livestock.Count);
        Assert.DoesNotContain(worker, livestock);
    }

    [Fact]
    public void NonViolentRepatriation_CageAndLeash_UnlockSpeciesForPurchase()
    {
        var world = new World { Treasury = 1000 };
        var player = world.Spawn("player", null, 100, 100);
        var inv = new Inventory();
        var coop = world.Spawn(Construction.Construction.BuildingKind, "coop", 120, 128);
        var barn = world.Spawn(Construction.Construction.BuildingKind, "barn", 130, 128);

        // Buying before repatriation is strictly refused
        var buyLocked = LivestockSystem.BuyLivestock(world, Db, "chicken", coop);
        Assert.False(buyLocked.Ok);
        Assert.Equal(1000, world.Treasury);

        // 1. Cage repatriation: wild chicken -> transport_cage + wheat -> caged_chicken -> ReleaseCaged in coop
        var wildChicken = LivestockSystem.SpawnWild(world, Db, "chicken", 101, 100);
        inv.Add(Db, "wheat", 1);
        inv.Add(Db, "transport_cage", 1);

        var tameChicken = LivestockSystem.TameWild(world, Db, player, inv, 100, 100, wildChicken);
        Assert.True(tameChicken.Ok);
        Assert.Equal("caged_chicken", tameChicken.ItemId);
        Assert.Equal(1, inv.Count("caged_chicken"));
        Assert.Equal(0, inv.Count("wheat"));
        Assert.Equal(1, inv.Count("transport_cage")); // reusable cage kept
        Assert.False(world.TryGetEntity(wildChicken.Id, out _));

        // Wrong housing (barn instead of coop) refused
        Assert.False(LivestockSystem.ReleaseCaged(world, Db, player, inv, "caged_chicken", barn).Ok);
        Assert.Equal(1, inv.Count("caged_chicken"));

        // Correct housing (coop) succeeds and unlocks chicken
        var released = LivestockSystem.ReleaseCaged(world, Db, player, inv, "caged_chicken", coop);
        Assert.True(released.Ok);
        Assert.Equal(0, inv.Count("caged_chicken"));
        Assert.Contains("chicken", world.UnlockedLivestock);
        Assert.Equal(1, LivestockSystem.CountInPen(world, coop.Id.Value));

        // BuyLivestock now succeeds for chicken
        var boughtChicken = LivestockSystem.BuyLivestock(world, Db, "chicken", coop);
        Assert.True(boughtChicken.Ok);
        Assert.Equal(1000 - Db.Livestock["chicken"].BuyPrice, world.Treasury);
        Assert.Equal(2, LivestockSystem.CountInPen(world, coop.Id.Value));

        // 2. Leash repatriation: wild goat -> leash + wheat -> follows player -> CompleteLeashRepatriation in barn
        var wildGoat = LivestockSystem.SpawnWild(world, Db, "goat", 102, 100);
        inv.Add(Db, "wheat", 1);
        inv.Add(Db, "leash", 1);

        var tameGoat = LivestockSystem.TameWild(world, Db, player, inv, 100, 100, wildGoat);
        Assert.True(tameGoat.Ok);
        Assert.Equal(player.Id.Value, LivestockSystem.GetState(wildGoat).LeashedToPlayerId);

        // Move player to barn and tick: leashed goat follows player
        player.X = barn.X;
        player.Y = barn.Y;
        LivestockSystem.Tick(world, Db);
        Assert.Equal(barn.X, wildGoat.X);
        Assert.Equal(barn.Y, wildGoat.Y);

        // Wrong housing (coop) refused; barn succeeds
        Assert.False(LivestockSystem.CompleteLeashRepatriation(world, Db, player, wildGoat, coop).Ok);
        var repatriatedGoat = LivestockSystem.CompleteLeashRepatriation(world, Db, player, wildGoat, barn);
        Assert.True(repatriatedGoat.Ok);
        Assert.Contains("goat", world.UnlockedLivestock);
        Assert.False(LivestockSystem.GetState(wildGoat).Wild);
        Assert.Equal(0UL, LivestockSystem.GetState(wildGoat).LeashedToPlayerId);
        Assert.Equal(1, LivestockSystem.CountInPen(world, barn.Id.Value));

        // BuyLivestock now succeeds for goat
        var boughtGoat = LivestockSystem.BuyLivestock(world, Db, "goat", barn);
        Assert.True(boughtGoat.Ok);
        Assert.Equal(2, LivestockSystem.CountInPen(world, barn.Id.Value));
        Assert.True(PlayerMasteries.GetXp(player, MasteryIds.Taming) > 0);
    }

    [Fact]
    public void Livestock_NeverDiesWhenUnfed_PausesProduction_AndCapsStoredProduce()
    {
        var world = new World();
        var coop = world.Spawn(Construction.Construction.BuildingKind, "coop", 120, 128);
        var chicken = LivestockSystem.SpawnDomesticated(world, Db, "chicken", coop);
        var def = Db.Livestock["chicken"];

        // Unfed: FedTicksRemaining == 0 -> pauses production, never dies or flees
        var s = LivestockSystem.GetState(chicken);
        s.FedTicksRemaining = 0;
        s.StoredProduce = 0;
        s.ProduceProgressTicks = 0;
        LivestockSystem.SetState(chicken, s);

        LivestockSystem.Tick(world, Db, steps: 50_000, allowBreeding: false);
        Assert.True(world.TryGetEntity(chicken.Id, out _));
        s = LivestockSystem.GetState(chicken);
        Assert.Equal(0, s.FedTicksRemaining);
        Assert.Equal(0, s.StoredProduce);

        // Fed: produces up to MaxStoredProduce and strictly caps there
        s.FedTicksRemaining = def.ProduceIntervalTicks * 10;
        LivestockSystem.SetState(chicken, s);
        LivestockSystem.Tick(world, Db, steps: def.ProduceIntervalTicks * 10, allowBreeding: false);
        s = LivestockSystem.GetState(chicken);
        Assert.Equal(def.MaxStoredProduce, s.StoredProduce);
        Assert.Equal(0, s.ProduceProgressTicks);
    }

    [Fact]
    public void Worker_ExecutesFeedAndCollectLivestockJobs_WithZeroInvariantViolations()
    {
        var town = new Town_();
        var coop = town.World.Spawn(Construction.Construction.BuildingKind, "coop", 120, 128);
        var trough = town.Stock(126, 128, 2, 1);
        var ts = Stockpiles.GetState(trough);
        ts.Items.Add(Town_.Db, "hay", 5);
        Stockpiles.SetState(trough, ts);

        var chicken = LivestockSystem.SpawnDomesticated(town.World, Town_.Db, "chicken", coop);
        var cs = LivestockSystem.GetState(chicken);
        cs.FedTicksRemaining = 200; // <= LowFeedThresholdTicks -> triggers feed job
        cs.StoredProduce = 2;       // > 0 -> triggers collect job
        LivestockSystem.SetState(chicken, cs);

        town.Worker("cobble_golem", 124, 128);

        var ticks = town.RunUntil(
            () => LivestockSystem.GetState(chicken).FedTicksRemaining > 5000
               && LivestockSystem.GetState(chicken).StoredProduce == 0
               && town.Count("egg") == 2,
            maxTicks: 400);

        Assert.True(ticks >= 0, "Worker did not complete both feed and collect livestock jobs within 400 ticks.");
        Assert.Equal(4, town.Count("hay")); // 1 hay fed to chicken
        Assert.Equal(2, town.Count("egg")); // 2 eggs collected into stockpile
        Assert.Empty(town.Engine.CheckInvariants(town.World));
    }

    [Fact]
    public void Breeding_NeverRunsDuringOfflineOrCoarseSteps_AndStopsAtPenCapacity()
    {
        var world = new World();
        var loop = new TickLoop(world);
        loop.AddSystem(new LivestockTickSystem(Db));

        var coop = world.Spawn(Construction.Construction.BuildingKind, "coop", 120, 128);
        var cap = LivestockSystem.GetPenCapacity(world, Db, coop);
        Assert.Equal(4, cap);

        var p1 = LivestockSystem.SpawnDomesticated(world, Db, "chicken", coop);
        var p2 = LivestockSystem.SpawnDomesticated(world, Db, "chicken", coop);
        foreach (var p in new[] { p1, p2 })
        {
            var s = LivestockSystem.GetState(p);
            s.Happiness = LivestockSystem.BreedMinHappiness + 10;
            s.FedTicksRemaining = 50_000;
            s.BreedCooldownTicks = 0;
            LivestockSystem.SetState(p, s);
        }

        // 1. Coarse step (steps = 200) via TickLoop -> clock lands on 200, but allowBreeding is false -> 0 offspring
        loop.Step(200);
        Assert.Equal(2, LivestockSystem.CountInPen(world, coop.Id.Value));

        // 2. Direct Tick with allowBreeding: false on multiple of 200 -> 0 offspring
        world.Clock.Restore(1, WorldClock.DayBandStartTick + 400, 400);
        LivestockSystem.Tick(world, Db, steps: 1, allowBreeding: false);
        Assert.Equal(2, LivestockSystem.CountInPen(world, coop.Id.Value));

        // 3. Direct Tick with steps > 1 and allowBreeding: true -> still 0 offspring
        world.Clock.Restore(1, WorldClock.DayBandStartTick + 600, 600);
        LivestockSystem.Tick(world, Db, steps: 20, allowBreeding: true);
        Assert.Equal(2, LivestockSystem.CountInPen(world, coop.Id.Value));

        // 4. Live single-tick step landing on multiple of 200 -> spawns 1 child (count = 3)
        world.Clock.Restore(1, WorldClock.DayBandStartTick + 799, 799);
        loop.Step(1);
        Assert.Equal(800, world.Clock.TickCount);
        Assert.Equal(3, LivestockSystem.CountInPen(world, coop.Id.Value));
        Assert.True(LivestockSystem.GetState(p1).BreedCooldownTicks > 0);
        Assert.True(LivestockSystem.GetState(p2).BreedCooldownTicks > 0);

        // 5. Fill pen to capacity (4), reset parent cooldowns, tick at multiple of 200 -> stops strictly at cap (4)
        var p4 = LivestockSystem.SpawnDomesticated(world, Db, "chicken", coop);
        Assert.Equal(cap, LivestockSystem.CountInPen(world, coop.Id.Value));
        foreach (var p in new[] { p1, p2, p4 })
        {
            var s = LivestockSystem.GetState(p);
            s.Happiness = 100;
            s.FedTicksRemaining = 50_000;
            s.BreedCooldownTicks = 0;
            LivestockSystem.SetState(p, s);
        }
        world.Clock.Restore(1, WorldClock.DayBandStartTick + 999, 999);
        loop.Step(1);
        Assert.Equal(cap, LivestockSystem.CountInPen(world, coop.Id.Value));
    }
}
