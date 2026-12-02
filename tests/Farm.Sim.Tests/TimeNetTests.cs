using Farm.Protocol;
using Farm.Server;
using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>Step 8 server behaviour: co-op sleep skip (bounded per frame, client fade state) and the Morning Town Ledger on first join.</summary>
public sealed class TimeNetTests
{
    private const int Hour = WorldClock.TicksPerHour;
    private static string Secret(int i) => $"client-secret-number-{i:D4}-abcdef";

    private sealed class Rig : IDisposable
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly Town_ Town;
        public readonly GameServer Server;
        public readonly List<GameClient> Clients = [];

        public Rig(int startTick, TimeRules? rules = null)
        {
            Town = new Town_(startTick);
            Server = new GameServer(Net.Server, Town.Loop, Town_.Db, Town.Farming, new ServerOptions { Time = rules ?? new TimeRules { OfflineSpeedMult = 1.0 } }, Town.Engine);
        }

        public GameClient Join(int i)
        {
            var c = new GameClient(Net.CreateClient(), Town_.Db.Hash, Secret(i), $"P{i}");
            Clients.Add(c);
            for (var n = 0; n < 40 && c.State is ClientState.Connecting or ClientState.Handshaking; n++) Step();
            Assert.Equal(ClientState.Connected, c.State);
            return c;
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                foreach (var c in Clients) c.Poll();
            }
        }

        public void Dispose() { foreach (var c in Clients) c.Dispose(); Server.Dispose(); }
    }

    [Fact]
    public void TimeStatus_ReplicatesSeasonAndYear_AndResendsWhenTheSeasonTurns()
    {
        using var rig = new Rig(Hour * 6);
        rig.Town.World.Clock.Restore(4 * WorldClock.DefaultDaysPerSeason, WorldClock.TicksPerDay - 40, 0); // last day of year 1, 40 ticks to midnight
        var c = rig.Join(1);
        rig.Step(2);
        Assert.Equal((3, 1), (c.WorldSeason, c.WorldYear)); // winter, year 1
        rig.Step(60);                                        // midnight passes: winter -> spring of year 2
        Assert.Equal((0, 2), (c.WorldSeason, c.WorldYear));
    }

    [Fact]
    public void Sleep_IsRefusedByDay()
    {
        using var rig = new Rig(WorldClock.DayBandStartTick);
        var a = rig.Join(1);
        var seq = a.Send(new SleepIntent { Sleeping = true });
        rig.Step(3);
        Assert.Equal(CommandStatus.Rejected, a.Acks[seq].Status);
        Assert.False(rig.Server.SkippingNight);
    }

    [Fact]
    public void Sleep_BelowQuorum_DoesNotSkip()
    {
        using var rig = new Rig(22 * Hour);
        var a = rig.Join(1); rig.Join(2); rig.Join(3);                // 1 of 3 = 33% < 50%
        a.Send(new SleepIntent { Sleeping = true });
        rig.Step(10);
        Assert.False(rig.Server.SkippingNight);
        Assert.Equal(1, a.SleepingPlayers);
        Assert.Equal(3, a.OnlinePlayers);
        Assert.InRange(rig.Town.World.Clock.TickOfDay, 22 * Hour, 22 * Hour + 100);      // real time only
    }

    [Fact]
    public void Sleep_AtQuorum_FastForwardsToMorning_InBoundedSlices_WithClientFade()
    {
        var rules = new TimeRules { MaxTicksPerSlice = 400 };
        using var rig = new Rig(20 * Hour, rules);
        var a = rig.Join(1); var b = rig.Join(2);
        var world = rig.Town.World;
        a.Send(new SleepIntent { Sleeping = true });                  // 1 of 2 = 50% ≥ 50%
        rig.Step(2);
        Assert.True(rig.Server.SkippingNight);
        Assert.True(a.TimeSkipping && b.TimeSkipping);                // clients fade

        var worst = 0L;
        var ticks = 0;
        while (rig.Server.SkippingNight && ticks++ < 200)
        {
            var before = world.Clock.TickCount;
            rig.Step();
            worst = Math.Max(worst, world.Clock.TickCount - before);
        }
        Assert.True(worst <= rules.MaxTicksPerSlice, $"a single frame replayed {worst} ticks");
        Assert.InRange(ticks, 20, 40);                                // 10,000 ticks / 400 per frame
        Assert.Equal(WorldClock.DayBandStartTick, world.Clock.TickOfDay);
        Assert.Equal(2, world.Clock.Day);                             // calendar advanced: it is a real night
        rig.Step(3);
        Assert.False(a.TimeSkipping || b.TimeSkipping);
        Assert.Equal(0, rig.Server.SleepingPlayers);                  // everyone wakes up
    }

    [Fact]
    public void Sleep_WakingUpCancelsTheSkip()
    {
        using var rig = new Rig(20 * Hour);
        var a = rig.Join(1); rig.Join(2);
        a.Send(new SleepIntent { Sleeping = true });
        rig.Step(5);
        Assert.True(rig.Server.SkippingNight);
        a.Send(new SleepIntent { Sleeping = false });
        rig.Step(3);
        Assert.False(rig.Server.SkippingNight);
        Assert.True(rig.Town.World.Clock.TickCount < 4 * Hour);   // woke long before morning
    }

    [Fact]
    public void SleepSkip_RunsTheLogisticsSystems()
    {
        using var rig = new Rig(20 * Hour);
        var t = rig.Town;
        t.World.Treasury = 500;
        t.Stock(2, 2); t.Store("wheat", 10); t.Store("mana_fuel", 6);
        Bills.Add(t.World, Town_.Db, t.Station("mill", 8, 2), "flour_from_wheat", BillModes.DoN, 3);
        Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5);
        var a = rig.Join(1);
        a.Send(new SleepIntent { Sleeping = true });                  // 1 of 1
        rig.Step(60);
        Assert.Equal(3, t.Count("flour"));
        Assert.Equal(2, t.World.Clock.Day);
    }

    [Fact]
    public void OfflineServer_RunsBillsAndProjects_ThenTheFirstJoinerGetsTheMorningLedger()
    {
        using var rig = new Rig(20 * Hour);
        var t = rig.Town;
        t.World.Treasury = 500;
        t.Stock(2, 2); t.Store("wheat", 10); t.Store("mana_fuel", 6);
        Bills.Add(t.World, Town_.Db, t.Station("mill", 8, 2), "flour_from_wheat", BillModes.DoN, 3);
        Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5);

        rig.Step(4000);                                               // nobody home: offline sim (1x speed in this rig)
        Assert.Equal(3, t.Count("flour"));
        Assert.Equal(1, t.World.Clock.Day);                           // calendar frozen
        var idleAt = t.World.Clock.TickCount;
        rig.Step(200);
        Assert.Equal(idleAt, t.World.Clock.TickCount);                // bills done → the sim idles

        var a = rig.Join(1);
        rig.Step(3);
        Assert.NotNull(a.MorningLedger);
        Assert.Equal(["flour"], a.MorningLedger!.ProducedItems);
        Assert.Equal([3], a.MorningLedger.ProducedCounts);
        Assert.Contains("Morning Town Ledger", a.MorningLedger.Text);
        Assert.Contains("TargetMet", a.MorningLedger.Text);
        Assert.Equal(t.World.Ledger.Count, t.World.LedgerCursor);

        var b = rig.Join(2);                                          // not the first joiner: no recap
        rig.Step(3);
        Assert.Null(b.MorningLedger);
        Assert.True(t.World.Clock.TickCount > idleAt);                // live time runs again with players online
    }

    [Fact]
    public void LeavingStartsAFreshOfflinePeriod_AndNothingFromOnlinePlayIsReported()
    {
        using var rig = new Rig(WorldClock.DayBandStartTick);
        var t = rig.Town;
        t.World.Treasury = 500;
        t.Stock(2, 2); t.Store("wheat", 10); t.Store("mana_fuel", 6);
        var a = rig.Join(1);
        Bills.Add(t.World, Town_.Db, t.Station("mill", 8, 2), "flour_from_wheat", BillModes.DoN, 1);
        Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5);
        rig.Step(1500);                                               // the flour is made while the player watches
        Assert.Equal(1, t.Count("flour"));
        a.Dispose();
        rig.Clients.Clear();
        rig.Step(300);                                                // offline: nothing runnable

        var b = rig.Join(1);
        rig.Step(3);
        Assert.Null(b.MorningLedger);                                 // nothing happened while away
    }

    [Fact]
    public void PausedOfflineMode_FreezesTheWorldWhileEmpty()
    {
        using var rig = new Rig(20 * Hour, new TimeRules { OfflineMode = OfflineSimMode.Paused });
        rig.Step(500);
        Assert.Equal(0, rig.Town.World.Clock.TickCount);
    }
}
