using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>M3a-1h (ADR-008 §2): a tile's environment is <c>cave</c>, else <c>indoor</c>, else <c>outdoor</c>, and every placement rule reads it.</summary>
public sealed class CaveEnvironmentTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private static World WorldOn(Season season)
    {
        var w = new World();
        w.Clock.Restore(1 + (int)season * WorldClock.DefaultDaysPerSeason, WorldClock.DayBandStartTick, 0);
        return w;
    }

    [Fact]
    public void EnvAt_IsCave_ThenIndoor_ThenOutdoor()
    {
        var w = new World();
        w.SetTile(1, 1, new Tile(0, Tile.CaveFlag));
        w.SetTile(2, 2, new Tile(0, Tile.IndoorFlag));
        w.SetTile(3, 3, new Tile(0, Tile.IndoorFlag | Tile.CaveFlag)); // cave wins over the indoor bit
        Assert.Equal("outdoor", JobBoard.EnvAt(w, 0, 0));
        Assert.Equal("cave", JobBoard.EnvAt(w, 1, 1));
        Assert.Equal("indoor", JobBoard.EnvAt(w, 2, 2));
        Assert.Equal("cave", JobBoard.EnvAt(w, 3, 3));
    }

    [Fact]
    public void Workstation_RefusedInCave_AcceptedOutdoors()
    {
        var w = new World();
        for (var x = 10; x < 12; x++) for (var y = 10; y < 12; y++) w.SetTile(x, y, new Tile(0, Tile.CaveFlag)); // whole 2x2 footprint
        Assert.Null(Workstations.Place(w, Db, "mill", 10, 10));
        Assert.NotNull(Workstations.Place(w, Db, "mill", 20, 20));
    }

    [Fact]
    public void Workstation_IndoorOnly_RefusedInCave()
    {
        var w = new World();
        for (var x = 10; x < 12; x++) for (var y = 10; y < 12; y++) w.SetTile(x, y, new Tile(0, Tile.CaveFlag)); // whole 2x2 footprint
        Assert.Null(Workstations.Place(w, Db, "loom", 10, 10));
    }

    [Fact]
    public void Workstation_FootprintMixingCaveAndOutdoor_IsRefused()
    {
        var w = new World();
        w.SetTile(31, 31, new Tile(0, Tile.CaveFlag)); // one cell of the 2x2 mill footprint
        Assert.Null(Workstations.Place(w, Db, "mill", 30, 30));
    }

    [Fact]
    public void Habitat_RefusedInCave_AcceptedOutdoors()
    {
        var w = new World();
        w.SetTile(10, 10, new Tile(0, Tile.CaveFlag));
        Assert.Null(Habitats.Place(w, Db, "loam_patch", 10, 10));
        Assert.NotNull(Habitats.Place(w, Db, "loam_patch", 20, 20));
    }

    [Fact]
    public void Crop_WithEnvironments_RefusedInCave()
    {
        var farm = new FarmingSystem(Db);
        var w = WorldOn(Season.Spring);
        w.SetTile(5, 5, new Tile(0, Tile.TilledFlag | Tile.CaveFlag));
        Assert.Equal(FarmError.WrongEnvironment, farm.Plant(w, 5, 5, "clover_herb").Error);

        w.SetTile(6, 6, new Tile(0, Tile.TilledFlag));
        Assert.True(farm.Plant(w, 6, 6, "clover_herb").Ok); // same crop, same season, outdoors
    }
}
