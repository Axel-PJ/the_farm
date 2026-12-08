using System.Text.RegularExpressions;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 2 (ADR-006): chunk format v3 (indoor/fertilized bits), the Greenhouse planting rule and the compost command.</summary>
public sealed class GreenhouseCompostTests
{
    private const int Day = WorldClock.TicksPerDay;
    private const byte SoilIndoor = Tile.TilledFlag | Tile.IndoorFlag;

    /// <summary>Repo content plus an in-memory indoor-only winter <c>frost_mint</c> (content/*.json are owned by #34), unless already present.</summary>
    private static readonly ContentDatabase Db = BuildContent();

    private static ContentDatabase BuildContent()
    {
        var src = ContentLoader.KnownFiles.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        if (!src[ContentLoader.CropsFile].Contains("\"frost_mint\""))
        {
            src[ContentLoader.ItemsFile] = Regex.Replace(src[ContentLoader.ItemsFile], @"\]\s*$",
                ",{\"id\":\"frost_mint_seed\",\"name\":\"Frost-Mint Seed\",\"stack\":99,\"tags\":[\"seed\"],\"value\":4},"
                + "{\"id\":\"frost_mint\",\"name\":\"Frost-Mint\",\"stack\":99,\"tags\":[\"crop\"],\"value\":12}]");
            src[ContentLoader.CropsFile] = Regex.Replace(src[ContentLoader.CropsFile], @"\]\s*$",
                ",{\"id\":\"frost_mint\",\"seed\":\"frost_mint_seed\",\"growth_days\":3,\"stages\":4,\"water_need\":\"low\","
                + "\"seasons\":[\"winter\"],\"environments\":[\"indoor\"],\"grow_band\":\"any\",\"harvest_band\":\"any\","
                + "\"yield\":{\"item\":\"frost_mint\",\"min\":2,\"max\":3}}]");
        }
        return ContentLoader.Load(src);
    }

    private readonly FarmingSystem _farm = new(Db);

    private TickLoop Loop(World w) { var l = new TickLoop(w); l.AddSystem(_farm); return l; }

    private static World WorldOn(Season season)
    {
        var w = new World();
        w.Clock.Restore(1 + (int)season * WorldClock.DefaultDaysPerSeason, WorldClock.DayBandStartTick, 0);
        return w;
    }

    private static Inventory InvWith(int compost)
    {
        var inv = new Inventory(8);
        if (compost > 0) inv.Add(Db, "compost", compost);
        return inv;
    }

    // ---------------------------------------------------------------- chunk v3

    [Fact]
    public void ChunkV3_RoundTripsIndoorTilledAndFertilizedBits()
    {
        var chunk = new Chunk();
        chunk.Set(0, 0, new Tile(5, Tile.IndoorFlag));
        chunk.Set(1, 0, new Tile(5, Tile.TilledFlag | Tile.FertilizedFlag));
        chunk.Set(2, 0, new Tile(5, Tile.KnownFlags));
        var bytes = ChunkCodec.Encode(new ChunkCoord(1, 2), chunk);
        Assert.Equal(4, bytes[4]);
        var (coord, back) = ChunkCodec.Decode(bytes);
        Assert.Equal(new ChunkCoord(1, 2), coord);
        Assert.Equal(new Tile(5, Tile.IndoorFlag), back.Get(0, 0));
        Assert.True(back.Get(1, 0).Fertilized);
        Assert.Equal(new Tile(5, Tile.KnownFlags), back.Get(2, 0));
    }

    [Fact]
    public void ChunkV2_StillLoads_WithoutAFertilizedBit()
    {
        var chunk = new Chunk();
        chunk.Set(3, 3, new Tile(2, SoilIndoor));
        chunk.SetCrop(3, 3, new CropState("wheat", 10, 20));
        var v2 = ChunkCodec.Encode(new ChunkCoord(0, 0), chunk);
        v2[4] = ChunkCodec.FormatV2; // identical layout, older tag
        var (_, back) = ChunkCodec.Decode(v2);
        Assert.Equal(new Tile(2, SoilIndoor), back.Get(3, 3));
        Assert.False(back.Get(3, 3).Fertilized);
        Assert.True(back.TryGetCrop(3, 3, out var crop) && crop == new CropState("wheat", 10, 20));

    }

