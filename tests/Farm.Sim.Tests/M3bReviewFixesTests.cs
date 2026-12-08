using Farm.Protocol;
using Farm.Protocol.Client;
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
using Farm.Sim.Time;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>Regression tests covering all 12 PR #278 review fixes (M3b).</summary>
public sealed class M3bReviewFixesTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private sealed class NetRig : IDisposable
    {
        public readonly InMemoryNetwork Net;
        public readonly World World = new() { Seed = 20260308UL };
        public readonly GameServer Server;
        public readonly GameClient Client;

        public NetRig(
            List<ItemStack>? startingItems = null,
            Action<World>? prep = null,
            int latencyTicks = 0,
            ServerOptions? options = null)
        {
            Net = new InMemoryNetwork(7) { LatencyTicks = latencyTicks };
            World.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            var engine = new LogisticsEngine(Db, farming);
            engine.Install(loop);
            var opt = options ?? new ServerOptions
            {
                StartingItems = startingItems ?? [],
                StartingTreasury = 2000,
            };
            Server = new GameServer(Net.Server, loop, Db, farming, opt);
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-m3b-review-fixes-01", "Tester");
            for (var i = 0; i < 80 && Client.State != ClientState.Connected; i++) Step();
            Step(4);
        }

        public Entity Player => World.Entities.Single(e => e.Id.Value == Client.PlayerEntityId);

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                Client.Poll();
            }
        }

        public CommandAck Do(Intent intent)
        {
            var seq = Client.Send(intent);
            for (var i = 0; i < 80 && !Client.Acks.ContainsKey(seq); i++) Step();
            return Client.Acks[seq];
        }

        public void Dispose()
        {
            Client.Dispose();
            Server.Dispose();
        }
    }

    // #2: Port NPCs have shared deterministic positions on the Port dock
    [Fact]
    public void PortNpcs_HaveSharedDeterministicDockPositions_BetweenServerAndClient()
    {
        using var rig = new NetRig(prep: w => IslandGenerator.Generate(w, w.Seed));
        rig.Step(4);

        Assert.Equal(rig.World.Seed, rig.Client.WorldSeed);
        var portNpcs = Townsfolk.PortNpcs(rig.Client, Db).ToList();
        Assert.Contains(portNpcs, n => n.Def.Id == "npc_fisher" && (n.X, n.Y) == IslandGenerator.FisherSpot(rig.World.Seed));
        Assert.Contains(portNpcs, n => n.Def.Id == "npc_spinning_seal" && (n.X, n.Y) == IslandGenerator.SpinningSealSpot(rig.World.Seed));

        var fisher = IslandGenerator.FisherSpot(rig.World.Seed);
        var seal = IslandGenerator.SpinningSealSpot(rig.World.Seed);
        Assert.Equal(TerrainKinds.Dock, rig.World.GetTile(fisher.X, fisher.Y).Kind);
        Assert.Equal(TerrainKinds.Dock, rig.World.GetTile(seal.X, seal.Y).Kind);
    }

    // #3: Fresh player with 0 husbandry XP can place a Coop construction site
    [Fact]
    public void FreshPlayer_CanPlaceCoopSite_WithoutHusbandryMasteryLevel()
    {
        using var rig = new NetRig();
        Assert.Equal(0, PlayerMasteries.GetXp(rig.Player, MasteryIds.Husbandry));

        var ack = rig.Do(new PlaceSiteIntent { Def = "coop", X = rig.Player.X + 1, Y = rig.Player.Y });
        Assert.Equal(CommandStatus.Ok, ack.Status);
    }

    // #4: Real OfflineSim in SlowContinuous (0.25 and 1.0) NEVER breeds livestock
    [Theory]
    [InlineData(0.25)]
    [InlineData(1.0)]
    public void RealOfflineSim_NeverBreedsLivestock_AtDefaultOrUnitSpeed(double offlineSpeedMult)
    {
        var w = new World { Seed = 42UL };
        var farming = new FarmingSystem(Db);
        var loop = new TickLoop(w);
        loop.AddSystem(farming);
        var engine = new LogisticsEngine(Db, farming);
        engine.Install(loop);

        var coop = w.Spawn(Construction.Construction.BuildingKind, "coop", 120, 120);
        var c1 = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
        var c2 = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
        foreach (var c in new[] { c1, c2 })
        {
            var s = LivestockSystem.GetState(c);
            s.Happiness = 100;
            s.FedTicksRemaining = 50_000;
            s.BreedCooldownTicks = 0;
            LivestockSystem.SetState(c, s);
        }

        var rules = new TimeRules
        {
            OfflineMode = OfflineSimMode.SlowContinuous,
            OfflineSpeedMult = offlineSpeedMult,
            CoarseStepTicks = 20,
            MaxTicksPerSlice = 200,
        };
        var offline = new OfflineSim(loop, engine, rules);

        for (var i = 0; i < 2000; i++)
            offline.Pump(TimeSpan.FromMilliseconds(50));

        Assert.True(offline.SimulatedTicks > 0);
        Assert.Equal(2, LivestockSystem.All(w).Count());
    }

    // #5: Server enforces InteractRange on all 7 M3b proximity intents
    [Fact]
    public void Server_RejectsAllSevenM3bIntents_WhenOutOfInteractRange()
    {
        Entity coop = null!, barn = null!, museum = null!, tameChicken = null!, leashedGoat = null!;
        using var rig = new NetRig(
            startingItems:
            [
                new("sardine", 5),
                new("ammonite_fossil", 1),
                new("caged_chicken", 1),
                new("wheat", 2),
                new("hay", 2),
                new("leash", 1),
            ],
            prep: w =>
            {
                w.Tech.Add(MuseumSystem.BuiltTechFlag);
                museum = w.Spawn(Construction.Construction.BuildingKind, "museum", 20, 20);
                coop = w.Spawn(Construction.Construction.BuildingKind, "coop", 30, 30);
                barn = w.Spawn(Construction.Construction.BuildingKind, "barn", 40, 40);
                tameChicken = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
                var cs = LivestockSystem.GetState(tameChicken);
                cs.StoredProduce = 2;
                LivestockSystem.SetState(tameChicken, cs);
                leashedGoat = LivestockSystem.SpawnWild(w, Db, "goat", 100, 100);
            });

        // Player spawns at (128, 128), far from seal, museum (20,20), coop (30,30), barn (40,40), tameChicken (30,30)
        var gs = LivestockSystem.GetState(leashedGoat);
        gs.LeashedToPlayerId = rig.Player.Id.Value;
        LivestockSystem.SetState(leashedGoat, gs);

        Assert.Equal(CommandStatus.Rejected, rig.Do(new FeedSealIntent { Count = 1 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new DonateMuseumIntent { ItemId = "ammonite_fossil" }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new ReleaseCagedLivestockIntent { CagedItem = "caged_chicken", PenId = coop.Id.Value }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new CompleteLeashIntent { AnimalId = leashedGoat.Id.Value, PenId = barn.Id.Value }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PetLivestockIntent { AnimalId = tameChicken.Id.Value }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new FeedLivestockIntent { AnimalId = tameChicken.Id.Value }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(new CollectLivestockIntent { AnimalId = tameChicken.Id.Value }).Status);

        // Even when player stands next to barn, CompleteLeash fails if the leashed animal is still far away!
        rig.Player.X = barn.X; rig.Player.Y = barn.Y;
        Assert.Equal(CommandStatus.Rejected, rig.Do(new CompleteLeashIntent { AnimalId = leashedGoat.Id.Value, PenId = barn.Id.Value }).Status);
    }

    // #6a: Auto-collector does not destroy produce when stockpiles are full
    [Fact]
    public void AutoCollector_LeavesProduceOnAnimal_WhenStockpilesAreFull()
    {
        var w = new World { Seed = 10UL };
        var coop = w.Spawn(Construction.Construction.BuildingKind, "coop", 120, 120);
        var chicken = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
        var cs = LivestockSystem.GetState(chicken);
        cs.StoredProduce = 3;
        LivestockSystem.SetState(chicken, cs);

        w.Spawn(FarmObjects.EntityKind, "auto_collector", 121, 120);
        // Create a 1x1 stockpile and fill it completely so StoreNearest returns 0
        var sp = Stockpiles.Create(w, Db, 122, 120, 1, 1)!;
        var st = Stockpiles.GetState(sp);
        st.Items.Add(Db, "stone", 99);
        Stockpiles.SetState(sp, st);

        w.Clock.Restore(1, 200, 0); // TickCount % 200 == 0
        LivestockSystem.Tick(w, Db, 1, allowBreeding: false);

        Assert.Equal(3, LivestockSystem.GetState(chicken).StoredProduce);
    }

    // #6b: Worker CollectLivestock respects stop.N (carry cap) and leaves remainder on animal
    [Fact]
    public void WorkerCollectLivestock_RespectsCarryCap_AndLeavesRemainderOnAnimal()
    {
        var w = new World { Seed = 11UL };
        var farming = new FarmingSystem(Db);
        var loop = new TickLoop(w);
        loop.AddSystem(farming);
        var engine = new LogisticsEngine(Db, farming);
        engine.Install(loop);

        var coop = w.Spawn(Construction.Construction.BuildingKind, "coop", 120, 120);
        var chicken = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
        // Set StoredProduce higher than worker carry capacity
        var speciesId = Db.Species.Values.OrderBy(s => s.Stats.Carry).First().Id;
        var carryCap = Db.Species[speciesId].Stats.Carry;
        var cs = LivestockSystem.GetState(chicken);
        cs.StoredProduce = carryCap + 3;
        LivestockSystem.SetState(chicken, cs);

        var sp = Stockpiles.Create(w, Db, 122, 120, 2, 2)!;
        var worker = Workers.Spawn(w, Db, speciesId, 120, 120)!;

        // Tick until worker picks up and drops off once
        for (var i = 0; i < 60; i++)
        {
            loop.Step();
            var ws = Workers.GetState(worker);
            if (ws.Carry is { } carried)
            {
                Assert.True(carried.N <= carryCap, $"Worker carried {carried.N} exceeding carry cap {carryCap}.");
                Assert.Equal(3, LivestockSystem.GetState(chicken).StoredProduce);
                return;
            }
        }
        // Or if already deposited in stockpile, verify stockpile received carryCap and 3 remained (or second trip started)
        var total = Stockpiles.GetState(sp).Items.Count("egg") + LivestockSystem.GetState(chicken).StoredProduce;
        Assert.Equal(carryCap + 3, total);
    }

    // #7: Every item accepted by the Museum and every fishing rod / taming tool has at least one obtainable source
    [Fact]
    public void AllMuseumItems_AndFishingRods_AndTamingTools_HaveAtLeastOneSource()
    {
        var obtainable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in Db.Merchant.Sells)
            if (!string.IsNullOrEmpty(s.Item)) obtainable.Add(s.Item);
        foreach (var r in Db.Recipes.Values)
            foreach (var o in r.Outputs) obtainable.Add(o.Item);
        foreach (var f in Db.Fish.Values)
            obtainable.Add(f.Id);
        foreach (var ins in Db.Museum.Insects)
            obtainable.Add(ins.Id);
        foreach (var e in Db.ErrandLoot)
            obtainable.Add(e.Item);
        foreach (var ms in SpinningSeal.Milestones)
            if (!string.IsNullOrEmpty(ms.RewardItem)) obtainable.Add(ms.RewardItem);
        foreach (var f in ResourceNodes.RareMuseumFinds)
            obtainable.Add(f);

        foreach (var wing in Db.Museum.Wings)
        {
            foreach (var itemId in wing.Items)
                Assert.True(obtainable.Contains(itemId), $"Museum item '{itemId}' (wing '{wing.Id}') has no obtainable source.");
        }

        foreach (var required in new[] { "fishing_rod_wood", "fishing_rod_copper", "fishing_rod_iron", "leash_reinforced", "transport_cage_large" })
            Assert.True(obtainable.Contains(required), $"Tool '{required}' has no obtainable source.");
    }

    // #8: plan_smoker and plan_fish_pond unlock smoker / fish_pond as alternative to fishing mastery
    [Fact]
    public void SealPlans_UnlockSmokerAndFishPond_WithoutFishingMasteryLevel()
    {
        using var rig = new NetRig(
            startingItems: [new("plank", 20), new("stone", 20)],
            prep: w =>
            {
                w.Tech.Add("plan_smoker");
                w.Tech.Add("plan_fish_pond");
            });

        Assert.Equal(0, PlayerMasteries.GetXp(rig.Player, MasteryIds.Fishing));
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceStationIntent { Def = "smoker", X = rig.Player.X + 1, Y = rig.Player.Y }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "fish_pond", X = rig.Player.X - 2, Y = rig.Player.Y }).Status);
    }

    // #9: Mount prediction parity under latency across grass -> dock -> grass yields MaxCorrection == 0
    [Fact]
    public void MountPrediction_AcrossGrassDockGrass_UnderLatency_HasZeroMaxCorrection()
    {
        using var rig = new NetRig(
            latencyTicks: 3,
            startingItems: [new(MountRules.CallWhistleItemId, 1)],
            prep: w =>
            {
                // Paint a dock strip across x = 130..133 on row y = 128 (grass -> dock -> grass)
                for (var x = 130; x <= 133; x++)
                    w.SetTile(x, 128, new Tile(TerrainKinds.Dock, 0));
            });

        MountRules.GrantMount(rig.Player, "moss_deer"); // has TrailBonus on Dock
        Assert.Equal(CommandStatus.Ok, rig.Do(new MountIntent { MountId = "moss_deer" }).Status);
        rig.Step(10);
        Assert.Equal("moss_deer", rig.Client.MountedId);

        var predictor = new MovementPredictor(
            rig.Client.TickRateHz,
            passable: (tx, ty) => Db.IsWalkable(rig.World.GetTile(tx, ty).Kind),
            speedMultiplierAtTile: (tx, ty) =>
            {
                var kind = rig.World.GetTile(tx, ty).Kind;
                var walkBonus = PlayerMasteries.ComputeBonuses(Db, rig.Client.MasteryXp).WalkSpeedBonus;
                return MountRules.EffectiveSpeedMultiplier(Db, walkBonus, rig.Client.MountedId, kind);
            });
        predictor.Reset(rig.Client.X, rig.Client.Y);
        rig.Client.SnapshotReceived += snap =>
        {
            var me = snap.Players.FirstOrDefault(p => p.Slot == rig.Client.Slot);
            if (me is not null) predictor.Reconcile(me.X, me.Y, me.LastMoveSeq);
        };

        // Walk east across grass (128..129) -> dock (130..133) -> grass (134..136)
        for (var i = 0; i < 50; i++)
        {
            var seq = rig.Client.SendMove(1, 0);
            predictor.Apply(seq, 1, 0);
            rig.Step();
        }
        rig.Step(12);

        Assert.True(rig.Player.X >= 134, $"Expected player to cross dock into grass (reached x={rig.Player.X}).");
        Assert.Equal(0.0, predictor.MaxCorrection);
    }

    // #10: InsectSystem.Tick respects InsectDef.Regions and covers all declared regions
    [Fact]
    public void InsectSpawns_RespectDeclaredRegions_AndCoverAllRegions()
    {
        var w = new World { Seed = 20260308UL };
        IslandGenerator.Generate(w, w.Seed);
        var seenRegions = new HashSet<string>(StringComparer.Ordinal);
        var defById = Db.Museum.Insects.ToDictionary(i => i.Id, StringComparer.Ordinal);

        // Sample across day/night and summer/autumn so all 5 insect species can spawn
        foreach (var season in new[] { Season.Summer, Season.Autumn })
        foreach (var bandTick in new[] { WorldClock.DayBandStartTick, WorldClock.NightBandStartTick })
        {
            for (var step = 0; step < 40; step++)
            {
                w.TransientInsects.Clear();
                w.Clock.Restore((int)season * 28 + 1 + step, bandTick, (long)(step + 1) * InsectSystem.SpawnIntervalTicks);
                InsectSystem.Tick(w, Db);
                foreach (var ins in w.TransientInsects)
                {
                    var region = IslandGenerator.RegionAt(ins.X, ins.Y).ToString().ToLowerInvariant();
                    Assert.Contains(region, defById[ins.InsectId].Regions);
                    seenRegions.Add(region);
                }
            }
        }

        Assert.Contains("village", seenRegions);
        Assert.Contains("forest", seenRegions);
        Assert.Contains("mountains", seenRegions);
        Assert.Contains("port", seenRegions);
    }

    // #11: fish_pond counts in MaxFarmObjects, not MaxStations, and PlaceStationIntent rejects it
    [Fact]
    public void FishPond_CountsAsFarmObject_NotStation()
    {
        using var rig = new NetRig(
            options: new ServerOptions
            {
                StartingItems = [new("plank", 30), new("stone", 40)],
                StartingTreasury = 1000,
                MaxFarmObjects = 1,
                MaxStations = 1,
            },
            prep: w => w.Tech.Add("plan_fish_pond"));

        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "fish_pond", X = rig.Player.X + 1, Y = rig.Player.Y }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "fish_pond", X = rig.Player.X + 1, Y = rig.Player.Y }).Status);
        // Second farm object hits MaxFarmObjects = 1
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "fence", X = rig.Player.X - 1, Y = rig.Player.Y }).Status);
        // Normal station still succeeds because fish_pond did NOT consume MaxStations = 1
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceStationIntent { Def = "mill", X = rig.Player.X - 2, Y = rig.Player.Y }).Status);
    }

    // #12: smoke_fish XP, breed XP, and TameWild rejects already-leashed animal without re-granting XP
    [Fact]
    public void MasteryXp_SmokeFish_Breed_AndNoDoubleLeashXp()
    {
        // Part A: smoke_fish XP granted when smoking a sardine in a smoker
        using var rig = new NetRig(
            startingItems: [new("sardine", 2), new("wheat", 4), new("leash", 1)],
            prep: w => w.Tech.Add("plan_smoker"));
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceStationIntent { Def = "smoker", X = rig.Player.X + 1, Y = rig.Player.Y }).Status);
        rig.Step(2);
        var smokerId = rig.Client.Stations.Single(s => s.Def == "smoker").Id;
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationLoadIntent { StationId = smokerId, Item = "sardine", N = 1 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new StationStartIntent { StationId = smokerId, Recipe = "smoke_sardine" }).Status);
        rig.Step(400);
        Assert.True(PlayerMasteries.GetXp(rig.Player, MasteryIds.Fishing) >= 8, "Expected fishing smoke_fish XP to be granted.");

        // Part B: TameWild on already-leashed animal is rejected and does not grant XP twice
        var wildGoat = LivestockSystem.SpawnWild(rig.World, Db, "goat", rig.Player.X + 1, rig.Player.Y);
        var xpBefore = PlayerMasteries.GetXp(rig.Player, MasteryIds.Taming);
        Assert.Equal(CommandStatus.Ok, rig.Do(new TameLivestockIntent { AnimalId = wildGoat.Id.Value }).Status);
        var xpAfterFirst = PlayerMasteries.GetXp(rig.Player, MasteryIds.Taming);
        Assert.Equal(xpBefore + 10, xpAfterFirst);

        Assert.Equal(CommandStatus.Rejected, rig.Do(new TameLivestockIntent { AnimalId = wildGoat.Id.Value }).Status);
        Assert.Equal(xpAfterFirst, PlayerMasteries.GetXp(rig.Player, MasteryIds.Taming));

        // Part C: breed XP granted when two happy fed animals breed online
        var coop = rig.World.Spawn(Construction.Construction.BuildingKind, "coop", 110, 110);
        var c1 = LivestockSystem.SpawnDomesticated(rig.World, Db, "chicken", coop);
        var c2 = LivestockSystem.SpawnDomesticated(rig.World, Db, "chicken", coop);
        foreach (var c in new[] { c1, c2 })
        {
            var s = LivestockSystem.GetState(c);
            s.Happiness = 100;
            s.FedTicksRemaining = 50_000;
            s.BreedCooldownTicks = 0;
            LivestockSystem.SetState(c, s);
        }
        var husbBefore = PlayerMasteries.GetXp(rig.Player, MasteryIds.Husbandry);
        // Step up to 200 live ticks so tick % 200 == 0 triggers TryBreeding
        rig.Step(200);
        Assert.True(LivestockSystem.All(rig.World).Count(e => !LivestockSystem.GetState(e).Wild) >= 3);
        Assert.True(PlayerMasteries.GetXp(rig.Player, MasteryIds.Husbandry) >= husbBefore + 25, "Expected husbandry breed XP to be granted.");
    }
}
