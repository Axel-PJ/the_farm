using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

public sealed class ErrandEngineTests : IDisposable
{
    private const int Hour = WorldClock.TicksPerHour;
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static (Town_ Town, Entity Golem) SetupTown(int startTickOfDay = 10 * Hour, int golemX = 12, int golemY = 10, bool withStockpile = true)
    {
        var t = new Town_(startTickOfDay);
        t.World.Seed = 42;
        if (withStockpile) t.Stock(10, 10);
        // Allocate ids up to 6 so the golem gets id 7 when stockpile is id 1
        while (t.World.Ids.Next < 7) t.World.Ids.Allocate();
        var golem = t.Worker("cobble_golem", golemX, golemY);
        return (t, golem);
    }

    [Fact]
    public void FullTrip_WalksToEdge_HidesAtNight_ReturnsAtDawnAndDepositsLoot()
    {
        var (t, golem) = SetupTown(startTickOfDay: 10 * Hour);
        Assert.Equal(7UL, golem.Id.Value);
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));

        // Walks to west edge (0, 10) and becomes errand_away
        Assert.True(t.RunUntil(() => t.State(golem).Activity == Activities.ErrandAway, 500) >= 0);
        Assert.True(golem.X <= 1 && golem.Y == 10);
        Assert.NotNull(t.State(golem).Errand);

        // Run up to 05:59 on day 2 (1 tick before dawn): still away
        var ticksToPreDawn = (24 * Hour - t.World.Clock.TickOfDay) + 6 * Hour - 1;
        t.Run(ticksToPreDawn);
        Assert.Equal(Activities.ErrandAway, t.State(golem).Activity);
        Assert.True(t.State(golem).Errand!.NightSeen);
        Assert.DoesNotContain(t.World.Ledger, e => e.Kind == LedgerKinds.Errand);

        // 06:00 day 2: returns with deterministic loot (wheat x2 for seed=42, worker=7, day=1)
        t.Run(1);
        var st = t.State(golem);
        Assert.Null(st.Errand);
        Assert.NotNull(st.Carry);
        Assert.Equal("wheat", st.Carry!.Item);
        Assert.Equal(2, st.Carry.N);
        Assert.NotNull(st.Job);
        Assert.Equal(JobKind.ErrandReturn, st.Job!.Kind);

        var entry = Assert.Single(t.World.Ledger, e => e.Kind == LedgerKinds.Errand);
        Assert.Equal($"{st.Name} came back from the night with 2 x Wheat.", entry.Message);
        Assert.Equal("wheat", entry.Subject);
        Assert.Equal(2, entry.Amount);

        // Deposits loot into the stockpile
        Assert.True(t.RunUntil(() => t.Count("wheat") == 2 && t.State(golem).Carry is null, 1000) >= 0);
    }

    [Fact]
    public void Determinism_LiveVsFastForwardVsSaveLoadDuringWalkAndAway()
    {
        const int Start = 18 * Hour;
        const int TotalTicks = 14 * Hour; // 18:00 day 1 -> 08:00 day 2 (past dawn and deposit)

        // 1. Tick-by-tick live
        var (live, liveGolem) = SetupTown(startTickOfDay: Start, golemX: 18, golemY: 10);
        Assert.Equal(ErrandError.None, Errands.Send(live.World, Town_.Db, liveGolem));
        live.Run(TotalTicks);

        // 2. FastForward
        var (ffTown, ffGolem) = SetupTown(startTickOfDay: Start, golemX: 18, golemY: 10);
        Assert.Equal(ErrandError.None, Errands.Send(ffTown.World, Town_.Db, ffGolem));
        var ff = new FastForward(ffTown.Loop);
        ff.Start(TotalTicks, TimeFlags.All);
        ff.RunToEnd();
        Assert.Empty(ffTown.Engine.CheckInvariants(ffTown.World));

        // 3. Save/load while walking (after 10 ticks) AND while away (at 22:00)
        var (sl1, slGolem) = SetupTown(startTickOfDay: Start, golemX: 18, golemY: 10);
        Assert.Equal(ErrandError.None, Errands.Send(sl1.World, Town_.Db, slGolem));
        sl1.Run(10);
        Assert.Equal(JobKind.Errand, sl1.State(slGolem).Job!.Kind);

        var storeWalk = new SaveStore(Path.Combine(_dir, "save_walk"));
        storeWalk.Save(sl1.World, Town_.Db.Hash);
        var sl2 = new Town_(storeWalk.Load().World);
        sl2.Run(4 * Hour - 10); // now at 22:00, away
        Assert.True(sl2.World.TryGetEntity(slGolem.Id, out var g2));
        Assert.Equal(Activities.ErrandAway, sl2.State(g2).Activity);

        var storeAway = new SaveStore(Path.Combine(_dir, "save_away"));
        storeAway.Save(sl2.World, Town_.Db.Hash);
        var sl3 = new Town_(storeAway.Load().World);
        sl3.Run(TotalTicks - 4 * Hour);

        var liveEntry = Assert.Single(live.World.Ledger, e => e.Kind == LedgerKinds.Errand);
        var ffEntry = Assert.Single(ffTown.World.Ledger, e => e.Kind == LedgerKinds.Errand);
        var slEntry = Assert.Single(sl3.World.Ledger, e => e.Kind == LedgerKinds.Errand);

        Assert.Equal(liveEntry, ffEntry);
        Assert.Equal(liveEntry, slEntry);
        Assert.Equal(2, live.Count("wheat"));
        Assert.Equal(2, ffTown.Count("wheat"));
        Assert.Equal(2, sl3.Count("wheat"));
    }

    [Fact]
    public void GolemWithTinyFuel_StillReturnsAndDepositsLoot()
    {
        var (t, golem) = SetupTown(startTickOfDay: 19 * Hour, golemX: 20, golemY: 10);
        var s = t.State(golem);
        s.Fuel = 0.01;
        Workers.SetState(golem, s);

        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));
        t.Run(12 * Hour); // 19:00 -> 07:00 next day

        Assert.Equal(2, t.Count("wheat"));
        Assert.Equal(0.01, t.State(golem).Fuel!.Value, 6);
    }

    [Fact]
    public void UnreachableWestEdge_HidesInPlaceAndStillReturnsAtDawn()
    {
        var (t, golem) = SetupTown(startTickOfDay: 19 * Hour, golemX: 15, golemY: 10);
        // Full wall column blocking x = 5 from y = 0..255 (tile kind 4 = wall)
        for (var y = 0; y < WorldConstants.WorldSizeTiles; y++)
            t.World.SetTile(5, y, new Tile(4, 0));

        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));
        t.Run(5);
        Assert.Equal(Activities.ErrandAway, t.State(golem).Activity);
        Assert.Equal((15, 10), (golem.X, golem.Y));

        t.Run(12 * Hour);
        Assert.Equal(2, t.Count("wheat"));
        Assert.Single(t.World.Ledger, e => e.Kind == LedgerKinds.Errand);
    }

    [Fact]
    public void LateDepartureAt1959WithLongWalk_StillReturnsAtDawn()
    {
        // 19:59 is 1 minute (1000/60 ≈ 17 ticks) before night band (20:00)
        var (t, golem) = SetupTown(startTickOfDay: WorldClock.NightBandStartTick - 10, golemX: 240, golemY: 10);
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));

        // Runs through the night while still walking, then crosses dawn at 06:00
        t.Run(10 * Hour + 20);
        Assert.Null(t.State(golem).Errand);
        Assert.Single(t.World.Ledger, e => e.Kind == LedgerKinds.Errand);
    }

    [Fact]
    public void NoStockpile_KeepsLootInCarryWithoutLoss_ThenStoresWhenStockpileAdded()
    {
        var (t, golem) = SetupTown(startTickOfDay: 19 * Hour, golemX: 10, golemY: 10, withStockpile: false);
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));

        t.Run(12 * Hour);
        Assert.DoesNotContain(t.World.Ledger, e => e.Kind == LedgerKinds.ItemLost);
        Assert.NotNull(t.State(golem).Carry);
        Assert.Equal("wheat", t.State(golem).Carry!.Item);
        Assert.Equal(2, t.State(golem).Carry!.N);

        // Now add a stockpile: self-care stores the carried loot
        t.Stock(12, 10);
        Assert.True(t.RunUntil(() => t.Count("wheat") == 2 && t.State(golem).Carry is null, 200) >= 0);
        Assert.DoesNotContain(t.World.Ledger, e => e.Kind == LedgerKinds.ItemLost);
    }

    [Fact]
    public void Offline_HasRunnableWorkTrueDuringErrand_FalseAfterDeposit()
    {
        var (t, golem) = SetupTown(startTickOfDay: 19 * Hour, golemX: 6, golemY: 10);
        Assert.False(t.Engine.HasRunnableWork(t.World));

        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));
        Assert.True(t.Engine.HasRunnableWork(t.World));

        // Even while hidden (job == null, activity == errand_away)
        Assert.True(t.RunUntil(() => t.State(golem).Activity == Activities.ErrandAway, 500) >= 0);
        Assert.True(t.Engine.HasRunnableWork(t.World));

        // After dawn and deposit
        Assert.True(t.RunUntil(() => t.Count("wheat") == 2 && t.State(golem).Job is null, 14 * Hour) >= 0);
        Assert.False(t.Engine.HasRunnableWork(t.World));
    }

    [Fact]
    public void FrozenCalendar_TimeOfDayOnly_StillReturnsAtDawn()
    {
        var (t, golem) = SetupTown(startTickOfDay: 19 * Hour, golemX: 8, golemY: 10);
        Assert.Equal(ErrandError.None, Errands.Send(t.World, Town_.Db, golem));

        var ff = new FastForward(t.Loop);
        ff.Start(12 * Hour, TimeFlags.TimeOfDay);
        ff.RunToEnd();

        Assert.Equal(1, t.World.Clock.Day); // calendar frozen
        Assert.Null(t.State(golem).Errand);
        Assert.Equal(2, t.Count("wheat"));
        Assert.Single(t.World.Ledger, e => e.Kind == LedgerKinds.Errand);
    }
}