    [Fact]
    public void GoldenM1Save_LoadsAndResavesAsChunkV3()
    {
        var dir = TestPaths.NewTempDir();
        try
        {
            var save = Path.Combine(dir, "save");
            CopyDir(Path.Combine(AppContext.BaseDirectory, "Golden", "save_m1_v3"), save, TestPaths.RepoRoot);
            var store = new SaveStore(save);
            var world = store.Load().World;
            Assert.All(world.NonEmptyChunks().SelectMany(c => Enumerable.Range(0, 256).Select(i => c.Value.Get(i % 16, i / 16))), t => Assert.False(t.Fertilized));
            world.SetTile(10, 10, new Tile(1, Tile.TilledFlag | Tile.FertilizedFlag));
            store.Save(world, "h");
            Assert.All(Directory.GetFiles(Path.Combine(save, "chunks")), f => Assert.Equal(4, File.ReadAllBytes(f)[4]));
            Assert.True(new SaveStore(save).Load().World.GetTile(10, 10).Fertilized);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static void CopyDir(string from, string to, string _)
    {
        if (!Directory.Exists(from)) from = Path.Combine(TestPaths.RepoRoot, "tests", "Farm.Sim.Tests", "Golden", "save_m1_v3");
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var dst = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(f, dst);
        }
    }

    // ---------------------------------------------------------------- Greenhouse rule

    [Fact]
    public void FrostMint_NeedsAnIndoorTile()
    {
        var w = WorldOn(Season.Winter);
        w.SetTile(1, 1, new Tile(0, Tile.TilledFlag));
        w.SetTile(2, 2, new Tile(0, SoilIndoor));
        Assert.Equal(FarmError.WrongEnvironment, _farm.Plant(w, 1, 1, "frost_mint").Error);
        Assert.False(w.TryGetCrop(1, 1, out _));
        Assert.True(_farm.Plant(w, 2, 2, "frost_mint").Ok);
    }

    [Fact]
    public void IndoorTile_IgnoresSeasonWindowWhenPlanting()
    {
        var w = WorldOn(Season.Winter);
        w.SetTile(1, 1, new Tile(0, Tile.TilledFlag));
        w.SetTile(2, 2, new Tile(0, SoilIndoor));
        Assert.Equal(FarmError.OutOfSeason, _farm.Plant(w, 1, 1, "wheat").Error);
        Assert.True(_farm.Plant(w, 2, 2, "wheat").Ok);
    }

    [Fact]
    public void GreenhouseCrops_SurviveTheAutumnToWinterTurn_WhileOutdoorCropsWither()
    {
        var w = new World();
        w.Clock.Restore(3 * WorldClock.DefaultDaysPerSeason, WorldClock.DayBandStartTick, 0); // last autumn day
        w.SetTile(1, 1, new Tile(0, Tile.TilledFlag));
        w.SetTile(2, 2, new Tile(0, SoilIndoor));
        w.SetTile(3, 3, new Tile(0, SoilIndoor));
        w.SetCrop(1, 1, new CropState("wheat", 100, 0)); // immature outdoors: withers
        w.SetCrop(2, 2, new CropState("wheat", 100, 0)); // immature indoors: survives
        w.SetCrop(3, 3, new CropState("frost_mint", 0, 0));
        var loop = Loop(w);
        loop.Step(Day);
        Assert.Equal(Season.Winter, w.Clock.Season);
        Assert.False(w.TryGetCrop(1, 1, out _));
        Assert.True(w.TryGetCrop(2, 2, out _));
        Assert.True(w.TryGetCrop(3, 3, out _));
        // ... and a whole winter later (past the grace window) they are still there.
        loop.Step(WorldClock.DefaultDaysPerSeason * Day);
        Assert.True(w.TryGetCrop(2, 2, out _) && w.TryGetCrop(3, 3, out _));
    }

    // ---------------------------------------------------------------- compost

    [Fact]
    public void ApplyCompost_ConsumesOneCompost_AndFertilizesTheTile()
    {
        var w = WorldOn(Season.Spring);
        w.SetTile(4, 4, new Tile(7, Tile.TilledFlag));
        var inv = InvWith(3);
        var r = _farm.ApplyCompost(w, inv, 4, 4);
        Assert.True(r.Ok);
        Assert.Equal(2, inv.Count("compost"));
        Assert.Equal(new Tile(7, Tile.TilledFlag | Tile.FertilizedFlag), w.GetTile(4, 4));
    }

    [Theory]
    [InlineData(false, 2, FarmError.NotTilled)]   // untilled tile
    [InlineData(true, 0, FarmError.NoCompost)]    // nothing to spend
    public void ApplyCompost_IsAtomic_NothingChangesOnRefusal(bool tilled, int compost, FarmError expected)
    {
        var w = WorldOn(Season.Spring);
        var before = new Tile(7, tilled ? Tile.TilledFlag : (byte)0);
        w.SetTile(4, 4, before);
        var inv = InvWith(compost);
        Assert.Equal(expected, _farm.ApplyCompost(w, inv, 4, 4).Error);
        Assert.Equal(compost, inv.Count("compost"));
        Assert.Equal(before, w.GetTile(4, 4));
    }

    [Fact]
    public void ApplyCompost_RefusesDoubleApplication_WithoutSpendingCompost_AndOutOfBounds()
    {
        var w = WorldOn(Season.Spring);
        w.SetTile(4, 4, new Tile(0, Tile.TilledFlag));
        var inv = InvWith(5);
        Assert.True(_farm.ApplyCompost(w, inv, 4, 4).Ok);
        Assert.Equal(FarmError.AlreadyFertilized, _farm.ApplyCompost(w, inv, 4, 4).Error);
        Assert.Equal(4, inv.Count("compost"));
        Assert.Equal(FarmError.OutOfBounds, _farm.ApplyCompost(w, inv, -1, 0).Error);
        Assert.Equal(4, inv.Count("compost"));
    }

    [Fact]
    public void ApplyCompostCommand_RunsOnTheTickLoop()
    {
        var w = WorldOn(Season.Spring);
        w.SetTile(4, 4, new Tile(0, Tile.TilledFlag));
        var inv = InvWith(1);
        FarmResult? result = null;
        var loop = Loop(w);
        loop.Enqueue(new ApplyCompostCommand(_farm, inv, 4, 4, r => result = r));
        loop.Step(1);
        Assert.True(result?.Ok);
        Assert.Equal(0, inv.Count("compost"));
        Assert.True(w.GetTile(4, 4).Fertilized);
    }

    [Fact]
    public void Fertilized_ReducesGrowthByOneDay_MinimumOneDay_AndClearsOnHarvest()
    {
        var wheat = Db.Crops["wheat"]; // 2 days, band any
        var normal = FarmingSystem.RequiredGrowthTicks(wheat);
        var fert = FarmingSystem.RequiredGrowthTicks(wheat, fertilized: true);
        Assert.Equal(wheat.GrowthDays * Day, normal);
        Assert.Equal((wheat.GrowthDays - 1) * Day, fert);
        Assert.Equal(Day, FarmingSystem.RequiredGrowthTicks(new CropDef { GrowthDays = 1, GrowBand = "any" }, fertilized: true)); // floor

        var w = WorldOn(Season.Spring);
        w.SetTile(5, 5, new Tile(0, Tile.TilledFlag | Tile.FertilizedFlag));
        Assert.True(_farm.Plant(w, 5, 5, "wheat").Ok);
        _farm.Water(w, 5, 5);
        w.SetCrop(5, 5, w.TryGetCrop(5, 5, out var c) ? c with { Progress = fert, Moisture = 10 * Day } : default);
        Assert.False(w.TryGetCrop(5, 5, out var ready) && FarmingSystem.IsRipe(wheat, ready)); // not ripe unfertilized
        Assert.True(_farm.Harvest(w, 5, 5).Ok);                                                   // ripe on a fertilized tile
        Assert.False(w.GetTile(5, 5).Fertilized);
        Assert.True(w.GetTile(5, 5).Tilled);
    }

    [Fact]
    public void FertilizedCrop_ActuallyGrowsFasterInTheCropsPhase()
    {
        var wheat = Db.Crops["wheat"];
        int Days(bool fertilized)
        {
            var w = WorldOn(Season.Spring);
            w.SetTile(5, 5, new Tile(0, (byte)(Tile.TilledFlag | (fertilized ? Tile.FertilizedFlag : 0))));
            _farm.Plant(w, 5, 5, "wheat");
            var loop = Loop(w);
            for (var d = 1; d <= 10; d++)
            {
                _farm.Water(w, 5, 5);
                loop.Step(Day);
                if (w.TryGetCrop(5, 5, out var cs) && FarmingSystem.IsRipe(wheat, cs, w.GetTile(5, 5).Fertilized)) return d;
            }
            return -1;
        }
        Assert.Equal(Days(false) - 1, Days(true));
    }

    [Fact]
    public void WitheredCrop_ClearsFertilized()
    {
        var w = new World();
        w.Clock.Restore(3 * WorldClock.DefaultDaysPerSeason, WorldClock.DayBandStartTick, 0);
        w.SetTile(1, 1, new Tile(0, Tile.TilledFlag | Tile.FertilizedFlag));
        w.SetCrop(1, 1, new CropState("wheat", 100, 0));
        Loop(w).Step(Day);
        Assert.False(w.TryGetCrop(1, 1, out _));
        Assert.False(w.GetTile(1, 1).Fertilized);
    }
}
