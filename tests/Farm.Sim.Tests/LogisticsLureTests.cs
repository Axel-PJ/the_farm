using System.Diagnostics;
using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

[Collection(TickTimingCollection.Name)]
public sealed class LogisticsLureTests : IDisposable
{
    private const int Hour = WorldClock.TicksPerHour;
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static Town_ TreantTown(int wheat = 3)
    {
        var t = new Town_();                       // starts 06:00, tick count 0
        t.Stock(2, 2);
        t.Store("wheat", wheat);
        t.Habitat("loam_patch", 20, 20);
        return t;
    }

    [Fact]
    public void Content_DefinesTheThreeM1Workers()
    {
        var sp = Town_.Db.Species;
        Assert.Equal(["cobble_golem", "lantern_moth", "treant"], sp.Keys.OrderBy(k => k).ToArray());
        Assert.Equal(("day", "organic"), (sp["treant"].Schedule, sp["treant"].Kind));
        Assert.Equal(("night", "organic"), (sp["lantern_moth"].Schedule, sp["lantern_moth"].Kind));
        Assert.Equal(("24_7", "construct"), (sp["cobble_golem"].Schedule, sp["cobble_golem"].Kind));
        Assert.All(sp.Values, s => Assert.Equal(0, s.Stages[0].MinAgeDays));
        Assert.Contains(Town_.Db.Merchant.Sells, s => s.Species == "cobble_golem");
        Assert.Equal(["lure_lantern_moth", "lure_treant"], Town_.Db.LureRules.Keys.OrderBy(k => k).ToArray());
    }

    [Fact]
    public void SpawnedWorkers_CarryAgeAndStageForSaves()
    {
        var t = new Town_();
        foreach (var sp in Town_.Db.Species.Keys)
        {
            var w = t.Worker(sp, 5, 5);
            var s = t.State(w);
            Assert.Equal(0, s.AgeDays);
            Assert.Equal(Town_.Db.Species[sp].Stages[0].Id, s.StageId);
            Assert.Equal(1.0, s.Need.Food);
            Assert.False(string.IsNullOrEmpty(s.BackstoryKey));
        }
    }

    [Fact]
    public void Lure_FiresOneDwellAfterTheHourlyCheck_AndConsumesOneItemOnArrival()
    {
        var t = TreantTown();
        t.Run(Hour + 50);                                     // dwell began at the 1,000 boundary
        Assert.Empty(Workers.All(t.World));
        t.Run(Hour - 50 - 1);                                 // tick 1,999
        Assert.Empty(Workers.All(t.World));
        t.Run(1);                                             // tick 2,000: dwell complete
        var treant = Workers.All(t.World).Single();
        Assert.Equal("treant", treant.Def);
        Assert.Equal((0, 20), (treant.X, treant.Y));          // spawned at the map edge
        Assert.Equal(Activities.Arriving, t.State(treant).Activity);
        Assert.Equal(3, t.Count("wheat"));                    // nothing consumed yet

        var habitat = Habitats.All(t.World).Single();
        Assert.True(t.RunUntil(() => Habitats.GetState(habitat).Occupant == treant.Id, 1000) >= 0);
        Assert.Equal(2, t.Count("wheat"));                    // exactly 1 consumed on arrival
        Assert.Equal(habitat.Id, t.State(treant).Home);
        Assert.True(t.State(treant).Need.HabitatOk);
        t.Run(3 * WorldClock.TicksPerDay);
        Assert.Single(Workers.All(t.World));                  // an occupied habitat never lures again
    }

    [Fact]
    public void Lure_BreakingTheConditions_ResetsTheTimer()
    {
        var t = TreantTown();
        t.Run(Hour + 500);
        var habitat = Habitats.All(t.World).Single();
        Assert.Equal(Hour, Habitats.GetState(habitat).DwellStartTick);

        Logistics.Town.Take(t.World, "wheat", 3);             // lure items vanish mid-dwell
        t.Run(40);
        Assert.Equal(-1, Habitats.GetState(habitat).DwellStartTick);

        t.Store("wheat", 3);
        t.Run(Hour);                                          // restocked: a *new* dwell starts at the next hourly check...
        Assert.Empty(Workers.All(t.World));
        t.Run(Hour);                                          // ...and only completes a full hour later
        Assert.Single(Workers.All(t.World));
    }

    [Fact]
    public void Lure_RespectsTheRulesTimeBand()
    {
        var moth = new Town_(WorldClock.DayBandStartTick);    // roost is a night lure: nothing happens by day
        moth.Stock(2, 2);
        moth.Store("sunberry_jam", 2);
        moth.Habitat("lantern_roost", 20, 20);
        moth.Run(6 * Hour);
        Assert.Empty(Workers.All(moth.World));

        var night = new Town_(21_000);
        night.Stock(2, 2);
        night.Store("sunberry_jam", 2);
        night.Habitat("lantern_roost", 20, 20);
        night.Run(2 * Hour + 1);
        Assert.Equal("lantern_moth", Workers.All(night.World).Single().Def);
    }

    [Fact]
    public void Lure_WithoutStock_NeverFires()
    {
        var t = TreantTown(wheat: 0);
        t.Run(5 * Hour);
        Assert.Empty(Workers.All(t.World));
    }

