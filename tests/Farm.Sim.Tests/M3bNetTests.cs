using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Fishing;
using Farm.Sim.Livestock;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Mounts;
using Farm.Sim.Museum;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class M3bNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private sealed class MultiRig : IDisposable
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new() { Seed = 20260308UL };
        public readonly GameServer Server;
        public readonly List<GameClient> Clients = [];

        public MultiRig(int clientCount = 1, List<ItemStack>? startingItems = null, Action<World>? prep = null)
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
                StartingTreasury = 2000,
            });

            for (var i = 0; i < clientCount; i++)
            {
                var client = new GameClient(Net.CreateClient(), Db.Hash, $"client-secret-m3b-net-test-00{i + 1}", $"P{i + 1}");
                Clients.Add(client);
            }
            for (var i = 0; i < 60 && Clients.Any(c => c.State != ClientState.Connected); i++) Step();
            Step(4);
        }

        public GameClient C1 => Clients[0];
        public GameClient C2 => Clients[1];
        public Entity Player(GameClient c) => World.Entities.Single(e => e.Id.Value == c.PlayerEntityId);

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                foreach (var c in Clients) c.Poll();
            }
        }

        public CommandAck Do(GameClient c, Intent intent)
        {
            var seq = c.Send(intent);
            for (var i = 0; i < 60 && !c.Acks.ContainsKey(seq); i++) Step();
            return c.Acks[seq];
        }

        public void Dispose()
        {
            foreach (var c in Clients) c.Dispose();
            Server.Dispose();
        }
    }

    [Fact]
    public void FishingCastCancelAndReel_WorkEndToEnd_AndReplicateFishingState()
    {
        using var rig = new MultiRig(
            startingItems:
            [
                new("fishing_rod_copper", 1),
                new("bait_worm", 2),
                new("lure_spinner", 1),
            ],
            prep: w => w.SetTile(129, 128, new Tile(TerrainKinds.Water, 0)));

        // Cast with bait_worm -> active FishingStateMsg & bait consumed
        var castAck = rig.Do(rig.C1, new CastLineIntent
        {
            WaterX = 129,
            WaterY = 128,
            RodId = "fishing_rod_copper",
            BaitId = "bait_worm",
        });
        Assert.Equal(CommandStatus.Ok, castAck.Status);
        rig.Step(2);
        Assert.NotNull(rig.C1.FishingState);
        Assert.True(rig.C1.FishingState!.Active);
        Assert.Equal(1, rig.C1.Inventory["bait_worm"]);

        // Cancel clears FishingState
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new CancelFishingIntent()).Status);
        rig.Step(2);
        Assert.Null(rig.C1.FishingState);

        // Cast with reusable lure_spinner -> lure kept
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new CastLineIntent
        {
            WaterX = 129,
            WaterY = 128,
            RodId = "fishing_rod_copper",
            BaitId = "lure_spinner",
        }).Status);
        rig.Step(2);
        var fs = rig.C1.FishingState!;
        Assert.NotNull(fs);
        Assert.Equal(1, rig.C1.Inventory["lure_spinner"]);

        // Generate optimal inputs from the replicated FishingStateMsg and wait until BiteTick + inputs.Length
        var inputs = FishingGauge.GenerateOptimalInputs(fs.GaugeSeed, fs.Difficulty, fs.CaptureWindowBonus);
        var needed = (int)(fs.BiteTick + inputs.Length - rig.World.Clock.TickCount) + 1;
        if (needed > 0) rig.Step(needed);

        var reelAck = rig.Do(rig.C1, new ReelFishIntent { Inputs = [.. inputs] });
        Assert.Equal(CommandStatus.Ok, reelAck.Status);
        Assert.NotEqual("escaped", reelAck.Error);
        rig.Step(2);

        Assert.Null(rig.C1.FishingState);
        Assert.Equal(1, rig.C1.Inventory.GetValueOrDefault(reelAck.Error));
        Assert.Equal(1, rig.C1.Inventory["lure_spinner"]);
        Assert.True(rig.C1.MasteryXp.GetValueOrDefault(MasteryIds.Fishing) > 0);
    }

    [Fact]
    public void SealAndMuseum_SyncAcrossCoopClients_ViaM3bSync()
    {
        using var rig = new MultiRig(
            clientCount: 2,
            startingItems:
            [
                new("sardine", 5),
                new("ammonite_fossil", 1),
            ]);

        // Move P1 and P2 to the Spinning Seal at the Port dock.
        var sealSpot = Farm.Sim.WorldGen.IslandGenerator.SpinningSealSpot(rig.World.Seed);
        rig.Player(rig.C1).X = sealSpot.X; rig.Player(rig.C1).Y = sealSpot.Y;
        rig.Player(rig.C2).X = sealSpot.X; rig.Player(rig.C2).Y = sealSpot.Y;

        // P1 feeds 3, P2 feeds 2 -> shared 5 -> milestone 5 claimed & synced to both
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new FeedSealIntent { Count = 3 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C2, new FeedSealIntent { Count = 2 }).Status);
        rig.Step(3);

        Assert.Equal(5, rig.C1.SealSardines);
        Assert.Equal(5, rig.C2.SealSardines);
        Assert.Contains(5, rig.C1.SealClaimed);
        Assert.Contains(5, rig.C2.SealClaimed);
        Assert.Equal(5, rig.C2.Inventory.GetValueOrDefault("bait_rare"));

        // Museum donation rejected before museum_built
        Assert.Equal(CommandStatus.Rejected, rig.Do(rig.C1, new DonateMuseumIntent { ItemId = "ammonite_fossil" }).Status);

        // Unlock museum_built and donate
        rig.World.Tech.Add(MuseumSystem.BuiltTechFlag);
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new DonateMuseumIntent { ItemId = "ammonite_fossil" }).Status);
        rig.Step(3);

        Assert.False(rig.C1.Inventory.ContainsKey("ammonite_fossil"));
        Assert.Contains("ammonite_fossil", rig.C1.MuseumDonated);
        Assert.Contains("ammonite_fossil", rig.C2.MuseumDonated);
        Assert.Contains("fossils:10", rig.C1.MuseumClaimed);
        Assert.Contains("fossils:25", rig.C2.MuseumClaimed);
    }

    [Fact]
    public void CatchInsect_ReplicatesTransientSpawnAndUpdatesInventory()
    {
        using var rig = new MultiRig(startingItems: [new(InsectSystem.BugNetItemId, 1)]);

        // Spawn a transient insect right next to player (128, 128)
        var spawnId = rig.World.NextTransientInsectId();
        rig.World.TransientInsects.Add(new TransientInsect(spawnId, "meadow_butterfly", 129, 128, rig.World.Clock.TickCount + 500));
        rig.Step(4);

        var snap = Assert.Single(rig.C1.Insects, i => i.SpawnId == spawnId);
        Assert.Equal("meadow_butterfly", snap.InsectId);

        var ack = rig.Do(rig.C1, new CatchInsectIntent { SpawnId = spawnId });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        Assert.Equal("meadow_butterfly", ack.Error);
        rig.Step(4);

        Assert.Equal(1, rig.C1.Inventory.GetValueOrDefault("meadow_butterfly"));
        Assert.DoesNotContain(rig.C1.Insects, i => i.SpawnId == spawnId);
    }

    [Fact]
    public void LivestockIntents_TameReleaseLeashBuyAndTend_WorkOverNet()
    {
        Entity coop = null!, barn = null!, wildChicken = null!, wildGoat = null!;
        using var rig = new MultiRig(
            startingItems:
            [
                new("wheat", 4),
                new("hay", 2),
                new("transport_cage", 1),
                new("leash", 1),
            ],
            prep: w =>
            {
                coop = w.Spawn(Construction.Construction.BuildingKind, "coop", 120, 128);
                barn = w.Spawn(Construction.Construction.BuildingKind, "barn", 132, 128);
                wildChicken = LivestockSystem.SpawnWild(w, Db, "chicken", 129, 128);
                wildGoat = LivestockSystem.SpawnWild(w, Db, "goat", 127, 128);
            });

        rig.Step(3);
        Assert.Equal(2, rig.C1.Livestock.Count);

        // Buying chicken before repatriation is rejected
        Assert.Equal(CommandStatus.Rejected, rig.Do(rig.C1, new BuyLivestockIntent { Species = "chicken", PenId = coop.Id.Value }).Status);

        // Tame & release caged chicken (move next to coop)
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new TameLivestockIntent { AnimalId = wildChicken.Id.Value }).Status);
        Assert.Equal(1, rig.C1.Inventory.GetValueOrDefault("caged_chicken"));
        rig.Player(rig.C1).X = coop.X; rig.Player(rig.C1).Y = coop.Y;
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new ReleaseCagedLivestockIntent { CagedItem = "caged_chicken", PenId = coop.Id.Value }).Status);
        rig.Step(4);
        Assert.Contains("chicken", rig.C1.UnlockedLivestock);

        // Buy chicken now succeeds
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new BuyLivestockIntent { Species = "chicken", PenId = coop.Id.Value }).Status);
        rig.Step(4);

        // Tame & complete leash repatriation for goat (walk to wild goat, then bring to barn)
        rig.Player(rig.C1).X = wildGoat.X; rig.Player(rig.C1).Y = wildGoat.Y;
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new TameLivestockIntent { AnimalId = wildGoat.Id.Value }).Status);
        rig.Player(rig.C1).X = barn.X; rig.Player(rig.C1).Y = barn.Y;
        wildGoat.X = barn.X; wildGoat.Y = barn.Y;
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new CompleteLeashIntent { AnimalId = wildGoat.Id.Value, PenId = barn.Id.Value }).Status);
        rig.Step(4);
        Assert.Contains("goat", rig.C1.UnlockedLivestock);

        // Pet, hand-feed, and hand-collect domesticated chicken (move next to chicken)
        var tameChickenId = rig.C1.Livestock.First(l => l.Species == "chicken" && !l.Wild).Id;
        var chickenEntity = rig.World.Entities.Single(e => e.Id.Value == tameChickenId);
        var cs = LivestockSystem.GetState(chickenEntity);
        cs.StoredProduce = 2;
        LivestockSystem.SetState(chickenEntity, cs);
        rig.Player(rig.C1).X = chickenEntity.X; rig.Player(rig.C1).Y = chickenEntity.Y;

        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new PetLivestockIntent { AnimalId = tameChickenId }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new FeedLivestockIntent { AnimalId = tameChickenId }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new CollectLivestockIntent { AnimalId = tameChickenId }).Status);
        rig.Step(3);

        Assert.True(rig.C1.Inventory.GetValueOrDefault("egg") >= 2);
        Assert.True(rig.C1.MasteryXp.GetValueOrDefault(MasteryIds.Husbandry) > 0);
    }

    [Fact]
    public void MountIntents_BuyMountAndDismount_SyncAndInteractWithFishing()
    {
        using var rig = new MultiRig(
            startingItems:
            [
                new(MountRules.CallWhistleItemId, 1),
                new("fishing_rod_wood", 1),
            ],
            prep: w => w.SetTile(129, 128, new Tile(TerrainKinds.Water, 0)));

        var player = rig.Player(rig.C1);
        PlayerMasteries.AddXp(Db, player, MasteryIds.Taming, 1000); // level 6

        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new BuyMountIntent { MountId = "mountain_goat" }).Status);
        rig.Step(2);
        Assert.Contains("mountain_goat", rig.C1.UnlockedMounts);

        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new MountIntent { MountId = "mountain_goat" }).Status);
        rig.Step(3);
        Assert.Equal("mountain_goat", rig.C1.MountedId);

        // Fishing while mounted is rejected
        var castWhileMounted = rig.Do(rig.C1, new CastLineIntent { WaterX = 129, WaterY = 128, RodId = "fishing_rod_wood" });
        Assert.Equal(CommandStatus.Rejected, castWhileMounted.Status);

        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new DismountIntent()).Status);
        rig.Step(3);
        Assert.Equal("", rig.C1.MountedId);

        // Fishing works again after dismount
        Assert.Equal(CommandStatus.Ok, rig.Do(rig.C1, new CastLineIntent { WaterX = 129, WaterY = 128, RodId = "fishing_rod_wood" }).Status);
    }
}
