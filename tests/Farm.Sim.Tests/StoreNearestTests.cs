using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class StoreNearestTests
{
    [Fact]
    public void Deposits_NearestFirst_ThenSecond_WhenOverflowing()
    {
        var t = new Town_();
        var first = t.Stock(10, 10, 1, 1);
        var second = t.Stock(20, 10, 1, 1);
        var deposited = Stockpiles.StoreNearest(t.World, Town_.Db, 9, 10, "stone", 100);
        Assert.Equal(100, deposited);
        Assert.Equal(99, Stockpiles.GetState(first).Items.Count("stone"));
        Assert.Equal(1, Stockpiles.GetState(second).Items.Count("stone"));
    }

    [Fact]
    public void Deposits_ToNearest_Only()
    {
        var t = new Town_();
        var near = t.Stock(10, 10, 1, 1);
        var far = t.Stock(20, 10, 1, 1);
        var deposited = Stockpiles.StoreNearest(t.World, Town_.Db, 21, 10, "stone", 1);
        Assert.Equal(1, deposited);
        Assert.Equal(1, Stockpiles.GetState(far).Items.Count("stone"));
        Assert.Equal(0, Stockpiles.GetState(near).Items.Count("stone"));
    }

    [Fact]
    public void TiedDistance_WinsByZoneId()
    {
        var t = new Town_();
        var older = t.Stock(8, 10, 1, 1);
        var newer = t.Stock(12, 10, 1, 1);
        var deposited = Stockpiles.StoreNearest(t.World, Town_.Db, 10, 10, "stone", 50);
        Assert.Equal(50, deposited);
        Assert.Equal(50, Stockpiles.GetState(older).Items.Count("stone"));
        Assert.Equal(0, Stockpiles.GetState(newer).Items.Count("stone"));
    }

    [Fact]
    public void ReturnsZero_WhenZoneFullAndItemDoesNotFit()
    {
        var t = new Town_();
        var zone = t.Stock(0, 0, 1, 1);
        var state = Stockpiles.GetState(zone);
        state.Items.Add(Town_.Db, "wood", 99);
        Stockpiles.SetState(zone, state);
        var deposited = Stockpiles.StoreNearest(t.World, Town_.Db, 0, 0, "stone", 1);
        Assert.Equal(0, deposited);
        Assert.Equal(99, Stockpiles.GetState(zone).Items.Count("wood"));
    }

    [Fact]
    public void ReturnsZero_WhenNoStockpile()
    {
        var t = new Town_();
        var deposited = Stockpiles.StoreNearest(t.World, Town_.Db, 0, 0, "stone", 5);
        Assert.Equal(0, deposited);
    }

    [Fact]
    public void ReturnsZero_ForUnknownItem_WithoutThrowing()
    {
        var t = new Town_();
        var zone = t.Stock(0, 0, 1, 1);
        var deposited = Stockpiles.StoreNearest(t.World, Town_.Db, 0, 0, "nope", 5);
        Assert.Equal(0, deposited);
        Assert.Equal(0, Stockpiles.GetState(zone).Items.Count("nope"));
    }
}
