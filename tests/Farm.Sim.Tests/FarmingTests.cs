using System.IO.Compression;
using System.Text.Json.Nodes;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Save;

namespace Farm.Sim.Tests;

public sealed class FarmingTests : IDisposable
{
    private const int Day = WorldClock.TicksPerDay;
    private static readonly ContentDatabase Content = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private readonly string _dir = TestPaths.NewTempDir();
    private readonly FarmingSystem _farm = new(Content);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    /// <summary>World whose clock sits at the given tick of day (day band 6000..20000).</summary>
    private static World WorldAt(int tickOfDay, int day = 1)
    {
        var w = new World();
        w.Clock.Restore(day, tickOfDay, 0);
        return w;
    }

    private static World PlantedWorld(string crop, int tickOfDay, FarmingSystem farm)
    {
        var w = WorldAt(tickOfDay, crop == "mana_bloom" ? 57 : 1); // mana_bloom is autumn/winter: start on day 57 (first autumn day)
        Assert.True(farm.Till(w, 5, 5).Ok);
        Assert.True(farm.Plant(w, 5, 5, crop).Ok);
        return w;
    }

    /// <summary>Runs the sim for <paramref name="ticks"/> in coarse steps, re-watering whenever dry (keeps growth unconstrained by water).</summary>
    private static void Run(World w, FarmingSystem farm, int ticks, int step = 500, bool keepWatered = true)
    {
        var loop = new TickLoop(w);
        loop.AddSystem(farm);
        for (var done = 0; done < ticks; done += step)
        {
            if (keepWatered && w.TryGetCrop(5, 5, out var c) && FarmingSystem.NeedsWater(c)) farm.Water(w, 5, 5);
            loop.Step(Math.Min(step, ticks - done));
        }
    }

    // ---- content ----

    [Fact]
    public void M1Crops_AreDefinedOnlyInContentJson()
    {
        Assert.Equal(["amber_pumpkin", "clover_herb", "frost_mint", "golden_melon", "mana_bloom", "sunberry", "wheat"], Content.Crops.Keys.Order());
        Assert.Equal(("any", "any", "low", 2), (Content.Crops["wheat"].GrowBand, Content.Crops["wheat"].HarvestBand, Content.Crops["wheat"].WaterNeed, Content.Crops["wheat"].GrowthDays));
        Assert.Equal(("day", "any", "high", 3), (Content.Crops["sunberry"].GrowBand, Content.Crops["sunberry"].HarvestBand, Content.Crops["sunberry"].WaterNeed, Content.Crops["sunberry"].GrowthDays));
        Assert.Equal(("night", "night", "low", 3), (Content.Crops["mana_bloom"].GrowBand, Content.Crops["mana_bloom"].HarvestBand, Content.Crops["mana_bloom"].WaterNeed, Content.Crops["mana_bloom"].GrowthDays));
    }

    // ---- till / plant / water / harvest ----

    [Fact]
    public void Till_MarksTile_AndRejectsRepeatIndoorAndOutOfBounds()
    {
        var w = WorldAt(8000);
        Assert.True(_farm.Till(w, 3, 4).Ok);
        Assert.True(w.GetTile(3, 4).Tilled);
        Assert.Equal(FarmError.AlreadyTilled, _farm.Till(w, 3, 4).Error);

        w.SetTile(9, 9, new Tile(0, Tile.IndoorFlag));
        Assert.Equal(FarmError.Indoor, _farm.Till(w, 9, 9).Error);
        Assert.Equal(FarmError.OutOfBounds, _farm.Till(w, -1, 0).Error);
        Assert.Equal(FarmError.OutOfBounds, _farm.Till(w, 0, 256).Error);
    }

    [Fact]
    public void Till_KeepsExistingTileKindAndIndoorFlagsIntact()
    {
        var w = WorldAt(8000);
        w.SetTile(2, 2, new Tile(7, 0));
        _farm.Till(w, 2, 2);
        Assert.Equal(new Tile(7, Tile.TilledFlag), w.GetTile(2, 2));
    }

    [Fact]
    public void Plant_RequiresTilledEmptyTileAndKnownCrop_AndReportsSeed()
    {
        var w = WorldAt(8000);
        Assert.Equal(FarmError.NotTilled, _farm.Plant(w, 1, 1, "wheat").Error);
        _farm.Till(w, 1, 1);
        Assert.Equal(FarmError.UnknownCrop, _farm.Plant(w, 1, 1, "turnip").Error);

        var r = _farm.Plant(w, 1, 1, "wheat");
        Assert.True(r.Ok);
        Assert.Equal("wheat_seed", r.SeedItem);
        Assert.Equal(new CropState("wheat", 0, 0), Assert.IsType<CropState>(Get(w, 1, 1)));
        Assert.Equal(FarmError.Occupied, _farm.Plant(w, 1, 1, "sunberry").Error);
    }

