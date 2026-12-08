using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class FarmObjectNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new() { Seed = 2026UL };
        public readonly GameServer Server;
        public readonly GameClient Client;
        private readonly List<GameClient> _clients = [];

        public Rig(List<ItemStack>? startingItems = null, Action<World>? prep = null, int maxFarmObjects = 512, int maxStations = 64)
        {
            World.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            var engine = new LogisticsEngine(Db, farming);
            engine.Install(loop);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions
            {
                StartingItems = startingItems ?? [],
                StartingTreasury = 500,
                MaxFarmObjects = maxFarmObjects,
                MaxStations = maxStations,
            });
            Client = ConnectClient("client-secret-number-0219-player1", "P1");
        }

        public GameClient ConnectClient(string secret, string name)
        {
            var c = new GameClient(Net.CreateClient(), Db.Hash, secret, name);
            _clients.Add(c);
            for (var i = 0; i < 40 && c.State != ClientState.Connected; i++) Step();
            Step(3);
            return c;
        }

        public Entity Player(int slot = 0) =>
            World.Entities.Single(e => e.Kind == "player" && e.Data?["slot"]?.GetValue<int>() == slot);

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                foreach (var c in _clients) c.Poll();
            }
        }

        public CommandAck Do(Intent intent, GameClient? client = null)
        {
            client ??= Client;
            var seq = client.Send(intent);
            for (var i = 0; i < 40 && !client.Acks.ContainsKey(seq); i++) Step();
            return client.Acks[seq];
        }
    }

    [Fact]
    public void PlaceFarmObject_Rejections_And_SuccessfulReplicationToTwoClients()
    {
        var rig = new Rig(
            startingItems: [new("copper_bar", 2), new("wood", 2)],
            prep: w =>
            {
                w.SetTile(128, 130, new Tile(TerrainKinds.Grass, Tile.TilledFlag));
                w.SetCrop(128, 130, new CropState("wheat", 0, 0));
            },
            maxFarmObjects: 1);

        // Unknown def -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PlaceFarmObjectIntent { Def = "no_such_object", X = 129, Y = 128 }).Status);
        // Out of bounds -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PlaceFarmObjectIntent { Def = "fence", X = -1, Y = 0 }).Status);
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PlaceFarmObjectIntent { Def = "fence", X = WorldConstants.WorldSizeTiles, Y = 0 }).Status);

        // Too far -> Rejected
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "fence", X = 140, Y = 128 }).Status);

        // Plan locked at farming Lv1 -> Rejected (both fence Lv2 and sprinkler_basic Lv4)
        var locked = rig.Do(new PlaceFarmObjectIntent { Def = "sprinkler_basic", X = 129, Y = 128 });
        Assert.Equal(CommandStatus.Rejected, locked.Status);
        Assert.Contains("Farming", locked.Error);
        Assert.Equal(2, rig.Client.Inventory["copper_bar"]);

        // Grant farming Lv4 (450 XP) -> unlocks fence (Lv2) and sprinkler_basic (Lv4), still locks sprinkler_advanced (Lv8)
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Farming, 450);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "sprinkler_advanced", X = 129, Y = 128 }).Status);

        // Occupied tile (crop at 128, 130) -> Rejected
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "sprinkler_basic", X = 128, Y = 130 }).Status);
        Assert.Equal(2, rig.Client.Inventory["copper_bar"]);

        // Connect a second client before placement
        var client2 = rig.ConnectClient("client-secret-number-0219-player2", "P2");

        // Place sprinkler_basic at (129, 128) -> Ok, consumes 2 copper_bar, replicates to both clients
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "sprinkler_basic", X = 129, Y = 128 }).Status);
        rig.Step(4);
        Assert.False(rig.Client.Inventory.ContainsKey("copper_bar"));

        var snap1 = Assert.Single(rig.Client.FarmObjects);
        var snap2 = Assert.Single(client2.FarmObjects);
        Assert.Equal(("sprinkler_basic", 129, 128), (snap1.Def, snap1.X, snap1.Y));
        Assert.Equal((snap1.Id, snap1.Def, snap1.X, snap1.Y), (snap2.Id, snap2.Def, snap2.X, snap2.Y));

        // Max farm objects limit (maxFarmObjects: 1) -> Rejected even with materials and unlock
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "fence", X = 127, Y = 128 }).Status);
        Assert.Equal(2, rig.Client.Inventory["wood"]);

        // Remove sprinkler_basic -> refunds 2 copper_bar, clears FarmObjects on both clients, frees slot under limit
        Assert.Equal(CommandStatus.Ok, rig.Do(new RemoveFarmObjectIntent { Id = snap1.Id }).Status);
        rig.Step(4);
        Assert.Empty(rig.Client.FarmObjects);
        Assert.Empty(client2.FarmObjects);
        Assert.Equal(2, rig.Client.Inventory["copper_bar"]);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "fence", X = 127, Y = 128 }).Status);
        rig.Step(4);
        Assert.Equal("fence", Assert.Single(rig.Client.FarmObjects).Def);

        // Missing materials -> Rejected without consuming partial materials
        var rig2 = new Rig(startingItems: [new("copper_bar", 1)]);
        PlayerMasteries.AddXp(Db, rig2.Player(), MasteryIds.Farming, 450);
        Assert.Equal(CommandStatus.Rejected, rig2.Do(new PlaceFarmObjectIntent { Def = "sprinkler_basic", X = 129, Y = 128 }).Status);
        Assert.Equal(1, rig2.Client.Inventory["copper_bar"]);
    }

    [Fact]
    public void Beehive_PlaceViaFarmObject_StationBypassRejected_TeammateRemoves_AndNotEmptyRejected()
    {
        var rig = new Rig(startingItems: [new("wood", 10), new("clover_herb", 3)]);
        var client2 = rig.ConnectClient("client-secret-number-0219-player2", "P2");

        // Free workstation bypass must be rejected
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "beehive", X = 129, Y = 128 }).Status);
        Assert.Empty(rig.Client.Stations);

        // Farming Lv6 (1000 XP) unlocks beehive
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Farming, 1000);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "beehive", X = 129, Y = 128 }).Status);
        rig.Step(4);

        Assert.False(rig.Client.Inventory.ContainsKey("wood"));
        Assert.False(rig.Client.Inventory.ContainsKey("clover_herb"));
        Assert.Empty(rig.Client.FarmObjects); // hives replicate via Stations
        var hive = Assert.Single(rig.Client.Stations);
        Assert.Equal(("beehive", 129, 128), (hive.Def, hive.X, hive.Y));

        // Non-empty beehive cannot be removed
        Assert.True(rig.World.TryGetEntity(new EntityId(hive.Id), out var hiveEntity));
        var st = Workstations.GetState(hiveEntity);
        st.Output.Add(Db, "honey", 1);
        Workstations.SetState(hiveEntity, st);

        Assert.Equal(CommandStatus.Rejected, rig.Do(new RemoveFarmObjectIntent { Id = hive.Id }, client2).Status);
        Assert.True(rig.World.TryGetEntity(new EntityId(hive.Id), out _));

        // Collect/clear output, then second client (still Farming Lv1!) removes it and gets refunded
        st.Output.Stacks.Clear();
        Workstations.SetState(hiveEntity, st);

        var beforeWood = client2.Inventory["wood"];
        var beforeClover = client2.Inventory["clover_herb"];
        Assert.Equal(0, PlayerMasteries.GetXp(rig.Player(1), MasteryIds.Farming));
        Assert.Equal(CommandStatus.Ok, rig.Do(new RemoveFarmObjectIntent { Id = hive.Id }, client2).Status);
        rig.Step(4);

        Assert.False(rig.World.TryGetEntity(new EntityId(hive.Id), out _));
        Assert.Empty(rig.Client.Stations);
        Assert.Equal(beforeWood + 10, client2.Inventory["wood"]);
        Assert.Equal(beforeClover + 3, client2.Inventory["clover_herb"]);

        // Removing missing id -> Rejected
        Assert.Equal(CommandStatus.Rejected, rig.Do(new RemoveFarmObjectIntent { Id = 999_999 }).Status);
    }

    [Fact]
    public void AdvancedCrops_GatedAtLv1_UnlockedAtLv4AndLv6_BothSingleAndArea()
    {
        // Summer (day 29) for star_corn
        var summerRig = new Rig(
            startingItems: [new("star_corn_seed", 4)],
            prep: w =>
            {
                w.Clock.Restore(29, WorldClock.DayBandStartTick, 0);
                w.SetTile(128, 129, new Tile(TerrainKinds.Grass, Tile.TilledFlag));
                w.SetTile(129, 129, new Tile(TerrainKinds.Grass, Tile.TilledFlag));
            });

        Assert.Equal(CommandStatus.Rejected, summerRig.Do(new PlantIntent { X = 128, Y = 129, CropId = "star_corn" }).Status);
        Assert.Equal(CommandStatus.Rejected, summerRig.Do(new AreaPlantIntent { Xs = [129], Ys = [129], CropId = "star_corn" }).Status);
        Assert.Equal(4, summerRig.Client.Inventory["star_corn_seed"]);

        // Lv4 (450 XP) unlocks star_corn
        PlayerMasteries.AddXp(Db, summerRig.Player(), MasteryIds.Farming, 450);
        Assert.Equal(CommandStatus.Ok, summerRig.Do(new PlantIntent { X = 128, Y = 129, CropId = "star_corn" }).Status);
        Assert.Equal(CommandStatus.Ok, summerRig.Do(new AreaPlantIntent { Xs = [129], Ys = [129], CropId = "star_corn" }).Status);
        summerRig.Step(3);
        Assert.Equal(2, summerRig.Client.Inventory["star_corn_seed"]);

        // Autumn (day 57) for snow_leek
        var autumnRig = new Rig(
            startingItems: [new("snow_leek_seed", 4)],
            prep: w =>
            {
                w.Clock.Restore(57, WorldClock.DayBandStartTick, 0);
                w.SetTile(128, 129, new Tile(TerrainKinds.Grass, Tile.TilledFlag));
                w.SetTile(129, 129, new Tile(TerrainKinds.Grass, Tile.TilledFlag));
            });

        Assert.Equal(CommandStatus.Rejected, autumnRig.Do(new PlantIntent { X = 128, Y = 129, CropId = "snow_leek" }).Status);
        Assert.Equal(CommandStatus.Rejected, autumnRig.Do(new AreaPlantIntent { Xs = [129], Ys = [129], CropId = "snow_leek" }).Status);
        Assert.Equal(4, autumnRig.Client.Inventory["snow_leek_seed"]);

        // Still locked at Lv4 (450 XP), unlocked at Lv6 (1000 XP)
        PlayerMasteries.AddXp(Db, autumnRig.Player(), MasteryIds.Farming, 450);
        Assert.Equal(CommandStatus.Rejected, autumnRig.Do(new PlantIntent { X = 128, Y = 129, CropId = "snow_leek" }).Status);

        PlayerMasteries.AddXp(Db, autumnRig.Player(), MasteryIds.Farming, 550);
        Assert.Equal(CommandStatus.Ok, autumnRig.Do(new PlantIntent { X = 128, Y = 129, CropId = "snow_leek" }).Status);
        Assert.Equal(CommandStatus.Ok, autumnRig.Do(new AreaPlantIntent { Xs = [129], Ys = [129], CropId = "snow_leek" }).Status);
        autumnRig.Step(3);
        Assert.Equal(2, autumnRig.Client.Inventory["snow_leek_seed"]);
    }

    [Fact]
    public void FarmObjectTileProtection_BlocksAllOtherPlacementsAndFarming()
    {
        var w = new World();
        var farming = new FarmingSystem(Db);
        var inv = new Inventory();
        inv.Add(Db, "wood", 10);
        inv.Add(Db, "wheat_seed", 5);
        inv.Add(Db, "sapling", 5);

        // Pre-till (20, 20) to verify Plant refuses a tile occupied by a farm_object placed later
        Assert.True(farming.Till(w, 20, 20).Ok);
        Assert.True(FarmObjects.Place(w, Db, inv, "fence", 20, 20).Ok);
        Assert.True(FarmObjects.Place(w, Db, inv, "fence", 25, 25).Ok);

        Assert.Equal(FarmError.Occupied, farming.Till(w, 25, 25).Error);
        Assert.Equal(FarmError.Occupied, farming.Plant(w, 20, 20, "wheat").Error);
        Assert.Null(Workstations.Place(w, Db, "mill", 24, 24)); // 2x2 covering (25, 25)
        Assert.Null(Stockpiles.Create(w, Db, 24, 24, 2, 2));     // 2x2 covering (25, 25)
        Assert.Null(Habitats.Place(w, Db, "loam_patch", 25, 25)); // 1x1 at (25, 25)
        Assert.Equal(ConstructionStatus.Blocked, Farm.Sim.Construction.Construction.Place(w, Db, "farmhouse_repair", 24, 24).Status);
        Assert.Equal(NodeError.CannotPlant, ResourceNodes.Plant(w, Db, inv, "tree", 25, 25).Error);
        Assert.Equal(5, inv.Count("sapling"));
    }

    [Fact]
    public void HandsOnCooking_HoneyCake_GrantsCookingXp_AndProducesCulinaryQuality()
    {
        Entity hearth = null!;
        var rig = new Rig(
            startingItems: [new("flour", 10), new("honey", 10)],
            prep: w => hearth = Workstations.Place(w, Db, "hearth", 129, 128)!);

        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Cooking, 3200);
        var startXp = PlayerMasteries.GetXp(rig.Player(), MasteryIds.Cooking);
        var cooked = 0;

        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth.Id.Value, Item = "flour", N = 1 }).Status);
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth.Id.Value, Item = "honey", N = 1 }).Status);
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationStartIntent { StationId = hearth.Id.Value, Recipe = "cake_from_flour_honey" }).Status);
            rig.Step(175);
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationCollectIntent { StationId = hearth.Id.Value }).Status);
            cooked++;
        }
        rig.Step(3);

        var expectedGain = cooked * Db.Masteries[MasteryIds.Cooking].XpActions["cook"];
        Assert.Equal(startXp + expectedGain, rig.Client.MasteryXp[MasteryIds.Cooking]);
        Assert.Equal(cooked, rig.Client.Inventory["honey_cake"]);
        var nonNormal = rig.Client.QualityInventory.GetValueOrDefault(("honey_cake", CookingQualities.FineTag))
                      + rig.Client.QualityInventory.GetValueOrDefault(("honey_cake", CookingQualities.MasterworkTag));
        Assert.True(nonNormal > 0, "Expected at least one fine or masterwork honey_cake over 6 cooks at cooking level 10.");
    }

    [Fact]
    public void CookingMasteryUnlocks_GateStationStartAndBills()
    {
        Entity hearth1 = null!;
        Entity hearth2 = null!;
        var rig = new Rig(
            startingItems: [new("flour", 2), new("honey", 2), new("sunberry_jam", 2), new("beeswax", 2)],
            prep: w =>
            {
                hearth1 = Workstations.Place(w, Db, "hearth", 129, 128)!;
                hearth2 = Workstations.Place(w, Db, "hearth", 126, 128)!;
            });

        // Load inputs into both hearths (loading is never mastery-gated)
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth1.Id.Value, Item = "flour", N = 1 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth1.Id.Value, Item = "honey", N = 1 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth2.Id.Value, Item = "sunberry_jam", N = 1 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth2.Id.Value, Item = "beeswax", N = 1 }).Status);

        // Lv 1: cake_from_flour_honey is locked; loaded inputs stay in the hearth
        Assert.Equal(CommandStatus.Rejected, rig.Do(new StationStartIntent { StationId = hearth1.Id.Value, Recipe = "cake_from_flour_honey" }).Status);
        var st1 = Workstations.GetState(hearth1);
        Assert.Equal(1, st1.Input.Count("flour"));
        Assert.Equal(1, st1.Input.Count("honey"));
        Assert.Null(st1.Run);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new AddBillIntent { StationId = hearth1.Id.Value, Recipe = "cake_from_flour_honey", Mode = BillModes.DoN, Target = 1 }).Status);

        // Lv 2 (100 XP): cake_from_flour_honey is unlocked; seal_jam_with_wax is still locked
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Cooking, 100);
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationStartIntent { StationId = hearth1.Id.Value, Recipe = "cake_from_flour_honey" }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new AddBillIntent { StationId = hearth1.Id.Value, Recipe = "cake_from_flour_honey", Mode = BillModes.DoN, Target = 1 }).Status);

        Assert.Equal(CommandStatus.Rejected, rig.Do(new StationStartIntent { StationId = hearth2.Id.Value, Recipe = "seal_jam_with_wax" }).Status);
        var st2 = Workstations.GetState(hearth2);
        Assert.Equal(1, st2.Input.Count("sunberry_jam"));
        Assert.Equal(1, st2.Input.Count("beeswax"));
        Assert.Null(st2.Run);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new AddBillIntent { StationId = hearth2.Id.Value, Recipe = "seal_jam_with_wax", Mode = BillModes.DoN, Target = 1 }).Status);

        // Lv 4 (450 XP total): seal_jam_with_wax is unlocked
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Cooking, 350);
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationStartIntent { StationId = hearth2.Id.Value, Recipe = "seal_jam_with_wax" }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new AddBillIntent { StationId = hearth2.Id.Value, Recipe = "seal_jam_with_wax", Mode = BillModes.DoN, Target = 1 }).Status);
    }

    [Fact]
    public void Beehive_DoesNotConsumeMaxStationsCap()
    {
        var rig = new Rig(
            startingItems: [new("wood", 10), new("clover_herb", 3)],
            maxStations: 1);

        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Farming, 1000);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "beehive", X = 128, Y = 129 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceStationIntent { Def = "mill", X = 129, Y = 128 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "press", X = 126, Y = 128 }).Status);
    }
}
