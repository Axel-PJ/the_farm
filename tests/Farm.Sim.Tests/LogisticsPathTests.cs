using Farm.Sim;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

public class LogisticsPathTests
{
    private static (World W, Pathfinder P) Open()
    {
        var w = new World();
        var p = new Pathfinder();
        p.Sync(w, Town_.Db);
        return (w, p);
    }

    [Fact]
    public void OpenField_PathIsShortest_AndStopsWithinReach()
    {
        var (_, p) = Open();
        var path = p.FindPath(0, 0, new GoalRect(10, 0, 1, 1))!;
        Assert.Equal(9, path.Length); // arrives on the neighbouring tile
        Assert.Empty(p.FindPath(9, 0, new GoalRect(10, 0, 1, 1))!); // already there
    }

    [Fact]
    public void Path_RoutesAroundStationFootprints()
    {
        var w = new World();
        for (var y = 0; y < 6; y += 2) Assert.NotNull(Farm.Sim.Stations.Workstations.Place(w, Town_.Db, "mill", 10, y));
        var p = new Pathfinder();
        p.Sync(w, Town_.Db);
        var path = p.FindPath(8, 2, new GoalRect(14, 2, 1, 1))!;
        Assert.NotNull(path);
        Assert.True(path.Length > 5); // had to detour around y = 0..5
        foreach (var n in path) Assert.True(p.Walkable(n % 256, n / 256));
        var end = path[^1];
        Assert.True(new GoalRect(14, 2, 1, 1).Reached(end % 256, end / 256));
    }

    [Fact]
    public void WalledInGoal_IsUnreachable()
    {
        var w = new World();
        foreach (var (x, y) in new[] { (28, 28), (30, 28), (32, 28), (28, 30), (32, 30), (28, 32), (30, 32), (32, 32) })
            Assert.NotNull(Farm.Sim.Stations.Workstations.Place(w, Town_.Db, "mill", x, y));
        var p = new Pathfinder();
        p.Sync(w, Town_.Db);
        Assert.Null(p.FindPath(0, 0, new GoalRect(30, 30, 1, 1)));
    }

    [Fact]
    public void Search_IsBudgeted()
    {
        var (_, p) = Open();
        Assert.Null(p.FindPath(0, 0, new GoalRect(200, 200, 1, 1), maxExpansions: 50));
        Assert.True(p.LastExpansions <= 51);
        Assert.NotNull(p.FindPath(0, 0, new GoalRect(200, 200, 1, 1)));
    }

    [Fact]
    public void WalkabilityCache_RebuildsOnlyWhenTheEntitySetChanges()
    {
        var w = new World();
        var p = new Pathfinder();
        p.Sync(w, Town_.Db);
        var baseline = p.CacheRebuilds;
        for (var i = 0; i < 100; i++) p.Sync(w, Town_.Db);
        Assert.Equal(baseline, p.CacheRebuilds);

        Farm.Sim.Stations.Workstations.Place(w, Town_.Db, "mill", 10, 10);
        p.Sync(w, Town_.Db);
        Assert.Equal(baseline + 1, p.CacheRebuilds);
        Assert.False(p.Walkable(10, 10));
        Assert.True(p.Walkable(12, 10));

        p.Invalidate();
        p.Sync(w, Town_.Db);
        Assert.Equal(baseline + 2, p.CacheRebuilds);
    }

    [Fact]
    public void Engine_DoesNotRebuildTheCacheEveryTick()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 8);
        var mill = t.Station("mill", 10, 2);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 4);
        t.Worker("cobble_golem", 4, 4);
        t.Run(2000);
        Assert.True(t.Engine.Paths.CacheRebuilds <= 3, $"rebuilds={t.Engine.Paths.CacheRebuilds}");
    }
}
