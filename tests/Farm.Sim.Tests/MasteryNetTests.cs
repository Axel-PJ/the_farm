using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class MasteryNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new() { Seed = 2026UL };
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig(List<ItemStack>? startingItems = null, Action<World>? prep = null)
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
            });
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-number-0154-mastery", "P1");
            for (var i = 0; i < 40 && Client.State != ClientState.Connected; i++) Step();
            Step(3);
        }

        public Entity Player => World.Entities.Single(e => e.Kind == "player");

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++) { Server.Tick1(); Net.Advance(); Client.Poll(); }
        }

        public CommandAck Do(Intent intent)
        {
            var seq = Client.Send(intent);
            for (var i = 0; i < 40 && !Client.Acks.ContainsKey(seq); i++) Step();
            return Client.Acks[seq];
        }
    }

    [Fact]
    public void FailedServerCommand_GrantsZeroXp_WhileSuccessfulFarmingGrantsAndSyncsXp()
    {
        var rig = new Rig(startingItems: [new("wheat_seed", 5)]);

        // Out-of-range till is rejected and grants 0 XP
        var bad = rig.Do(new TillIntent { X = 10, Y = 10 });
        Assert.Equal(CommandStatus.Rejected, bad.Status);
        Assert.Equal(0, rig.Client.MasteryXp.GetValueOrDefault(MasteryIds.Farming));

        // Valid till + plant + water near spawn (128, 128)
        Assert.Equal(CommandStatus.Ok, rig.Do(new TillIntent { X = 128, Y = 129 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlantIntent { X = 128, Y = 129, CropId = "wheat" }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new WaterIntent { X = 128, Y = 129 }).Status);
        rig.Step(3);

        var expectedXp = Db.Masteries[MasteryIds.Farming].XpActions["till"]
                       + Db.Masteries[MasteryIds.Farming].XpActions["plant"]
                       + Db.Masteries[MasteryIds.Farming].XpActions["water"];
        Assert.Equal(expectedXp, rig.Client.MasteryXp[MasteryIds.Farming]);
    }

    [Fact]
    public void ExplorationMastery_GrantsXpOnRealMovement_AndIncreasesWalkSpeed()
    {
        var slowRig = new Rig();
        var startX = slowRig.Client.X;
        for (var i = 0; i < 50; i++)
        {
            slowRig.Client.SendMove(1, 0);
            slowRig.Step();
        }
        slowRig.Step(5);
        var slowDist = slowRig.Client.X - startX;
        Assert.True(slowRig.Client.MasteryXp[MasteryIds.Exploration] > 0, "Walking 10+ tiles should grant exploration XP.");

        // Level 10 exploration player walks faster (+20%) over the same 50 ticks
        var fastRig = new Rig();
        PlayerMasteries.AddXp(Db, fastRig.Player, MasteryIds.Exploration, 3200);
        var fastStartX = fastRig.Client.X;
        for (var i = 0; i < 50; i++)
        {
            fastRig.Client.SendMove(1, 0);
            fastRig.Step();
        }
        fastRig.Step(5);
        var fastDist = fastRig.Client.X - fastStartX;
        Assert.True(fastDist > slowDist, $"Expected level 10 walk distance ({fastDist}) > level 1 ({slowDist}).");
    }

    [Fact]
    public void LoggingAndMining_GrantXpOnSuccessfulNodeHits()
    {
        Entity tree = null!, rock = null!;
        var rig = new Rig(prep: w =>
        {
            tree = ResourceNodes.Spawn(w, Db, "tree", 129, 128)!;
            rock = ResourceNodes.Spawn(w, Db, "stone", 127, 128)!;
        });

        Assert.Equal(CommandStatus.Ok, rig.Do(new GatherNodeIntent { NodeId = tree.Id.Value }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new GatherNodeIntent { NodeId = rock.Id.Value }).Status);
        rig.Step(3);

        Assert.True(rig.Client.MasteryXp[MasteryIds.Logging] > 0);
        Assert.True(rig.Client.MasteryXp[MasteryIds.Mining] > 0);
    }

    [Fact]
    public void HandsOnCooking_GrantsCookingXp_AndProducesReplicatedCulinaryQuality()
    {
        Entity hearth = null!;
        var rig = new Rig(
            startingItems: [new("flour", 10), new("sunberry_jam", 10)],
            prep: w => hearth = Workstations.Place(w, Db, "hearth", 129, 128)!);

        // Give player level 10 cooking (50% fine, 35% masterwork) so quality triggers reliably across several dishes
        PlayerMasteries.AddXp(Db, rig.Player, MasteryIds.Cooking, 3200);

        var startXp = PlayerMasteries.GetXp(rig.Player, MasteryIds.Cooking);
        var cooked = 0;
        for (var dish = 0; dish < 6; dish++)
        {
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth.Id.Value, Item = "flour", N = 1 }).Status);
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = hearth.Id.Value, Item = "sunberry_jam", N = 1 }).Status);
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationStartIntent { StationId = hearth.Id.Value, Recipe = "tart_from_flour_jam" }).Status);
            // WorkUnits = 80 at 0.5 wu/tick -> 160 ticks
            rig.Step(175);
            Assert.Equal(CommandStatus.Ok, rig.Do(new StationCollectIntent { StationId = hearth.Id.Value }).Status);
            cooked++;
        }
        rig.Step(3);

        var expectedGain = cooked * Db.Masteries[MasteryIds.Cooking].XpActions["cook"];
        Assert.Equal(startXp + expectedGain, rig.Client.MasteryXp[MasteryIds.Cooking]);
        Assert.Equal(cooked, rig.Client.Inventory["sunberry_tart"]);
        var nonNormal = rig.Client.QualityInventory.GetValueOrDefault(("sunberry_tart", CookingQualities.FineTag))
                      + rig.Client.QualityInventory.GetValueOrDefault(("sunberry_tart", CookingQualities.MasterworkTag));
        Assert.True(nonNormal > 0, "Expected at least one fine or masterwork dish over 6 cooks at level 10.");
    }

    [Fact]
    public void StockpileTransfer_DepositAndWithdraw_PreservesMasterworkQuality()
    {
        Entity stockpile = null!;
        var rig = new Rig(
            startingItems: [new("sunberry_tart", 1, CookingQualities.MasterworkTag)],
            prep: w => stockpile = Stockpiles.Create(w, Db, 129, 128, 2, 2)!);

        Assert.Equal(1, rig.Client.QualityInventory.GetValueOrDefault(("sunberry_tart", CookingQualities.MasterworkTag)));

        // Deposit into stockpile
        var dep = rig.Do(new StockpileTransferIntent { StockpileId = stockpile.Id.Value, Item = "sunberry_tart", N = 1, Deposit = true });
        Assert.Equal(CommandStatus.Ok, dep.Status);
        rig.Step(2);
        Assert.Equal(0, rig.Client.Inventory.GetValueOrDefault("sunberry_tart"));
        Assert.Equal(1, Stockpiles.GetState(stockpile).Items.Count("sunberry_tart", CookingQualities.MasterworkTag));

        // Withdraw back to player inventory
        var wit = rig.Do(new StockpileTransferIntent { StockpileId = stockpile.Id.Value, Item = "sunberry_tart", N = 1, Deposit = false });
        Assert.Equal(CommandStatus.Ok, wit.Status);
        rig.Step(2);
        Assert.Equal(1, rig.Client.Inventory["sunberry_tart"]);
        Assert.Equal(1, rig.Client.QualityInventory.GetValueOrDefault(("sunberry_tart", CookingQualities.MasterworkTag)));
    }

    [Fact]
    public void ReWateringWetCrop_SucceedsWithZeroXp_SingleAndArea()
    {
        var rig = new Rig(startingItems: [new("wheat_seed", 4), new("copper_bar", 5)]);
        // Enable Smithy + upgrade watering_can to copper so AreaWaterIntent works on 2 tiles.
        rig.World.Tech.Add(PlayerTools.SmithyTech);
        Assert.Equal(CommandStatus.Ok, rig.Do(new UpgradeToolIntent { Tool = "watering_can" }).Status);

        // Plant two dry crops at (128, 129) and (129, 129)
        Assert.Equal(CommandStatus.Ok, rig.Do(new TillIntent { X = 128, Y = 129 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlantIntent { X = 128, Y = 129, CropId = "wheat" }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new TillIntent { X = 129, Y = 129 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlantIntent { X = 129, Y = 129, CropId = "wheat" }).Status);
        rig.Step(2);

        var waterXp = Db.Masteries[MasteryIds.Farming].XpActions["water"];
        var xpBefore = rig.Client.MasteryXp[MasteryIds.Farming];

        // First water on dry (128, 129) grants water XP once
        Assert.Equal(CommandStatus.Ok, rig.Do(new WaterIntent { X = 128, Y = 129 }).Status);
        rig.Step(2);
        Assert.Equal(xpBefore + waterXp, rig.Client.MasteryXp[MasteryIds.Farming]);

        // Second water on already-wet (128, 129) still succeeds, with 0 extra XP
        Assert.Equal(CommandStatus.Ok, rig.Do(new WaterIntent { X = 128, Y = 129 }).Status);
        rig.Step(2);
        Assert.Equal(xpBefore + waterXp, rig.Client.MasteryXp[MasteryIds.Farming]);

        // Area water covering 1 wet crop (128, 129) and 1 dry crop (129, 129) grants XP for exactly 1 tile
        Assert.Equal(CommandStatus.Ok, rig.Do(new AreaWaterIntent { Xs = [128, 129], Ys = [129, 129] }).Status);
        rig.Step(2);
        Assert.Equal(xpBefore + 2 * waterXp, rig.Client.MasteryXp[MasteryIds.Farming]);
    }
}
