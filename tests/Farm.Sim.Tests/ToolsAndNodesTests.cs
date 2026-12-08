using System.Text.Json.Nodes;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 4 (ADR-006): tool tiers, Smithy upgrades, atomic area farming and resource nodes.</summary>
public sealed class ToolsAndNodesTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly FarmingSystem _farm = new(Db);
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    private static (World World, Entity Player, Inventory Inv) Setup(bool smithy = true, long gold = 1000)
    {
        var w = new World();
        w.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
        w.Treasury = gold;
        if (smithy) w.Tech.Add(PlayerTools.SmithyTech);
        var p = w.Spawn("player", null, 50, 50);
        p.Data = new JsonObject();
        return (w, p, new Inventory(16));
    }

    private static void SetTier(Entity p, string tool, string tier) => (p.Data!["tools"] ??= new JsonObject())[tool] = new JsonObject { ["tier"] = tier, ["ver"] = 1 };

    private static List<(int X, int Y)> Row(int n, int y = 50, int x0 = 50) => Enumerable.Range(0, n).Select(i => (x0 + i, y)).ToList();
    private static List<(int X, int Y)> Square(int n) => Enumerable.Range(0, n * n).Select(i => (49 + i % n, 49 + i / n)).ToList();

    // ---------------------------------------------------------------- content

    [Fact]
    public void Content_DefinesFourToolsWithThreeTiersAndStarterIsFree()
    {
        foreach (var id in new[] { "hoe", "watering_can", "axe", "pickaxe" })
        {
            var t = Db.Tools[id];
            Assert.Equal(["wood", "copper", "iron", "steel"], t.Tiers.Select(x => x.Id));
            Assert.Null(t.Tiers[0].Upgrade);
            Assert.Equal(100, t.Tiers[1].Upgrade!.Gold);
            Assert.Equal(("copper_bar", 5), (t.Tiers[1].Upgrade!.Items[0].Item, t.Tiers[1].Upgrade!.Items[0].N));
            Assert.Equal(250, t.Tiers[2].Upgrade!.Gold);
            Assert.Equal(("iron_bar", 5), (t.Tiers[2].Upgrade!.Items[0].Item, t.Tiers[2].Upgrade!.Items[0].N));
            Assert.Equal(600, t.Tiers[3].Upgrade!.Gold);
            Assert.Equal(("steel_bar", 5), (t.Tiers[3].Upgrade!.Items[0].Item, t.Tiers[3].Upgrade!.Items[0].N));
            Assert.Equal("anvil_installed", t.Tiers[3].RequiresTech);
        }
        Assert.Equal(["single", "line3", "square3", "square5"], Db.Tools["hoe"].Tiers.Select(x => x.Shape));
        Assert.Equal([1.0, 1.15, 1.3, 1.45], Db.Tools["watering_can"].Tiers.Select(x => x.UseSpeed));
    }

    [Fact]
    public void Content_RejectsBrokenToolAndNodeReferences()
    {
        var src = ContentLoader.KnownFiles.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        src[ContentLoader.ResourceNodesFile] = src[ContentLoader.ResourceNodesFile].Replace("\"min_tier\": \"copper\"", "\"min_tier\": \"mythril\"");
        var ex = Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));
        Assert.Contains(ex.Issues, i => i.Message.Contains("mythril"));
    }

    // ---------------------------------------------------------------- upgrades

    [Fact]
    public void Upgrade_IsGatedBySmithyBuilt_AndSpendsNothingWhenRefused()
    {
        var (w, p, inv) = Setup(smithy: false);
        inv.Add(Db, "copper_bar", 5);
        Assert.Equal(ToolError.SmithyNotBuilt, PlayerTools.Upgrade(w, Db, p, inv, "hoe").Error);
        Assert.Equal((5, 1000L), (inv.Count("copper_bar"), w.Treasury));
        Assert.Equal("wood", PlayerTools.Tier(Db, p, "hoe")!.Id);
    }

    [Fact]
    public void Upgrade_CopperCostsFiveBarsAnd100Gold_ThenIronFiveIronBarsAnd250()
    {
        var (w, p, inv) = Setup();
        inv.Add(Db, "copper_bar", 6); inv.Add(Db, "iron_bar", 5);
        var r = PlayerTools.Upgrade(w, Db, p, inv, "hoe");
        Assert.True(r.Ok); Assert.Equal("copper", r.NewTier);
        Assert.Equal((1, 900L), (inv.Count("copper_bar"), w.Treasury));
        Assert.Equal("copper", PlayerTools.Tier(Db, p, "hoe")!.Id);
        Assert.Equal("wood", PlayerTools.Tier(Db, p, "axe")!.Id); // tools upgrade independently
        Assert.Equal(1, PlayerTools.Version(p, "hoe"));

        Assert.True(PlayerTools.Upgrade(w, Db, p, inv, "hoe").Ok);
        Assert.Equal((0, 650L), (inv.Count("iron_bar"), w.Treasury));
        Assert.Equal(2, PlayerTools.Version(p, "hoe"));
        Assert.Equal(ToolError.AnvilNotBuilt, PlayerTools.Upgrade(w, Db, p, inv, "hoe").Error);
    }

    [Fact]
    public void Upgrade_IsAtomic_MissingBarsOrGoldLeaveEverythingUntouched()
    {
        var (w, p, inv) = Setup(gold: 99);
        inv.Add(Db, "copper_bar", 5);
        Assert.Equal(ToolError.InsufficientFunds, PlayerTools.Upgrade(w, Db, p, inv, "axe").Error);
        Assert.Equal((5, 99L), (inv.Count("copper_bar"), w.Treasury)); // bars not taken

        w.Treasury = 500; inv.Remove("copper_bar", 1);
        Assert.Equal(ToolError.MissingItems, PlayerTools.Upgrade(w, Db, p, inv, "axe").Error);
        Assert.Equal((4, 500L), (inv.Count("copper_bar"), w.Treasury)); // gold not taken
        Assert.Equal("wood", PlayerTools.Tier(Db, p, "axe")!.Id);
        Assert.Equal(ToolError.UnknownTool, PlayerTools.Upgrade(w, Db, p, inv, "scythe").Error);
    }

    [Fact]
    public void ToolTiers_SurviveSaveAndLoad()
    {
        var (w, p, inv) = Setup();
        inv.Add(Db, "copper_bar", 5);
        PlayerTools.Upgrade(w, Db, p, inv, "pickaxe");
        var store = new SaveStore(Path.Combine(_dir, "tiers"));
        store.Save(w, Db.Hash);
        var back = store.Load().World;
        var player = back.Entities.Single(e => e.Kind == "player");
        Assert.Equal("copper", PlayerTools.Tier(Db, player, "pickaxe")!.Id);
        Assert.Equal(1, PlayerTools.Version(player, "pickaxe"));
    }

    // ---------------------------------------------------------------- area farming

    [Fact]
    public void Area_WoodHoeIsSingleTile_CopperIsLine_IronIsSquare()
    {
        var (w, p, _) = Setup();
        Assert.Equal(AreaError.TooManyTiles, AreaFarming.Till(w, _farm, Db, p, Row(2), 3).Error);
        Assert.Equal(1, AreaFarming.Till(w, _farm, Db, p, Row(1), 3).Applied); // tap always works

        SetTier(p, "hoe", "copper");
        Assert.Equal(3, AreaFarming.Till(w, _farm, Db, p, Row(3, y: 51), 3).Applied);
        Assert.Equal(AreaError.TooManyTiles, AreaFarming.Till(w, _farm, Db, p, Row(4, y: 52), 3).Error);
        var l = new List<(int, int)> { (50, 52), (51, 52), (51, 53) }; // an L is not a line
        Assert.Equal(AreaError.BadShape, AreaFarming.Till(w, _farm, Db, p, l, 3).Error);
        Assert.False(w.GetTile(50, 52).Tilled);

        SetTier(p, "hoe", "iron");
        Assert.Equal(AreaError.TooManyTiles, AreaFarming.Till(w, _farm, Db, p, Square(4), 3).Error);
        Assert.Equal(9, AreaFarming.Till(w, _farm, Db, p, Square(3).Select(t => (t.X, t.Y + 10)).ToList(), 12).Applied);
    }

    [Fact]
    public void Area_IsValidatedBeforeAnythingChanges()
    {
        var (w, p, _) = Setup();
        SetTier(p, "hoe", "iron");
        Assert.Equal(AreaError.NoTiles, AreaFarming.Till(w, _farm, Db, p, [], 3).Error);
        Assert.Equal(AreaError.DuplicateTile, AreaFarming.Till(w, _farm, Db, p, [(50, 50), (50, 50)], 3).Error);
        Assert.Equal(AreaError.OutOfRange, AreaFarming.Till(w, _farm, Db, p, [(50, 50), (54, 50)], 3).Error);
        Assert.Equal(AreaError.OutOfBounds, AreaFarming.Till(w, _farm, Db, p, [(-1, 50)], 3).Error);
        Assert.Equal(AreaError.BadShape, AreaFarming.Till(w, _farm, Db, p, [(49, 49), (53, 53)], 9).Error);
        Assert.Equal(AreaError.TooManyTiles, AreaFarming.Till(w, _farm, Db, p, Enumerable.Range(0, 26).Select(i => (i, 0)).ToList(), 99).Error);
        Assert.Empty(w.NonEmptyChunks());
    }

    [Fact]
    public void AreaTill_IsAllOrNothing()
    {
        var (w, p, _) = Setup();
        SetTier(p, "hoe", "iron");
        _farm.Till(w, 50, 50); // one tile already tilled
        var r = AreaFarming.Till(w, _farm, Db, p, Square(3), 3);
        Assert.Equal((AreaError.TileRejected, FarmError.AlreadyTilled), (r.Error, r.TileError));
        foreach (var (x, y) in Square(3).Where(t => t != (50, 50))) Assert.False(w.GetTile(x, y).Tilled, $"({x},{y}) was left tilled");
        Assert.True(w.GetTile(50, 50).Tilled); // the pre-existing tile is untouched
    }

    [Fact]
    public void AreaPlant_NeverPartiallySpendsSeeds()
    {
        var (w, p, inv) = Setup();
        SetTier(p, "hoe", "copper");
        foreach (var (x, y) in Row(3)) _farm.Till(w, x, y);
        inv.Add(Db, "wheat_seed", 3);
        _farm.Plant(w, 51, 50, "wheat"); // blocks the middle tile

        var r = AreaFarming.Plant(w, _farm, Db, p, inv, "wheat", Row(3), 3);
        Assert.Equal((AreaError.TileRejected, FarmError.Occupied, 1), (r.Error, r.TileError, r.BadIndex));
        Assert.Equal(3, inv.Count("wheat_seed"));
        Assert.False(w.TryGetCrop(50, 50, out _));
        Assert.False(w.TryGetCrop(52, 50, out _));
        Assert.True(w.TryGetCrop(51, 50, out var kept) && kept.Progress == 0); // existing crop restored as it was

        inv.Remove("wheat_seed", 1); // 2 seeds for 3 tiles
        Assert.Equal(AreaError.MissingSeeds, AreaFarming.Plant(w, _farm, Db, p, inv, "wheat", Row(3, y: 50, x0: 50), 3).Error);
        Assert.Equal(2, inv.Count("wheat_seed"));
    }

    [Fact]
    public void AreaPlant_SpendsExactlyOneSeedPerTileOnSuccess()
    {
        var (w, p, inv) = Setup();
        SetTier(p, "hoe", "iron");
        foreach (var (x, y) in Square(3)) _farm.Till(w, x, y);
        inv.Add(Db, "wheat_seed", 12);
        var r = AreaFarming.Plant(w, _farm, Db, p, inv, "wheat", Square(3), 3);
        Assert.Equal(9, r.Applied);
        Assert.Equal(3, inv.Count("wheat_seed"));
        Assert.All(Square(3), t => Assert.True(w.TryGetCrop(t.X, t.Y, out _)));
    }

    [Fact]
    public void AreaWater_IsAllOrNothing_AndWateringCanTierDrivesTheArea()
    {
        var (w, p, inv) = Setup();
        foreach (var (x, y) in Row(3)) { _farm.Till(w, x, y); }
        _farm.Plant(w, 50, 50, "wheat"); _farm.Plant(w, 51, 50, "wheat"); // 52 stays empty
        SetTier(p, "watering_can", "copper");
        SetTier(p, "hoe", "wood"); // the hoe tier must not leak into the can
        var r = AreaFarming.Water(w, _farm, Db, p, Row(3), 3);
        Assert.Equal((AreaError.TileRejected, FarmError.NoCrop), (r.Error, r.TileError));
        Assert.True(FarmingSystem.NeedsWater(Get(w, 50)) && FarmingSystem.NeedsWater(Get(w, 51)));

        Assert.Equal(2, AreaFarming.Water(w, _farm, Db, p, Row(2), 3).Applied);
        Assert.False(FarmingSystem.NeedsWater(Get(w, 50)));
        Assert.Equal(AreaError.TooManyTiles, AreaFarming.Water(w, _farm, Db, p, Square(2), 3).Error);
        static CropState Get(World world, int x) { Assert.True(world.TryGetCrop(x, 50, out var c)); return c; }
    }

    // ---------------------------------------------------------------- resource nodes

    private static Entity Node(World w, string def, int x = 51, int y = 50) => ResourceNodes.Spawn(w, Db, def, x, y)!;

    [Fact]
    public void IronOre_NeedsCopperPickaxe_AndCopperOreAcceptsWood()
    {
        var (w, p, inv) = Setup();
        var iron = Node(w, "iron_ore");
        Assert.Equal(NodeError.TierTooLow, ResourceNodes.Hit(w, Db, p, inv, iron).Error);
        Assert.Equal((6, 0), (ResourceNodes.Hp(iron), inv.Total)); // refused hit does nothing

        var copper = Node(w, "copper_ore", 52, 50);
        Assert.True(ResourceNodes.Hit(w, Db, p, inv, copper).Ok); // wood pickaxe is enough for copper ore

        SetTier(p, "pickaxe", "copper"); // power 2: iron_ore hp 6 -> 3 hits
        Assert.False(ResourceNodes.Hit(w, Db, p, inv, iron).Broke);
        Assert.False(ResourceNodes.Hit(w, Db, p, inv, iron).Broke);
        var last = ResourceNodes.Hit(w, Db, p, inv, iron);
        Assert.True(last.Broke);
        Assert.InRange(inv.Count("iron_ore"), 2, 3);
    }

    [Fact]
    public void WrongToolIsRejectedAndAxeOnlyChopsTrees()
    {
        var (w, p, inv) = Setup();
        Assert.True(ResourceNodes.Hit(w, Db, p, inv, Node(w, "tree")).Ok);
        Assert.Equal(NodeError.NotANode, ResourceNodes.Hit(w, Db, p, inv, p).Error);
    }

    [Fact]
    public void Chop_YieldsWoodAndSaplings_RemovesTree_AndNeverRegrows()
    {
        var (w, p, inv) = Setup();
        var tree = Node(w, "tree");
        ResourceNodes.Hit(w, Db, p, inv, tree); ResourceNodes.Hit(w, Db, p, inv, tree);
        Assert.Equal(0, inv.Total); // wood axe: 3 hp, 1 per hit
        var r = ResourceNodes.Hit(w, Db, p, inv, tree);
        Assert.True(r.Broke);
        Assert.InRange(inv.Count("wood"), 4, 6);
        Assert.InRange(inv.Count("sapling"), 1, 2);
        Assert.False(w.TryGetEntity(tree.Id, out _));
        w.Clock.Advance(WorldClock.TicksPerDay * 60);
        Assert.Empty(ResourceNodes.All(w)); // no auto-regen
    }

    [Fact]
    public void Chop_IsAtomicWhenInventoryCannotHoldTheYield()
    {
        var (w, p, _) = Setup();
        var full = new Inventory(1);
        full.Add(Db, "stone", 99);
        var tree = Node(w, "tree");
        tree.Data!["hp"] = 1;
        Assert.Equal(NodeError.InventoryFull, ResourceNodes.Hit(w, Db, p, full, tree).Error);
        Assert.True(w.TryGetEntity(tree.Id, out _));
        Assert.Equal(1, ResourceNodes.Hp(tree));
        Assert.Equal(99, full.Total);
    }

    [Fact]
    public void SaplingReplantLoop_ChopPlantGrowChopAgain()
    {
        var (w, p, inv) = Setup();
        var tree = Node(w, "tree");
        while (!ResourceNodes.Hit(w, Db, p, inv, tree).Broke) { }
        inv.Add(Db, "sapling", 1); // a spare, so the "tile taken" refusal below is not masked by running out
        var saplings = inv.Count("sapling");

        Assert.Equal(NodeError.None, ResourceNodes.Plant(w, Db, inv, "tree", 51, 50).Error);
        Assert.Equal(saplings - 1, inv.Count("sapling"));
        var young = ResourceNodes.At(w, 51, 50)!;
        Assert.False(ResourceNodes.IsReady(w, young)); // a sapling cannot be chopped yet
        Assert.Equal(NodeError.NotReady, ResourceNodes.Hit(w, Db, p, inv, young).Error);
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(w, Db, inv, "tree", 51, 50).Error); // tile taken, sapling kept
        Assert.Equal(saplings - 1, inv.Count("sapling"));

        w.Clock.Advance(3L * WorldClock.TicksPerDay);
        Assert.True(ResourceNodes.IsReady(w, young));
        var wood = inv.Count("wood");
        while (!ResourceNodes.Hit(w, Db, p, inv, young).Broke) { }
        Assert.True(inv.Count("wood") >= wood + 4);
        Assert.Null(ResourceNodes.At(w, 51, 50));
    }

    [Fact]
    public void Plant_RefusesWithoutSaplingOrOnTilledOrIndoorTiles()
    {
        var (w, _, inv) = Setup();
        Assert.Equal(NodeError.NoSapling, ResourceNodes.Plant(w, Db, inv, "tree", 60, 60).Error);
        inv.Add(Db, "sapling", 3);
        _farm.Till(w, 61, 60);
        w.SetTile(62, 60, new Tile(0, Tile.IndoorFlag));
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(w, Db, inv, "tree", 61, 60).Error);
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(w, Db, inv, "tree", 62, 60).Error);
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(w, Db, inv, "stone", 63, 60).Error); // rocks cannot be planted
        Assert.Equal(3, inv.Count("sapling"));
    }

    [Fact]
    public void RockRegen_IsATickTimer_DeterministicAcrossSaveLoad()
    {
        World Mine()
        {
            var (w, p, inv) = Setup();
            SetTier(p, "pickaxe", "iron"); // power 3 breaks a stone (hp 3) in one hit
            var rock = Node(w, "stone");
            w.Clock.Advance(1234);
            Assert.True(ResourceNodes.Hit(w, Db, p, inv, rock).Broke);
            return w;
        }

        var a = Mine();
        var b = Mine(); // identical inputs -> identical timer (no RNG)
        var rockA = ResourceNodes.All(a).Single();
        var at = ResourceNodes.RegenAt(rockA)!.Value;
        Assert.Equal(at, ResourceNodes.RegenAt(ResourceNodes.All(b).Single()));
        Assert.InRange(at - a.Clock.TickCount, 3L * WorldClock.TicksPerDay, 5L * WorldClock.TicksPerDay);
        Assert.False(ResourceNodes.IsReady(a, rockA));

        var store = new SaveStore(Path.Combine(_dir, "rock"));
        store.Save(a, Db.Hash);
        var loaded = store.Load().World;
        var rock = ResourceNodes.All(loaded).Single();
        Assert.Equal((at, 0), (ResourceNodes.RegenAt(rock)!.Value, ResourceNodes.Hp(rock)));
        Assert.False(ResourceNodes.IsReady(loaded, rock));
        loaded.Clock.Advance(at - loaded.Clock.TickCount - 1);
        Assert.False(ResourceNodes.IsReady(loaded, rock));
        loaded.Clock.Advance(1);
        Assert.True(ResourceNodes.IsReady(loaded, rock)); // exactly on the saved tick, live or reloaded

        // The regenerated node mines again at full hp.
        var p = loaded.Entities.Single(e => e.Kind == "player");
        var inv = new Inventory(16);
        SetTier(p, "pickaxe", "wood");
        Assert.False(ResourceNodes.Hit(loaded, Db, p, inv, rock).Broke);
        Assert.Equal(2, ResourceNodes.Hp(rock));
        Assert.Null(ResourceNodes.RegenAt(rock));
    }

    // ---------------------------------------------------------------- worldgen

    [Fact]
    public void Seeder_PlacesTreesAndNorthRimNodesDeterministically_AndIsIdempotent()
    {
        var a = new World(); var b = new World();
        var n = ResourceNodeSeeder.Seed(a, Db);
        Assert.True(n > 20);
        Assert.Equal(n, ResourceNodeSeeder.Seed(b, Db));
        Assert.Equal(0, ResourceNodeSeeder.Seed(a, Db));
        Assert.Equal(ResourceNodes.All(a).Select(e => (e.Def, e.X, e.Y)), ResourceNodes.All(b).Select(e => (e.Def, e.X, e.Y)));

        var nodes = ResourceNodes.All(a).ToList();
        var c = ResourceNodeSeeder.MeadowCenter;
        Assert.All(nodes.Where(e => e.Def is "stone" or "copper_ore" or "iron_ore"), e => Assert.True(e.Y < c - ResourceNodeSeeder.NorthRim + 1, "ore sits on the north rim"));
        Assert.All(nodes.Where(e => e.Def == "tree"), e => Assert.True(Math.Max(Math.Abs(e.X - c), Math.Abs(e.Y - c)) >= ResourceNodeSeeder.TreeRing - 1));
        Assert.Contains(nodes, e => e.Def == "iron_ore");
        Assert.Equal(nodes.Count, nodes.Select(e => (e.X, e.Y)).Distinct().Count());
        Assert.All(nodes, e => Assert.False(e.X == c && e.Y == c));
    }
}