    private static CropState? Get(World w, int x, int y) => w.TryGetCrop(x, y, out var c) ? c : null;

    [Fact]
    public void Water_RequiresCrop_FillsMoistureByWaterNeed_AndDoesNotStack()
    {
        var w = WorldAt(8000);
        _farm.Till(w, 1, 1);
        Assert.Equal(FarmError.NoCrop, _farm.Water(w, 1, 1).Error);

        foreach (var (crop, expected) in new[] { ("wheat", 2 * Day), ("sunberry", Day / 2), ("mana_bloom", 2 * Day) })
        {
            var x = 10 + expected % 7;
            w.SetTile(x, 0, new Tile(0, Tile.TilledFlag));
            w.SetCrop(x, 0, new CropState(crop, 0, 0));
            Assert.True(_farm.Water(w, x, 0).Ok);
            Assert.Equal(expected, Get(w, x, 0)!.Value.Moisture);
            Assert.True(_farm.Water(w, x, 0).Ok);
            Assert.Equal(expected, Get(w, x, 0)!.Value.Moisture);
            w.RemoveCrop(x, 0);
        }
    }

    [Fact]
    public void Harvest_Errors_WhenEmptyOrUnripe()
    {
        var w = WorldAt(8000);
        _farm.Till(w, 5, 5);
        Assert.Equal(FarmError.NoCrop, _farm.Harvest(w, 5, 5).Error);
        _farm.Plant(w, 5, 5, "wheat");
        Assert.Equal(FarmError.NotRipe, _farm.Harvest(w, 5, 5).Error);
        Assert.True(w.TryGetCrop(5, 5, out _));
    }

    [Fact]
    public void FullLifecycle_Wheat_TillPlantWaterGrowHarvest()
    {
        var w = PlantedWorld("wheat", 6000, _farm);
        _farm.Water(w, 5, 5);
        Run(w, _farm, 2 * Day);

        Assert.True(w.TryGetCrop(5, 5, out var crop));
        Assert.True(FarmingSystem.IsRipe(Content.Crops["wheat"], crop));
        Assert.Equal(Content.Crops["wheat"].Stages - 1, FarmingSystem.Stage(Content.Crops["wheat"], crop));

        var r = _farm.Harvest(w, 5, 5);
        Assert.True(r.Ok);
        Assert.Equal("wheat", r.Yield!.Value.ItemId);
        Assert.InRange(r.Yield.Value.Count, 2, 3);
        Assert.False(w.TryGetCrop(5, 5, out _));
        Assert.True(w.GetTile(5, 5).Tilled); // soil stays tilled for replanting
        Assert.True(_farm.Plant(w, 5, 5, "wheat").Ok);
    }

    [Fact]
    public void Harvest_YieldIsDeterministicAndWithinContentRange()
    {
        var counts = new HashSet<int>();
        for (var t = 0; t < 200; t++)
        {
            var w = WorldAt(8000);
            w.Clock.Restore(1, 8000, t);
            _farm.Till(w, 5, 5);
            w.SetCrop(5, 5, new CropState("wheat", FarmingSystem.RequiredGrowthTicks(Content.Crops["wheat"]), 0));
            var a = _farm.Harvest(w, 5, 5).Yield!.Value;
            Assert.InRange(a.Count, 2, 3);
            counts.Add(a.Count);

            var w2 = WorldAt(8000);
            w2.Clock.Restore(1, 8000, t);
            _farm.Till(w2, 5, 5);
            w2.SetCrop(5, 5, new CropState("wheat", FarmingSystem.RequiredGrowthTicks(Content.Crops["wheat"]), 0));
            Assert.Equal(a, _farm.Harvest(w2, 5, 5).Yield!.Value);
        }
        Assert.Equal([2, 3], counts.Order());
    }

    // ---- growth & watering ----

    [Fact]
    public void Wheat_DoesNotGrowWithoutWater_AndGrowsDayAndNight()
    {
        var w = PlantedWorld("wheat", 6000, _farm);
        Run(w, _farm, Day, keepWatered: false);
        Assert.Equal(0, Get(w, 5, 5)!.Value.Progress);

        _farm.Water(w, 5, 5);
        Run(w, _farm, 6000, keepWatered: false); // 6000 ticks wet, mixed bands
        Assert.Equal(6000, Get(w, 5, 5)!.Value.Progress);
    }

