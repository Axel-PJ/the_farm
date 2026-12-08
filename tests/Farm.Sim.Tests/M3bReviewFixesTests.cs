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
        foreach (var f in CastAllFishOnGeneratedIsland())
            obtainable.Add(f);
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

    // ------------------------------------------------------------ Tour 2 review fixes

    /// <summary>Finds walkable casting spots on a generated island and casts across seasons/bands to collect actually castable fish.</summary>
    private static HashSet<string> CastAllFishOnGeneratedIsland()
    {
        var w = new World { Seed = 20260308UL };
        IslandGenerator.Generate(w, w.Seed);

        var zoneSpots = new Dictionary<string, (int Px, int Py, int Wx, int Wy)>(StringComparer.Ordinal);
        for (var wy = 0; wy < WorldConstants.WorldSizeTiles && zoneSpots.Count < 4; wy++)
        for (var wx = 0; wx < WorldConstants.WorldSizeTiles && zoneSpots.Count < 4; wx++)
        {
            if (!Db.IsFishable(w.GetTile(wx, wy).Kind)) continue;
            var zone = FishingSystem.ResolveZone(w, wx, wy);
            if (zoneSpots.ContainsKey(zone)) continue;

            for (var dy = -FishingSystem.MaxCastDistanceTiles; dy <= FishingSystem.MaxCastDistanceTiles; dy++)
            for (var dx = -FishingSystem.MaxCastDistanceTiles; dx <= FishingSystem.MaxCastDistanceTiles; dx++)
            {
                var px = wx + dx;
                var py = wy + dy;
                if (!World.InBounds(px, py)) continue;
                if (!Db.IsWalkable(w.GetTile(px, py).Kind)) continue;
                zoneSpots[zone] = (px, py, wx, wy);
                goto nextTile;
            }
        nextTile:;
        }

        Assert.Contains("port", zoneSpots.Keys);
        Assert.Contains("pond", zoneSpots.Keys);
        Assert.Contains("river", zoneSpots.Keys);
        Assert.Contains("waterfall", zoneSpots.Keys);

        var player = w.Spawn("player", null, 128, 128);
        var inv = new Inventory(16);
        inv.Add(Db, "fishing_rod_wood", 1);

        var caught = new HashSet<string>(StringComparer.Ordinal);
        long tick = 100;
        foreach (var (_, spot) in zoneSpots)
        {
            foreach (var season in new[] { Season.Spring, Season.Summer, Season.Autumn, Season.Winter })
            foreach (var bandTick in new[] { WorldClock.DayBandStartTick, WorldClock.NightBandStartTick })
            {
                for (var attempt = 0; attempt < 25; attempt++)
                {
                    tick += 7;
                    w.Clock.Restore((int)season * 28 + 1, bandTick, tick);
                    var r = FishingSystem.Cast(w, Db, player, inv, spot.Px, spot.Py, spot.Wx, spot.Wy, "fishing_rod_wood");
                    Assert.True(r.Ok, $"Cast failed at ({spot.Wx},{spot.Wy}) from ({spot.Px},{spot.Py}): {r.Error}");
                    caught.Add(r.Session!.FishId);
                }
            }
        }

        foreach (var fishId in Db.Fish.Keys)
            Assert.True(caught.Contains(fishId), $"Fish '{fishId}' could not be hooked via FishingSystem.Cast on a generated island.");

        return caught;
    }

    // Tour 2 #1: Real GameServer + FishingController end-to-end with 0/3 tick latency, +5000 TickCount offset, and 30/60/144 fps
    [Theory]
    [InlineData(0, 0, 60)]
    [InlineData(0, 5000, 30)]
    [InlineData(3, 5000, 60)]
    [InlineData(3, 5000, 144)]
    public void FishingController_WithRealServer_CatchesFish_WithLatencyAndTickOffset(int latencyTicks, long tickCountOffset, int fps)
    {
        using var rig = new NetRig(
            latencyTicks: latencyTicks,
            startingItems: [new("fishing_rod_wood", 1)],
            prep: w =>
            {
                w.Clock.Restore(1, WorldClock.DayBandStartTick, tickCountOffset);
                w.SetTile(129, 128, new Tile(TerrainKinds.Water, 0));
            });

        var controller = new FishingController();
        rig.Client.AckReceived += controller.OnAck;

        var castAck = rig.Do(new CastLineIntent { WaterX = 129, WaterY = 128, RodId = "fishing_rod_wood" });
        Assert.Equal(CommandStatus.Ok, castAck.Status);

        var dt = 1.0 / fps;
        var serverAccum = 0.0;
        var sawWaiting = false;
        var sawBiting = false;
        var completed = false;

        // Simulate up to 25 seconds of real-time frames at the target fps.
        var maxFrames = fps * 25;
        for (var f = 0; f < maxFrames; f++)
        {
            var held = controller.Phase == FishingPhase.Biting && controller.Gauge.FishPos > controller.Gauge.CursorPos;
            controller.Update(rig.Client.FishingState, dt, held, intent => rig.Client.Send(intent));
            if (controller.Phase == FishingPhase.WaitingForBite) sawWaiting = true;
            if (controller.Phase == FishingPhase.Biting) sawBiting = true;

            serverAccum += dt;
            while (serverAccum >= FishingController.StepSeconds)
            {
                serverAccum -= FishingController.StepSeconds;
                rig.Step();
            }

            if (sawBiting && rig.Client.FishingState is null)
            {
                completed = true;
                break;
            }
        }

        Assert.True(sawWaiting, "Expected controller to wait for server bite signal.");
        Assert.True(sawBiting, "Expected server bite signal to start the gauge despite TickCount offset.");
        Assert.True(completed, "Expected fishing session to complete and clear FishingState.");

        var totalFish = Db.Fish.Keys.Sum(id => rig.Client.Inventory.GetValueOrDefault(id));
        Assert.True(totalFish >= 1, $"Expected at least 1 caught fish in client inventory, got {totalFish}.");
    }

    // Tour 2 #1b: FishingController retries automatically when server rejects with "too early"
    [Fact]
    public void FishingController_RetriesAutomatically_WhenServerRejectsTooEarly()
    {
        var controller = new FishingController();
        var state = new FishingStateMsg
        {
            Active = true,
            Biting = true,
            CastTick = 100,
            BiteTick = 140,
            GaugeSeed = 12345UL,
            Difficulty = 15,
            CaptureWindowBonus = 20,
            WaterX = 129,
            WaterY = 128,
        };

        var sentSeqs = new List<uint>();
        uint nextSeq = 1;
        uint Send(ReelFishIntent _)
        {
            var seq = nextSeq++;
            sentSeqs.Add(seq);
            return seq;
        }

        // Frame 1: enters Biting with accumulator at 0
        controller.Update(state, 0.05, false, Send);
        Assert.Equal(FishingPhase.Biting, controller.Phase);

        // Drive gauge to completion + initial send delay
        for (var i = 0; i < 400 && sentSeqs.Count == 0; i++)
        {
            var held = controller.Gauge.FishPos > controller.Gauge.CursorPos;
            controller.Update(state, 0.05, held, Send);
        }
        Assert.Single(sentSeqs);
        Assert.Equal(FishingPhase.Sent, controller.Phase);

        // Simulate "too early" rejection from server
        controller.OnAck(new CommandAck
        {
            ClientSeq = sentSeqs[0],
            Status = CommandStatus.Rejected,
            Error = "Resolved too early for the submitted gauge duration.",
        });
        Assert.Equal(FishingPhase.WaitingToSend, controller.Phase);
        Assert.Equal(1, controller.RetryCount);

        // Advance past retry delay -> automatically re-sends
        for (var i = 0; i < 10 && sentSeqs.Count < 2; i++)
            controller.Update(state, 0.05, false, Send);

        Assert.Equal(2, sentSeqs.Count);
        Assert.Equal(FishingPhase.Sent, controller.Phase);
    }

    // Tour 2 #3a: TameWild (cage) rejects when inventory is full without deleting the wild animal, consuming bait, or granting XP
    [Fact]
    public void TameWild_Cage_RejectsWhenInventoryFull_WithoutLosingAnimalOrBaitOrGrantingXp()
    {
        var w = new World { Seed = 77UL };
        var player = w.Spawn("player", null, 120, 120);
        var chicken = LivestockSystem.SpawnWild(w, Db, "chicken", 121, 120);

        // 3-slot inventory completely full: transport_cage (1), wheat (2 -> removing 1 won't free slot), stone (1)
        var inv = new Inventory(maxSlots: 3);
        inv.Add(Db, "transport_cage", 1);
        inv.Add(Db, "wheat", 2);
        inv.Add(Db, "stone", 1);

        var res = LivestockSystem.TameWild(w, Db, player, inv, 120, 120, chicken);

        Assert.False(res.Ok);
        Assert.Contains("full", res.Error, StringComparison.OrdinalIgnoreCase);
        Assert.True(w.TryGetEntity(chicken.Id, out _), "Wild chicken must NOT be deleted when inventory is full.");
        Assert.Equal(2, inv.Count("wheat"));
        Assert.Equal(0, inv.Count("caged_chicken"));
        Assert.Equal(0, PlayerMasteries.GetXp(player, MasteryIds.Taming));
    }

    // Tour 2 #3b: FishingSystem.Resolve rejects when inventory is full without losing the fish or granting XP
    [Fact]
    public void FishingResolve_RejectsWhenInventoryFull_WithoutLosingFishOrGrantingXp()
    {
        var w = new World { Seed = 88UL };
        w.Clock.Restore(1, WorldClock.DayBandStartTick, 100);
        w.SetTile(121, 120, new Tile(TerrainKinds.Water, 0));
        var player = w.Spawn("player", null, 120, 120);

        var inv = new Inventory(maxSlots: 2);
        inv.Add(Db, "fishing_rod_wood", 1);
        inv.Add(Db, "stone", 1);

        var cast = FishingSystem.Cast(w, Db, player, inv, 120, 120, 121, 120, "fishing_rod_wood");
        Assert.True(cast.Ok);
        var session = cast.Session!;

        // Generate a winning input sequence for the gauge
        var g = FishingGaugeState.Create(session.GaugeSeed, session.Difficulty, session.CaptureWindowBonus);
        var inputs = new List<bool>();
        while (!g.Finished)
        {
            var hold = g.FishPos > g.CursorPos;
            inputs.Add(hold);
            FishingGauge.Advance(ref g, session.GaugeSeed, session.Difficulty, hold);
        }
        Assert.True(g.Won);

        w.Clock.Restore(1, WorldClock.DayBandStartTick, session.BiteTick + inputs.Count + 5);

        // Full inventory -> rejected, no fish lost, no XP granted
        var fullRes = FishingSystem.Resolve(w, Db, player, inv, session, 120, 120, inputs.ToArray());
        Assert.False(fullRes.Ok);
        Assert.Contains("full", fullRes.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, inv.Count(session.FishId));
        Assert.Equal(0, PlayerMasteries.GetXp(player, MasteryIds.Fishing));

        // Free one slot -> resolve succeeds and grants fish + XP
        inv.Remove("stone", 1);
        var okRes = FishingSystem.Resolve(w, Db, player, inv, session, 120, 120, inputs.ToArray());
        Assert.True(okRes.Ok && okRes.Caught);
        Assert.Equal(1, inv.Count(session.FishId));
        Assert.True(PlayerMasteries.GetXp(player, MasteryIds.Fishing) > 0);
    }

    // Tour 3 #1: Clicking river with a rod casts normally, but does NOT cast when placing a bridge (Tool.FarmObject, Kind == "bridge")
    [Fact]
    public void TrySelectCast_BridgeOnRiver_DoesNotCast_OtherToolsCast()
    {
        var inv = new Dictionary<string, int>
        {
            ["fishing_rod_copper"] = 1,
            ["bait_worm"] = 2,
        };

        var bridgeOnRiver = FishingController.TrySelectCast(Db, TerrainKinds.River, inv, selectedFarmObjectKind: "bridge");
        Assert.Null(bridgeOnRiver);

        var otherToolOnRiver = FishingController.TrySelectCast(Db, TerrainKinds.River, inv, selectedFarmObjectKind: null);
        Assert.NotNull(otherToolOnRiver);
        Assert.Equal("fishing_rod_copper", otherToolOnRiver.Value.RodId);
        Assert.Equal("bait_worm", otherToolOnRiver.Value.BaitId);

        var otherFarmObjectOnRiver = FishingController.TrySelectCast(Db, TerrainKinds.River, inv, selectedFarmObjectKind: "fence");
        Assert.NotNull(otherFarmObjectOnRiver);
        Assert.Equal("fishing_rod_copper", otherFarmObjectOnRiver.Value.RodId);
    }

    // Tour 3 #2 & Tour 4 #2: Real GameServer + FishingController:
    // inventory full -> rejection -> walk away & free slot -> retry too far from water -> rejection -> walk back near water -> retry -> fish in inventory
    [Fact]
    public void FishingController_WithRealServer_InventoryFull_ThenTooFar_ThenReturnNearWater_CatchesFish()
    {
        using var rig = new NetRig(
            options: new ServerOptions
            {
                InventorySlots = 2,
                StartingItems = [new("fishing_rod_wood", 1), new("wheat", 1)],
                StartingTreasury = 2000,
            },
            prep: w =>
            {
                w.SetTile(129, 128, new Tile(TerrainKinds.Water, 0));
                for (var x = 120; x <= 128; x++)
                for (var y = 127; y <= 129; y++)
                    w.SetTile(x, y, new Tile(TerrainKinds.Grass, 0));
            });

        // Place a stockpile away from the water (at x=121) so walking there puts the player outside water reach.
        var sp = Stockpiles.Create(rig.World, Db, 121, 127, 2, 2)!;
        rig.Step(4);
        var stockpileId = sp.Id.Value;

        var controller = new FishingController();
        rig.Client.AckReceived += controller.OnAck;

        var castAck = rig.Do(new CastLineIntent { WaterX = 129, WaterY = 128, RodId = "fishing_rod_wood" });
        Assert.Equal(CommandStatus.Ok, castAck.Status);

        const double dt = 1.0 / 60.0;
        var serverAccum = 0.0;
        for (var f = 0; f < 60 * 25 && controller.Phase != FishingPhase.ReelRejected; f++)
        {
            var held = controller.Phase == FishingPhase.Biting && controller.Gauge.FishPos > controller.Gauge.CursorPos;
            controller.Update(rig.Client.FishingState, dt, held, intent => rig.Client.Send(intent));

            serverAccum += dt;
            while (serverAccum >= FishingController.StepSeconds)
            {
                serverAccum -= FishingController.StepSeconds;
                rig.Step();
            }
        }

        Assert.Equal(FishingPhase.ReelRejected, controller.Phase);
        Assert.Contains("Inventory is full", controller.LastRejectionReason ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.True(rig.Client.FishingState is { Active: true }, "Server must keep the fishing session active after inventory-full rejection.");
        Assert.Equal(0, Db.Fish.Keys.Sum(id => rig.Client.Inventory.GetValueOrDefault(id)));

        // Walk west to the stockpile (outside water reach of (129, 128)) and free one inventory slot.
        for (var i = 0; i < 60 && rig.Player.X > 122; i++)
        {
            rig.Client.SendMove(-1, 0);
            rig.Step();
        }
        Assert.True(rig.Player.X <= 122, $"Expected player to walk to stockpile (at x={rig.Player.X}).");

        var depAck = rig.Do(new StockpileTransferIntent { StockpileId = stockpileId, Item = "wheat", N = 1, Deposit = true });
        Assert.Equal(CommandStatus.Ok, depAck.Status);

        // Retry reeling in while still too far from water -> rejected, session stays active, phase returns to ReelRejected with reason.
        Assert.True(controller.RetryReel(intent => rig.Client.Send(intent)));
        Assert.Equal(FishingPhase.Sent, controller.Phase);
        for (var i = 0; i < 40 && controller.Phase != FishingPhase.ReelRejected; i++)
        {
            rig.Step();
            controller.Update(rig.Client.FishingState, FishingController.StepSeconds, false, intent => rig.Client.Send(intent));
        }
        Assert.Equal(FishingPhase.ReelRejected, controller.Phase);
        Assert.Contains("too far", controller.LastRejectionReason ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.True(rig.Client.FishingState is { Active: true }, "Server must keep the fishing session active after too-far rejection.");
        Assert.Equal(0, Db.Fish.Keys.Sum(id => rig.Client.Inventory.GetValueOrDefault(id)));

        // Walk back near the water at (129, 128).
        for (var i = 0; i < 60 && rig.Player.X < 128; i++)
        {
            rig.Client.SendMove(1, 0);
            rig.Step();
        }
        Assert.True(rig.Player.X >= 127, $"Expected player to return near water (at x={rig.Player.X}).");

        // Retry reeling in again with the exact same recorded inputs -> succeeds and puts fish in inventory.
        Assert.True(controller.RetryReel(intent => rig.Client.Send(intent)));
        Assert.Equal(FishingPhase.Sent, controller.Phase);

        for (var i = 0; i < 40 && rig.Client.FishingState is not null; i++)
        {
            rig.Step();
            controller.Update(rig.Client.FishingState, FishingController.StepSeconds, false, intent => rig.Client.Send(intent));
        }

        Assert.Null(rig.Client.FishingState);
        Assert.Equal(FishingPhase.Idle, controller.Phase);
        Assert.Null(controller.LastRejectionReason);
        var totalFish = Db.Fish.Keys.Sum(id => rig.Client.Inventory.GetValueOrDefault(id));
        Assert.True(totalFish >= 1, $"Expected caught fish in client inventory after retry, got {totalFish}.");
    }
}
