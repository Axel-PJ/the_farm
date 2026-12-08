using Farm.Sim;
using Farm.Sim.Construction;
using Con = Farm.Sim.Construction.Construction;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

/// <summary>M3a-1g: water, rivers, walls, docks and waterfalls (non-buildable terrain) and cave tiles refuse tilling, planting and construction.</summary>
public sealed class BuildableTerrainTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private const ushort Water = 1; // buildable: false
    private const ushort Rock = 3;  // buildable: true

    /// <summary>Fills the w×h rectangle at (x, y) with the given terrain kind.</summary>
    private static void Fill(World w, int x, int y, int width, int height, ushort kind)
    {
        for (var ty = y; ty < y + height; ty++)
            for (var tx = x; tx < x + width; tx++)
                w.SetTile(tx, ty, new Tile(kind, 0));
    }

    [Fact]
    public void CanBuildOn_is_false_as_soon_as_one_tile_is_water()
    {
        var w = new World();
        Fill(w, 10, 10, 2, 2, Rock);
        Assert.True(Db.CanBuildOn(w, 10, 10, 2, 2));
        w.SetTile(11, 11, new Tile(Water, 0));
        Assert.False(Db.CanBuildOn(w, 10, 10, 2, 2));
    }

    [Fact]
    public void Till_refuses_water_and_accepts_rock()
    {
        var farm = new FarmingSystem(Db);

        var water = new World();
        water.SetTile(10, 10, new Tile(Water, 0));
        Assert.Equal(FarmError.BadTerrain, farm.Till(water, 10, 10).Error);

        var rock = new World();
        rock.SetTile(10, 10, new Tile(Rock, 0));
        Assert.Equal(FarmError.None, farm.Till(rock, 10, 10).Error);
    }

    [Fact]
    public void Till_refuses_a_cave_tile_even_on_rock()
    {
        var w = new World();
        w.SetTile(10, 10, new Tile(Rock, Tile.CaveFlag));
        Assert.Equal(FarmError.BadTerrain, new FarmingSystem(Db).Till(w, 10, 10).Error);
    }

    [Fact]
    public void Stockpiles_Create_refuses_water_and_accepts_rock()
    {
        var water = new World();
        water.SetTile(10, 10, new Tile(Water, 0));
        Assert.Null(Stockpiles.Create(water, Db, 9, 9, 2, 2));

        var rock = new World();
        Fill(rock, 9, 9, 2, 2, Rock);
        Assert.NotNull(Stockpiles.Create(rock, Db, 9, 9, 2, 2));
    }

    [Fact]
    public void Workstations_Place_refuses_water_and_accepts_rock()
    {
        // "smelter" is a 2×2 outdoor station.
        var water = new World();
        water.SetTile(10, 10, new Tile(Water, 0));
        Assert.Null(Workstations.Place(water, Db, "smelter", 9, 9));

        var rock = new World();
        Fill(rock, 9, 9, 2, 2, Rock);
        Assert.NotNull(Workstations.Place(rock, Db, "smelter", 9, 9));
    }

    [Fact]
    public void Habitats_Place_refuses_water_and_accepts_rock()
    {
        // "loam_patch" is a 1×1 outdoor habitat.
        var water = new World();
        water.SetTile(10, 10, new Tile(Water, 0));
        Assert.Null(Habitats.Place(water, Db, "loam_patch", 10, 10));

        var rock = new World();
        rock.SetTile(10, 10, new Tile(Rock, 0));
        Assert.NotNull(Habitats.Place(rock, Db, "loam_patch", 10, 10));
    }

    [Fact]
    public void Construction_Place_refuses_water_and_accepts_rock()
    {
        // "workshop_shed" footprint is 6×5; ignoreUnlock keeps the tech gate out of this test.
        var water = new World();
        Fill(water, 9, 9, 6, 5, Rock);
        water.SetTile(10, 10, new Tile(Water, 0));
        Assert.Equal(ConstructionStatus.Blocked, Con.Place(water, Db, "workshop_shed", 9, 9, ignoreUnlock: true).Status);

        var rock = new World();
        Fill(rock, 9, 9, 6, 5, Rock);
        Assert.Equal(ConstructionStatus.Ok, Con.Place(rock, Db, "workshop_shed", 9, 9, ignoreUnlock: true).Status);
    }

    [Fact]
    public void ResourceNodes_Plant_refuses_water_and_cave_and_accepts_grass()
    {
        var inv = new Inventory(10);
        inv.Add(Db, "sapling", 3);

        var water = new World();
        water.SetTile(50, 50, new Tile(Water, 0));
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(water, Db, inv, "tree", 50, 50).Error);

        var cave = new World();
        cave.SetTile(50, 50, new Tile(0, Tile.CaveFlag));
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(cave, Db, inv, "tree", 50, 50).Error);

        var grass = new World();
        Assert.Equal(NodeError.None, ResourceNodes.Plant(grass, Db, inv, "tree", 50, 50).Error);
    }
}
