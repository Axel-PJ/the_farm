using Farm.Sim.Logistics;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

public class CaveLightJobTests
{
    private static void CarveCave(World w, int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                w.SetTile(x, y, new Tile(3, Tile.CaveFlag));
    }

    private static (Town_ Town, Entity Low, Entity High) CaveRebalanceSetup(int startTickOfDay)
    {
        var t = new Town_(startTickOfDay);
        CarveCave(t.World, 10, 10, 30, 20);
        var low = t.Stock(12, 12, 2, 2, priority: 1);
        var high = t.Stock(18, 12, 2, 2, priority: 3);
        var ls = Stockpiles.GetState(low);
        ls.Items.Add(Town_.Db, "stone", 4);
        Stockpiles.SetState(low, ls);
        return (t, low, high);
    }

    [Fact]
    public void DiurnalTreant_WorksInCaveOnlyWhenLit()
    {
        // Dark cave: treant takes no haul job
        var (dark, _, darkHigh) = CaveRebalanceSetup(WorldClock.DayBandStartTick);
        var treant = dark.Worker("treant", 15, 15);
        dark.Run(60);
        Assert.Equal(0, Stockpiles.GetState(darkHigh).Items.Count("stone"));
        Assert.Null(dark.State(treant).Job);

        // Out lantern (brightness 0.0): treant still does not haul (will tend the lantern instead, so let's test LightOk directly)
        var (outTown, _, _) = CaveRebalanceSetup(WorldClock.DayBandStartTick);
        var outLantern = Lights.Place(outTown.World, Town_.Db, "cave_lantern", 15, 12)!;
        Lights.Tend(outLantern, -20000);
        var t2 = outTown.Worker("treant", 15, 15);
        var snap = new Snapshot(outTown.World, Town_.Db, outTown.Engine.Reservations, TimeBand.Day, outTown.World.Clock.TickCount);
        var wInfo = snap.Crew.Single(c => c.Entity.Id == t2.Id);
        Assert.False(JobBoard.LightOk(snap, wInfo, 12, 12));

        // Lit lantern in range of both stockpiles: treant completes the rebalance haul
        var (lit, _, litHigh) = CaveRebalanceSetup(WorldClock.DayBandStartTick);
        Assert.NotNull(Lights.Place(lit.World, Town_.Db, "cave_lantern", 15, 12));
        lit.Worker("treant", 15, 15);
        var ticks = lit.RunUntil(() => Stockpiles.GetState(litHigh).Items.Count("stone") == 4, 400);
        Assert.True(ticks >= 0, "Treant should haul stone between lit cave stockpiles.");
    }

    [Fact]
    public void NocturnalMothAndGolem_WorkInDarkCave()
    {
        // Lantern moth at night in dark cave
        var (mothTown, _, mothHigh) = CaveRebalanceSetup(WorldClock.NightBandStartTick);
        mothTown.Worker("lantern_moth", 15, 15);
        Assert.True(mothTown.RunUntil(() => Stockpiles.GetState(mothHigh).Items.Count("stone") == 4, 400) >= 0);

        // Cobble golem in dark cave
        var (golemTown, _, golemHigh) = CaveRebalanceSetup(WorldClock.DayBandStartTick);
        golemTown.Worker("cobble_golem", 15, 15);
        Assert.True(golemTown.RunUntil(() => Stockpiles.GetState(golemHigh).Items.Count("stone") == 4, 400) >= 0);
    }

    [Fact]
    public void TendLight_ThresholdReservationCompletionAndOutRelight()
    {
        var t = new Town_(WorldClock.DayBandStartTick);
        CarveCave(t.World, 10, 10, 20, 20);
        t.World.Clock.Restore(1, WorldClock.DayBandStartTick, 1000);
        var lantern = Lights.Place(t.World, Town_.Db, "cave_lantern", 15, 15)!;
        var w1 = t.Worker("treant", 14, 15);
        var w2 = t.Worker("treant", 16, 15);

        // At tick 10000 (brightness == 0.25): no tend job
        t.World.Clock.Restore(1, WorldClock.DayBandStartTick, 10000);
        var snapAtThreshold = new Snapshot(t.World, Town_.Db, t.Engine.Reservations, TimeBand.Day, 10000);
        Assert.Null(JobBoard.Pick(snapAtThreshold, snapAtThreshold.Crew[0], t.Engine.Reservations, new Dictionary<string, long>(), 10000));

        // At tick 10001 (brightness < 0.25): only one treant claims it, even with two idle
        t.World.Clock.Restore(1, WorldClock.DayBandStartTick, 10001);
        t.Run(5);
        var claimers = new[] { w1, w2 }.Count(w => t.State(w).Job?.Kind == JobKind.TendLight);
        Assert.Equal(1, claimers);
        Assert.Equal(1, t.Engine.Reservations.Get(Keys.Light(lantern.Id)));

        // After work completes, tended_tick is updated and reservation released
        var doneTicks = t.RunUntil(() => Lights.GetState(lantern).TendedTick > 1000, 100);
        Assert.True(doneTicks >= 0);
        Assert.Equal(0, t.Engine.Reservations.Get(Keys.Light(lantern.Id)));

        // Out lantern (0.0) can still be relit by a treant (exempt from light filter)
        Lights.Tend(lantern, -50000);
        Assert.Equal(LightPhase.Out, Lights.PhaseAt(Town_.Db.Lights["cave_lantern"], Lights.GetState(lantern).TendedTick, t.World.Clock.TickCount));
        var relit = t.RunUntil(() => Lights.GetState(lantern).TendedTick > 0, 100);
        Assert.True(relit >= 0);

        // Without any worker, an out lantern stays in the world forever (never breaks)
        var tAlone = new Town_(WorldClock.DayBandStartTick);
        CarveCave(tAlone.World, 10, 10, 15, 15);
        var soloLantern = Lights.Place(tAlone.World, Town_.Db, "cave_lantern", 12, 12)!;
        tAlone.World.Clock.Restore(3, WorldClock.DayBandStartTick, 50000);
        tAlone.Run(10);
        Assert.True(tAlone.World.TryGetEntity(soloLantern.Id, out _));
        Assert.Equal(0.0, Lights.Brightness(Town_.Db.Lights["cave_lantern"], Lights.GetState(soloLantern).TendedTick, tAlone.World.Clock.TickCount));
    }

    [Fact]
    public void OfflineSim_StopsIdleWhenOnlyTendLightRemains()
    {
        var t = new Town_(WorldClock.DayBandStartTick);
        CarveCave(t.World, 10, 10, 20, 20);
        var lantern = Lights.Place(t.World, Town_.Db, "cave_lantern", 15, 15)!;
        Lights.Tend(lantern, -20000); // dim/out -> needs tending
        var treant = t.Worker("treant", 14, 15);

        // Even while the treant is actively running a TendLight job, HasRunnableWork is false
        t.Run(5);
        Assert.Equal(JobKind.TendLight, t.State(treant).Job?.Kind);
        Assert.False(t.Engine.HasRunnableWork(t.World));

        // OfflineSim immediately becomes Idle and never loops forever on lantern tending
        var sim = new OfflineSim(t.Loop, t.Engine, new TimeRules { OfflineSpeedMult = 1.0, OfflineMaxHours = 24 });
        for (var i = 0; i < 100 && !sim.Idle; i++) sim.Pump(TimeSpan.FromSeconds(1));
        Assert.True(sim.Idle);
    }
}
