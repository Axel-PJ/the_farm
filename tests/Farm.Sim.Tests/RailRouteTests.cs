using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

public sealed class RailRouteTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"farm-rail-routes-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static (Town_ Town, Entity S1, Entity S2, Entity StopA, Entity StopB, Entity Cart) SetupLine(int coalInS1 = 100)
    {
        var t = new Town_();
        for (var y = 8; y <= 14; y++)
            for (var x = 6; x <= 26; x++)
                t.World.SetTile(x, y, new Tile(TerrainKinds.Rock, 0));

        var inv = new Inventory(20);
        inv.Add(Db, "stone", 11); inv.Add(Db, "wood", 11);
        inv.Add(Db, "plank", 12); inv.Add(Db, "iron_bar", 2);
        for (var x = 10; x <= 20; x++)
            Assert.True(Rails.PlaceRail(t.World, Db, inv, x, 10).Ok);
        var stopA = Rails.PlaceStop(t.World, Db, inv, 10, 10).Entity!;
        var stopB = Rails.PlaceStop(t.World, Db, inv, 20, 10).Entity!;
        var cart = Rails.PlaceCart(t.World, Db, inv, stopA.Id, stopB.Id).Entity!;

        var s1 = t.Stock(7, 10, 2, 2);
        var s2 = t.Stock(22, 10, 2, 2);
        var st1 = Stockpiles.GetState(s1);
        st1.Items.Add(Db, "coal", coalInS1);
        Stockpiles.SetState(s1, st1);

        return (t, s1, s2, stopA, stopB, cart);
    }

    private static int TotalCoal(World w, Entity s1, Entity s2, Entity stopA, Entity stopB, Entity cart)
    {
        var sum = Stockpiles.GetState(s1).Items.Count("coal")
            + Stockpiles.GetState(s2).Items.Count("coal")
            + Rails.GetStop(stopA).Items.Count("coal")
            + Rails.GetStop(stopB).Items.Count("coal")
            + Rails.GetCart(cart).Cargo.Count("coal");
        foreach (var wk in Workers.All(w))
        {
            var carry = Workers.GetState(wk).Carry;
            if (carry is { Item: "coal" }) sum += carry.N;
        }
        return sum;
    }

    [Fact]
    public void FullChain_S1ToAToCartToBToS2_ConservesTotalEveryTick()
    {
        var (t, s1, s2, stopA, stopB, cart) = SetupLine(coalInS1: 40);
        var (r1, e1) = Routes.Create(t.World, Db, s1.Id, stopA.Id, "coal", maintain: 20);
        var (r2, e2) = Routes.Create(t.World, Db, stopB.Id, s2.Id, "coal");
        Assert.Equal(RouteError.None, e1);
        Assert.Equal(RouteError.None, e2);

        var g1 = t.Worker("cobble_golem", 8, 11);
        var g2 = t.Worker("cobble_golem", 21, 11);
        Workers.SetPinnedRoute(g1, r1!.Id);
        Workers.SetPinnedRoute(g2, r2!.Id);

        for (var i = 0; i < 400; i++)
        {
            t.Run(1);
            Assert.Equal(40, TotalCoal(t.World, s1, s2, stopA, stopB, cart));
        }

        Assert.True(Stockpiles.GetState(s2).Items.Count("coal") >= 20);
    }

    [Fact]
    public void MaintainThreshold_CountsBothStopsCartAndInTransitCarriers()
    {
        var (t, s1, s2, stopA, stopB, cart) = SetupLine(coalInS1: 100);
        var (r1, e1) = Routes.Create(t.World, Db, s1.Id, stopA.Id, "coal", maintain: 20);
        Assert.Equal(RouteError.None, e1);

        var g1 = t.Worker("cobble_golem", 8, 11);
        var g2 = t.Worker("cobble_golem", 9, 11);
        Workers.SetPinnedRoute(g1, r1!.Id);
        Workers.SetPinnedRoute(g2, r1.Id);

        for (var i = 0; i < 300; i++)
        {
            t.Run(1);
            Assert.Equal(100, TotalCoal(t.World, s1, s2, stopA, stopB, cart));
            var lineCount = Carts.LineCount(t.World, stopA.Id, "coal");
            var carried = Workers.All(t.World).Sum(w => Workers.GetState(w).Carry is { Item: "coal" } c ? c.N : 0);
            Assert.True(lineCount + carried <= 20, $"tick {i}: line={lineCount} carried={carried} exceeded maintain 20");
        }

        Assert.Equal(20, Carts.LineCount(t.World, stopA.Id, "coal"));
        Assert.Equal(80, Stockpiles.GetState(s1).Items.Count("coal"));
    }

    [Fact]
    public void CutRailMidTrip_ConservesTotal_AndResumesAfterRepair()
    {
        var (t, s1, s2, stopA, stopB, cart) = SetupLine(coalInS1: 30);
        var (r1, _) = Routes.Create(t.World, Db, s1.Id, stopA.Id, "coal", maintain: 10);
        var (r2, _) = Routes.Create(t.World, Db, stopB.Id, s2.Id, "coal");
        var g1 = t.Worker("cobble_golem", 8, 11);
        var g2 = t.Worker("cobble_golem", 21, 11);
        Workers.SetPinnedRoute(g1, r1!.Id);
        Workers.SetPinnedRoute(g2, r2!.Id);

        // Run until cart is mid-trip carrying coal.
        var mid = t.RunUntil(() => Rails.GetCart(cart).Cargo.Count("coal") > 0 && cart.X > 10 && cart.X < 15, 200);
        Assert.True(mid >= 0);

        // Cut rail at (15, 10).
        var midRail = Rails.AllRails(t.World).Single(r => r.X == 15 && r.Y == 10);
        var inv = new Inventory(10);
        Assert.True(Rails.Remove(t.World, Db, inv, midRail).Ok);

        for (var i = 0; i < 100; i++)
        {
            t.Run(1);
            Assert.Equal(30, TotalCoal(t.World, s1, s2, stopA, stopB, cart));
        }
        Assert.Equal(0, Stockpiles.GetState(s2).Items.Count("coal"));

        // Repair rail -> coal arrives at S2.
        Assert.True(Rails.PlaceRail(t.World, Db, inv, 15, 10).Ok);
        var delivered = t.RunUntil(() => Stockpiles.GetState(s2).Items.Count("coal") >= 10, 300);
        Assert.True(delivered >= 0);
        Assert.Equal(30, TotalCoal(t.World, s1, s2, stopA, stopB, cart));
    }

    [Fact]
    public void RouteClosingLoopThroughRail_IsRejectedAsCycle()
    {
        var (t, s1, s2, stopA, stopB, _) = SetupLine();
        Assert.Equal(RouteError.None, Routes.Create(t.World, Db, s1.Id, stopA.Id, "coal").Error);
        Assert.Equal(RouteError.None, Routes.Create(t.World, Db, stopB.Id, s2.Id, "coal").Error);
        Assert.Equal(RouteError.Cycle, Routes.Create(t.World, Db, s2.Id, s1.Id, "coal").Error);
        Assert.Equal(RouteError.Cycle, Routes.Create(t.World, Db, stopB.Id, stopA.Id, "coal").Error);
    }

    [Fact]
    public void PlaceCart_ClosingCycleWithExistingRoute_ReturnsCycleWithoutMutation()
    {
        var t = new Town_();
        for (var x = 10; x <= 14; x++)
            t.World.SetTile(x, 10, new Tile(TerrainKinds.Rock, 0));

        var inv = new Inventory(20);
        inv.Add(Db, "stone", 5); inv.Add(Db, "wood", 5);
        inv.Add(Db, "plank", 12); inv.Add(Db, "iron_bar", 2);
        for (var x = 10; x <= 14; x++)
            Assert.True(Rails.PlaceRail(t.World, Db, inv, x, 10).Ok);
        var stopA = Rails.PlaceStop(t.World, Db, inv, 10, 10).Entity!;
        var stopB = Rails.PlaceStop(t.World, Db, inv, 14, 10).Entity!;

        // Create route B -> A first, then attempt to place cart A -> B.
        Assert.Equal(RouteError.None, Routes.Create(t.World, Db, stopB.Id, stopA.Id, "coal").Error);
        var plankBefore = inv.Count("plank");
        var ironBefore = inv.Count("iron_bar");

        var res = Rails.PlaceCart(t.World, Db, inv, stopA.Id, stopB.Id);
        Assert.Equal(RailError.Cycle, res.Error);
        Assert.Equal(plankBefore, inv.Count("plank"));
        Assert.Equal(ironBefore, inv.Count("iron_bar"));
        Assert.Empty(Rails.AllCarts(t.World));
    }

    [Fact]
    public void SaveAndLoad_WithLoadedCartInTransit_PreservesCargoDestinationAndMaintain()
    {
        var (t, s1, _, stopA, stopB, cart) = SetupLine(coalInS1: 50);
        var (r1, _) = Routes.Create(t.World, Db, s1.Id, stopA.Id, "coal", maintain: 10);
        var g1 = t.Worker("cobble_golem", 8, 11);
        Workers.SetPinnedRoute(g1, r1!.Id);

        var mid = t.RunUntil(() => Rails.GetCart(cart).Cargo.Count("coal") > 0 && cart.X > 10 && cart.X < 20, 200);
        Assert.True(mid >= 0);

        var store = new SaveStore(_dir);
        store.Save(t.World, Db.Hash);
        var loaded = new Town_(store.Load().World);

        var loadedCart = Rails.AllCarts(loaded.World).Single();
        Assert.Equal(Rails.GetCart(cart).Cargo.Count("coal"), Rails.GetCart(loadedCart).Cargo.Count("coal"));
        Assert.Equal(stopB.Id, Rails.GetCart(loadedCart).Destination);

        loaded.Run(200);
        Assert.Equal(10, Carts.LineCount(loaded.World, stopA.Id, "coal"));
        Assert.Equal(40, Stockpiles.GetState(loaded.World.Entities.Single(e => e.Id == s1.Id)).Items.Count("coal"));
    }

    [Fact]
    public void FineAndCoarseSteps_ProduceIdenticalFinalState()
    {
        var (tFine, s1F, s2F, stopAF, stopBF, _) = SetupLine(coalInS1: 30);
        var (tCoarse, s1C, s2C, stopAC, stopBC, _) = SetupLine(coalInS1: 30);

        var (r1F, _) = Routes.Create(tFine.World, Db, s1F.Id, stopAF.Id, "coal", maintain: 10);
        var (r2F, _) = Routes.Create(tFine.World, Db, stopBF.Id, s2F.Id, "coal");
        var g1F = tFine.Worker("cobble_golem", 8, 11);
        var g2F = tFine.Worker("cobble_golem", 21, 11);
        Workers.SetPinnedRoute(g1F, r1F!.Id);
        Workers.SetPinnedRoute(g2F, r2F!.Id);

        var (r1C, _) = Routes.Create(tCoarse.World, Db, s1C.Id, stopAC.Id, "coal", maintain: 10);
        var (r2C, _) = Routes.Create(tCoarse.World, Db, stopBC.Id, s2C.Id, "coal");
        var g1C = tCoarse.Worker("cobble_golem", 8, 11);
        var g2C = tCoarse.Worker("cobble_golem", 21, 11);
        Workers.SetPinnedRoute(g1C, r1C!.Id);
        Workers.SetPinnedRoute(g2C, r2C!.Id);

        tFine.Run(200);
        tCoarse.Loop.Step(200);
        Assert.Empty(tCoarse.Engine.CheckInvariants(tCoarse.World));

        Assert.Equal(tFine.Fingerprint(), tCoarse.Fingerprint());
    }

    [Fact]
    public void OfflineSimulation_StopsWhenThresholdMet_AndWhenRailCut()
    {
        // Case 1: stops when maintain threshold is met.
        var (t1, s1, _, stopA, _, _) = SetupLine(coalInS1: 50);
        var (r1, _) = Routes.Create(t1.World, Db, s1.Id, stopA.Id, "coal", maintain: 10);
        var g1 = t1.Worker("cobble_golem", 8, 11);
        Workers.SetPinnedRoute(g1, r1!.Id);

        var rules = new TimeRules { OfflineMode = OfflineSimMode.BillsAndProjects, OfflineMaxHours = 24, OfflineSpeedMult = 1.0, MaxTicksPerSlice = 500 };
        var off1 = new OfflineSim(t1.Loop, t1.Engine, rules);
        for (var i = 0; i < 20 && !off1.Idle; i++) off1.Pump(TimeSpan.FromSeconds(10));
        Assert.True(off1.Idle);
        Assert.Equal(10, Carts.LineCount(t1.World, stopA.Id, "coal"));

        // Case 2: rail cut mid-trip -> cart has no pending move, offline stops idle.
        var (t2, _, _, stopA2, _, cart2) = SetupLine(coalInS1: 0);
        var sa2 = Rails.GetStop(stopA2); sa2.Items.Add(Db, "coal", 10); Rails.SetStop(stopA2, sa2);
        Carts.Advance(t2.World, Db, cart2, 5);
        var midRail = Rails.AllRails(t2.World).Single(r => r.X == 15 && r.Y == 10);
        Rails.Remove(t2.World, Db, new Inventory(10), midRail);

        var off2 = new OfflineSim(t2.Loop, t2.Engine, rules);
        off2.Pump(TimeSpan.FromSeconds(10));
        Assert.True(off2.Idle);
        Assert.Equal(10, Rails.GetCart(cart2).Cargo.Count("coal"));
    }
}
