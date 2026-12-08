using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

public sealed class RouteJobTests : IDisposable
{
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static void AddStock(Entity zone, string item, int n)
    {
        var st = Stockpiles.GetState(zone);
        st.Items.Add(Town_.Db, item, n);
        Stockpiles.SetState(zone, st);
    }

    private static int StockCount(World w, EntityId zoneId, string item) =>
        w.TryGetEntity(zoneId, out var z) && Stockpiles.IsStockpile(z) ? Stockpiles.GetState(z).Items.Count(item) : 0;

    private static int TotalItemInWorld(World w, string item)
    {
        var total = 0;
        foreach (var z in Stockpiles.All(w)) total += Stockpiles.GetState(z).Items.Count(item);
        foreach (var st in Workstations.All(w))
        {
            var s = Workstations.GetState(st);
            total += s.Input.Count(item) + s.Output.Count(item);
        }
        foreach (var worker in Workers.All(w))
        {
            var c = Workers.GetState(worker).Carry;
            if (c is not null && c.Item == item) total += c.N;
        }
        return total;
    }

    [Fact]
    public void MaintainThreshold_TwoGolemsSamePass_NeverExceedsLimit()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(14, 2);
        AddStock(a, "wood", 40);

        var (route, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 12);
        Assert.Equal(RouteError.None, err);

        var g1 = t.Worker("cobble_golem", 2, 6);
        var g2 = t.Worker("cobble_golem", 3, 6);
        Workers.SetPinnedRoute(g1, route!.Id);
        Workers.SetPinnedRoute(g2, route.Id);

        // First assignment pass: g1 claims 10, g2 claims 2.
        t.Run(LogisticsEngine.AssignIntervalTicks);
        var j1 = t.State(g1).Job;
        var j2 = t.State(g2).Job;
        Assert.NotNull(j1);
        Assert.NotNull(j2);
        Assert.Equal(10, j1!.Stops[0].N);
        Assert.Equal(2, j2!.Stops[0].N);

        // Step tick by tick, checking count(B) + inTransit <= 12 at every tick.
        for (var i = 0; i < 400; i++)
        {
            t.Run(1);
            var atB = StockCount(t.World, b.Id, "wood");
            var inTransit = t.Engine.Reservations.Get($"in:{b.Id}:wood");
            Assert.True(atB + inTransit <= 12, $"tick {t.World.Clock.TickCount}: atB={atB} + inTransit={inTransit} > 12");
        }

