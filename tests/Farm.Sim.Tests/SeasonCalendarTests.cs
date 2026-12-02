using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 1a (ADR-006): calendar year/season, the SeasonChanged spine, crop windows, grace/compost, hands_on_only and save v4.</summary>
public sealed class SeasonCalendarTests : IDisposable
{
    private const int Dps = WorldClock.DefaultDaysPerSeason;
    private const int Day = WorldClock.TicksPerDay;
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    // ---------------------------------------------------------------- clock

    [Theory]
    [InlineData(1, Season.Spring, 1, 0)]
    [InlineData(28, Season.Spring, 1, 27)]
    [InlineData(29, Season.Summer, 1, 0)]
    [InlineData(57, Season.Autumn, 1, 0)]
    [InlineData(85, Season.Winter, 1, 0)]
    [InlineData(112, Season.Winter, 1, 27)]
    [InlineData(113, Season.Spring, 2, 0)]
    [InlineData(225, Season.Spring, 3, 0)]
    public void SeasonYearAndDayOfSeason_DeriveFromDay(int day, Season season, int year, int dayOfSeason)
    {
        var c = new WorldClock();
        c.Restore(day, 0, 0);
        Assert.Equal((season, year, dayOfSeason), (c.Season, c.Year, c.DayOfSeason));
    }

    [Fact]
    public void SeasonChanged_FiresOncePerTurn_WithFromToYearAndDay()
    {
        var c = new WorldClock();
        var raised = new List<SeasonChanged>();
        c.SeasonChanged += raised.Add;
        for (var d = 0; d < 4 * Dps; d++) c.Advance(Day); // a whole year, one day per step
        Assert.Equal(
        [
            new SeasonChanged(Season.Spring, Season.Summer, 1, 29),
            new SeasonChanged(Season.Summer, Season.Autumn, 1, 57),
            new SeasonChanged(Season.Autumn, Season.Winter, 1, 85),
            new SeasonChanged(Season.Winter, Season.Spring, 2, 113),
        ], raised);
    }

    [Fact]
    public void SeasonChanged_IsVisibleForOneStepOnly_AndNotRaisedWithoutCalendar()
    {
        var c = new WorldClock();
        c.Restore(Dps, WorldClock.TicksPerDay - 10, 0); // last day of spring, 10 ticks to midnight
        c.Advance(5);
        Assert.Null(c.LastSeasonChange);
        c.Advance(5);
        Assert.Equal(Season.Summer, c.LastSeasonChange?.To);
        Assert.True(c.DayChanged);
        c.Advance(1);
        Assert.Null(c.LastSeasonChange);
        Assert.False(c.DayChanged);

        var frozen = new WorldClock();
        frozen.Restore(Dps, WorldClock.TicksPerDay - 10, 0);
        var raised = 0;
        frozen.SeasonChanged += _ => raised++;
        frozen.Advance(Day, TimeFlags.TimeOfDay);
        Assert.Equal((0, Dps), (raised, frozen.Day)); // offline mode: time of day moves, the calendar (and seasons) do not
    }

    [Fact]
    public void CoarseStepSpanningSeveralSeasons_RaisesASingleEvent()
    {
        var c = new WorldClock();
        var raised = new List<SeasonChanged>();
        c.SeasonChanged += raised.Add;
        c.Advance(2L * Dps * Day + Day);
        Assert.Single(raised);
        Assert.Equal(Season.Spring, raised[0].From);
        Assert.Equal(Season.Autumn, raised[0].To);
    }

    // ---------------------------------------------------------------- content

