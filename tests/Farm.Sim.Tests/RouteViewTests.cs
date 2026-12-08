using Farm.Protocol;
using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class RouteViewTests
{
    [Fact]
    public void Endpoint_FormatsStockpileStationAndUnknown()
    {
        var stations = new[] { new StationSnapshot { Id = 7, Def = "smelter", X = 20, Y = 4 } };
        var stockpiles = new[] { new StockpileSnapshot { Id = 3, X = 1, Y = 2, W = 3, H = 3 } };

        Assert.Equal("Stockpile #3", RouteView.Endpoint(Town_.Db, 3, stations, stockpiles));
        Assert.Equal("Stone Smelter (20,4)", RouteView.Endpoint(Town_.Db, 7, stations, stockpiles));
        Assert.Equal("#99", RouteView.Endpoint(Town_.Db, 99, stations, stockpiles));
    }

    [Fact]
    public void Line_FormatsSpecExamples()
    {
        var stations = new[] { new StationSnapshot { Id = 7, Def = "smelter", X = 20, Y = 4 } };
        var stockpiles = new[]
        {
            new StockpileSnapshot { Id = 3, X = 1, Y = 2, W = 3, H = 3 },
            new StockpileSnapshot { Id = 4, X = 6, Y = 2, W = 3, H = 3 },
        };
        var workers = new[]
        {
            new WorkerSnapshot { Id = 1, Name = "Moss", PinnedRoute = 12 },
            new WorkerSnapshot { Id = 2, Name = "Fern", PinnedRoute = 0 },
        };

        var r12 = new RouteSnapshot { Id = 12, SourceId = 3, TargetId = 7, Item = "copper_ore", Maintain = 40 };
        Assert.Equal(
            "Route #12: Stockpile #3 -> Stone Smelter (20,4) | Copper Ore | maintain 40 | porters: Moss",
            RouteView.Line(Town_.Db, r12, stations, stockpiles, workers));

        var r13 = new RouteSnapshot { Id = 13, SourceId = 3, TargetId = 4, Item = "", Maintain = 0 };
        Assert.Equal(
            "Route #13: Stockpile #3 -> Stockpile #4 | any item | porters: none",
            RouteView.Line(Town_.Db, r13, stations, stockpiles, workers));
    }

    [Fact]
    public void NextPin_CyclesRoutesAndHandlesEmptyOrUnknown()
    {
        var routes = new[]
        {
            new RouteSnapshot { Id = 12 },
            new RouteSnapshot { Id = 13 },
        };

        Assert.Equal(12UL, RouteView.NextPin(routes, 0));
        Assert.Equal(13UL, RouteView.NextPin(routes, 12));
        Assert.Equal(0UL, RouteView.NextPin(routes, 13));
        Assert.Equal(0UL, RouteView.NextPin(routes, 99));
        Assert.Equal(0UL, RouteView.NextPin([], 0));
        Assert.Equal(0UL, RouteView.NextPin([], 12));
    }

    [Fact]
    public void NextMaintain_CyclesThresholds()
    {
        Assert.Equal(10, RouteView.NextMaintain(0));
        Assert.Equal(20, RouteView.NextMaintain(10));
        Assert.Equal(40, RouteView.NextMaintain(20));
        Assert.Equal(0, RouteView.NextMaintain(40));
        Assert.Equal(0, RouteView.NextMaintain(99));
    }

    [Fact]
    public void ItemChoices_StockpileAndStationTargets()
    {
        var stations = new[] { new StationSnapshot { Id = 7, Def = "smelter", X = 20, Y = 4 } };
        var stockpiles = new[]
        {
            new StockpileSnapshot
            {
                Id = 3,
                Items = [new ItemCount { Item = "wood", N = 5 }, new ItemCount { Item = "copper_ore", N = 2 }],
            },
            new StockpileSnapshot { Id = 4 },
        };

        Assert.Equal(["", "copper_ore", "wood"], RouteView.ItemChoices(Town_.Db, 3, 4, stations, stockpiles));
        Assert.Equal(["copper_ore", "iron_ore", "wood"], RouteView.ItemChoices(Town_.Db, 3, 7, stations, stockpiles));
    }
}