        Assert.Equal(12, StockCount(t.World, b.Id, "wood"));
        Assert.Equal(28, StockCount(t.World, a.Id, "wood"));
        Assert.Null(t.State(g1).Job);
        Assert.Null(t.State(g2).Job);
    }

    [Fact]
    public void MaintainThreshold_CountsNonRouteHaulInTransit()
    {
        // Low priority C has 7 wood -> rebalance will haul 7 wood to high-priority B.
        // Route A -> B maintains 12 wood: pinned golem should only take 5 more (7 + 5 = 12).
        var t = new Town_();
        var a = t.Stock(2, 2, priority: 3);
        var b = t.Stock(22, 2, priority: 3);
        var c = t.Stock(22, 10, priority: 1);
        AddStock(a, "wood", 40);
        AddStock(c, "wood", 7);
        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 12);

        var unpinned = t.Worker("cobble_golem", 22, 14);
        var pinned = t.Worker("cobble_golem", 2, 6);
        Workers.SetPinnedRoute(pinned, route!.Id);

        t.Run(LogisticsEngine.AssignIntervalTicks);
        Assert.NotNull(t.State(unpinned).Job);
        Assert.Equal(EntityId.None, t.State(unpinned).Job!.Route);
        Assert.Equal(b.Id, t.State(unpinned).Job!.Stops[1].Entity);
        Assert.Equal(7, t.State(unpinned).Job!.Stops[0].N);

        Assert.NotNull(t.State(pinned).Job);
        Assert.Equal(route.Id, t.State(pinned).Job!.Route);
        Assert.Equal(5, t.State(pinned).Job!.Stops[0].N);

        t.Run(400);
        Assert.Equal(12, StockCount(t.World, b.Id, "wood"));
    }

    [Fact]
    public void RouteToWorkstation_DeliversCopperOreToSmelter()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var smelter = t.Station("smelter", 12, 2);
        AddStock(a, "copper_ore", 15);

        var (route, err) = Routes.Create(t.World, Town_.Db, a.Id, smelter.Id, "copper_ore", 8);
        Assert.Equal(RouteError.None, err);

        var g = t.Worker("cobble_golem", 2, 6);
        Workers.SetPinnedRoute(g, route!.Id);

        var ticks = t.RunUntil(() => Workstations.GetState(smelter).Input.Count("copper_ore") == 8, 400);
        Assert.True(ticks >= 0, "Smelter did not receive 8 copper_ore");
        t.Run(50);
        Assert.Equal(8, Workstations.GetState(smelter).Input.Count("copper_ore"));
        Assert.Equal(7, StockCount(t.World, a.Id, "copper_ore"));
    }

    [Fact]
    public void UnpinnedRoute_DoesNotChangeJobBoardBehavior()
    {
        static string RunWithoutRouteEntity(bool withRoute)
        {
            var t = new Town_();
            var a = t.Stock(2, 2, priority: 3);
            var b = t.Stock(14, 2, priority: 1);
            AddStock(b, "wood", 15);
            t.Worker("cobble_golem", 8, 6);

            EntityId routeId = default;
            if (withRoute)
            {
                var (r, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 10);
                routeId = r!.Id;
            }

            t.Run(250);
            if (routeId.IsValid) t.World.RemoveEntity(routeId);
            return t.Fingerprint();
        }

        Assert.Equal(RunWithoutRouteEntity(false), RunWithoutRouteEntity(true));
    }

    [Fact]
    public void ProtectedTarget_PreventsRebalancePingPong()
    {
        var t = new Town_();
        // A has higher priority than B, but a pinned route A -> B maintains 10 wood in B.
        var a = t.Stock(2, 2, priority: 4);
        var b = t.Stock(12, 2, priority: 1);
        AddStock(a, "wood", 20);

        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 10);
        var pinned = t.Worker("cobble_golem", 2, 6);
        var free = t.Worker("cobble_golem", 12, 6);
        Workers.SetPinnedRoute(pinned, route!.Id);

        t.Run(400);
        Assert.Equal(10, StockCount(t.World, b.Id, "wood"));
        Assert.Equal(10, StockCount(t.World, a.Id, "wood"));
        Assert.Null(t.State(free).Job);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void RemovingEndpoint_DeletesRouteFreesWorkerAndPreservesItems(bool removeSource, bool afterPickup)
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(24, 2);
        var c = t.Stock(12, 10); // fallback stockpile
        AddStock(a, "wood", 20);

        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 10);
        var g = t.Worker("cobble_golem", 12, 6);
        Workers.SetPinnedRoute(g, route!.Id);

        if (afterPickup)
        {
            var ticks = t.RunUntil(() => t.State(g).Carry is { Item: "wood", N: 10 }, 300);
            Assert.True(ticks >= 0, "Worker never picked up wood");
        }
        else
        {
            var ticks = t.RunUntil(() => t.State(g).Job is not null && t.State(g).Carry is null, 50);
            Assert.True(ticks >= 0, "Worker never started route job");
        }

        var removedEntity = removeSource ? a : b;
        var removedStock = StockCount(t.World, removedEntity.Id, "wood");
        var expectedRemaining = TotalItemInWorld(t.World, "wood") - removedStock;

        t.World.RemoveEntity(removedEntity.Id);
        t.Run(20);

        Assert.Empty(Routes.All(t.World));
        Assert.Equal(EntityId.None, t.State(g).PinnedRoute);
        Assert.Null(t.State(g).Job);
        Assert.Null(t.State(g).Carry);
        Assert.Equal(expectedRemaining, TotalItemInWorld(t.World, "wood"));
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == LedgerKinds.ItemLost);
    }

    [Fact]
    public void InterruptedRouteWithNoStockpile_KeepsCarryUntilRoomExists()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(20, 2);
        AddStock(a, "wood", 10);

        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 10);
        var g = t.Worker("cobble_golem", 2, 6);
        Workers.SetPinnedRoute(g, route!.Id);

        var picked = t.RunUntil(() => t.State(g).Carry is { Item: "wood", N: 10 }, 200);
        Assert.True(picked >= 0);

        // Remove both stockpiles: no room anywhere.
        t.World.RemoveEntity(a.Id);
        t.World.RemoveEntity(b.Id);
        t.Run(50);

        Assert.Null(t.State(g).Job);
        Assert.Equal(new ItemStack("wood", 10), t.State(g).Carry);
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == LedgerKinds.ItemLost);

        // Now create a stockpile: worker stores carried wood on next self-care retry.
        var c = t.Stock(6, 6);
        var stored = t.RunUntil(() => t.State(g).Carry is null, 100);
        Assert.True(stored >= 0, "Carried wood was not stored once a stockpile appeared");
        Assert.Equal(10, StockCount(t.World, c.Id, "wood"));
    }

    [Fact]
    public void SaveLoadMidTrip_ResumesJobAndHoldsThreshold()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(22, 2);
        AddStock(a, "wood", 40);

        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 12);
        var g1 = t.Worker("cobble_golem", 2, 6);
        var g2 = t.Worker("cobble_golem", 3, 6);
        Workers.SetPinnedRoute(g1, route!.Id);
        Workers.SetPinnedRoute(g2, route.Id);

        var picked = t.RunUntil(() => t.State(g1).Carry is { Item: "wood", N: 10 }, 200);
        Assert.True(picked >= 0);

        var saveDir = Path.Combine(_dir, "save");
        new SaveStore(saveDir).Save(t.World, "hash");

        var loadedWorld = new SaveStore(saveDir).Load().World;
        var t2 = new Town_(loadedWorld);
        for (var i = 0; i < 400; i++)
        {
            t2.Run(1);
            var atB = StockCount(t2.World, b.Id, "wood");
            var inTransit = t2.Engine.Reservations.Get($"in:{b.Id}:wood");
            Assert.True(atB + inTransit <= 12);
        }

        Assert.Equal(12, StockCount(t2.World, b.Id, "wood"));
        Assert.Equal(28, StockCount(t2.World, a.Id, "wood"));
    }

    [Fact]
    public void HasRunnableWork_BecomesFalseWhenThresholdReached()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(12, 2);
        AddStock(a, "wood", 30);

        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 10);
        var g = t.Worker("cobble_golem", 2, 6);
        Workers.SetPinnedRoute(g, route!.Id);

        Assert.True(t.Engine.HasRunnableWork(t.World));
        var done = t.RunUntil(() => !t.Engine.HasRunnableWork(t.World), 400);
        Assert.True(done >= 0, "HasRunnableWork never became false");
        Assert.Equal(10, StockCount(t.World, b.Id, "wood"));
    }

    private static void CarveCave(World w, int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                w.SetTile(x, y, new Tile(3, Tile.CaveFlag));
    }

    [Fact]
    public void CaveRoute_DiurnalRequiresLightAtBothEndpoints()
    {
        // Two stockpiles in a cave, 16 tiles apart (cave_lantern radius = 6, so one lantern cannot light both).
        static (Town_ Town, Entity Src, Entity Dst, Entity Treant) Setup(bool lightSrc, bool lightDst)
        {
            var t = new Town_(WorldClock.DayBandStartTick);
            CarveCave(t.World, 6, 8, 34, 18);
            var src = t.Stock(10, 12, 2, 2);
            var dst = t.Stock(26, 12, 2, 2);
            AddStock(src, "stone", 20);
            if (lightSrc) Assert.NotNull(Lights.Place(t.World, Town_.Db, "cave_lantern", 12, 12));
            if (lightDst) Assert.NotNull(Lights.Place(t.World, Town_.Db, "cave_lantern", 24, 12));
            var (route, err) = Routes.Create(t.World, Town_.Db, src.Id, dst.Id, "stone", 8);
            Assert.Equal(RouteError.None, err);
            var treant = t.Worker("treant", 18, 14);
            Workers.SetPinnedRoute(treant, route!.Id);
            return (t, src, dst, treant);
        }

        // Source lit, target dark -> diurnal treant does not haul
        var (onlySrc, _, onlySrcDst, onlySrcTreant) = Setup(lightSrc: true, lightDst: false);
        onlySrc.Run(80);
        Assert.Equal(0, StockCount(onlySrc.World, onlySrcDst.Id, "stone"));
        Assert.Null(onlySrc.State(onlySrcTreant).Job);
        Assert.False(onlySrc.Engine.HasRunnableWork(onlySrc.World));

        // Source dark, target lit -> diurnal treant does not haul
        var (onlyDst, _, onlyDstDst, onlyDstTreant) = Setup(lightSrc: false, lightDst: true);
        onlyDst.Run(80);
        Assert.Equal(0, StockCount(onlyDst.World, onlyDstDst.Id, "stone"));
        Assert.Null(onlyDst.State(onlyDstTreant).Job);
        Assert.False(onlyDst.Engine.HasRunnableWork(onlyDst.World));

        // Both endpoints lit -> diurnal treant completes the route
        var (bothLit, _, bothLitDst, _) = Setup(lightSrc: true, lightDst: true);
        var done = bothLit.RunUntil(() => StockCount(bothLit.World, bothLitDst.Id, "stone") == 8, 500);
        Assert.True(done >= 0, "Diurnal treant should haul when both cave endpoints are lit");
        Assert.Empty(bothLit.Engine.CheckInvariants(bothLit.World));

        // Dark cave with cobble_golem -> hauls without any lantern
        var darkGolem = new Town_(WorldClock.DayBandStartTick);
        CarveCave(darkGolem.World, 6, 8, 34, 18);
        var gSrc = darkGolem.Stock(10, 12, 2, 2);
        var gDst = darkGolem.Stock(26, 12, 2, 2);
        AddStock(gSrc, "stone", 20);
        var (gRoute, _) = Routes.Create(darkGolem.World, Town_.Db, gSrc.Id, gDst.Id, "stone", 8);
        var golem = darkGolem.Worker("cobble_golem", 18, 14);
        Workers.SetPinnedRoute(golem, gRoute!.Id);
        Assert.True(darkGolem.RunUntil(() => StockCount(darkGolem.World, gDst.Id, "stone") == 8, 500) >= 0);
    }

    [Fact]
    public void OfflineSim_CompletesRouteAndStopsIdleEvenWithDimLantern()
    {
        var t = new Town_(WorldClock.DayBandStartTick);
        CarveCave(t.World, 6, 8, 24, 18);
        var src = t.Stock(10, 12, 2, 2);
        var dst = t.Stock(16, 12, 2, 2);
        AddStock(src, "stone", 20);

        // One fresh lantern lights both endpoints; a second lantern is dim and needs tending.
        Assert.NotNull(Lights.Place(t.World, Town_.Db, "cave_lantern", 13, 12));
        var dimLantern = Lights.Place(t.World, Town_.Db, "cave_lantern", 20, 12)!;
        Lights.Tend(dimLantern, -20000);

        var (route, err) = Routes.Create(t.World, Town_.Db, src.Id, dst.Id, "stone", 6);
        Assert.Equal(RouteError.None, err);
        var treant = t.Worker("treant", 13, 14);
        Workers.SetPinnedRoute(treant, route!.Id);

        var sim = new OfflineSim(t.Loop, t.Engine, new TimeRules { OfflineSpeedMult = 1.0, OfflineMaxHours = 24 });
        for (var i = 0; i < 400 && !sim.Idle; i++)
            sim.Pump(TimeSpan.FromSeconds(1));

        Assert.True(sim.Idle, "OfflineSim should stop idle once the route threshold is met, ignoring tend_light");
        Assert.Equal(6, StockCount(t.World, dst.Id, "stone"));
        Assert.Empty(t.Engine.CheckInvariants(t.World));
    }

    [Fact]
    public void HeldRouteLoad_PreservedWhenSelfRefuelFails()
    {
        var t = new Town_();
        // Distant stockpile accepting only mana_fuel so the golem cannot drop wood and runs dry on the way.
        var fuelZone = t.Stock(40, 2);
        var fs = Stockpiles.GetState(fuelZone);
        fs.Filter.AllowItems = ["mana_fuel"];
        fs.Items.Add(Town_.Db, "mana_fuel", 5);
        Stockpiles.SetState(fuelZone, fs);

        var golem = t.Worker("cobble_golem", 2, 2);
        var ws = t.State(golem);
        ws.Carry = new ItemStack("wood", 10);
        ws.Fuel = 0.001;
        Workers.SetState(golem, ws);

        // Starts SelfRefuel, then runs dry mid-trip and fails the self-care job.
        var started = t.RunUntil(() => t.State(golem).Job?.Kind == JobKind.SelfRefuel, 40);
        Assert.True(started >= 0, "Golem should start SelfRefuel");
        var dry = t.RunUntil(() => t.State(golem).Job is null && (t.State(golem).Fuel ?? 0) <= 0, 200);
        Assert.True(dry >= 0, "Golem should run dry before reaching distant fuel stockpile");

        Assert.Equal(new ItemStack("wood", 10), t.State(golem).Carry);
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == LedgerKinds.ItemLost);
        Assert.Empty(t.Engine.CheckInvariants(t.World));
    }

    [Fact]
    public void HasRunnableWork_FalseWhenPinnedPorterBlockedByHeldCarry()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(14, 2);
        var sa = Stockpiles.GetState(a);
        sa.Filter.AllowItems = ["stone"];
        sa.Items.Add(Town_.Db, "stone", 20);
        Stockpiles.SetState(a, sa);
        var sb = Stockpiles.GetState(b);
        sb.Filter.AllowItems = ["stone"];
        Stockpiles.SetState(b, sb);

        var (route, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "stone", 10);
        Assert.Equal(RouteError.None, err);

        var golem = t.Worker("cobble_golem", 2, 6);
        var ws = t.State(golem);
        ws.Carry = new ItemStack("wood", 10);
        Workers.SetState(golem, ws);
        Workers.SetPinnedRoute(golem, route!.Id);

        t.Run(600);
        Assert.False(t.Engine.HasRunnableWork(t.World));
        Assert.Equal(new ItemStack("wood", 10), t.State(golem).Carry);
        Assert.Equal(0, StockCount(t.World, b.Id, "stone"));
        Assert.Empty(t.Engine.CheckInvariants(t.World));
    }
}