    private static Dictionary<string, string> Sources() =>
        ContentLoader.KnownFiles.Where(f => File.Exists(Path.Combine(TestPaths.ContentDir, f)))
            .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));

    [Fact]
    public void ShippedContent_HasCompostAndCalendarConfig()
    {
        var db = Town_.Db;
        Assert.True(db.Items.ContainsKey(ContentDatabase.CompostItem));
        Assert.Equal(1, db.Config.SeasonGraceDays);
        Assert.Equal(["spring", "summer", "autumn", "winter"], db.Config.SeasonOrder);
    }

    [Fact]
    public void Loader_ReadsCropEnvironments_AndHandsOnOnly()
    {
        var src = Sources();
        src[ContentLoader.CropsFile] = src[ContentLoader.CropsFile].Replace("\"seasons\": [\"spring\", \"summer\", \"autumn\"]", "\"seasons\": [\"spring\"], \"environments\": [\"outdoor\", \"indoor\"]");
        src[ContentLoader.RecipesFile] = src[ContentLoader.RecipesFile].Replace("\"work_units\": 40", "\"work_units\": 40, \"hands_on_only\": true");
        src[ContentLoader.ConfigFile] = "{\"season_grace_days\":3}";
        var db = ContentLoader.Load(src);
        Assert.Equal(["outdoor", "indoor"], db.Crops["wheat"].Environments);
        Assert.True(db.Recipes["flour_from_wheat"].HandsOnOnly);
        Assert.False(db.Recipes["jam_from_sunberry"].HandsOnOnly);
        Assert.Equal(3, db.Config.SeasonGraceDays);
    }

    [Fact]
    public void Validator_RejectsBadCalendarContent()
    {
        void Fails(Action<Dictionary<string, string>> mutate, string expected)
        {
            var src = Sources();
            mutate(src);
            var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));
            Assert.Contains(ex.Issues, i => i.Message.Contains(expected));
        }
        Fails(s => s[ContentLoader.ConfigFile] = "{\"season_grace_days\":-1}", ">= 0");
        Fails(s => s[ContentLoader.ConfigFile] = "{\"season_order\":[\"summer\",\"spring\",\"autumn\",\"winter\"]}", "Must be exactly");
        Fails(s => s[ContentLoader.CropsFile] = s[ContentLoader.CropsFile].Replace("\"grow_band\": \"any\"", "\"grow_band\": \"any\", \"environments\": [\"moon\"]"), "'moon'");
        Fails(s => s[ContentLoader.ItemsFile] = s[ContentLoader.ItemsFile].Replace("\"compost\"", "\"mulch\""), "season-limited crops wither into compost");
    }

    // ---------------------------------------------------------------- hands_on_only

    private static ContentDatabase HandsOnDb()
    {
        var src = Sources();
        src[ContentLoader.RecipesFile] = src[ContentLoader.RecipesFile].Replace("\"work_units\": 40", "\"work_units\": 40, \"hands_on_only\": true");
        return ContentLoader.Load(src);
    }

    [Fact]
    public void BillCreation_RejectsHandsOnOnlyRecipes()
    {
        var db = HandsOnDb();
        var w = new World();
        var mill = Workstations.Place(w, db, "mill", 8, 2)!;
        Assert.Null(Bills.Add(w, db, mill, "flour_from_wheat", BillModes.DoN, 2));
        Assert.Empty(Workstations.GetState(mill).Bills);
    }

    [Fact]
    public void JobBoard_NeverRunsAHandsOnOnlyBill_EvenOneLoadedFromAnOlderSave()
    {
        // The bill is created while the recipe is still bill-able, then content flips to hands_on_only (an old save + new content).
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 10);
        t.Store("mana_fuel", 6);
        var mill = t.Station("mill", 8, 2);
        Assert.NotNull(Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 2));

        var db = HandsOnDb();
        var farming = new FarmingSystem(db);
        var loop = new TickLoop(t.World);
        loop.AddSystem(farming);
        var engine = new LogisticsEngine(db, farming);
        engine.Install(loop);
        Workers.Purchase(t.World, db, "cobble_golem", 5, 5);
        for (var i = 0; i < 4000; i++) loop.Step();

        Assert.Equal(0, Logistics.Town.Count(t.World, "flour"));
        Assert.Equal(BlockReason.HandsOnOnly, engine.BillReport(t.World, mill).Single().Reason);
        Assert.False(engine.HasRunnableWork(t.World));
    }

    // ---------------------------------------------------------------- crop windows, grace and compost

    private const int AutumnLastDay = 3 * Dps; // day 84; the next day is the first of winter

    private static int Ripe(string crop) => FarmingSystem.RequiredGrowthTicks(Town_.Db.Crops[crop]);

    /// <summary>Last autumn day, 06:00: one ripe and one growing wheat (winter is out of wheat's window), one ripe wheat indoors, one immature out-of-season sunberry.</summary>
    private static Town_ WinterEveTown()
    {
        var w = new World();
        w.Clock.Restore(AutumnLastDay, WorldClock.DayBandStartTick, 0);
        var t = new Town_(w);
        t.Stock(2, 2);
        foreach (var (x, y) in new[] { (10, 10), (11, 10), (12, 10), (13, 10) }) w.SetTile(x, y, new Tile(1, Tile.TilledFlag));
        w.SetTile(12, 10, new Tile(1, (byte)(Tile.TilledFlag | Tile.IndoorFlag)));
        w.SetCrop(10, 10, new CropState("wheat", Ripe("wheat"), 0));         // mature -> grace
        w.SetCrop(11, 10, new CropState("wheat", 1_000, 0));                  // immature -> withers at the turn
        w.SetCrop(12, 10, new CropState("wheat", Ripe("wheat"), 0));         // indoor -> ignores windows
        w.SetCrop(13, 10, new CropState("sunberry", 100, 0));                  // spring/summer crop, immature: out of season too
        return t;
    }

    [Fact]
    public void ImmatureOutOfSeasonCrops_WitherAtTheTurn_MatureOnesGetGrace_ThenWither()
    {
        var t = WinterEveTown();
        var w = t.World;
        t.Loop.Step(Day); // 06:00 -> next 06:00: the season turns
        Assert.Equal((Season.Winter, 0), (w.Clock.Season, w.Clock.DayOfSeason));
        Assert.True(w.TryGetCrop(10, 10, out _));                    // grace day: still harvestable
        Assert.False(w.TryGetCrop(11, 10, out _));                   // immature: gone
        Assert.False(w.TryGetCrop(13, 10, out _));
        Assert.Equal(2, t.Count("compost"));                         // one each for the two withered
        Assert.True(w.GetTile(11, 10).Tilled);                       // soil stays tilled

        t.Loop.Step(Day); // grace over
        Assert.False(w.TryGetCrop(10, 10, out _));
        Assert.Equal(3, t.Count("compost"));
        Assert.True(w.TryGetCrop(12, 10, out _));                    // indoor crop untouched, forever
        Assert.Equal(3, w.Ledger.Count(l => l.Kind == LedgerKinds.Withered));
    }

    [Fact]
    public void MatureCrop_CanBeHarvestedDuringTheGraceDay()
    {
        var t = WinterEveTown();
        t.Loop.Step(Day);
        var r = t.Farming.Harvest(t.World, 10, 10);
        Assert.True(r.Ok);
        Assert.Equal("wheat", r.Yield!.Value.ItemId);
    }

    [Fact]
    public void GraceDays_AreConfigurable()
    {
        var src = Sources();
        src[ContentLoader.ConfigFile] = "{\"season_grace_days\":0}";
        var db = ContentLoader.Load(src);
        var w = new World();
        w.Clock.Restore(AutumnLastDay, WorldClock.DayBandStartTick, 0);
        w.SetCrop(10, 10, new CropState("wheat", FarmingSystem.RequiredGrowthTicks(db.Crops["wheat"]), 0));
        var loop = new TickLoop(w);
        loop.AddSystem(new FarmingSystem(db));
        Stockpiles.Create(w, db, 2, 2, 3, 3);
        loop.Step(Day);
        Assert.False(w.TryGetCrop(10, 10, out _)); // zero grace: even a ripe crop withers at the turn
        Assert.Equal(1, Logistics.Town.Count(w, "compost"));
    }

    [Fact]
    public void WitheredCompost_WithNoStockpile_IsReportedAsLost()
    {
        var w = new World();
        w.Clock.Restore(AutumnLastDay, WorldClock.DayBandStartTick, 0);
        w.SetCrop(10, 10, new CropState("wheat", 10, 0));
        var loop = new TickLoop(w);
        loop.AddSystem(new FarmingSystem(Town_.Db));
        loop.Step(Day);
        Assert.False(w.TryGetCrop(10, 10, out _));
        Assert.Contains(w.Ledger, l => l.Kind == LedgerKinds.ItemLost && l.Subject == "compost");
    }

    [Fact]
    public void Plant_RejectsOutOfSeasonOutdoors_AndWrongEnvironment()
    {
        var w = new World();
        w.Clock.Restore(AutumnLastDay + 1, WorldClock.DayBandStartTick, 0); // winter
        var farm = new FarmingSystem(Town_.Db);
        w.SetTile(5, 5, new Tile(1, Tile.TilledFlag));
        Assert.Equal(FarmError.OutOfSeason, farm.Plant(w, 5, 5, "wheat").Error);
        w.SetTile(6, 5, new Tile(1, (byte)(Tile.TilledFlag | Tile.IndoorFlag)));
        Assert.True(farm.Plant(w, 6, 5, "wheat").Ok);                        // indoor ignores the window
        Assert.True(farm.Till(w, 7, 5).Ok);
        w.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
        Assert.True(farm.Plant(w, 7, 5, "wheat").Ok);

        var src = Sources();
        src[ContentLoader.CropsFile] = src[ContentLoader.CropsFile].Replace("\"grow_band\": \"any\", \"harvest_band\": \"any\",\n    \"yield\": { \"item\": \"wheat\"", "\"grow_band\": \"any\", \"harvest_band\": \"any\", \"environments\": [\"indoor\"],\n    \"yield\": { \"item\": \"wheat\"");
        var indoorOnly = new FarmingSystem(ContentLoader.Load(src));
        w.SetTile(8, 5, new Tile(1, Tile.TilledFlag));
        Assert.Equal(FarmError.WrongEnvironment, indoorOnly.Plant(w, 8, 5, "wheat").Error);
    }

    // ---------------------------------------------------------------- live / sleep-skip / offline equivalence

    private static string Digest(Town_ t)
    {
        var sb = new StringBuilder(t.Fingerprint());
        foreach (var (x, y, c) in t.World.AllCrops()) sb.Append($"crop {x},{y} {c}\n");
        sb.Append($"compost {t.Count("compost")} season {t.World.Clock.Season} year {t.World.Clock.Year}\n");
        return sb.ToString();
    }

    [Fact]
    public void SeasonTurn_IsIdentical_LiveVersusSleepSkip()
    {
        var live = WinterEveTown();
        for (var i = 0; i < 3 * Day; i++) live.Loop.Step();

        var skip = WinterEveTown();
        var ff = new FastForward(skip.Loop);
        ff.Start(3 * Day, TimeFlags.All);
        ff.RunToEnd();

        Assert.Equal(Digest(live), Digest(skip));
        Assert.Equal(3, live.Count("compost")); // 2 at the turn + 1 after the grace day
        Assert.Equal(Season.Winter, live.World.Clock.Season);
    }

    [Fact]
    public void OfflineRun_FreezesTheCalendar_SoNothingWithersAndNoSeasonTurns()
    {
        var t = WinterEveTown();
        var ff = new FastForward(t.Loop);
        ff.Start(3 * Day, TimeFlags.TimeOfDay); // what OfflineSim runs in bills_and_projects mode
        ff.RunToEnd();
        Assert.Equal((Season.Autumn, AutumnLastDay), (t.World.Clock.Season, t.World.Clock.Day));
        Assert.Equal(4, t.World.AllCrops().Count());
        Assert.Equal(0, t.Count("compost"));
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == LedgerKinds.Withered);

        // ...and the turn still happens, identically, once real days resume.
        var resumed = WinterEveTown();
        for (var i = 0; i < 2 * Day; i++) resumed.Loop.Step();
        ff.Start(2 * Day, TimeFlags.All);
        ff.RunToEnd();
        Assert.Equal(resumed.Count("compost"), t.Count("compost"));
    }

    [Fact]
    public void SlowContinuousOffline_CrossesTheTurnLikeLivePlay()
    {
        var live = WinterEveTown();
        for (var i = 0; i < 2 * Day; i++) live.Loop.Step();
        var t = WinterEveTown();
        var sim = new OfflineSim(t.Loop, null, new TimeRules { OfflineMode = OfflineSimMode.SlowContinuous, OfflineSpeedMult = 1.0 });
        while (t.World.Clock.TickCount < 2L * Day) sim.Pump(TimeSpan.FromSeconds(60));
        Assert.Equal(Digest(live), Digest(t));
    }

    // ---------------------------------------------------------------- save v4

    private static string GoldenV3 => Path.Combine(TestPaths.RepoRoot, "tests", "Farm.Sim.Tests", "Golden", "save_m1_v3");

    private string CopyGolden()
    {
        var dst = Path.Combine(_dir, "m1_save");
        foreach (var f in Directory.GetFiles(GoldenV3, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dst, Path.GetRelativePath(GoldenV3, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        return dst;
    }

    [Fact]
    public void M1V3GoldenSave_MigratesCleanlyToV4()
    {
        Assert.Equal(4, SaveFormat.CurrentVersion);
        var path = CopyGolden();
        Assert.Equal(3, SchemaVersionOf(path)); // the fixture really is a v3 save

        var loaded = new SaveStore(path).Load(Dps);
        var w = loaded.World;
        Assert.Equal("m1-golden", loaded.ContentHash);
        Assert.Equal((30, Season.Summer, 1), (w.Clock.Day, w.Clock.Season, w.Clock.Year));
        Assert.Equal(250, w.Treasury);
        Assert.Contains("town_ledger", w.Tech);
        Assert.Contains("first_loaf", w.Contracts.Completed);
        Assert.Equal(new CropState("wheat", 48_000, 12_000), Assert.IsType<CropState>(Get(w, 10, 10)));
        Assert.Equal(new CropState("sunberry", 5_000, 0), Assert.IsType<CropState>(Get(w, 11, 10)));
        Assert.Single(w.Entities);

        // Saving again writes v4 with the (empty) M2 slot, and that round-trips.
        var store = new SaveStore(Path.Combine(_dir, "resaved"));
        store.Save(w, loaded.ContentHash);
        Assert.Equal(4, SchemaVersionOf(store.Path));
        Assert.NotNull(WorldJson(store.Path)["m2"]);
        var again = store.Load().World;
        Assert.Equal((w.Clock.Day, w.Treasury), (again.Clock.Day, again.Treasury));
    }

    [Fact]
    public void M1Save_KeepsItsCrops_WhenTheSeasonRulesFirstRun()
    {
        // Day 30 is summer: wheat and sunberry are in season, so the migrated crops survive a full season of play.
        var loaded = new SaveStore(CopyGolden()).Load(Dps).World;
        var loop = new TickLoop(loaded);
        loop.AddSystem(new FarmingSystem(Town_.Db));
        for (var i = 0; i < 20; i++) loop.Step(Day);
        Assert.True(loaded.TryGetCrop(10, 10, out _));
    }

    private static object Get(World w, int x, int y) => w.TryGetCrop(x, y, out var c) ? c : "none";

    private static int SchemaVersionOf(string savePath) => WorldJson(savePath)["schema_version"]!.GetValue<int>();

    private static JsonObject WorldJson(string savePath)
    {
        using var fs = File.OpenRead(Path.Combine(savePath, "world.json.gz"));
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        return JsonNode.Parse(gz)!.AsObject();
    }
}