    [Fact]
    public void Wheat_LowWaterNeed_OneWateringCoversTwoDays()
    {
        var w = PlantedWorld("wheat", 6000, _farm);
        _farm.Water(w, 5, 5);
        Run(w, _farm, 2 * Day, keepWatered: false);
        Assert.True(FarmingSystem.IsRipe(Content.Crops["wheat"], Get(w, 5, 5)!.Value));
    }

    [Fact]
    public void Sunberry_HighWaterNeed_SingleWateringIsNotEnough()
    {
        var def = Content.Crops["sunberry"];
        var w = PlantedWorld("sunberry", 6000, _farm);
        _farm.Water(w, 5, 5); // lasts 12,000 ticks of the 14,000-tick day
        Run(w, _farm, Day, keepWatered: false);
        Assert.Equal(Day / 2, Get(w, 5, 5)!.Value.Progress);
        Assert.True(FarmingSystem.NeedsWater(Get(w, 5, 5)!.Value));
        Assert.False(FarmingSystem.IsRipe(def, Get(w, 5, 5)!.Value));
    }

    [Fact]
    public void Sunberry_GrowsOnlyInDayBand_AndRipensAfterThreeDayBands()
    {
        var def = Content.Crops["sunberry"];
        var w = PlantedWorld("sunberry", 6000, _farm);
        Run(w, _farm, 14_000); // exactly one day band
        Assert.Equal(14_000, Get(w, 5, 5)!.Value.Progress);

        Run(w, _farm, 10_000); // the night: no growth
        Assert.Equal(14_000, Get(w, 5, 5)!.Value.Progress);
        Assert.Equal(WorldClock.DayBandStartTick, w.Clock.TickOfDay);

        Run(w, _farm, 14_000 * 2 + 10_000 * 2);
        var crop = Get(w, 5, 5)!.Value;
        Assert.Equal(3 * 14_000, crop.Progress);
        Assert.True(FarmingSystem.IsRipe(def, crop));
        Assert.True(_farm.Harvest(w, 5, 5).Ok); // harvest_band any: fine at 06:00 (day)
    }

    [Fact]
    public void Sunberry_Harvestable_AtNightToo()
    {
        var w = WorldAt(22_000);
        _farm.Till(w, 5, 5);
        w.SetCrop(5, 5, new CropState("sunberry", FarmingSystem.RequiredGrowthTicks(Content.Crops["sunberry"]), 0));
        Assert.Equal(TimeBand.Night, w.Clock.Band);
        Assert.Equal("sunberry", _farm.Harvest(w, 5, 5).Yield!.Value.ItemId);
    }

    [Fact]
    public void ManaBloom_GrowsOnlyAtNight()
    {
        var w = PlantedWorld("mana_bloom", 6000, _farm);
        Run(w, _farm, 14_000); // whole day band
        Assert.Equal(0, Get(w, 5, 5)!.Value.Progress);

        Run(w, _farm, 10_000); // whole night band
        Assert.Equal(10_000, Get(w, 5, 5)!.Value.Progress);

        Run(w, _farm, 14_000);
        Assert.Equal(10_000, Get(w, 5, 5)!.Value.Progress);
    }

    [Fact]
    public void ManaBloom_RipensAfterThreeNights_AndHarvestsOnlyAtNight()
    {
        var def = Content.Crops["mana_bloom"];
        var w = PlantedWorld("mana_bloom", 20_000, _farm); // plant at dusk
        Run(w, _farm, 10_000 * 3 + 14_000 * 2);            // three nights, with days between
        Assert.True(FarmingSystem.IsRipe(def, Get(w, 5, 5)!.Value));
        Assert.Equal(WorldClock.DayBandStartTick, w.Clock.TickOfDay); // morning: day band
        Assert.Equal(FarmError.WrongBand, _farm.Harvest(w, 5, 5).Error);
        Assert.True(w.TryGetCrop(5, 5, out _));

        Run(w, _farm, 14_000); // dusk
        var r = _farm.Harvest(w, 5, 5);
        Assert.True(r.Ok);
        Assert.Equal("mana_bloom", r.Yield!.Value.ItemId);
        Assert.InRange(r.Yield.Value.Count, 1, 2);
    }

    [Fact]
    public void ManaBloom_NotRipeAfterTwoNights()
    {
        var w = PlantedWorld("mana_bloom", 20_000, _farm);
        Run(w, _farm, 10_000 * 2 + 14_000); // two nights then daytime... then into third night start
        Assert.False(FarmingSystem.IsRipe(Content.Crops["mana_bloom"], Get(w, 5, 5)!.Value));
    }

