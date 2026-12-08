using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Save;

namespace Farm.Sim.Tests;

public sealed class RouteTests : IDisposable
{
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    [Fact]
    public void Create_ValidatesAllErrorsInOrder()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(10, 2);
        var smelter = t.Station("smelter", 20, 2);
        var worker = t.Worker("treant", 1, 1);

        // UnknownSource
        var (r, err) = Routes.Create(t.World, Town_.Db, new EntityId(999), b.Id);
        Assert.Null(r);
        Assert.Equal(RouteError.UnknownSource, err);
        (_, err) = Routes.Create(t.World, Town_.Db, worker.Id, b.Id);
        Assert.Equal(RouteError.UnknownSource, err);

        // UnknownTarget
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, new EntityId(999));
        Assert.Equal(RouteError.UnknownTarget, err);
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, worker.Id);
        Assert.Equal(RouteError.UnknownTarget, err);

        // SameEndpoint
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, a.Id);
        Assert.Equal(RouteError.SameEndpoint, err);

        // UnknownItem
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "not_an_item");
        Assert.Equal(RouteError.UnknownItem, err);

        // BadMaintain
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 0);
        Assert.Equal(RouteError.BadMaintain, err);
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", -5);
        Assert.Equal(RouteError.BadMaintain, err);
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", Routes.MaxMaintain + 1);
        Assert.Equal(RouteError.BadMaintain, err);

        // MaintainNeedsItem
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, null, 10);
        Assert.Equal(RouteError.MaintainNeedsItem, err);

        // StationNeedsItem
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, smelter.Id);
        Assert.Equal(RouteError.StationNeedsItem, err);

        // ItemNotUsed
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, smelter.Id, "copper_bar");
        Assert.Equal(RouteError.ItemNotUsed, err);

        // Valid station target
        (r, err) = Routes.Create(t.World, Town_.Db, a.Id, smelter.Id, "copper_ore");
        Assert.NotNull(r);
        Assert.Equal(RouteError.None, err);
        Assert.True(Routes.IsRoute(r!));
        Assert.Equal((a.X, a.Y), (r!.X, r.Y));
        Assert.Null(r.Def);

        // Nothing created on error
        Assert.Single(Routes.All(t.World));
    }

    [Fact]
    public void Create_RejectsCycles_AllowsDisjointItems()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(10, 2);
        var c = t.Stock(18, 2);

        // A -> B (any item), then B -> A ("wood") => Cycle
        var (ab, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id);
        Assert.Equal(RouteError.None, err);
        (_, err) = Routes.Create(t.World, Town_.Db, b.Id, a.Id, "wood");
        Assert.Equal(RouteError.Cycle, err);

        // Replace with A -> B ("wood"), then B -> A ("copper_ore") => None
        Assert.True(Routes.Delete(t.World, ab!.Id));
        (_, err) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood");
        Assert.Equal(RouteError.None, err);
        (_, err) = Routes.Create(t.World, Town_.Db, b.Id, a.Id, "copper_ore");
        Assert.Equal(RouteError.None, err);

        // 3-stockpile cycle: A -> B ("wood"), B -> C (any), C -> A ("wood") => Cycle
        (_, err) = Routes.Create(t.World, Town_.Db, b.Id, c.Id);
        Assert.Equal(RouteError.None, err);
        (_, err) = Routes.Create(t.World, Town_.Db, c.Id, a.Id, "wood");
        Assert.Equal(RouteError.Cycle, err);
        // C -> A ("copper_ore") also cycles via A->B? No, A->B is wood, so copper_ore does not cycle!
        (_, err) = Routes.Create(t.World, Town_.Db, c.Id, a.Id, "copper_ore");
        Assert.Equal(RouteError.None, err);
    }

    [Fact]
    public void Amount_ComputesSpecExamples()
    {
        Assert.Equal(5, Routes.Amount(10, 100, 50, 40, 25, 10));
        Assert.Equal(0, Routes.Amount(10, 100, 50, 40, 25, 15));
        Assert.Equal(0, Routes.Amount(10, 100, 50, 40, 50, 0));
        Assert.Equal(3, Routes.Amount(10, 3, 50, null, 999, 999));
        Assert.Equal(0, Routes.Amount(10, 0, 50, null, 0, 0));
        Assert.Equal(0, Routes.Amount(10, 10, 0, null, 0, 0));
    }

    [Fact]
    public void Delete_UnpinsWorkers_AndReturnsFalseForNonRoutes()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(10, 2);
        var w1 = t.Worker("cobble_golem", 1, 1);
        var w2 = t.Worker("cobble_golem", 2, 1);
        var (route, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id, "wood", 20);
        Workers.SetPinnedRoute(w1, route!.Id);
        Workers.SetPinnedRoute(w2, route.Id);

        Assert.False(Routes.Delete(t.World, a.Id));
        Assert.False(Routes.Delete(t.World, new EntityId(999)));
        Assert.True(Routes.Delete(t.World, route.Id));
        Assert.False(Routes.Delete(t.World, route.Id));
        Assert.Empty(Routes.All(t.World));
        Assert.Equal(EntityId.None, Workers.GetState(w1).PinnedRoute);
        Assert.Equal(EntityId.None, Workers.GetState(w2).PinnedRoute);
    }

    [Fact]
    public void Orphans_DetectsRemovedSourceAndTarget()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(10, 2);
        var c = t.Stock(18, 2);
        var (r1, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id);
        var (r2, _) = Routes.Create(t.World, Town_.Db, b.Id, c.Id);

        Assert.Empty(Routes.Orphans(t.World));

        t.World.RemoveEntity(a.Id);
        Assert.Equal([r1!.Id], Routes.Orphans(t.World));

        t.World.RemoveEntity(c.Id);
        Assert.Equal([r1.Id, r2!.Id], Routes.Orphans(t.World));
    }

    [Fact]
    public void SaveLoad_PreservesRoutesAndPinnedRoute()
    {
        var t = new Town_();
        var a = t.Stock(2, 2);
        var b = t.Stock(10, 2);
        var smelter = t.Station("smelter", 20, 2);
        var w = t.Worker("cobble_golem", 1, 1);

        var (r1, _) = Routes.Create(t.World, Town_.Db, a.Id, b.Id);
        var (r2, _) = Routes.Create(t.World, Town_.Db, a.Id, smelter.Id, "copper_ore", 40);
        Workers.SetPinnedRoute(w, r2!.Id);

        var saveDir = Path.Combine(_dir, "save");
        new SaveStore(saveDir).Save(t.World, "hash");
        var loaded = new SaveStore(saveDir).Load().World;

        var loadedRoutes = Routes.All(loaded).ToDictionary(e => e.Id, Routes.GetState);
        Assert.Equal(2, loadedRoutes.Count);

        var s1 = loadedRoutes[r1!.Id];
        Assert.Equal((a.Id, b.Id, (string?)null, (int?)null), (s1.Source, s1.Target, s1.Item, s1.Maintain));

        var s2 = loadedRoutes[r2.Id];
        Assert.Equal((a.Id, smelter.Id, "copper_ore", 40), (s2.Source, s2.Target, s2.Item, s2.Maintain));

        var loadedWorker = Workers.All(loaded).Single();
        Assert.Equal(r2.Id, Workers.GetState(loadedWorker).PinnedRoute);
    }
}
