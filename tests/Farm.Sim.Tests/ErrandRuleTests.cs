using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class ErrandRuleTests : IDisposable
{
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static void House(Entity worker)
    {
        var s = Workers.GetState(worker);
        s.Need.HabitatOk = true;
        Workers.SetState(worker, s);
    }

    [Fact]
    public void Check_EachErrandError()
    {
        var t = new Town_();
        var stock = t.Stock(20, 20);
        Assert.Equal(ErrandError.UnknownWorker, Errands.Check(t.World, Town_.Db, stock));

        var treant = t.Worker("treant", 10, 10);
        Assert.Equal(ErrandError.NotHoused, Errands.Check(t.World, Town_.Db, treant));

        House(treant);
        var s = t.State(treant);
        s.Need.Food = 0.1;
        Workers.SetState(treant, s);
        Assert.Equal(ErrandError.Hungry, Errands.Check(t.World, Town_.Db, treant));

        s.Need.Food = 1.0;
        s.Carry = new ItemStack("wheat", 1);
        Workers.SetState(treant, s);
        Assert.Equal(ErrandError.Busy, Errands.Check(t.World, Town_.Db, treant));

        s.Carry = null;
        s.Activity = Activities.Arriving;
        Workers.SetState(treant, s);
        Assert.Equal(ErrandError.Busy, Errands.Check(t.World, Town_.Db, treant));

        s.Activity = Activities.Working;
        s.Job = new JobState { Kind = JobKind.Haul };
        Workers.SetState(treant, s);
        Assert.Equal(ErrandError.Busy, Errands.Check(t.World, Town_.Db, treant));

        s.Job = null;
        s.Activity = Activities.Idle;
        Workers.SetState(treant, s);
        t.World.Clock.Restore(1, WorldClock.NightBandStartTick, 0);
        Assert.Equal(ErrandError.NotInDaytime, Errands.Check(t.World, Town_.Db, treant));

        t.World.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
        s.Errand = new ErrandState { DepartDay = 1 };
        Workers.SetState(treant, s);
        Assert.Equal(ErrandError.AlreadyAway, Errands.Check(t.World, Town_.Db, treant));

        var golem = t.Worker("cobble_golem", 12, 10);
        var gs = t.State(golem);
        gs.Fuel = 0;
        Workers.SetState(golem, gs);
        Assert.Equal(ErrandError.Unpowered, Errands.Check(t.World, Town_.Db, golem));

        gs.Fuel = 5;
        Workers.SetState(golem, gs);
        var emptyLootDb = new ContentDatabase
        {
            Items = Town_.Db.Items,
            Crops = Town_.Db.Crops,
            Workstations = Town_.Db.Workstations,
            Recipes = Town_.Db.Recipes,
            Species = Town_.Db.Species,
            Habitats = Town_.Db.Habitats,
            LureRules = Town_.Db.LureRules,
            Contracts = Town_.Db.Contracts,
            Merchant = Town_.Db.Merchant,
            Config = Town_.Db.Config,
            Hash = Town_.Db.Hash,
            Warnings = Town_.Db.Warnings,
            ErrandLoot = [],
        };
        Assert.Equal(ErrandError.NoLoot, Errands.Check(t.World, emptyLootDb, golem));
    }

    [Fact]
    public void Send_AcceptedForHousedFedTreant_RestingMoth_AndPoweredGolemWithoutHabitat()
    {
        var t = new Town_();
        var treant = t.Worker("treant", 10, 10);
        House(treant);

        var moth = t.Worker("lantern_moth", 12, 10);
        var ms = t.State(moth);
        ms.Need.HabitatOk = true;
        ms.Activity = Activities.Resting;
        ms.Job = new JobState { Kind = JobKind.GoHome };
        Workers.SetState(moth, ms);

        var golem = t.Worker("cobble_golem", 14, 10); // no habitat, full fuel by default

        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, treant));
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, moth));
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));

        foreach (var w in new[] { treant, moth, golem })
        {
            var st = t.State(w);
            Assert.NotNull(st.Errand);
            Assert.Equal(1, st.Errand!.DepartDay);
            Assert.False(st.Errand.NightSeen);
            Assert.Equal(Activities.Working, st.Activity);
            Assert.NotNull(st.Job);
            Assert.Equal(JobKind.Errand, st.Job!.Kind);
            Assert.Single(st.Job.Stops);
            Assert.Equal(StopAction.Depart, st.Job.Stops[0].Action);
        }
    }

    [Theory]
    [InlineData(7UL, 1, "wheat", 2)]
    [InlineData(7UL, 2, "wheat_seed", 3)]
    [InlineData(8UL, 1, "sunberry_seed", 2)]
    [InlineData(7UL, 3, "sunberry_jam", 1)]
    [InlineData(7UL, 29, "sunberry_seed", 1)]
    [InlineData(7UL, 57, "mana_bloom_seed", 1)]
    [InlineData(7UL, 85, "shiny_pebble", 1)]
    public void Roll_MatchesReferenceDeterministicDraws(ulong workerId, int departDay, string expectedItem, int expectedCount)
    {
        var roll = Errands.Roll(Town_.Db, 42UL, new EntityId(workerId), departDay, 28);

        Assert.NotNull(roll);
        Assert.Equal(expectedItem, roll!.Item);
        Assert.Equal(expectedCount, roll.N);
    }

    [Fact]
    public void ExitTile_SkipsWaterTilesOnWestEdge()
    {
        var t = new Town_();
        var w = t.Worker("cobble_golem", 20, 15);
        for (var x = 0; x < 10; x++)
            t.World.SetTile(x, 15, new Tile(1, 0));

        var exit = Errands.ExitTile(t.World, Town_.Db, w);

        Assert.Equal((10, 15), exit);
    }

    [Fact]
    public void SaveAndLoad_PreservesErrandStateAndJob()
    {
        var t = new Town_();
        t.World.Seed = 42;
        var golem = t.Worker("cobble_golem", 14, 12);
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));

        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(t.World, Town_.Db.Hash);
        var loaded = store.Load().World;

        Assert.True(loaded.TryGetEntity(golem.Id, out var reloaded));
        var st = Workers.GetState(reloaded);
        Assert.NotNull(st.Errand);
        Assert.Equal(1, st.Errand!.DepartDay);
        Assert.False(st.Errand.NightSeen);
        Assert.NotNull(st.Job);
        Assert.Equal(JobKind.Errand, st.Job!.Kind);
        Assert.Equal($"errand:{golem.Id}", st.Job.Key);
        Assert.Single(st.Job.Stops);
        Assert.Equal(StopAction.Depart, st.Job.Stops[0].Action);
        Assert.Equal((0, 12), (st.Job.Stops[0].X, st.Job.Stops[0].Y));
    }
}