    [Fact]
    public void Growth_IsIndependentOfStepSize_IncludingCoarseFastForward()
    {
        foreach (var crop in new[] { "wheat", "sunberry", "mana_bloom" })
        {
            var results = new List<int>();
            foreach (var step in new[] { 7, 500, 4_000, 3 * Day })
            {
                var w = PlantedWorld(crop, 11_111, _farm);
                w.SetCrop(5, 5, new CropState(crop, 0, 3 * Day)); // plenty of water so only banding matters
                Run(w, _farm, 3 * Day, step: step, keepWatered: false);
                results.Add(Get(w, 5, 5)!.Value.Progress);
            }
            Assert.Single(results.Distinct());
        }
    }

    [Theory]
    [InlineData(TimeBand.Day, 0, 24_000, 14_000)]
    [InlineData(TimeBand.Night, 0, 24_000, 10_000)]
    [InlineData(TimeBand.Day, 5_000, 2_000, 1_000)]      // straddles 06:00
    [InlineData(TimeBand.Night, 19_000, 2_000, 1_000)]   // straddles 20:00
    [InlineData(TimeBand.Night, 23_000, 8_000, 7_000)]   // wraps midnight into the day band
    [InlineData(TimeBand.Day, 23_000, 3 * 24_000, 3 * 14_000)]
    [InlineData(TimeBand.Any, 1, 123, 123)]
    public void CountBandTicks_MatchesBruteForce(TimeBand band, int start, int n, int expected)
    {
        Assert.Equal(expected, FarmingSystem.CountBandTicks(band, start, n));
        long brute = 0;
        for (var i = 0; i < n; i++)
            if (TimeBands.Matches(band, WorldClock.BandAt((start + i) % Day))) brute++;
        Assert.Equal(brute, FarmingSystem.CountBandTicks(band, start, n));
    }

    [Fact]
    public void Offline_StepWithoutTimeOfDay_DoesNotGrow()
    {
        var w = PlantedWorld("wheat", 8000, _farm);
        _farm.Water(w, 5, 5);
        var loop = new TickLoop(w);
        loop.AddSystem(_farm);
        loop.Step(5_000, TimeFlags.None);
        Assert.Equal(0, Get(w, 5, 5)!.Value.Progress);
    }

    [Fact]
    public void Stage_ProgressesAcrossStages()
    {
        var def = Content.Crops["wheat"];
        var req = FarmingSystem.RequiredGrowthTicks(def);
        Assert.Equal(0, FarmingSystem.Stage(def, new CropState("wheat", 0, 0)));
        Assert.Equal(1, FarmingSystem.Stage(def, new CropState("wheat", req / 2, 0)));
        Assert.Equal(2, FarmingSystem.Stage(def, new CropState("wheat", req - 1, 0)));
        Assert.Equal(3, FarmingSystem.Stage(def, new CropState("wheat", req, 0)));
    }

    // ---- commands through the tick loop ----

    [Fact]
    public void Commands_RunThroughTickLoop_AndReportResults()
    {
        var w = WorldAt(6000, 57);
        var loop = new TickLoop(w);
        loop.AddSystem(_farm);
        var results = new List<FarmResult>();
        loop.Enqueue(new TillCommand(_farm, 2, 2, results.Add));
        loop.Step();
        loop.Enqueue(new PlantCommand(_farm, 2, 2, "mana_bloom", results.Add));
        loop.Enqueue(new WaterCommand(_farm, 2, 2, results.Add));
        loop.Enqueue(new HarvestCommand(_farm, 2, 2, results.Add));
        loop.Step();
        Assert.Equal([FarmError.None, FarmError.None, FarmError.None, FarmError.NotRipe], results.Select(r => r.Error));
    }

    // ---- persistence ----

    [Fact]
    public void ChunkCodec_RoundTripsCrops_AndEmptyCropChunkIsStillPersisted()
    {
        var w = new World();
        w.SetCrop(20, 21, new CropState("sunberry", 1234, 5678)); // chunk has a crop but only default tiles
        Assert.Single(w.NonEmptyChunks());

        var (coord, chunk) = w.NonEmptyChunks().Single();
        var (c2, back) = ChunkCodec.Decode(ChunkCodec.Encode(coord, chunk));
        Assert.Equal(coord, c2);
        Assert.True(back.TryGetCrop(4, 5, out var crop));
        Assert.Equal(new CropState("sunberry", 1234, 5678), crop);
    }

