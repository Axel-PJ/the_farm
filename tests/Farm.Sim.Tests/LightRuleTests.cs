using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;

namespace Farm.Sim.Tests;

public class LightRuleTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private static LightDef Lantern => Db.Lights["cave_lantern"];

    [Theory]
    [InlineData(1000, 1.0, LightPhase.Lit, false)]
    [InlineData(7000, 0.5, LightPhase.Lit, false)]
    [InlineData(10000, 0.25, LightPhase.Lit, false)]
    [InlineData(10001, 1.0 - 9001.0 / 12000.0, LightPhase.Dim, true)]
    [InlineData(13000, 0.0, LightPhase.Out, true)]
    [InlineData(50000, 0.0, LightPhase.Out, true)]
    public void DerivedBrightness_PhaseAndTending(long now, double expectedBrightness, LightPhase expectedPhase, bool expectedNeedsTend)
    {
        Assert.Equal(expectedBrightness, Lights.Brightness(Lantern, 1000, now), 9);
        Assert.Equal(expectedPhase, Lights.PhaseAt(Lantern, 1000, now));
        Assert.Equal(expectedNeedsTend, Lights.NeedsTending(Lantern, 1000, now));
    }

    [Fact]
    public void IsLit_DiscRadiusAndOutSource()
    {
        var w = new World();
        w.Clock.Restore(1, 0, 1000);
        w.SetTile(10, 10, new Tile(3, Tile.CaveFlag));
        var lantern = Lights.Place(w, Db, "cave_lantern", 10, 10);
        Assert.NotNull(lantern);

        var sources = Lights.Sources(w, Db);
        Assert.True(Lights.IsLit(sources, 16, 10, 1000));  // dx=6, dy=0 -> 36 <= 36
        Assert.True(Lights.IsLit(sources, 14, 14, 1000));  // dx=4, dy=4 -> 32 <= 36
        Assert.False(Lights.IsLit(sources, 17, 10, 1000)); // dx=7, dy=0 -> 49 > 36
        Assert.False(Lights.IsLit(sources, 15, 14, 1000)); // dx=5, dy=4 -> 41 > 36

        // Walls do not block light
        w.SetTile(12, 10, new Tile(4, Tile.CaveFlag));
        Assert.True(Lights.IsLit(sources, 14, 10, 1000));

        // Out source (brightness == 0.0) lights nothing
        Assert.False(Lights.IsLit(sources, 10, 10, 13000));
    }

    [Fact]
    public void Place_ValidatesCaveWalkableAndOccupancy()
    {
        var w = new World();
        w.Clock.Restore(1, 0, 1000);
        w.SetTile(20, 20, new Tile(3, Tile.CaveFlag)); // walkable cave floor
        w.SetTile(21, 20, new Tile(4, Tile.CaveFlag)); // cave wall (non-walkable)
        // (22, 20) is default grass outside cave

        Assert.Null(Lights.Place(w, Db, "unknown", 20, 20));
        Assert.Null(Lights.Place(w, Db, "cave_lantern", -1, 0));
        Assert.Null(Lights.Place(w, Db, "cave_lantern", 22, 20)); // outside cave
        Assert.Null(Lights.Place(w, Db, "cave_lantern", 21, 20)); // cave wall

        // Worker standing on the cave tile does not block placement
        Workers.Spawn(w, Db, "treant", 20, 20);
        var placed = Lights.Place(w, Db, "cave_lantern", 20, 20);
        Assert.NotNull(placed);
        Assert.Equal(1000, Lights.GetState(placed).TendedTick);

        // Cannot place another lantern on the same tile
        Assert.Null(Lights.Place(w, Db, "cave_lantern", 20, 20));

        // Data contains only tended_tick
        Assert.NotNull(placed.Data);
        Assert.Single(placed.Data);
        Assert.True(placed.Data.ContainsKey("tended_tick"));
    }

    [Fact]
    public void Tend_RefreshesOutLantern_AndRoundTripsSaveLoad()
    {
        var w = new World();
        w.Clock.Restore(1, 0, 1000);
        w.SetTile(30, 30, new Tile(3, Tile.CaveFlag));
        var lantern = Lights.Place(w, Db, "cave_lantern", 30, 30)!;

        Assert.Equal(LightPhase.Out, Lights.PhaseAt(Lantern, Lights.GetState(lantern).TendedTick, 50000));
        Lights.Tend(lantern, 50000);
        Assert.Equal(50000, Lights.GetState(lantern).TendedTick);
        Assert.Equal(LightPhase.Lit, Lights.PhaseAt(Lantern, Lights.GetState(lantern).TendedTick, 50000));

        var dir = Path.Combine(Path.GetTempPath(), $"the_farm_light_test_{Guid.NewGuid():N}");
        try
        {
            new SaveStore(dir).Save(w, Db.Hash);
            var loaded = new SaveStore(dir).Load();
            var reloaded = Assert.Single(Lights.All(loaded.World));
            Assert.Equal("cave_lantern", reloaded.Def);
            Assert.Equal((30, 30), (reloaded.X, reloaded.Y));
            Assert.Equal(50000, Lights.GetState(reloaded).TendedTick);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
