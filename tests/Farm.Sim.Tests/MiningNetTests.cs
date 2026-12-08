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

/// <summary>M3a-8c over the wire: mining mastery locks, bombs, rails, minecart riding/disconnect, steel upgrade, rail tile protection.</summary>
public sealed class MiningNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new();
        public readonly LogisticsEngine Engine;
        public readonly GameServer Server;
        public readonly GameClient Client;
        public readonly GameClient? Client2;

        public Rig(Action<World>? prep = null, IReadOnlyList<ItemStack>? startItems = null, bool twoClients = false, long treasury = 2000)
        {
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Engine = new LogisticsEngine(Db, farming);
            Engine.Install(loop);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions
            {
                StartingTreasury = treasury,
                StartingItems = startItems ?? [],
                SpawnX = 50,
                SpawnY = 50,
            }, Engine);
            Client = new GameClient(Net.CreateClient(), Db.Hash, "mining-secret-0001-abcdef", "P1");
            if (twoClients)
                Client2 = new GameClient(Net.CreateClient(), Db.Hash, "mining-secret-0002-abcdef", "P2");
            for (var i = 0; i < 60 && (Client.State != ClientState.Connected || (Client2 is not null && Client2.State != ClientState.Connected)); i++)
                Step();
            Step(4);
        }

        public Entity Player1 => World.Entities.First(e => e.Kind == "player");

        public void SetMiningLevel(int level)
        {
            var xp = Db.Masteries[MasteryIds.Mining].XpThresholds[level - 1];
            PlayerMasteries.AddXp(Db, Player1, MasteryIds.Mining, xp);
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                Client.Poll();
                Client2?.Poll();
            }
        }

        public CommandAck Do(Intent intent, GameClient? c = null)
        {
            var cli = c ?? Client;
            var seq = cli.Send(intent);
            for (var i = 0; i < 40 && !cli.Acks.ContainsKey(seq); i++) Step();
            return cli.Acks[seq];
        }
    }

    private static void MakeCave(World w, int x0 = 40, int y0 = 40, int x1 = 65, int y1 = 60)
    {
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                w.SetTile(x, y, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
    }

    [Fact]
    public void MasteryLocks_GateAllMiningPlans_AndSlowDrillCannotBePlacedAsFreeStation()
    {
        var rig = new Rig(
            prep: w =>
            {
                w.Tech.Add(PlayerTools.SmithyTech);
                MakeCave(w, 48, 48, 55, 52);
                w.SetTile(46, 50, new Tile(TerrainKinds.Grass, 0));
                w.SetTile(47, 50, new Tile(TerrainKinds.Grass, 0));
                w.SetTile(46, 51, new Tile(TerrainKinds.Grass, 0));
                w.SetTile(47, 51, new Tile(TerrainKinds.Grass, 0));
                ResourceNodes.Spawn(w, Db, "copper_ore", 51, 50);
                w.SetTile(50, 51, new Tile(TerrainKinds.Wall, Tile.CaveFlag));
            },
            startItems:
            [
                new ItemStack("mining_bomb", 2),
                new ItemStack("steel_bar", 4),
                new ItemStack("copper_bar", 4),
                new ItemStack("stone", 10),
                new ItemStack("wood", 10),
                new ItemStack("plank", 20),
                new ItemStack("iron_bar", 4),
            ]);

        // Level 1: all mining plans locked.
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "advanced_furnace", X = 46, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceSiteIntent { Def = "anvil", X = 47, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new UseBombIntent { X = 50, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "slow_drill", X = 51, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "rail", X = 50, Y = 50 }).Status);

        // PlaceStationIntent always rejects slow_drill (even at level 8).
        rig.SetMiningLevel(8);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "slow_drill", X = 51, Y = 50 }).Status);

        // Level 8: all plans unlocked.
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "slow_drill", X = 51, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "rail", X = 50, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "rail_stop", X = 50, Y = 50 }).Status);
    }

    [Fact]
    public void BombAndWalls_ReplicateToBothClients_AndGrantMiningXp()
    {
        var rig = new Rig(
            prep: w =>
            {
                MakeCave(w);
                ResourceNodes.Spawn(w, Db, "copper_ore", 49, 50);
                w.SetTile(51, 50, new Tile(TerrainKinds.Wall, Tile.CaveFlag));
            },
            startItems: [new ItemStack("mining_bomb", 1)],
            twoClients: true);

        // Locked at level 1.
        Assert.Equal(CommandStatus.Rejected, rig.Do(new UseBombIntent { X = 50, Y = 50 }).Status);
        Assert.Equal(1, rig.Client.Inventory["mining_bomb"]);

        // Unlocked at level 4 -> breaks vein and wall, replicates to both clients.
        rig.SetMiningLevel(4);
        var xpBefore = PlayerMasteries.GetXp(rig.Player1, MasteryIds.Mining);
        Assert.Equal(CommandStatus.Ok, rig.Do(new UseBombIntent { X = 50, Y = 50 }).Status);
        rig.Step(4);

        Assert.False(rig.Client.Inventory.ContainsKey("mining_bomb"));
        Assert.True(rig.Client.Inventory.GetValueOrDefault("copper_ore") > 0);
        Assert.True(PlayerMasteries.GetXp(rig.Player1, MasteryIds.Mining) > xpBefore);

        // Wall at (51, 50) became Rock on both clients!
        var cc = ChunkCoord.FromTile(51, 50);
        var idx = (50 % WorldConstants.ChunkSize) * WorldConstants.ChunkSize + (51 % WorldConstants.ChunkSize);
        Assert.Equal(TerrainKinds.Rock, rig.Client.Chunks[cc].Cells[idx].Kind);
        Assert.Equal(TerrainKinds.Rock, rig.Client2!.Chunks[cc].Cells[idx].Kind);
    }

    [Fact]
    public void MinecartRide_MovesPlayerToOtherStop_AndDisconnectDismounts()
    {
        var rig = new Rig(
            prep: w => MakeCave(w, 45, 45, 65, 55),
            startItems:
            [
                new ItemStack("stone", 10),
                new ItemStack("wood", 10),
                new ItemStack("plank", 16),
                new ItemStack("iron_bar", 4),
            ]);

        rig.SetMiningLevel(8);
        // Lay a 5-tile rail line from (50,50) to (54,50).
        for (var x = 50; x <= 53; x++)
            Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "rail", X = x, Y = 50 }).Status);

        // Place stops at (50,50) and (53,50).
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "rail_stop", X = 50, Y = 50 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "rail_stop", X = 53, Y = 50 }).Status);
        rig.Step(3);
        Assert.Equal(4, rig.Client.Rails.Count);
        Assert.Equal(2, rig.Client.RailStops.Count);

        var stopA = rig.Client.RailStops.Single(s => s.X == 50);
        var stopB = rig.Client.RailStops.Single(s => s.X == 53);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceMinecartIntent { LoadStopId = stopA.Id, UnloadStopId = stopB.Id }).Status);
        rig.Step(3);
        var cart = Assert.Single(rig.Client.Minecarts);

        // Board the cart; MoveInput while riding is ignored (but seq acked).
        Assert.Equal(CommandStatus.Ok, rig.Do(new BoardCartIntent { CartId = cart.Id }).Status);
        rig.Step(2);
        Assert.True(rig.Client.IsRidingCart);
        var moveSeq = rig.Client.SendMove(-1, 0);
        rig.Step(10);

        Assert.True(rig.Client.LastProcessedMoveSeq >= moveSeq);
        Assert.False(rig.Client.IsRidingCart);
        Assert.Equal(53, rig.Client.TileX);
        Assert.Equal(50, rig.Client.TileY);

        // Call cart back from B to A? No, we are at B; board back to A and disconnect mid-trip.
        Assert.Equal(CommandStatus.Ok, rig.Do(new BoardCartIntent { CartId = cart.Id }).Status);
        rig.Step(2);
        Assert.True(rig.Client.IsRidingCart);
        rig.Client.Dispose();
        rig.Step(2);
        var cartEntity = Rails.AllCarts(rig.World).Single();
        Assert.Equal(EntityId.None, Rails.GetCart(cartEntity).Rider);
    }

    [Fact]
    public void UpgradeToSteel_OverTheWire_RequiresAnvilTech()
    {
        var rig = new Rig(
            prep: w => w.Tech.Add(PlayerTools.SmithyTech),
            startItems:
            [
                new ItemStack("copper_bar", 5),
                new ItemStack("iron_bar", 5),
                new ItemStack("steel_bar", 5),
            ]);

        Assert.Equal(CommandStatus.Ok, rig.Do(new UpgradeToolIntent { Tool = "pickaxe" }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new UpgradeToolIntent { Tool = "pickaxe" }).Status);
        // Without anvil_installed -> rejected.
        var rej = rig.Do(new UpgradeToolIntent { Tool = "pickaxe" });
        Assert.Equal(CommandStatus.Rejected, rej.Status);
        Assert.Equal("AnvilNotBuilt", rej.Error);

        // With anvil_installed -> ok!
        rig.World.Tech.Add("anvil_installed");
        Assert.Equal(CommandStatus.Ok, rig.Do(new UpgradeToolIntent { Tool = "pickaxe" }).Status);
        rig.Step(3);
        Assert.Equal("steel", rig.Client.ToolTiers["pickaxe"]);
    }

    [Fact]
    public void RailTile_BlocksOtherPlacements()
    {
        var rig = new Rig(
            prep: w => MakeCave(w, 48, 48, 54, 54),
            startItems: [new ItemStack("stone", 2), new ItemStack("wood", 2)]);

        rig.SetMiningLevel(8);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "rail", X = 50, Y = 50 }).Status);

        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStockpileIntent { X = 50, Y = 50, W = 1, H = 1 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = 50, Y = 50 }).Status);
        Assert.Null(Workstations.Place(rig.World, Db, "slow_drill", 50, 50));
        Assert.Equal(ConstructionStatus.Blocked, Construction.Construction.Place(rig.World, Db, "anvil", 50, 50, ignoreUnlock: true).Status);
    }

    [Fact]
    public void BombWithTwoVeins_RollsDoubleOrePerVeinIndependently()
    {
        var rig = new Rig(
            prep: w =>
            {
                MakeCave(w);
                ResourceNodes.Spawn(w, Db, "copper_ore", 49, 50);
                ResourceNodes.Spawn(w, Db, "copper_ore", 51, 50);
            },
            startItems: [new ItemStack("mining_bomb", 1)]);

        // Level 10 mining -> DoubleOreChance = 0.30.
        rig.SetMiningLevel(10);
        var chance = PlayerMasteries.ComputeBonuses(Db, rig.Player1).DoubleOreChance;
        Assert.True(chance > 0);

        // Find a starting roll counter where vein 1 doubles and vein 2 does NOT (proving independent per-vein rolls).
        ulong startCounter = 0;
        for (ulong c = 0; c < 1000; c++)
        {
            var r0 = PlayerMasteries.DeterministicUnit(rig.World.Seed, rig.Player1.Id.Value, MasteryRollSalts.DoubleOre, c) < chance;
            var r1 = PlayerMasteries.DeterministicUnit(rig.World.Seed, rig.Player1.Id.Value, MasteryRollSalts.DoubleOre, c + 1) < chance;
            if (r0 != r1) { startCounter = c; break; }
        }
        rig.Player1.Data ??= new System.Text.Json.Nodes.JsonObject();
        rig.Player1.Data[PlayerMasteries.RollCounterKey] = startCounter;

        // Compute expected base yields at the tick the command will execute (current tick + 1).
        var expectedDouble0 = PlayerMasteries.DeterministicUnit(rig.World.Seed, rig.Player1.Id.Value, MasteryRollSalts.DoubleOre, startCounter) < chance;
        var expectedDouble1 = PlayerMasteries.DeterministicUnit(rig.World.Seed, rig.Player1.Id.Value, MasteryRollSalts.DoubleOre, startCounter + 1) < chance;
        Assert.NotEqual(expectedDouble0, expectedDouble1);

        var v0 = ResourceNodes.At(rig.World, 49, 50)!;
        var v1 = ResourceNodes.At(rig.World, 51, 50)!;

        // Send bomb intent and capture exact tick it runs on.
        var ack = rig.Do(new UseBombIntent { X = 50, Y = 50 });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        rig.Step(2);

        // Roll counter must have advanced by exactly 2 (one per broken vein).
        Assert.Equal(startCounter + 2, PlayerMasteries.GetRollCounter(rig.Player1));

        // Base yields are deterministic at the break tick (v0 & v1 regen_at_tick was set on that tick;
        // verify total ore is strictly between base sum and 2x base sum because exactly one vein doubled).
        var totalOre = rig.Client.Inventory.GetValueOrDefault("copper_ore");
        // Each copper_ore vein yields 2..3 ore: 2 base veins = 4..6, with exactly 1 doubled = 6..9 (never all-or-nothing 8..12 when 1 fails).
        Assert.InRange(totalOre, 6, 9);
    }
}
