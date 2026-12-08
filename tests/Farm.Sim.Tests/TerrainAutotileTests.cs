using Farm.Protocol.Client;
using Farm.Sim;

namespace Farm.Sim.Tests;

/// <summary>M3a-3c (Godot-free): type visuel d'une tuile et masque de voisinage de l'autotiling client.</summary>
public sealed class TerrainAutotileTests
{
    // Classify : chaque règle, dans l'ordre de priorité.

    [Theory]
    [InlineData(TerrainKinds.Wall, TerrainVisual.CaveWall)]
    [InlineData(TerrainKinds.Water, TerrainVisual.Water)]
    [InlineData(TerrainKinds.River, TerrainVisual.River)]
    [InlineData(TerrainKinds.Waterfall, TerrainVisual.Waterfall)]
    [InlineData(TerrainKinds.Dock, TerrainVisual.Dock)]
    [InlineData(TerrainKinds.Bridge, TerrainVisual.Bridge)]
    public void Classify_terrain_kinds_map_directly(ushort kind, TerrainVisual expected)
    {
        Assert.Equal(expected, TerrainAutotile.Classify(new Tile(kind, 0), wet: false));
        // Les types d'eau et de muraille priment sur les drapeaux de sol.
        Assert.Equal(expected, TerrainAutotile.Classify(new Tile(kind, Tile.TilledFlag | Tile.IndoorFlag), wet: true));
    }

    [Fact]
    public void Classify_tilled_is_dry_or_wet_by_caller()
    {
        var tilled = new Tile(TerrainKinds.Grass, Tile.TilledFlag);
        Assert.Equal(TerrainVisual.Tilled, TerrainAutotile.Classify(tilled, wet: false));
        Assert.Equal(TerrainVisual.TilledWet, TerrainAutotile.Classify(tilled, wet: true));
    }

    [Fact]
    public void Classify_indoor_beats_cave_floor_and_rock()
    {
        Assert.Equal(TerrainVisual.Indoor, TerrainAutotile.Classify(new Tile(TerrainKinds.Grass, Tile.IndoorFlag), wet: false));
        Assert.Equal(TerrainVisual.Indoor, TerrainAutotile.Classify(new Tile(TerrainKinds.Rock, Tile.IndoorFlag), wet: false));
    }

    [Fact]
    public void Classify_cave_flag_gives_cave_floor_even_on_rock()
    {
        Assert.Equal(TerrainVisual.CaveFloor, TerrainAutotile.Classify(new Tile(TerrainKinds.Rock, Tile.CaveFlag), wet: false));
        Assert.Equal(TerrainVisual.CaveFloor, TerrainAutotile.Classify(new Tile(TerrainKinds.Grass, Tile.CaveFlag), wet: false));
    }

    [Fact]
    public void Classify_rock_without_flags_is_rock()
    {
        Assert.Equal(TerrainVisual.Rock, TerrainAutotile.Classify(new Tile(TerrainKinds.Rock, 0), wet: false));
    }

    [Fact]
    public void Classify_grass_and_unknown_kind_are_grass()
    {
        Assert.Equal(TerrainVisual.Grass, TerrainAutotile.Classify(new Tile(TerrainKinds.Grass, 0), wet: false));
        Assert.Equal(TerrainVisual.Grass, TerrainAutotile.Classify(new Tile(999, 0), wet: false));
    }

    // Connects

    [Fact]
    public void Connects_water_family_joins_each_other_and_dock()
    {
        TerrainVisual[] water = [TerrainVisual.Water, TerrainVisual.River, TerrainVisual.Waterfall];
        foreach (var self in water)
        {
            foreach (var other in water) Assert.True(TerrainAutotile.Connects(self, other));
            Assert.True(TerrainAutotile.Connects(self, TerrainVisual.Dock));
            Assert.True(TerrainAutotile.Connects(self, TerrainVisual.Bridge));
            Assert.False(TerrainAutotile.Connects(self, TerrainVisual.Grass));
        }
    }

