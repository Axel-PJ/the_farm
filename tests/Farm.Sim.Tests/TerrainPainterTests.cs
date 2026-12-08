using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>Peinture procédurale des tuiles de terrain 16x16 (issue #189).</summary>
public sealed class TerrainPainterTests
{
    private static uint Pixel(uint[] pixels, int x, int y) => pixels[y * TerrainPainter.Size + x];

    [Fact]
    public void Paint_spring_variant0_examples_match_spec()
    {
        var grass = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Spring, 0);
        Assert.Equal(0x78A64AFFu, Pixel(grass, 1, 0));

        var tilled = TerrainPainter.Paint(TerrainVisual.Tilled, 15, Season.Spring, 0);
        Assert.Equal(0x5E4032FFu, Pixel(tilled, 8, 8));
        Assert.Equal(0x4F362AFFu, Pixel(tilled, 8, 2));

        var tilledWet = TerrainPainter.Paint(TerrainVisual.TilledWet, 15, Season.Spring, 0);
        Assert.Equal(0x463025FFu, Pixel(tilledWet, 8, 8));

        var waterN = TerrainPainter.Paint(TerrainVisual.Water, 14, Season.Spring, 0);
        Assert.Equal(0xA9C9D8FFu, Pixel(waterN, 8, 0));
        Assert.Equal(0x6A9BB5FFu, Pixel(waterN, 8, 1));
        Assert.Equal(0x3A6F8FFFu, Pixel(waterN, 8, 8));

        var waterNW = TerrainPainter.Paint(TerrainVisual.Water, 6, Season.Spring, 0);
        Assert.Equal(0x78A64AFFu, Pixel(waterNW, 0, 0));

        var caveWallS = TerrainPainter.Paint(TerrainVisual.CaveWall, 11, Season.Spring, 0);
        Assert.Equal(0x3C3F4AFFu, Pixel(caveWallS, 8, 8));
        Assert.Equal(0x8B8F99FFu, Pixel(caveWallS, 8, 10));
        Assert.Equal(0x5D6170FFu, Pixel(caveWallS, 8, 15));
    }

    [Fact]
    public void Paint_all_combinations_have_256_opaque_pixels()
    {
        var visuals = Enum.GetValues<TerrainVisual>();
        var seasons = Enum.GetValues<Season>();
        Assert.Equal(12, visuals.Length);
        Assert.Equal(4, seasons.Length);

        foreach (var visual in visuals)
        {
            foreach (var season in seasons)
            {
                for (int mask = 0; mask < 16; mask++)
                {
                    for (int variant = 0; variant <= 1; variant++)
                    {
                        var pixels = TerrainPainter.Paint(visual, mask, season, variant);
                        Assert.Equal(256, pixels.Length);
                        foreach (var px in pixels)
                            Assert.Equal(0xFFu, px & 0xFFu);
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(Season.Spring)]
    [InlineData(Season.Summer)]
    [InlineData(Season.Autumn)]
    [InlineData(Season.Winter)]
    public void Paint_mask15_core_terrain_images_are_all_distinct(Season season)
    {
        TerrainVisual[] visuals =
        [
            TerrainVisual.Grass,
            TerrainVisual.Tilled,
            TerrainVisual.TilledWet,
            TerrainVisual.Water,
            TerrainVisual.River,
            TerrainVisual.CaveFloor,
            TerrainVisual.CaveWall,
        ];

        var images = visuals.Select(v => TerrainPainter.Paint(v, 15, season, 0)).ToArray();
        for (int i = 0; i < images.Length; i++)
        {
            for (int j = i + 1; j < images.Length; j++)
            {
                Assert.False(images[i].SequenceEqual(images[j]),
                    $"{visuals[i]} and {visuals[j]} produced identical images in {season}");
            }
        }
    }

    [Fact]
    public void Paint_normalizes_variant_with_lsb()
    {
        var v0 = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Autumn, 0);
        var v2 = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Autumn, 2);
        var vNeg2 = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Autumn, -2);
        Assert.Equal(v0, v2);
        Assert.Equal(v0, vNeg2);

        var v1 = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Autumn, 1);
        var v3 = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Autumn, 3);
        var vNeg1 = TerrainPainter.Paint(TerrainVisual.Grass, 15, Season.Autumn, -1);
        Assert.Equal(v1, v3);
        Assert.Equal(v1, vNeg1);
    }

    [Theory]
    [InlineData(TerrainVisual.Grass)]
    [InlineData(TerrainVisual.Indoor)]
    [InlineData(TerrainVisual.Rock)]
    [InlineData(TerrainVisual.CaveFloor)]
    public void Paint_borderless_visuals_ignore_mask(TerrainVisual visual)
    {
        var full = TerrainPainter.Paint(visual, 15, Season.Summer, 1);
        for (int mask = 0; mask < 15; mask++)
            Assert.Equal(full, TerrainPainter.Paint(visual, mask, Season.Summer, 1));
    }

    [Fact]
    public void Paint_rounded_corners_apply_for_tilled_and_water_families()
    {
        // Mask 6 => N and W open. dN + dW = y + x < 3 => g0 (#78a64a in Spring).
        var tilled = TerrainPainter.Paint(TerrainVisual.Tilled, 6, Season.Spring, 0);
        Assert.Equal(0x78A64AFFu, Pixel(tilled, 0, 0));
        Assert.Equal(0x78A64AFFu, Pixel(tilled, 1, 1));
        Assert.Equal(0x78A64AFFu, Pixel(tilled, 2, 0));
        Assert.Equal(0x78A64AFFu, Pixel(tilled, 0, 2));
        // (1, 2): dN=2, dW=1 -> sum=3 (not <3), so W's d=1 border applies (s0 * 85 = 0x4F362AFF)
        // since y=2 is a furrow (s0 * 85 = 0x4F362AFF), W d=1 applies *85 again -> 79*85/100=67(0x43), 54*85/100=45(0x2D), 42*85/100=35(0x23)
        Assert.Equal(0x432D23FFu, Pixel(tilled, 1, 2));
        // (1, 3): y%4==3 (not furrow), W's d=1 border applies s0 * 85 = 0x4F362AFF
        Assert.Equal(0x4F362AFFu, Pixel(tilled, 1, 3));

        // Mask 9 => E and S open. At (15,15): dE+dS = 0; (14,14): dE+dS = 2 < 3 -> g0.
        var water = TerrainPainter.Paint(TerrainVisual.Waterfall, 9, Season.Winter, 0);
        Assert.Equal(0xCDD3C4FFu, Pixel(water, 15, 15));
        Assert.Equal(0xCDD3C4FFu, Pixel(water, 14, 14));
        Assert.Equal(0xCDD3C4FFu, Pixel(water, 13, 15));
    }

    [Fact]
    public void Paint_cave_wall_and_dock_borders_follow_spec()
    {
        // Mask 0: all sides open.
        var caveWall = TerrainPainter.Paint(TerrainVisual.CaveWall, 0, Season.Spring, 0);
        Assert.Equal(0x8B8F99FFu, Pixel(caveWall, 5, 0));   // N open
        Assert.Equal(0x8B8F99FFu, Pixel(caveWall, 0, 5));   // W open
        Assert.Equal(0x211C2BFFu, Pixel(caveWall, 15, 5));  // E open
        Assert.Equal(0x8B8F99FFu, Pixel(caveWall, 15, 10)); // S front face row 10 overrides E
        Assert.Equal(0x5D6170FFu, Pixel(caveWall, 0, 12));  // S front face rows 11..15 overrides W

        var dock = TerrainPainter.Paint(TerrainVisual.Dock, 0, Season.Spring, 0);
        Assert.Equal(0x3B2A26FFu, Pixel(dock, 8, 0));
        Assert.Equal(0x3B2A26FFu, Pixel(dock, 15, 8));
        Assert.Equal(0x3B2A26FFu, Pixel(dock, 8, 15));
        Assert.Equal(0x3B2A26FFu, Pixel(dock, 0, 8));
        Assert.Equal(0x8A6142FFu, Pixel(dock, 4, 4));
        Assert.Equal(0x5E4032FFu, Pixel(dock, 3, 4));
    }
}