    [Fact]
    public void SaveLoad_RoundTripsTilledTilesAndCrops()
    {
        var w = PlantedWorld("mana_bloom", 20_000, _farm);
        _farm.Till(w, 200, 201);
        _farm.Plant(w, 200, 201, "wheat");
        _farm.Water(w, 200, 201);
        Run(w, _farm, 12_345);

        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(w, Content.Hash);
        Assert.Equal(SaveFormat.CurrentVersion, JsonSchemaVersion());

        var loaded = store.Load().World;
        Assert.Equal(w.AllCrops().ToList(), loaded.AllCrops().ToList());
        Assert.True(loaded.GetTile(5, 5).Tilled);
        Assert.True(loaded.GetTile(200, 201).Tilled);
        Assert.Equal(w.Clock.TickOfDay, loaded.Clock.TickOfDay);
    }

    [Fact]
    public void V1Save_MigratesToV2_KeepingTilesAndAddingNoCrops()
    {
        var old = new World();
        old.SetTile(0, 0, new Tile(3, 0));
        old.SetTile(17, 33, new Tile(7, Tile.IndoorFlag));
        old.Treasury = 99;
        old.Spawn("station", "mill", 20, 20);
        var path = Path.Combine(_dir, "save");
        new SaveStore(path, new SaveMigrator(1)).Save(old, "h"); // schema_version 1
        DowngradeChunksToFormat1(path);
        Assert.Equal(1, JsonSchemaVersion());
        Assert.Equal(ChunkCodec.V1FileSize, new FileInfo(Path.Combine(path, "chunks", "0_0.bin")).Length);

        var loaded = new SaveStore(path).Load().World; // default migrator: v1 -> v2
        Assert.Equal(new Tile(3, 0), loaded.GetTile(0, 0));
        Assert.Equal(new Tile(7, Tile.IndoorFlag), loaded.GetTile(17, 33));
        Assert.Equal(99, loaded.Treasury);
        Assert.Equal(1, loaded.EntityCount);
        Assert.Empty(loaded.AllCrops());

        // The migrated world is fully farmable and re-saves at v2.
        Assert.True(_farm.Till(loaded, 0, 1).Ok);
        Assert.True(_farm.Plant(loaded, 0, 1, "wheat").Ok);
        var store = new SaveStore(path);
        store.Save(loaded, "h");
        Assert.Equal(SaveFormat.CurrentVersion, JsonSchemaVersion());
        Assert.Single(store.Load().World.AllCrops());
    }

    [Fact]
    public void Migration_RejectsMalformedV1Chunk()
    {
        var doc = new SaveDocument
        {
            World = new JsonObject { ["schema_version"] = 1 },
            Entities = new JsonObject { ["schema_version"] = 1 },
            Chunks = new() { [new ChunkCoord(0, 0)] = new byte[10] },
        };
        Assert.Throws<SaveException>(() => new ChunkFormatV1ToV2().Migrate(doc));
    }

    [Fact]
    public void Decode_RejectsFormat1_AndCorruptCropLists()
    {
        var bytes = ChunkCodec.Encode(new ChunkCoord(0, 0), new Chunk());
        var v1 = bytes[..ChunkCodec.V1FileSize]; v1[4] = 1;
        Assert.Throws<SaveException>(() => ChunkCodec.Decode(v1));
        Assert.Throws<SaveException>(() => ChunkCodec.Decode([.. bytes, 0])); // trailing byte

        var c = new Chunk();
        c.SetCrop(1, 1, new CropState("wheat", 1, 1));
        var good = ChunkCodec.Encode(new ChunkCoord(0, 0), c);
        Assert.Throws<SaveException>(() => ChunkCodec.Decode(good[..^3])); // truncated
    }

    private int JsonSchemaVersion()
    {
        using var fs = File.OpenRead(Path.Combine(_dir, "save", "world.json.gz"));
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        return JsonNode.Parse(gz)!["schema_version"]!.GetValue<int>();
    }

    /// <summary>Rewrites every chunk file as a genuine format-1 file (what a pre-farming build wrote).</summary>
    private static void DowngradeChunksToFormat1(string savePath)
    {
        foreach (var f in Directory.GetFiles(Path.Combine(savePath, "chunks"), "*.bin"))
        {
            var b = File.ReadAllBytes(f);
            var v1 = b[..ChunkCodec.V1FileSize];
            v1[4] = 1;
            File.WriteAllBytes(f, v1);
        }
    }
}