    [Fact]
    public void Connects_tilled_joins_only_tilled_kinds()
    {
        Assert.True(TerrainAutotile.Connects(TerrainVisual.Tilled, TerrainVisual.TilledWet));
        Assert.True(TerrainAutotile.Connects(TerrainVisual.TilledWet, TerrainVisual.Tilled));
        Assert.False(TerrainAutotile.Connects(TerrainVisual.Tilled, TerrainVisual.Grass));
        Assert.False(TerrainAutotile.Connects(TerrainVisual.TilledWet, TerrainVisual.Water));
    }

    [Fact]
    public void Connects_cave_wall_and_dock_are_strict()
    {
        Assert.True(TerrainAutotile.Connects(TerrainVisual.CaveWall, TerrainVisual.CaveWall));
        Assert.False(TerrainAutotile.Connects(TerrainVisual.CaveWall, TerrainVisual.CaveFloor));
        Assert.True(TerrainAutotile.Connects(TerrainVisual.Dock, TerrainVisual.Dock));
        Assert.False(TerrainAutotile.Connects(TerrainVisual.Dock, TerrainVisual.Water));
        Assert.True(TerrainAutotile.Connects(TerrainVisual.Bridge, TerrainVisual.Bridge));
        Assert.False(TerrainAutotile.Connects(TerrainVisual.Bridge, TerrainVisual.River));
    }

    [Fact]
    public void Connects_borderless_visuals_always_true()
    {
        TerrainVisual[] borderless = [TerrainVisual.Grass, TerrainVisual.Indoor, TerrainVisual.Rock, TerrainVisual.CaveFloor];
        foreach (var self in borderless)
            foreach (var other in Enum.GetValues<TerrainVisual>())
                Assert.True(TerrainAutotile.Connects(self, other));
    }

    [Fact]
    public void Connects_is_not_symmetric()
    {
        Assert.True(TerrainAutotile.Connects(TerrainVisual.Water, TerrainVisual.Dock));
        Assert.False(TerrainAutotile.Connects(TerrainVisual.Dock, TerrainVisual.Water));
    }

    // Mask

    [Fact]
    public void Mask_water_with_grass_north_is_14()
    {
        Assert.Equal(14, TerrainAutotile.Mask(TerrainVisual.Water, TerrainVisual.Grass, TerrainVisual.Water, TerrainVisual.Water, TerrainVisual.Water));
    }

    [Fact]
    public void Mask_water_with_grass_north_and_west_is_6()
    {
        Assert.Equal(6, TerrainAutotile.Mask(TerrainVisual.Water, TerrainVisual.Grass, TerrainVisual.Water, TerrainVisual.Water, TerrainVisual.Grass));
    }

    [Fact]
    public void Mask_null_neighbour_counts_as_connected()
    {
        Assert.Equal(15, TerrainAutotile.Mask(TerrainVisual.Water, TerrainVisual.Dock, null, TerrainVisual.River, TerrainVisual.Water));
    }

    [Fact]
    public void Mask_cave_wall_next_to_cave_floor_south_is_11()
    {
        Assert.Equal(11, TerrainAutotile.Mask(TerrainVisual.CaveWall, TerrainVisual.CaveWall, TerrainVisual.CaveWall, TerrainVisual.CaveFloor, TerrainVisual.CaveWall));
    }

    [Fact]
    public void Mask_grass_is_always_full()
    {
        Assert.Equal(15, TerrainAutotile.Mask(TerrainVisual.Grass, TerrainVisual.Water, TerrainVisual.Water, TerrainVisual.Water, TerrainVisual.Water));
    }

    [Fact]
    public void Mask_all_null_neighbours_is_all()
    {
        Assert.Equal(TerrainAutotile.All, TerrainAutotile.Mask(TerrainVisual.Tilled, null, null, null, null));
    }

    [Fact]
    public void Mask_bit_constants_match_spec()
    {
        Assert.Equal(1, TerrainAutotile.North);
        Assert.Equal(2, TerrainAutotile.East);
        Assert.Equal(4, TerrainAutotile.South);
        Assert.Equal(8, TerrainAutotile.West);
        Assert.Equal(15, TerrainAutotile.All);
    }
}
