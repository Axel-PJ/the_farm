using Farm.Protocol;
using Farm.Server;
using Farm.Sim;
using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 3 (ADR-006): construction sites, build jobs, Landmarks, the Farmhouse bed and respawn.</summary>
public sealed class ConstructionTests : IDisposable
{
    private static readonly ContentDatabase Db = Town_.Db;
    private const int Hour = WorldClock.TicksPerHour;
    private readonly string _saveDir = Path.Combine(Path.GetTempPath(), "farm-construction-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_saveDir)) Directory.Delete(_saveDir, true); }

    private static Inventory Bag(params (string Item, int N)[] items)
    {
        var inv = new Inventory(30);
        foreach (var (i, n) in items) inv.Add(Db, i, n);
        return inv;
    }

    private static Entity Site(World w, string def, int x = 20, int y = 20, bool ignoreUnlock = false)
    {
        var r = Con.Place(w, Db, def, x, y, ignoreUnlock);
        Assert.True(r.Ok, r.Status.ToString());
        return r.Entity!;
    }

    private static void StockUp(Entity site, World w) // delivers the whole bill by hand
    {
        var def = Db.Buildings[site.Def!];
        var bag = new Inventory(60);
        foreach (var (item, n) in def.Materials) bag.Add(Db, item, n);
        Assert.True(Con.Deliver(Db, site, bag).Ok);
    }

    // ------------------------------------------------------------------ content

    [Fact]
    public void Content_LoadsTheSixM2Buildings()
    {
        Assert.Equal(["anvil", "barn", "coop", "farmhouse_repair", "greenhouse", "landmark_botanical", "landmark_market", "landmark_smithy", "museum", "silo", "workshop_shed"], Db.Buildings.Keys.Order());
        var farm = Db.Buildings["farmhouse_repair"];
        Assert.Equal([6, 5], farm.Footprint);
        Assert.Equal([1, 1, 4, 3], farm.Interior);
        Assert.Equal(120, farm.BuildWorkUnits);
        Assert.Equal((20, 10), (farm.Materials["wood"], farm.Materials["stone"]));
        Assert.Equal((100L, 250L, 250L), (Db.Buildings["landmark_market"].CharterFee, Db.Buildings["landmark_smithy"].CharterFee, Db.Buildings["landmark_botanical"].CharterFee));
        Assert.Equal(["market_built"], Db.Buildings["landmark_market"].GrantsTech);
        Assert.Equal("farmhouse_restored", Db.Buildings["workshop_shed"].Unlock);
    }

    [Theory]
    [InlineData("\"interior\": [1, 1, 4, 3]", "\"interior\": [4, 4, 4, 3]", "must lie inside the footprint")]
    [InlineData("\"npc\": \"traveling_merchant\"", "\"npc\": null", "must name the npc")]
    [InlineData("\"wood\": 30", "\"mud\": 30", "mud")]
    public void Content_RejectsBadBuildings(string find, string replace, string expected)
    {
        var src = ContentLoader.KnownFiles.Where(f => File.Exists(Path.Combine(TestPaths.ContentDir, f)))
            .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        // Only the first occurrence of the pattern in either building matters for the cases above.
        var json = src[ContentLoader.BuildingsFile];
        if (!json.Contains(find)) find = find.Replace("[1, 1, 4, 3]", "[1, 1, 5, 4]"); // greenhouse/botanical interior
        Assert.Contains(find, json);
        src[ContentLoader.BuildingsFile] = json.Replace(find, replace);
        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));
        Assert.Contains(ex.Issues, i => i.Message.Contains(expected) || i.Path.Contains(expected));
    }

    [Fact]
    public void Content_MultiEnvironmentStations_AreDeclaredAndValidated()
    {
        Assert.True(Db.Workstations["smelter"].AllowsEnvironment("outdoor") && Db.Workstations["smelter"].AllowsEnvironment("indoor"));
        Assert.True(Db.Workstations["loom"].AllowsEnvironment("indoor") && !Db.Workstations["loom"].AllowsEnvironment("outdoor"));
        Assert.True(Db.Workstations["mill"].AllowsEnvironment("outdoor") && !Db.Workstations["mill"].AllowsEnvironment("indoor"));
        var src = ContentLoader.KnownFiles.Where(f => File.Exists(Path.Combine(TestPaths.ContentDir, f)))
            .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        src[ContentLoader.WorkstationsFile] = src[ContentLoader.WorkstationsFile].Replace("\"environments\": [\"outdoor\", \"indoor\"]", "\"environments\": [\"indoor\"]");
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src)); // must include the primary environment
    }

    [Fact]
    public void MultiEnvironmentStation_PlacesIndoorsAndOutdoors_ButSingleEnvironmentOnesStayStrict()
    {
        var w = new World();
        for (var x = 40; x < 44; x++) for (var y = 40; y < 44; y++) w.SetTile(x, y, w.GetTile(x, y).WithIndoor(true));
        Assert.NotNull(Workstations.Place(w, Db, "smelter", 40, 40));   // indoor
        Assert.NotNull(Workstations.Place(w, Db, "smelter", 60, 60));   // outdoor
        Assert.Null(Workstations.Place(w, Db, "mill", 42, 42));         // outdoor-only inside a roof
        Assert.Null(Workstations.Place(w, Db, "loom", 70, 70));         // indoor-only outside
        Assert.Null(Workstations.Place(w, Db, "smelter", 43, 43));      // straddling the wall is neither
    }

    // ------------------------------------------------------------------ placing

    [Fact]
    public void Place_ValidatesDefinitionUnlockOverlapAndUniqueness()
    {
        var w = new World();
        Assert.Equal(ConstructionStatus.UnknownBuilding, Con.Place(w, Db, "nope", 10, 10).Status);
        Assert.Equal(ConstructionStatus.Locked, Con.Place(w, Db, "workshop_shed", 10, 10).Status);   // needs the restored farmhouse
        Assert.Equal(ConstructionStatus.Blocked, Con.Place(w, Db, "farmhouse_repair", 253, 253).Status);
        var farm = Site(w, "farmhouse_repair", 10, 10);
        Assert.Equal(ConstructionStatus.AlreadyExists, Con.Place(w, Db, "farmhouse_repair", 30, 30).Status);
        w.Tech.Add(Tech.FarmhouseRestored);
        Assert.Equal(ConstructionStatus.Blocked, Con.Place(w, Db, "workshop_shed", 12, 12).Status);  // overlaps the first site
        Assert.True(Con.Place(w, Db, "workshop_shed", 30, 30).Ok);
        Assert.True(Con.GetState(farm).Started);                                                     // normal blueprints start at once
    }

    [Fact]
    public void Stations_AndStockpiles_CannotBePlacedOnAConstructionSite()
    {
        var w = new World();
        Site(w, "farmhouse_repair", 10, 10);
        Assert.Null(Workstations.Place(w, Db, "well", 12, 12));
        Assert.Null(Stockpiles.Create(w, Db, 14, 12, 2, 2));
        Assert.NotNull(Stockpiles.Create(w, Db, 16, 10, 2, 2)); // just outside the 6x5 footprint
    }

    // ------------------------------------------------------------------ hands-on delivery & building

    [Fact]
    public void HandsOn_DeliverAndBuild_CompletesTheBuilding_StampsIndoor_UnlocksTech_AndSpawnsStorage()
    {
        var w = new World();
        var site = Site(w, "farmhouse_repair", 30, 30);
        var bag = Bag(("wood", 50), ("stone", 50), ("wheat", 3));

        Assert.Equal(ConstructionStatus.MaterialsMissing, Con.AddWork(w, Db, site, 10).Status);      // can't build an empty site
        var d = Con.Deliver(Db, site, bag);
        Assert.Equal(30, d.Amount);                                                                  // exactly the bill, never more
        Assert.Equal((30, 40, 3), (bag.Count("wood"), bag.Count("stone"), bag.Count("wheat")));
        Assert.Equal(ConstructionStatus.NothingToDeliver, Con.Deliver(Db, site, bag).Status);
        Assert.False(w.GetTile(32, 32).Indoor);

        Assert.False(Con.AddWork(w, Db, site, 100).Completed);
        Assert.DoesNotContain(Tech.FarmhouseRestored, w.Tech);
        var done = Con.AddWork(w, Db, site, 20);
        Assert.True(done.Completed);

        Assert.False(w.TryGetEntity(site.Id, out _));                                                // site gone ...
        Assert.Contains(w.Entities, e => e.Kind == Con.BuildingKind && e.Def == "farmhouse_repair"); // ... building stays
        Assert.Contains(Tech.FarmhouseRestored, w.Tech);
        for (var y = 31; y < 34; y++)
            for (var x = 31; x < 35; x++) Assert.True(w.GetTile(x, y).Indoor, $"interior ({x},{y})");
        Assert.False(w.GetTile(30, 30).Indoor);                                                       // walls stay outdoor
        Assert.False(w.GetTile(35, 33).Indoor);
        Assert.Contains(Stockpiles.All(w), z => (z.X, z.Y) == (31, 33));                              // the farmhouse's storage
    }

    [Fact]
    public void WorkshopShed_UnlocksOnlyAfterTheFarmhouse_AndInteriorsAcceptIndoorStations()
    {
        var w = new World();
        var farm = Site(w, "farmhouse_repair", 30, 30); StockUp(farm, w); Con.AddWork(w, Db, farm, 500);
        var shed = Site(w, "workshop_shed", 60, 30); StockUp(shed, w); Assert.True(Con.AddWork(w, Db, shed, 500).Completed);
        Assert.Contains("workshop_shed_built", w.Tech);
        Assert.NotNull(Workstations.Place(w, Db, "loom", 61, 31));   // indoor-only station now fits the shed interior
        Assert.NotNull(Workstations.Place(w, Db, "hearth", 33, 31)); // multi-env hearth fits a restored farmhouse
    }

    [Fact]
    public void Greenhouse_NeedsTheBotanicalHall()
    {
        var w = new World();
        Assert.Equal(ConstructionStatus.Locked, Con.Place(w, Db, "greenhouse", 20, 20).Status);
        w.Tech.Add(Tech.BotanicalBuilt);
        var gh = Site(w, "greenhouse", 20, 20); StockUp(gh, w); Con.AddWork(w, Db, gh, 1000);
        Assert.True(w.GetTile(22, 22).Indoor);
        Assert.Contains("greenhouse_built", w.Tech);
    }

    // ------------------------------------------------------------------ cancel refunds

    [Fact]
    public void Cancel_RefundsEverythingToTheInventory_AndRemovesTheSite()
    {
        var w = new World();
        var site = Site(w, "farmhouse_repair");
        Con.Deliver(Db, site, Bag(("wood", 12), ("stone", 4)));
        var bag = Bag(("wheat", 5));
        var r = Con.Cancel(w, Db, site, bag);
        Assert.Equal((ConstructionStatus.Ok, 16), (r.Status, r.Amount));
        Assert.Equal((12, 4, 5), (bag.Count("wood"), bag.Count("stone"), bag.Count("wheat")));
        Assert.False(w.TryGetEntity(site.Id, out _));
    }

    [Fact]
    public void Cancel_OverflowGoesToStockpiles_AndIfNothingFitsNothingChanges()
    {
        var w = new World();
        var site = Site(w, "farmhouse_repair");
        Con.Deliver(Db, site, Bag(("wood", 20), ("stone", 10)));

        var full = new Inventory(1);                       // one slot, holds a stack of wheat
        full.Add(Db, "wheat", 1);
        var before = full.Stacks.ToList();
        var r = Con.Cancel(w, Db, site, full);             // no stockpile either -> refuse, change nothing
        Assert.Equal(ConstructionStatus.NoRoomForRefund, r.Status);
        Assert.Equal(before, full.Stacks);
        Assert.True(w.TryGetEntity(site.Id, out _));
        Assert.Equal(20, Con.GetState(site).Delivered.Count("wood"));

        var zone = Stockpiles.Create(w, Db, 100, 100, 3, 3)!;
        var ok = Con.Cancel(w, Db, site, full);           // overflow lands in the stockpile: all of it, atomically
        Assert.True(ok.Ok);
        Assert.Equal((20, 10), (Stockpiles.GetState(zone).Items.Count("wood"), Stockpiles.GetState(zone).Items.Count("stone")));
        Assert.Equal(before, full.Stacks);                 // the player's own bag was untouched
    }

    [Fact]
    public void Cancel_PartialOverflow_RollsBackBothInventoryAndStockpile()
    {
        var w = new World();
        var site = Site(w, "farmhouse_repair");
        Con.Deliver(Db, site, Bag(("wood", 20), ("stone", 10)));
        var zone = Stockpiles.Create(w, Db, 100, 100, 1, 1, capacityPerTile: 1)!;   // one slot only
        var bag = new Inventory(1);                                                 // one slot only: 99 wood fits, but wood+stone can't both
        var bagBefore = bag.Stacks.ToList();
        var zoneBefore = Stockpiles.GetState(zone).Items.Stacks.ToList();
        var r = Con.Cancel(w, Db, site, bag);       // wood -> the bag's one slot, stone -> the stockpile's one slot: fits
        Assert.True(r.Ok);
        Assert.NotEqual(bagBefore, bag.Stacks);
        Assert.NotEqual(zoneBefore, Stockpiles.GetState(zone).Items.Stacks);

        var site2 = Site(w, "farmhouse_repair", 60, 60);
        Con.Deliver(Db, site2, Bag(("wood", 20), ("stone", 10)));
        var bag2 = new Inventory(1); bag2.Add(Db, "wheat", 1);                      // bag full; the stockpile's only slot already holds stone
        var zs = Stockpiles.GetState(zone).Items.Stacks.ToList();
        var r2 = Con.Cancel(w, Db, site2, bag2);
        Assert.Equal(ConstructionStatus.NoRoomForRefund, r2.Status);
        Assert.Equal(zs, Stockpiles.GetState(zone).Items.Stacks);
        Assert.Equal(1, bag2.Total);
        Assert.Equal(20, Con.GetState(site2).Delivered.Count("wood"));
    }

    // ------------------------------------------------------------------ landmarks

    [Fact]
    public void Landmark_StartsUnpaid_AndStaysLockedUntilTheCharterFeeIsPaid()
    {
        var w = new World { Treasury = 99 };
        var site = Site(w, "landmark_market");
        Assert.False(Con.GetState(site).Started);
        Assert.Equal(ConstructionStatus.NotStarted, Con.Deliver(Db, site, Bag(("wood", 30))).Status);
        Assert.Equal(ConstructionStatus.NotStarted, Con.AddWork(w, Db, site, 10).Status);
        Assert.Equal(0, Con.Accept(Db, site, "wood", 5));

        Assert.Equal(ConstructionStatus.InsufficientFunds, Con.Start(w, Db, site).Status);
        Assert.Equal(99, w.Treasury);                                    // nothing deducted
        w.Treasury = 100;
        Assert.True(Con.Start(w, Db, site).Ok);
        Assert.Equal(0, w.Treasury);
        Assert.Equal(ConstructionStatus.AlreadyStarted, Con.Start(w, Db, site).Status);
        Assert.Equal(0, w.Treasury);                                     // never charged twice
        Assert.Equal(50, Con.Deliver(Db, site, Bag(("wood", 40), ("stone", 40))).Amount); // the 30 wood + 20 stone bill
    }

    [Theory]
    [InlineData("landmark_market", 100, "market_built", "traveling_merchant")]
    [InlineData("landmark_smithy", 250, "smithy_built", "retired_blacksmith")]
    [InlineData("landmark_botanical", 250, "botanical_built", "eccentric_botanist")]
    public void Landmark_Completion_FlipsTheTechFlag_AndFiresNpcSettled(string id, int fee, string flag, string npc)
    {
        var w = new World { Treasury = 1000 };
        var fired = new List<NpcSettled>();
        w.NpcSettled += fired.Add;
        var site = Site(w, id, 40, 40);
        Assert.True(Con.Start(w, Db, site).Ok);
        Assert.Equal(1000 - fee, w.Treasury);
        StockUp(site, w);
        Assert.DoesNotContain(flag, w.Tech);
        Assert.True(Con.AddWork(w, Db, site, 10_000).Completed);
        Assert.Contains(flag, w.Tech);
        Assert.Equal([new NpcSettled(npc, id, w.Clock.TickCount)], fired);
        Assert.Contains(w.Ledger, l => l.Kind == "npc_settled" && l.Subject == npc);
        Assert.Equal(1000 - fee, w.Treasury);                            // completing is free
    }

    [Fact]
    public void Landmark_Cancel_RefundsMaterialsAndFee_AndReturnsToAnUnstartedRuin()
    {
        var w = new World { Treasury = 500 };
        var site = Site(w, "landmark_smithy");
        Con.Start(w, Db, site);
        Con.Deliver(Db, site, Bag(("wood", 10), ("copper_ore", 5)));
        var bag = Bag();
        Assert.True(Con.Cancel(w, Db, site, bag).Ok);
        Assert.Equal(500, w.Treasury);                                   // fee refunded 100%
        Assert.Equal((10, 5), (bag.Count("wood"), bag.Count("copper_ore")));
        Assert.True(w.TryGetEntity(site.Id, out var ruin));              // the ruin itself stays
        var st = Con.GetState(ruin);
        Assert.Equal((false, 0, 0.0), (st.Started, st.Delivered.Total, st.Progress));
        Assert.True(Con.Start(w, Db, ruin).Ok);                          // can be restarted
    }

    // ------------------------------------------------------------------ seeding & bed

    [Fact]
    public void Seeder_PlacesTheRunDownFarmhouse_ItsBed_AndTheThreeRuins_Idempotently()
    {
        var w = new World();
        WorldSeeder.Seed(w, Db);
        WorldSeeder.Seed(w, Db);
        Assert.Equal(4, Con.Sites(w).Count());
        var farm = Con.Sites(w).Single(s => s.Def == "farmhouse_repair");
        Assert.True(Con.GetState(farm).Started);
        Assert.All(Con.Sites(w).Where(s => s.Def!.StartsWith("landmark_")), s => Assert.False(Con.GetState(s).Started));
        var bed = Assert.Single(Beds.All(w));
        Assert.True(w.GetTile(bed.X, bed.Y).Indoor);                      // the working bed sits in the (already roofed) interior
        Assert.Equal(("farmhouse_repair", true), (farm.Def, bed.X >= farm.X && bed.X < farm.X + 6 && bed.Y >= farm.Y && bed.Y < farm.Y + 5));
        Assert.Empty(w.Tech);
    }

    [Fact]
    public void Seeder_FootprintsDoNotOverlapEachOther()
    {
        var w = new World();
        WorldSeeder.Seed(w, Db);
        var sites = Con.Sites(w).Select(s => (s, st: Con.GetState(s))).ToList();
        for (var i = 0; i < sites.Count; i++)
            for (var j = i + 1; j < sites.Count; j++)
                Assert.False(Stockpiles.Overlaps(sites[i].s.X, sites[i].s.Y, sites[i].st.W, sites[i].st.H, sites[j].s.X, sites[j].s.Y, sites[j].st.W, sites[j].st.H));
    }

    [Fact]
    public void Seeder_SitesDoNotOverlapResourceNodes_InEitherSeedOrder()
    {
        foreach (var sitesFirst in new[] { true, false })
        {
            var w = new World();
            if (sitesFirst) WorldSeeder.Seed(w, Db);
            Assert.True(Farm.Sim.WorldGen.ResourceNodeSeeder.Seed(w, Db) > 0);
            if (!sitesFirst) WorldSeeder.Seed(w, Db);
            Assert.Equal(4, Con.Sites(w).Count());
            foreach (var site in Con.Sites(w))
            {
                var st = Con.GetState(site);
                foreach (var node in Farm.Sim.Tools.ResourceNodes.All(w))
                    Assert.False(node.X >= site.X && node.X < site.X + st.W && node.Y >= site.Y && node.Y < site.Y + st.H, $"{node.Def} at ({node.X},{node.Y}) inside {site.Def}");
            }
        }
    }

    // ------------------------------------------------------------------ workers (haul + build)

    private static Town_ NewTown()
    {
        var t = new Town_();
        t.World.Treasury = 1000;
        return t;
    }

    [Fact]
    public void Workers_HaulTheBill_AndBuild_TheFarmhouse_WithInvariantsHoldingEveryTick()
    {
        var t = NewTown();
        var site = Site(t.World, "farmhouse_repair", 100, 100);
        t.Stock(90, 100);
        t.Store("wood", 40); t.Store("stone", 20);                         // twice the bill
        t.Worker("treant", 96, 104); t.Worker("treant", 97, 104);

        var ticks = t.RunUntil(() => t.World.Tech.Contains(Tech.FarmhouseRestored), 12_000);
        Assert.True(ticks >= 0, "workers never finished the farmhouse");
        Assert.False(t.World.TryGetEntity(site.Id, out _));
        Assert.Equal((20, 10), (t.Count("wood"), t.Count("stone")));       // exactly the bill was consumed, no over-delivery
        Assert.True(t.World.GetTile(102, 102).Indoor);
        Assert.Empty(t.Engine.CheckInvariants(t.World));
        Assert.Equal(0, t.Engine.Reservations.Count);                      // every claim released
    }

    [Fact]
    public void Workers_DoNothing_ForAnUnpaidLandmark_UntilItIsStarted()
    {
        var t = NewTown();
        var site = Site(t.World, "landmark_market", 100, 100);
        t.Stock(90, 100); t.Store("wood", 30); t.Store("stone", 20);
        t.Worker("treant", 96, 104);
        t.Run(600);
        Assert.Equal(0, Con.GetState(site).Delivered.Total);               // nothing hauled while the fee is unpaid
        Assert.True(Con.Start(t.World, Db, site).Ok);
        Assert.True(t.RunUntil(() => t.World.Tech.Contains(Tech.MarketBuilt), 15_000) >= 0);
        Assert.Equal(900, t.World.Treasury);
    }

    [Fact]
    public void Workers_WaitForMaterials_ThenResume_WhenStockArrivesLater()
    {
        var t = NewTown();
        var site = Site(t.World, "farmhouse_repair", 100, 100);
        t.Stock(90, 100); t.Store("wood", 20);                              // no stone yet
        t.Worker("treant", 96, 104);
        t.Run(2000);
        Assert.Equal(20, Con.GetState(site).Delivered.Count("wood"));
        Assert.Equal(0, Con.GetState(site).Delivered.Count("stone"));
        Assert.Equal(0, Con.GetState(site).Progress);                       // not built until the whole bill is in
        t.Store("stone", 10);
        Assert.True(t.RunUntil(() => t.World.Tech.Contains(Tech.FarmhouseRestored), 12_000) >= 0);
    }

    [Fact]
    public void PlayerAndWorker_ShareTheSite_WithoutOverDeliveryOrLostItems()
    {
        var t = NewTown();
        var site = Site(t.World, "farmhouse_repair", 100, 100);
        t.Stock(90, 100); t.Store("wood", 20); t.Store("stone", 10);
        t.Worker("treant", 96, 104);
        t.Run(150);                                                          // the worker is mid-haul
        var bag = Bag(("wood", 20), ("stone", 10));
        Con.Deliver(Db, site, bag);                                          // the player tops the bill up by hand
        Assert.True(t.RunUntil(() => t.World.Tech.Contains(Tech.FarmhouseRestored), 12_000) >= 0);
        t.Run(300);
        // Bill = 20 wood + 10 stone, taken from stock and bag combined; everything else (incl. a load the site refused) is still there.
        Assert.Equal((20, 10), (t.Count("wood") + bag.Count("wood") + CarriedBy(t, "wood"), t.Count("stone") + bag.Count("stone") + CarriedBy(t, "stone")));
        Assert.Empty(t.Engine.CheckInvariants(t.World));
        Assert.Equal(0, t.Engine.Reservations.Count);
    }

    [Fact]
    public void Cancelling_WhileAWorkerHauls_ReleasesClaims_AndKeepsEveryItem()
    {
        var t = NewTown();
        var site = Site(t.World, "farmhouse_repair", 100, 100);
        t.Stock(90, 100); t.Store("wood", 20); t.Store("stone", 10);
        var worker = t.Worker("treant", 96, 104);
        Assert.True(t.RunUntil(() => t.State(worker).Job is { Kind: JobKind.Haul } && t.Engine.Reservations.Held.Keys.Any(k => k.StartsWith("site:")), 200) >= 0);
        var bag = Bag();
        Assert.True(Con.Cancel(t.World, Db, site, bag).Ok);
        t.Run(1500);
        Assert.Equal((20, 10), (t.Count("wood") + bag.Count("wood") + CarriedBy(t, "wood"), t.Count("stone") + bag.Count("stone") + CarriedBy(t, "stone")));
        Assert.Empty(t.Engine.CheckInvariants(t.World));
        Assert.Equal(0, t.Engine.Reservations.Count);
    }

    private static int CarriedBy(Town_ t, string item) => Workers.All(t.World).Sum(w => t.State(w).Carry is { } c && c.Item == item ? c.N : 0);

    [Fact]
    public void CheckInvariants_FlagsAnOverClaimedSite()
    {
        var t = NewTown();
        var site = Site(t.World, "farmhouse_repair", 100, 100);
        var w = t.Worker("treant", 96, 104);
        var s = t.State(w);
        s.Job = new JobState { Kind = JobKind.Haul, Key = "bogus", Stops = [new Stop { Action = StopAction.PickUp, Entity = site.Id, Item = "wood", N = 1 }],
            Claims = [new Claim { Key = $"site:{site.Id}:wood", N = 25 }, new Claim { Key = $"build:{site.Id}", N = 3 }] };
        Workers.SetState(w, s);
        t.Engine.Reservations.Rebuild([s.Job]);
        var bad = t.Engine.CheckInvariants(t.World);
        Assert.Contains(bad, p => p.Contains("claims more than the building's bill"));
        Assert.Contains(bad, p => p.Contains("over build slots"));
    }

    // ------------------------------------------------------------------ persistence

    [Fact]
    public void Save_RoundTripsSitesBedsAndBuildings()
    {
        var w = new World { Treasury = 321 };
        WorldSeeder.Seed(w, Db);
        var farm = Con.Sites(w).Single(s => s.Def == "farmhouse_repair");
        Con.Deliver(Db, farm, Bag(("wood", 7)));
        Con.AddWork(w, Db, Con.Sites(w).First(s => s.Def == "landmark_market"), 5);
        Site(w, "workshop_shed", 200, 200, ignoreUnlock: true);
        new SaveStore(_saveDir).Save(w, "hash");
        var back = new SaveStore(_saveDir).Load().World;
        Assert.Equal(w.Entities.Select(e => (e.Id, e.Kind, e.Def, e.X, e.Y)), back.Entities.Select(e => (e.Id, e.Kind, e.Def, e.X, e.Y)));
        var farm2 = Con.Sites(back).Single(s => s.Def == "farmhouse_repair");
        Assert.Equal(7, Con.GetState(farm2).Delivered.Count("wood"));
        Assert.Single(Beds.All(back));
        Assert.True(back.GetTile(Beds.All(back).Single().X, Beds.All(back).Single().Y).Indoor);
    }

    // ------------------------------------------------------------------ server: intents, sleep, respawn, replication

    private sealed class Rig : IDisposable
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly Town_ Town;
        public readonly GameServer Server;
        public readonly List<GameClient> Clients = [];

        public Rig(int startTick, bool seed, params (string Item, int N)[] items)
        {
            var w = new World();
            w.Clock.Restore(1, startTick, 0);
            w.Treasury = 1000;
            if (seed) WorldSeeder.Seed(w, Db);
            Town = new Town_(w);
            Server = new GameServer(Net.Server, Town.Loop, Db, Town.Farming,
                new ServerOptions { StartingItems = items.Select(i => new ItemStack(i.Item, i.N)).ToList() }, Town.Engine);
        }

        public GameClient Join(int i)
        {
            var c = new GameClient(Net.CreateClient(), Db.Hash, $"client-secret-number-{i:D4}-abcdef", $"P{i}");
            Clients.Add(c);
            for (var n = 0; n < 40 && c.State is ClientState.Connecting or ClientState.Handshaking; n++) Step();
            Assert.Equal(ClientState.Connected, c.State);
            return c;
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++) { Server.Tick1(); Net.Advance(); foreach (var c in Clients) c.Poll(); }
        }

        public CommandStatus Send(GameClient c, Intent intent) { var seq = c.Send(intent); Step(3); return c.Acks[seq].Status; }
        public void Dispose() { foreach (var c in Clients) c.Dispose(); Server.Dispose(); }
    }

    [Fact]
    public void Server_PlaceDeliverBuildAndCancel_ThroughIntents_AreRangeCheckedAndAtomic()
    {
        using var rig = new Rig(Hour * 8, seed: false, ("wood", 40), ("stone", 20));
        var c = rig.Join(1);
        Assert.Equal(CommandStatus.Rejected, rig.Send(c, new PlaceSiteIntent { Def = "farmhouse_repair", X = 200, Y = 200 })); // too far
        Assert.Equal(CommandStatus.Invalid, rig.Send(c, new PlaceSiteIntent { Def = "landmark_market", X = 130, Y = 130 }));    // landmarks are pre-placed only
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new PlaceSiteIntent { Def = "farmhouse_repair", X = 130, Y = 129 }));
        var site = Con.Sites(rig.Town.World).Single();
        Assert.Equal(CommandStatus.Rejected, rig.Send(c, new SiteBuildIntent { SiteId = site.Id.Value }));                       // no materials yet
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new SiteDeliverIntent { SiteId = site.Id.Value }));
        Assert.Equal((20, 10), (c.Inventory["wood"], c.Inventory["stone"]));
        rig.Step(2);
        Assert.Contains(c.Sites, s => s.Id == site.Id.Value && s.Missing.Count == 0);

        Assert.Equal(CommandStatus.Ok, rig.Send(c, new CancelSiteIntent { SiteId = site.Id.Value }));
        Assert.Equal((40, 20), (c.Inventory["wood"], c.Inventory["stone"]));                                                      // 100% back
        Assert.Empty(Con.Sites(rig.Town.World));
    }

    [Fact]
    public void Server_HandsOnBuilding_FinishesAfterEnoughSwings()
    {
        using var rig = new Rig(Hour * 8, seed: false, ("wood", 20), ("stone", 10));
        var c = rig.Join(1);
        rig.Send(c, new PlaceSiteIntent { Def = "farmhouse_repair", X = 130, Y = 129 });
        var site = Con.Sites(rig.Town.World).Single();
        rig.Send(c, new SiteDeliverIntent { SiteId = site.Id.Value });
        for (var i = 0; i < 24; i++) Assert.Equal(CommandStatus.Ok, rig.Send(c, new SiteBuildIntent { SiteId = site.Id.Value })); // 24 swings x 5 = 120 wu
        Assert.Contains(Tech.FarmhouseRestored, rig.Town.World.Tech);
        Assert.Empty(Con.Sites(rig.Town.World));
    }

    [Fact]
    public void Server_LandmarkCharter_IsTakenAtomically_AndRejectedWhenTooPoor()
    {
        using var rig = new Rig(Hour * 8, seed: true, ("wood", 30), ("stone", 20));
        var w = rig.Town.World;
        var c = rig.Join(1);
        // walk to the market ruin is out of scope: place the player next to it by relocating the ruin beside the spawn
        var market = Con.Sites(w).Single(s => s.Def == "landmark_market");
        market.X = 131; market.Y = 130;
        w.Treasury = 50;
        Assert.Equal(CommandStatus.Rejected, rig.Send(c, new StartSiteIntent { SiteId = market.Id.Value }));
        Assert.Equal(50, w.Treasury);
        Assert.Equal(CommandStatus.Rejected, rig.Send(c, new SiteDeliverIntent { SiteId = market.Id.Value }));                    // unpaid: no delivery
        w.Treasury = 400;
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new StartSiteIntent { SiteId = market.Id.Value }));
        Assert.Equal(300, w.Treasury);
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new SiteDeliverIntent { SiteId = market.Id.Value }));
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new CancelSiteIntent { SiteId = market.Id.Value }));
        Assert.Equal(400, w.Treasury);
    }

    [Fact]
    public void Sleep_NeedsABedInReach_WhenTheWorldHasOne_AndFeedsTheQuorum()
    {
        using var rig = new Rig(22 * Hour, seed: true);
        var w = rig.Town.World;
        var c = rig.Join(1);
        var bed = Beds.All(w).Single();
        var farm = Con.Sites(w).Single(s => s.Def == "farmhouse_repair");

        bed.X = 200; bed.Y = 200;                                           // move the bed out of reach (spawn is 128,128)
        Assert.Equal(CommandStatus.Rejected, rig.Send(c, new SleepIntent { Sleeping = true }));
        Assert.Equal(0, rig.Server.SleepingPlayers);
        bed.X = farm.X + WorldSeeder.FarmhouseBed.X; bed.Y = farm.Y + WorldSeeder.FarmhouseBed.Y;
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new SleepIntent { Sleeping = true }));
        Assert.Equal(1, rig.Server.SleepingPlayers);
        rig.Step(2);
        Assert.True(rig.Server.SkippingNight);                              // the lone sleeper is 100% of the quorum
    }

    [Fact]
    public void Respawn_ReturnsThePlayerToTheirBed()
    {
        using var rig = new Rig(Hour * 8, seed: true);
        var w = rig.Town.World;
        var c = rig.Join(1);
        for (var i = 0; i < 60; i++) { c.SendMove(1, 0); rig.Step(); }      // wander east
        var bed = Beds.All(w).Single();
        Assert.Equal(CommandStatus.Ok, rig.Send(c, new RespawnIntent()));
        rig.Step(3);
        var me = rig.Town.World.Entities.Single(e => e.Kind == GameServer.PlayerKind);
        Assert.Equal((bed.X, bed.Y), (me.X, me.Y));
    }

    [Fact]
    public void Respawn_IsRejectedWhenTheWorldHasNoBed()
    {
        using var rig = new Rig(Hour * 8, seed: false);
        var c = rig.Join(1);
        Assert.Equal(CommandStatus.Rejected, rig.Send(c, new RespawnIntent()));
    }

    [Fact]
    public void StructureSync_ReplicatesSitesAndBeds_AndUpdatesWhenTheyChange()
    {
        using var rig = new Rig(Hour * 8, seed: false, ("wood", 5));
        var w = rig.Town.World;
        var c = rig.Join(1);
        var site = Site(w, "farmhouse_repair", 130, 130);
        w.Spawn(Beds.EntityKind, Beds.EntityKind, 134, 131);
        rig.Step(3);
        var snap = Assert.Single(c.Sites);
        Assert.Equal(("farmhouse_repair", 6, 5, true, 0), (snap.Def, snap.W, snap.H, snap.Started, snap.ProgressPercent));
        Assert.Equal(30, snap.Missing.Sum(m => m.N));
        Assert.Single(c.Beds);
        Con.Deliver(Db, site, Bag(("wood", 5)));
        rig.Step(3);
        Assert.Equal(25, c.Sites.Single().Missing.Sum(m => m.N));
    }

    [Fact]
    public void ServerHost_NewWorld_IsSeeded_WithoutAffectingASavedWorld()
    {
        var cfg = new ServerConfig { SavePath = _saveDir };
        using (var host = new ServerHost(Db, cfg, new InMemoryNetwork(1).Server))
        {
            Assert.Equal(4, Con.Sites(host.World).Count());
            Assert.Single(Beds.All(host.World));
        }
    }
}
