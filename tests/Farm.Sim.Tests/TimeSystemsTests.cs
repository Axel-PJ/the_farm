using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>Step 8: sleep/offline fast-forward equivalence, calendar freeze, bill stop and the Morning Town Ledger.</summary>
public sealed class TimeSystemsTests : IDisposable
{
    private const int Hour = WorldClock.TicksPerHour;
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static readonly TimeRules Fast = new() { OfflineSpeedMult = 1.0 };

    /// <summary>Flour town: one golem, a mill with a do_n bill. Starts 20:00 so a long run crosses midnight.</summary>
    private static Town_ FlourTown(int target = 3, int wheat = 10, int start = 20 * Hour)
    {
        var t = new Town_(start);
        t.World.Treasury = 500;
        t.Stock(2, 2);
        t.Store("wheat", wheat);
        t.Store("mana_fuel", 6);
        var mill = t.Station("mill", 8, 2);
        Assert.NotNull(Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, target));
        Assert.NotNull(Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5));
        return t;
    }

    private static long PumpUntilIdle(OfflineSim sim, int maxPumps = 5000)
    {
        for (var i = 0; i < maxPumps && !sim.Idle; i++) sim.Pump(TimeSpan.FromSeconds(1));
        return sim.SimulatedTicks;
    }

    // ---------------------------------------------------------------- fast-forward basics

    [Fact]
    public void FastForward_TimeOfDayOnly_FreezesTheCalendar()
    {
        var t = new Town_(22 * Hour);
        var ff = new FastForward(t.Loop);
        ff.Start(8 * Hour, TimeFlags.TimeOfDay);
        ff.RunToEnd();
        Assert.Equal(1, t.World.Clock.Day);                          // crossed midnight, day number unchanged
        Assert.Equal(6 * Hour, t.World.Clock.TickOfDay);
        Assert.Equal(8 * Hour, t.World.Clock.TickCount);

        var all = new Town_(22 * Hour);
        var ff2 = new FastForward(all.Loop);
        ff2.Start(8 * Hour, TimeFlags.All);
        ff2.RunToEnd();
        Assert.Equal(2, all.World.Clock.Day);
    }

    [Fact]
    public void FastForward_RunsInBoundedSlices()
    {
        var t = new Town_();
        var ff = new FastForward(t.Loop);
        ff.Start(10_000, TimeFlags.All);
        var slices = 0;
        while (ff.Active)
        {
            Assert.True(ff.Run(400) <= 400);
            slices++;
        }
        Assert.Equal(25, slices);
        Assert.Equal(10_000, t.World.Clock.TickCount);
    }

    [Fact]
    public void FastForward_StepsStayOnTheCoarseGrid_EvenFromAnUnalignedStart()
    {
        var t = new Town_();
        t.Loop.Step(7);                                              // unaligned
        var ff = new FastForward(t.Loop);
        ff.Start(95, TimeFlags.All);
        Assert.Equal(33, ff.Run(33));                                // 13 to reach the grid, then one coarse step of 20
        Assert.Equal(40, t.World.Clock.TickCount);
    }

    // ---------------------------------------------------------------- equivalence (R3)

    [Fact]
    public void SleepFastForward_MatchesRealTime_ForTheTartTown()
    {
        static Town_ Build()
        {
            var t = new Town_(20 * Hour);
            t.World.Treasury = 500;
            t.Stock(2, 2);
            t.Store("wheat", 10); t.Store("sunberry", 10); t.Store("mana_fuel", 6);
            var mill = t.Station("mill", 8, 2);
            var press = t.Station("press", 8, 6);
            var hearth = t.Station("hearth", 8, 10);
            Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 4);
            Bills.Add(t.World, Town_.Db, press, "jam_from_sunberry", BillModes.DoN, 5);
            Bills.Add(t.World, Town_.Db, hearth, "tart_from_flour_jam", BillModes.UntilStock, 4);
            Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5);
            return t;
        }

        const int Night = 10 * Hour;                                 // 20:00 → 06:00
        var real = Build();
        real.Run(Night);
        var skip = Build();
        var ff = new FastForward(skip.Loop);
        ff.Start(Night, TimeFlags.All);
        ff.RunToEnd();

        Assert.Equal(real.World.Clock.TickCount, skip.World.Clock.TickCount);
        Assert.Equal((real.World.Clock.Day, real.World.Clock.TickOfDay), (skip.World.Clock.Day, skip.World.Clock.TickOfDay));
        foreach (var item in new[] { "wheat", "flour", "sunberry", "sunberry_jam", "sunberry_tart", "mana_fuel" })
            Assert.Equal(real.Count(item), skip.Count(item));
        Assert.Equal(DoneCounts(real), DoneCounts(skip));
        Assert.Equal(ProducedSummary(real.World), ProducedSummary(skip.World));
        Assert.Empty(skip.Engine.CheckInvariants(skip.World));
    }

    private static string DoneCounts(Town_ t) =>
        string.Join(",", Workstations.All(t.World).OrderBy(s => s.Id.Value).Select(s => $"{s.Def}:{string.Join('/', Workstations.GetState(s).Bills.Select(b => b.Done))}"));

    private static string ProducedSummary(World w) => MorningLedger.Build(w).Render();

    [Fact]
    public void CropGrowth_FastForwardMatchesRealTime()
    {
        static Town_ Build()
        {
            var t = new Town_(WorldClock.DayBandStartTick);
            t.World.SetTile(5, 5, new Tile(1, 0).WithTilled(true));
            t.Farming.Plant(t.World, 5, 5, "wheat");
            t.Farming.Water(t.World, 5, 5);
            return t;
        }
        var real = Build(); real.Run(8 * Hour);
        var skip = Build();
        var ff = new FastForward(skip.Loop); ff.Start(8 * Hour, TimeFlags.All); ff.RunToEnd();
        Assert.True(real.World.TryGetCrop(5, 5, out var a));
        Assert.True(skip.World.TryGetCrop(5, 5, out var b));
        Assert.Equal(a, b);
    }

    // ---------------------------------------------------------------- offline sim

    [Fact]
    public void Offline_BillsAndProjects_StopsAtTarget_FreezesCalendar_AndLogsTheLedger()
    {
        var t = FlourTown(target: 3);
        var sim = new OfflineSim(t.Loop, t.Engine, Fast);
        var ticks = PumpUntilIdle(sim);

        Assert.True(sim.Idle);
        Assert.Equal(3, t.Count("flour"));                           // bill stopped exactly at its target
        Assert.Equal(4, t.Count("wheat"));                           // 2 wheat per flour
        Assert.InRange(ticks, 1, 8 * Hour - 1);                      // ended by idling, not by the hours cap
        Assert.Equal(1, t.World.Clock.Day);                          // calendar frozen
        Assert.Equal(20 * Hour + ticks, t.World.Clock.TickOfDay);    // time of day advanced

        var frozenAt = t.World.Clock.TickCount;
        Assert.Equal(0, sim.Pump(TimeSpan.FromSeconds(100)));        // idle stays idle
        Assert.Equal(frozenAt, t.World.Clock.TickCount);

        var ledger = MorningLedger.Build(t.World);
        Assert.Equal(3, ledger.Produced["flour"]);
        Assert.Equal("TargetMet", ledger.Blocked.Single().Value);
    }

    [Fact]
    public void Offline_MatchesTheRealTimeRun_Within_Tolerance()
    {
        var offline = FlourTown(target: 3);
        PumpUntilIdle(new OfflineSim(offline.Loop, offline.Engine, Fast));

        var live = FlourTown(target: 3);
        live.RunUntil(() => live.Count("flour") == 3, 8 * Hour);
        var liveTicks = live.World.Clock.TickCount;

        Assert.Equal(live.Count("flour"), offline.Count("flour"));
        // Offline idles shortly after the last run completes (haul to stockpile + the 100-tick idle check granularity).
        Assert.InRange(offline.World.Clock.TickCount, liveTicks, liveTicks + 600);
    }

    [Fact]
    public void Offline_HonoursTheMaxHoursCap()
    {
        var t = FlourTown(target: 100_000, wheat: 0);                // a bill that can't run: wheat never arrives...
        t.Store("wheat", 2000);                                      // ...now it can, indefinitely
        var sim = new OfflineSim(t.Loop, t.Engine, Fast with { OfflineMaxHours = 2 });
        var ticks = PumpUntilIdle(sim);
        Assert.True(sim.Idle);
        Assert.Equal(2 * Hour, ticks);
        Assert.Equal(1, t.World.Clock.Day);
    }

    [Fact]
    public void Offline_Paused_FreezesEverything()
    {
        var t = FlourTown();
        var sim = new OfflineSim(t.Loop, t.Engine, Fast with { OfflineMode = OfflineSimMode.Paused });
        Assert.Equal(0, sim.Pump(TimeSpan.FromHours(1)));
        Assert.Equal(0, t.World.Clock.TickCount);
    }

    [Fact]
    public void Offline_SlowContinuous_AdvancesTheCalendarToo()
    {
        var t = new Town_(22 * Hour);
        var sim = new OfflineSim(t.Loop, t.Engine, Fast with { OfflineMode = OfflineSimMode.SlowContinuous });
        for (var i = 0; i < 500; i++) sim.Pump(TimeSpan.FromSeconds(1));   // 10,000 ticks
        Assert.False(sim.Idle);
        Assert.Equal(2, t.World.Clock.Day);
    }

    [Fact]
    public void Offline_SlowSpeed_BuysTicksAtTheConfiguredRate()
    {
        var t = FlourTown();
        var sim = new OfflineSim(t.Loop, t.Engine, new TimeRules());     // 0.25x → 5 ticks per real second
        sim.Pump(TimeSpan.FromSeconds(10));
        Assert.Equal(50, t.World.Clock.TickCount);
    }

    [Fact]
    public void Offline_NeverReplaysMoreThanTheSliceCap_PerPump()
    {
        var t = FlourTown(target: 100_000, wheat: 2000);
        var sim = new OfflineSim(t.Loop, t.Engine, Fast with { MaxTicksPerSlice = 100 });
        Assert.Equal(100, sim.Pump(TimeSpan.FromHours(10)));
        Assert.Equal(100, t.World.Clock.TickCount);
    }

    [Fact]
    public void Offline_LureArrivals_KeepFiring_AndAreLogged()
    {
        Town_ Build()
        {
            var t = new Town_();                                      // 06:00, day band
            t.Stock(2, 2);
            t.Store("wheat", 3);
            t.Habitat("loam_patch", 20, 20);
            return t;
        }
        var offline = Build();
        var sim = new OfflineSim(offline.Loop, offline.Engine, Fast);
        Assert.Equal(0, sim.Pump(TimeSpan.Zero));
        for (var i = 0; i < 400 && Workers.All(offline.World).Count() == 0; i++) sim.Pump(TimeSpan.FromSeconds(1));
        Assert.False(sim.Idle);                                       // a pending lure counts as work
        var live = Build();
        live.RunUntil(() => Workers.All(live.World).Any(), 3 * Hour);

        Assert.Equal(live.World.Clock.TickCount, offline.World.Clock.TickCount);   // same spawn tick as real time
        Assert.Equal(1, offline.World.Clock.Day);
        var lure = Assert.Single(offline.World.Ledger, e => e.Kind == LedgerKinds.Lure);
        Assert.Equal("treant", lure.Subject);
        Assert.Equal(2 * Hour, lure.Tick);
        Assert.Equal(["treant lured to loam_patch #" + Habitats.All(offline.World).Single().Id + "."], MorningLedger.Build(offline.World).Lures);
    }

    [Fact]
    public void Offline_LureRules_RespectTheTimeBand_WhileTimeOfDayAdvances()
    {
        var t = new Town_(WorldClock.DayBandStartTick);               // moth lure is night-only
        t.Stock(2, 2);
        t.Store("sunberry_jam", 2);
        t.Habitat("lantern_roost", 20, 20);
        var sim = new OfflineSim(t.Loop, t.Engine, Fast with { OfflineMode = OfflineSimMode.SlowContinuous });
        for (var i = 0; i < 1000 && !Workers.All(t.World).Any(); i++) sim.Pump(TimeSpan.FromSeconds(1));
        Assert.Equal("lantern_moth", Workers.All(t.World).Single().Def);
        Assert.True(t.World.Clock.TickOfDay >= 21 * Hour || t.World.Clock.TickOfDay < 6 * Hour);
    }

    // ---------------------------------------------------------------- Morning Town Ledger

    [Fact]
    public void MorningLedger_MatchesTheGoldenFile()
    {
        var t = FlourTown(target: 40, wheat: 100);
        t.Store("wheat", 5);
        t.Habitat("loam_patch", 20, 20);                              // the treant lure fires at dawn only (day band)
        t.World.Clock.Restore(1, 4 * Hour, 0);                        // 04:00 → dawn arrives during the offline run
        var sim = new OfflineSim(t.Loop, t.Engine, Fast);
        PumpUntilIdle(sim);
        var text = MorningLedger.Take(t.World).Render();
        Golden.Assert("morning_ledger_offline.txt", text);
        Assert.Equal(t.World.Ledger.Count, t.World.LedgerCursor);
        Assert.True(MorningLedger.Build(t.World).IsEmpty);            // nothing new until more happens
    }

    [Fact]
    public void MorningLedger_FuelBurnedIsRecordedPerHour()
    {
        var t = new Town_(20 * Hour);
        t.World.Treasury = 500;
        t.Stock(2, 2); t.Store("wheat", 500); t.Store("mana_fuel", 6);
        Bills.Add(t.World, Town_.Db, t.Station("mill", 8, 2), "flour_from_wheat", BillModes.Forever);
        Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5);
        t.Run(3 * Hour + 1);
        var ledger = MorningLedger.Build(t.World);
        Assert.InRange(ledger.FuelBurned["mana_fuel"], 1.0, 1.6);     // 0.5/hour while on jobs, up to 3 h
    }

    [Fact]
    public void LedgerCursor_SurvivesSaveAndLoad()
    {
        var t = FlourTown(target: 1);
        PumpUntilIdle(new OfflineSim(t.Loop, t.Engine, Fast));
        MorningLedger.Take(t.World);
        t.World.Ledger.Add(new LedgerEntry(t.World.Clock.TickCount, LedgerKinds.Produced, "extra", "flour", 2));

        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(t.World, Town_.Db.Hash);
        var back = store.Load(Town_.Db.Config.DaysPerSeason).World;

        Assert.Equal(t.World.Ledger.Count, back.Ledger.Count);
        Assert.Equal(t.World.LedgerCursor, back.LedgerCursor);
        Assert.Equal(2, MorningLedger.Build(back).Produced["flour"]);
        Assert.Equal(t.World.Ledger.Last(), back.Ledger.Last());      // structured fields round-trip
    }
}

internal static class Golden
{
    /// <summary>Compares against <c>Golden/&lt;name&gt;</c>; set <c>UPDATE_GOLDEN=1</c> to rewrite the file.</summary>
    public static void Assert(string name, string actual)
    {
        var path = Path.Combine(TestPaths.RepoRoot, "tests", "Farm.Sim.Tests", "Golden", name);
        actual = actual.Replace("\r\n", "\n");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1") { File.WriteAllText(path, actual); return; }
        Xunit.Assert.True(File.Exists(path), $"Golden file missing: {path} (run with UPDATE_GOLDEN=1)");
        Xunit.Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual);
    }
}