    [Fact]
    public void Lure_CreatureLeavesIfTheItemsVanishBeforeArrival()
    {
        var t = TreantTown(wheat: 1);
        t.Run(2 * Hour);
        var treant = Workers.All(t.World).Single();
        Logistics.Town.Take(t.World, "wheat", 1);
        Assert.True(t.RunUntil(() => !Workers.All(t.World).Any(), 1000) >= 0);
        var habitat = Habitats.All(t.World).Single();
        Assert.False(Habitats.GetState(habitat).Occupant.IsValid);
        Assert.False(Habitats.GetState(habitat).Arriving.IsValid);
        Assert.NotNull(treant);
    }

    [Fact]
    public void DwellTimers_AreSaved_AndTheLureCompletesAfterLoading()
    {
        var t = TreantTown();
        t.Run(Hour + 500);
        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(t.World, Town_.Db.Hash);

        var loaded = new Town_(store.Load().World);
        var habitat = Habitats.All(loaded.World).Single();
        Assert.Equal(Hour, Habitats.GetState(habitat).DwellStartTick);
        loaded.Run(Hour - 500 - 1);
        Assert.Empty(Workers.All(loaded.World));
        loaded.Run(1);
        Assert.Single(Workers.All(loaded.World));
    }

    [Fact]
    public void WorkersMidJob_SurviveASaveAndLoad()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 8);
        var mill = t.Station("mill", 30, 30);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 4);
        var golem = t.Worker("cobble_golem", 4, 4);
        Assert.True(t.RunUntil(() => t.State(golem).Carry is not null, 500) >= 0); // hauling, mid-walk
        var store = new SaveStore(Path.Combine(_dir, "mid"));
        store.Save(t.World, Town_.Db.Hash);

        var loaded = new Town_(store.Load().World);
        var g2 = Workers.All(loaded.World).Single();
        Assert.Equal(JobKind.Haul, loaded.State(g2).Job!.Kind);
        Assert.NotEmpty(loaded.State(g2).Job!.Claims);
        loaded.Run(1); // CheckInvariants: the reservation table was rebuilt from the saved claims
        loaded.Run(8000);
        Assert.Equal(4, Workstations.GetState(loaded.World.Entities.Single(e => e.Def == "mill")).Bills[0].Done);
        Assert.Equal(4, loaded.Count("flour"));
        Assert.Equal(0, loaded.Engine.Reservations.Count);
    }

    // ---------------- coarse stepping & performance ----------------

    [Fact]
    public void CoarseSteps_ProduceTheSameOutcomeAsFineSteps()
    {
        static Town_ Build()
        {
            var t = new Town_();
            t.Stock(2, 2);
            t.Store("wheat", 12);
            t.Store("sunberry", 12);
            var mill = t.Station("mill", 10, 2);
            var press = t.Station("press", 10, 8);
            Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 6);
            Bills.Add(t.World, Town_.Db, press, "jam_from_sunberry", BillModes.DoN, 6);
            t.Worker("cobble_golem", 4, 4);
            return t;
        }
        var fine = Build(); fine.Run(6000);
        var coarse = Build();
        for (var i = 0; i < 6; i++) coarse.Loop.Step(1000);
        Assert.Equal(fine.World.Clock.TickCount, coarse.World.Clock.TickCount);
        Assert.Equal(fine.Count("flour"), coarse.Count("flour"));
        Assert.Equal(fine.Count("sunberry_jam"), coarse.Count("sunberry_jam"));
        Assert.Equal(6, fine.Count("flour"));
    }

    [Fact]
    public void TickTime_StaysWellInsideTheBudget_WithAFullTown()
    {
        var t = new Town_();
        t.World.Treasury = 5000;
        t.Stock(2, 2, 6, 6, priority: 3);
        t.Stock(2, 12, 6, 6, priority: 1);
        t.Store("wheat", 90); t.Store("sunberry", 90); t.Store("mana_fuel", 30); t.Store("mana_bloom", 60);
        t.Station("well", 100, 100);
        var mill = t.Station("mill", 30, 2); var press = t.Station("press", 30, 8);
        var hearth = t.Station("hearth", 30, 14); var infuser = t.Station("infuser", 30, 20);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.Forever);
        Bills.Add(t.World, Town_.Db, press, "jam_from_sunberry", BillModes.Forever);
        Bills.Add(t.World, Town_.Db, hearth, "tart_from_flour_jam", BillModes.UntilStock, 20);
        Bills.Add(t.World, Town_.Db, infuser, "fuel_from_mana_bloom", BillModes.UntilStock, 40);
        for (var i = 0; i < 100; i++)                      // 100 growing crops all needing water
        {
            var (x, y) = (60 + i % 10, 60 + i / 10);
            Assert.True(t.Farming.Till(t.World, x, y).Ok);
            Assert.True(t.Farming.Plant(t.World, x, y, i % 2 == 0 ? "wheat" : "sunberry").Ok);
        }
        for (var i = 0; i < 4; i++) { t.Worker("treant", 10 + i, 30); t.Worker("lantern_moth", 10 + i, 32); t.Worker("cobble_golem", 10 + i, 34); }

        t.Run(500); // warm up (JIT, caches)
        var times = new List<double>();
        var sw = new Stopwatch();
        for (var i = 0; i < 4000; i++)
        {
            sw.Restart();
            t.Loop.Step();
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        var p99 = times[(int)(times.Count * 0.99)];
        var mean = times.Average();
        Assert.True(p99 < 25, $"p99 tick {p99:0.00} ms (mean {mean:0.00} ms) exceeds the 25 ms budget");
        Assert.Empty(t.Engine.CheckInvariants(t.World));
    }
}
