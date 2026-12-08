using System.IO.Compression;
using System.Text.Json.Nodes;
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
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class MountAndSaveV8Tests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
    private readonly string _dir = TestPaths.NewTempDir();
    private string SaveDir => Path.Combine(_dir, "save");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Mount_IsPlayerStateNotEntity_RequiresUnlockAndWhistle()
    {
        var world = new World { Treasury = 2000 };
        var player = world.Spawn("player", null, 128, 128);
        var inv = new Inventory();
        var initialEntities = world.EntityCount;

        // Taming level < 2 -> TryBuyMount mountain_goat refused
        var locked = MountRules.TryBuyMount(world, Db, player, "mountain_goat");
        Assert.False(locked.Ok);

        // Level up taming to level 6
        PlayerMasteries.AddXp(Db, player, MasteryIds.Taming, 1000);
        Assert.True(MountRules.TryBuyMount(world, Db, player, "mountain_goat").Ok);
        Assert.Equal(initialEntities, world.EntityCount); // mount is player state, never an entity
        Assert.Empty(Workers.All(world));

        // TryMount without call_whistle refused
        Assert.False(MountRules.TryMount(Db, player, inv, "mountain_goat").Ok);
        Assert.Null(MountRules.GetMounted(player));

        // Add call_whistle -> TryMount succeeds; unowned mount still refused
        inv.Add(Db, MountRules.CallWhistleItemId, 1);
        Assert.False(MountRules.TryMount(Db, player, inv, "moss_deer").Ok);
        Assert.True(MountRules.TryMount(Db, player, inv, "mountain_goat").Ok);
        Assert.Equal("mountain_goat", MountRules.GetMounted(player));
        Assert.Equal(initialEntities, world.EntityCount);

        MountRules.Dismount(player);
        Assert.Null(MountRules.GetMounted(player));
    }

    [Fact]
    public void MountSpeedMultiplier_MatchesBetweenGameServerAndMovementPredictor()
    {
        // Speed multiplier invariants
        Assert.Equal(1.0, MountRules.EffectiveSpeedMultiplier(Db, 0, null), precision: 6);
        Assert.Equal(1.7, MountRules.EffectiveSpeedMultiplier(Db, 0, "mountain_goat", TerrainKinds.Grass), precision: 6);
        Assert.Equal(1.85, MountRules.EffectiveSpeedMultiplier(Db, 0, "mountain_goat", TerrainKinds.Dock), precision: 6); // +0.15 trail bonus
        Assert.Equal(1.95, MountRules.EffectiveSpeedMultiplier(Db, 0, "moss_deer", TerrainKinds.Grass), precision: 6); // 1.8 + 0.15 offroad bonus

        // End-to-end server/predictor parity with mountain_goat + dock trail + exploration mastery
        var net = new InMemoryNetwork(7);
        var world = new World { Seed = 100UL };
        for (var x = 132; x <= 145; x++)
            world.SetTile(x, 128, new Tile(TerrainKinds.Dock, 0));

        var farming = new FarmingSystem(Db);
        var loop = new TickLoop(world);
        loop.AddSystem(farming);
        var server = new GameServer(net.Server, loop, Db, farming, new ServerOptions
        {
            StartingTreasury = 1000,
            StartingItems = [new(MountRules.CallWhistleItemId, 1)],
        });
        var client = new GameClient(net.CreateClient(), Db.Hash, "client-secret-number-0277-mount1", "Rider");

        void Step(int n = 1)
        {
            for (var i = 0; i < n; i++) { server.Tick1(); net.Advance(); client.Poll(); }
        }

        for (var i = 0; i < 40 && client.State != ClientState.Connected; i++) Step();
        Step(3);

        var player = world.Entities.Single(e => e.Kind == "player");
        PlayerMasteries.AddXp(Db, player, MasteryIds.Taming, 1000);
        PlayerMasteries.AddXp(Db, player, MasteryIds.Exploration, 3200); // +20% walk speed
        Step(2);

        CommandAck Send(Intent intent)
        {
            var seq = client.Send(intent);
            for (var i = 0; i < 40 && !client.Acks.ContainsKey(seq); i++) Step();
            return client.Acks[seq];
        }

        Assert.Equal(CommandStatus.Ok, Send(new BuyMountIntent { MountId = "mountain_goat" }).Status);
        Assert.Equal(CommandStatus.Ok, Send(new MountIntent { MountId = "mountain_goat" }).Status);
        Step(3);
        Assert.Equal("mountain_goat", client.MountedId);

        var predictor = new MovementPredictor(loop.TickRateHz, MovementPredictor.DefaultSpeedTilesPerSecond,
            (tx, ty) => Db.IsWalkable(world.GetTile(tx, ty).Kind));
        predictor.Reset(client.X, client.Y);
        client.SnapshotReceived += _ => predictor.Reconcile(client.X, client.Y, client.LastProcessedMoveSeq);

        var walkBonus = PlayerMasteries.ComputeBonuses(Db, player).WalkSpeedBonus;
        var startX = client.X;
        for (var i = 0; i < 40; i++)
        {
            var predTileX = predictor.X / WorldConstants.SubTile;
            var predTileY = predictor.Y / WorldConstants.SubTile;
            var tileKind = world.GetTile(predTileX, predTileY).Kind;
            predictor.SetSpeedMultiplier(MountRules.EffectiveSpeedMultiplier(Db, walkBonus, client.MountedId, tileKind));
            var seq = client.SendMove(1, 0);
            predictor.Apply(seq, 1, 0);
            Step();
        }
        Step(3);

        Assert.Equal(client.X, predictor.X);
        Assert.Equal(client.Y, predictor.Y);
        Assert.Equal(0, predictor.MaxCorrection, precision: 6);
        Assert.True(client.X - startX > 20 * WorldConstants.SubTile); // significantly faster than base 5 tiles/s * 2s = 10 tiles
    }

    [Fact]
    public void LanternBeetle_IlluminatesCaveTilesAroundMountedPlayer()
    {
        var world = new World { Treasury = 2000 };
        world.SetTile(132, 128, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
        world.SetTile(135, 128, new Tile(TerrainKinds.Rock, Tile.CaveFlag));

        var player = world.Spawn("player", null, 128, 128);
        var inv = new Inventory();
        inv.Add(Db, MountRules.CallWhistleItemId, 1);
        PlayerMasteries.AddXp(Db, player, MasteryIds.Taming, 1000); // level 6
        Assert.True(MountRules.TryBuyMount(world, Db, player, "lantern_beetle").Ok);

        // Unmounted: cave is dark
        var now = world.Clock.TickCount;
        Assert.False(Lights.IsLit(Lights.Sources(world, Db), 132, 128, now));

        // Mounted on lantern_beetle (radius 6): (132,128) dist 4 is lit, (135,128) dist 7 is dark
        Assert.True(MountRules.TryMount(Db, player, inv, "lantern_beetle").Ok);
        var sources = Lights.Sources(world, Db);
        Assert.True(Lights.IsLit(sources, 132, 128, now));
        Assert.False(Lights.IsLit(sources, 135, 128, now));

        // Dismounted: dark again
        MountRules.Dismount(player);
        Assert.False(Lights.IsLit(Lights.Sources(world, Db), 132, 128, now));
    }

    [Fact]
    public void SaveV8_RoundTripsM3bState_AndNeverPersistsTransientInsects()
    {
        var world = new World { Seed = 20260008UL, Treasury = 900 };
        world.Tech.Add(MuseumSystem.BuiltTechFlag);

        var player = world.Spawn("player", null, 128, 128);
        var inv = new Inventory();
        inv.Add(Db, "sardine", 12);
        inv.Add(Db, "ammonite_fossil", 1);
        inv.Add(Db, MountRules.CallWhistleItemId, 1);
        PlayerMasteries.AddXp(Db, player, MasteryIds.Taming, 1000);

        SpinningSeal.Feed(world, Db, inv, 12);
        MuseumSystem.Donate(world, Db, inv, "ammonite_fossil");

        var coop = world.Spawn(Construction.Construction.BuildingKind, "coop", 118, 128);
        var chicken = LivestockSystem.SpawnDomesticated(world, Db, "chicken", coop, rare: true);
        var cs = LivestockSystem.GetState(chicken);
        cs.StoredProduce = 2;
        cs.FedTicksRemaining = 12345;
        LivestockSystem.SetState(chicken, cs);
        world.UnlockedLivestock.Add("chicken");

        Assert.True(MountRules.TryBuyMount(world, Db, player, "lantern_beetle").Ok);
        Assert.True(MountRules.TryMount(Db, player, inv, "lantern_beetle").Ok);

        // Populate transient insects in memory -> must NOT be saved
        world.TransientInsects.Add(new TransientInsect(1, "meadow_butterfly", 120, 120, 99999));
        world.TransientInsects.Add(new TransientInsect(2, "firefly", 121, 121, 99999));

        var store = new SaveStore(SaveDir);
        store.Save(world, Db.Hash);

        // Inspect raw world.json.gz: schema v8, museum stores ONLY donated_ids + claimed_rewards (no derived fields)
        var worldJson = ReadWorldJson(SaveDir);
        Assert.Equal(8, worldJson["schema_version"]!.GetValue<int>());
        var m3b = worldJson["m3b"]!.AsObject();
        Assert.Equal(12, m3b["seal"]!["sardines_given"]!.GetValue<int>());
        var museumObj = m3b["museum"]!.AsObject();
        Assert.NotNull(museumObj["donated_ids"]);
        Assert.NotNull(museumObj["claimed_rewards"]);
        Assert.Null(museumObj["wings"]);
        Assert.Null(museumObj["vitrines"]);
        Assert.Null(m3b["transient_insects"]);

        // Reload and verify all M3b state persists, while TransientInsects is empty
        var loaded = store.Load().World;
        Assert.Equal(12, loaded.Seal.SardinesGiven);
        Assert.Equal([5, 10], loaded.Seal.ClaimedMilestones.ToArray());
        Assert.Equal(["ammonite_fossil"], loaded.Museum.DonatedIds.ToArray());
        Assert.Equal(["fossils:10", "fossils:25"], loaded.Museum.ClaimedRewards.ToArray());
        Assert.Equal(["chicken"], loaded.UnlockedLivestock.ToArray());

        var loadedChicken = Assert.Single(LivestockSystem.All(loaded));
        var lcs = LivestockSystem.GetState(loadedChicken);
        Assert.Equal("chicken", lcs.Species);
        Assert.True(lcs.Rare);
        Assert.Equal(2, lcs.StoredProduce);
        Assert.Equal(12345, lcs.FedTicksRemaining);
        Assert.Equal(coop.Id.Value, lcs.PenId);

        var loadedPlayer = loaded.Entities.Single(e => e.Kind == "player");
        Assert.Equal("lantern_beetle", MountRules.GetMounted(loadedPlayer));
        Assert.Equal(["lantern_beetle"], MountRules.GetUnlockedMounts(loadedPlayer).ToArray());

        Assert.Empty(loaded.TransientInsects);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void SaveOlderThanV8_IsRefusedWithSaveException_AndFilesLeftUntouched(int oldVersion)
    {
        new SaveStore(SaveDir, new SaveMigrator(oldVersion)).Save(new World(), "h");
        Assert.Equal(oldVersion, ReadWorldJson(SaveDir)["schema_version"]!.GetValue<int>());

        var before = Snapshot();
        var store = new SaveStore(SaveDir);
        var expected = $"Save at {SaveDir} uses schema v{oldVersion}, older than v{SaveFormat.CurrentVersion}, and cannot be loaded. "
            + "The files were left untouched; choose another save path to start a new world.";

        Assert.Equal(expected, Assert.Throws<SaveException>(() => store.Load()).Message);
        Assert.Equal(expected, Assert.Throws<SaveException>(() => store.Save(new World(), "h")).Message);
        Assert.Equal(before, Snapshot());
    }

    private List<string> Snapshot() =>
        Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(_dir, p) + (File.Exists(p) ? ":" + Convert.ToHexString(File.ReadAllBytes(p)) : "/"))
            .ToList();

    private static JsonObject ReadWorldJson(string path)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(path, SaveFormat.WorldFile)), CompressionMode.Decompress);
        return JsonNode.Parse(gz)!.AsObject();
    }
}
