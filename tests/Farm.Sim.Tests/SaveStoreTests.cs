using System.IO.Compression;
using System.Text.Json.Nodes;
using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Save;

namespace Farm.Sim.Tests;

public sealed class SaveStoreTests : IDisposable
{
    private readonly string _dir = TestPaths.NewTempDir();
    private string SaveDir => Path.Combine(_dir, "save");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static World SampleWorld()
    {
        var w = new World();
        w.SetTile(0, 0, new Tile(1, 0));
        w.SetTile(17, 33, new Tile(7, Tile.IndoorFlag));
        w.SetTile(255, 255, new Tile(65535, 255));
        w.Clock.Advance(31_337);
        w.Treasury = 1234;
        w.Tech.Add("town_ledger");
        w.Ledger.Add(new LedgerEntry(100, "produced", "5 flour"));
        var worker = w.Spawn("worker", "treant", 12, 40);
        worker.Data = new JsonObject { ["name"] = "Moss", ["age_days"] = 3, ["need"] = new JsonObject { ["food"] = 0.8 } };
        w.Spawn("station", "mill", 20, 20);
        var gone = w.Spawn("station", "well", 5, 5);
        w.RemoveEntity(gone.Id); // leaves a gap, next id must survive the round trip
        return w;
    }

    [Fact]
    public void RoundTrip_PreservesEverything()
    {
        var original = SampleWorld();
        var store = new SaveStore(SaveDir);
        store.Save(original, "hash123");

        var loaded = new SaveStore(SaveDir).Load();
        var w = loaded.World;
        Assert.Equal("hash123", loaded.ContentHash);
        Assert.Equal((original.Clock.Day, original.Clock.TickOfDay, original.Clock.TickCount), (w.Clock.Day, w.Clock.TickOfDay, w.Clock.TickCount));
        Assert.Equal(1234, w.Treasury);
        Assert.Equal(["town_ledger"], w.Tech.ToArray());
        Assert.Equal(original.Ledger, w.Ledger);
        Assert.Equal(new Tile(1, 0), w.GetTile(0, 0));
        Assert.True(w.GetTile(17, 33).Indoor);
        Assert.Equal(new Tile(65535, 255), w.GetTile(255, 255));
        Assert.Equal(3, w.ChunkCount);
        Assert.Equal(2, w.EntityCount);
        Assert.Equal(original.Ids.Next, w.Ids.Next);

        var worker = w.Entities.First(e => e.Kind == "worker");
        Assert.Equal((1UL, "treant", 12, 40), (worker.Id.Value, worker.Def, worker.X, worker.Y));
        Assert.Equal("Moss", worker.Data!["name"]!.GetValue<string>());
        Assert.Equal(0.8, worker.Data["need"]!["food"]!.GetValue<double>());
        Assert.True(w.Spawn("x", null, 0, 0).Id.Value > original.Ids.Next - 1); // allocator continues
    }

    [Fact]
    public void Save_IsDeterministic()
    {
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        var second = Path.Combine(_dir, "save2");
        new SaveStore(second).Save(SampleWorld(), "h");
        foreach (var rel in new[] { "world.json.gz", "entities.json.gz", Path.Combine("chunks", "0_0.bin") })
            Assert.Equal(File.ReadAllBytes(Path.Combine(SaveDir, rel)), File.ReadAllBytes(Path.Combine(second, rel)));
    }

    [Fact]
    public void Layout_MatchesAdr002()
    {
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        Assert.True(File.Exists(Path.Combine(SaveDir, "world.json.gz")));
        Assert.True(File.Exists(Path.Combine(SaveDir, "entities.json.gz")));
        Assert.Equal(new[] { "0_0.bin", "15_15.bin", "1_2.bin" }.Order(), Directory.GetFiles(Path.Combine(SaveDir, "chunks")).Select(f => Path.GetFileName(f)!).Order());
        Assert.Equal(SaveFormat.CurrentVersion, ReadWorldJson()["schema_version"]!.GetValue<int>());
    }

    [Fact]
    public void EmptyWorld_RoundTrips()
    {
        new SaveStore(SaveDir).Save(new World(), "");
        var w = new SaveStore(SaveDir).Load().World;
        Assert.Equal(0, w.ChunkCount);
        Assert.Equal(0, w.EntityCount);
        Assert.Equal(1, w.Clock.Day);
    }

    [Fact]
    public void Save_LeavesNoTempFiles_AndAtomicallyReplaces()
    {
        var store = new SaveStore(SaveDir);
        var w = SampleWorld();
        store.Save(w, "h");
        w.Treasury = 99;
        store.Save(w, "h");
        Assert.Empty(Directory.EnumerateFiles(SaveDir, "*.tmp", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(SaveDir + ".staging"));
        Assert.False(Directory.Exists(SaveDir + ".old"));
        Assert.Equal(99, store.Load().World.Treasury);
    }

    [Fact]
    public void LeftoverTempFile_FromCrashedWrite_IsIgnoredAndCleaned()
    {
        var store = new SaveStore(SaveDir);
        store.Save(SampleWorld(), "h");
        File.WriteAllText(Path.Combine(SaveDir, "world.json.gz.tmp"), "garbage");
        Assert.Equal(1234, store.Load().World.Treasury);
        store.Save(SampleWorld(), "h");
        Assert.False(File.Exists(Path.Combine(SaveDir, "world.json.gz.tmp")));
    }

    [Fact]
    public void ClearedChunks_AreRemovedFromDisk()
    {
        var store = new SaveStore(SaveDir);
        var w = SampleWorld();
        store.Save(w, "h");
        w.SetTile(255, 255, default);
        store.Save(w, "h");
        Assert.False(File.Exists(Path.Combine(SaveDir, "chunks", "15_15.bin")));
        Assert.Equal(2, store.Load().World.ChunkCount);
    }

    // ---- crash consistency ----

    private sealed class SimulatedCrash : Exception;

    private static World NewerWorld()
    {
        var w = SampleWorld();
        w.SetTile(100, 100, new Tile(9, 0)); // extra chunk
        w.SetTile(0, 0, new Tile(2, 0));     // changed chunk
        w.Clock.Advance(5_000);
        w.Treasury = 777;
        w.Spawn("station", "oven", 30, 30);
        return w;
    }

    private static void AssertIsOldSave(World w)
    {
        Assert.Equal(1234, w.Treasury);
        Assert.Equal(new Tile(1, 0), w.GetTile(0, 0));
        Assert.Equal(default, w.GetTile(100, 100));
        Assert.Equal(3, w.ChunkCount);
        Assert.Equal(2, w.EntityCount);
        Assert.Equal(31_337 + 0, w.Clock.TickCount);
    }

    private static void AssertIsNewSave(World w)
    {
        Assert.Equal(777, w.Treasury);
        Assert.Equal(new Tile(2, 0), w.GetTile(0, 0));
        Assert.Equal(new Tile(9, 0), w.GetTile(100, 100));
        Assert.Equal(4, w.ChunkCount);
        Assert.Equal(3, w.EntityCount);
        Assert.Equal(36_337, w.Clock.TickCount);
    }

    [Fact]
    public void CrashAtAnyPoint_LoadsCompleteOldOrCompleteNewSave_NeverMixed()
    {
        // First discover every checkpoint a save passes through.
        var stages = new List<string>();
        var probeDir = Path.Combine(_dir, "probe");
        var probe = new SaveStore(probeDir, options: new SaveStoreOptions { Checkpoint = stages.Add });
        probe.Save(SampleWorld(), "old");
        stages.Clear();
        probe.Save(NewerWorld(), "new");
        Assert.Contains("live-to-old", stages);
        Assert.Contains("staging-to-live", stages);
        Assert.True(stages.Count(s => s.StartsWith("staged:chunks/")) >= 4);

        foreach (var crashAt in stages)
        {
            var dir = Path.Combine(_dir, "crash_" + crashAt.Replace(':', '_').Replace('/', '_'));
            new SaveStore(dir).Save(SampleWorld(), "old");

            var crashing = new SaveStore(dir, options: new SaveStoreOptions { Checkpoint = s => { if (s == crashAt) throw new SimulatedCrash(); } });
            Assert.Throws<SimulatedCrash>(() => crashing.Save(NewerWorld(), "new"));

            // A fresh process (no hook) must see an intact, internally consistent save.
            var loaded = new SaveStore(dir).Load();
            var committed = crashAt is "staging-to-live" or "done";
            if (committed) { AssertIsNewSave(loaded.World); Assert.Equal("new", loaded.ContentHash); }
            else { AssertIsOldSave(loaded.World); Assert.Equal("old", loaded.ContentHash); }

            // And the store keeps working afterwards.
            new SaveStore(dir).Save(NewerWorld(), "new");
            AssertIsNewSave(new SaveStore(dir).Load().World);
            Assert.False(Directory.Exists(dir + ".staging"));
            Assert.False(Directory.Exists(dir + ".old"));
        }
    }

    [Fact]
    public void InterruptedSwap_LiveMissingOldPresent_IsRecoveredOnLoad()
    {
        var store = new SaveStore(SaveDir);
        store.Save(SampleWorld(), "old");
        Directory.Move(SaveDir, SaveDir + ".old"); // died between the two renames
        Assert.True(store.Exists);
        AssertIsOldSave(new SaveStore(SaveDir).Load().World);
        Assert.True(Directory.Exists(SaveDir));
        Assert.False(Directory.Exists(SaveDir + ".old"));
    }

    [Fact]
    public void FirstSaveCrash_LeavesNoSave_ThenSucceeds()
    {
        var crashing = new SaveStore(SaveDir, options: new SaveStoreOptions { Checkpoint = s => { if (s == "staged:world.json.gz") throw new SimulatedCrash(); } });
        Assert.Throws<SimulatedCrash>(() => crashing.Save(SampleWorld(), "h"));
        Assert.False(new SaveStore(SaveDir).Exists);
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        AssertIsOldSave(new SaveStore(SaveDir).Load().World);
    }

    [Fact]
    public void DaysPerSeason_IsSavedAndCanBeOverriddenByContent()
    {
        new SaveStore(SaveDir).Save(new World(10), "h");
        Assert.Equal(10, new SaveStore(SaveDir).Load().World.Clock.DaysPerSeason);
        Assert.Equal(7, new SaveStore(SaveDir).Load(daysPerSeason: 7).World.Clock.DaysPerSeason);
    }

    // ---- backups ----

    [Fact]
    public void FirstSave_CreatesNoBackup_SecondCreatesOne()
    {
        var store = new SaveStore(SaveDir);
        var w = SampleWorld();
        store.Save(w, "h");
        Assert.False(Directory.Exists(Path.Combine(_dir, "save.backups")));
        w.Treasury = 5;
        store.Save(w, "h");
        var backup = Path.Combine(_dir, "save.backups", "000001");
        Assert.True(File.Exists(Path.Combine(backup, "world.json.gz")));
        Assert.True(File.Exists(Path.Combine(backup, "chunks", "0_0.bin")));
        // the backup is itself a loadable save holding the previous state
        Assert.Equal(1234, new SaveStore(backup).Load().World.Treasury);
    }

    [Fact]
    public void Backups_RollOverAtLimit_KeepingNewest()
    {
        var store = new SaveStore(SaveDir, options: new SaveStoreOptions { MaxBackups = 3 });
        var w = new World();
        for (var i = 0; i < 8; i++) { w.Treasury = i; store.Save(w, "h"); }
        var names = Directory.GetDirectories(Path.Combine(_dir, "save.backups")).Select(d => Path.GetFileName(d)!).Order().ToArray();
        Assert.Equal(["000005", "000006", "000007"], names);
        Assert.Equal(6, new SaveStore(Path.Combine(_dir, "save.backups", "000007")).Load().World.Treasury); // state before last save
    }

    // ---- migrations ----

    private sealed class RenameTreasuryMigration : ISaveMigration
    {
        public int FromVersion => 1;
        public void Migrate(SaveDocument doc)
        {
            // v1 stored "treasury"; v2 stores "treasury" doubled as a stand-in for a real shape change,
            // and adds a worker field in entities.
            doc.World["treasury"] = doc.World["treasury"]!.GetValue<long>() * 2;
            foreach (var e in doc.Entities["entities"]!.AsArray())
                e!["data"] ??= new JsonObject();
        }
    }

    private sealed class SecondMigration : ISaveMigration
    {
        public int FromVersion => 2;
        public void Migrate(SaveDocument doc) => doc.World["treasury"] = doc.World["treasury"]!.GetValue<long>() + 1;
    }

    [Fact]
    public void OldVersionSave_IsMigratedThroughOrderedPipeline()
    {
        new SaveStore(SaveDir, new SaveMigrator(1)).Save(SampleWorld(), "h"); // writes schema v1
        Assert.Equal(1, ReadWorldJson()["schema_version"]!.GetValue<int>());

        var migrator = new SaveMigrator(3, [new SecondMigration(), new RenameTreasuryMigration()]); // registration order is irrelevant
        var w = new SaveStore(SaveDir, migrator).Load().World;
        Assert.Equal(1234 * 2 + 1, w.Treasury); // v1->v2 ran before v2->v3
        Assert.All(w.Entities, e => Assert.NotNull(e.Data));
    }

    [Fact]
    public void Migrated_SaveIsWrittenAtCurrentVersion()
    {
        new SaveStore(SaveDir, new SaveMigrator(1)).Save(SampleWorld(), "h");
        var migrator = new SaveMigrator(2, [new RenameTreasuryMigration()]);
        var store = new SaveStore(SaveDir, migrator);
        store.Save(store.Load().World, "h");
        Assert.Equal(2, ReadWorldJson()["schema_version"]!.GetValue<int>());
        Assert.Equal(2468, new SaveStore(SaveDir, migrator).Load().World.Treasury);
    }

    [Fact]
    public void MissingMigrationStep_Fails()
    {
        new SaveStore(SaveDir, new SaveMigrator(1)).Save(SampleWorld(), "h");
        var ex = Assert.Throws<SaveException>(() => new SaveStore(SaveDir, new SaveMigrator(3, [new SecondMigration()])).Load());
        Assert.Contains("No migration registered from schema v1", ex.Message);
    }

    [Fact]
    public void NewerSave_IsRejected()
    {
        var store = new SaveStore(SaveDir, new SaveMigrator(SaveFormat.CurrentVersion + 1));
        store.Save(new World(), "h");
        var ex = Assert.Throws<SaveException>(() => new SaveStore(SaveDir).Load());
        Assert.Contains("newer", ex.Message);
    }

    [Fact]
    public void DuplicateMigrations_AreRejected() =>
        Assert.Throws<ArgumentException>(() => new SaveMigrator(3, [new RenameTreasuryMigration(), new RenameTreasuryMigration()]));

    // ---- corruption ----

    [Fact]
    public void MissingChunkFile_Fails()
    {
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        File.Delete(Path.Combine(SaveDir, "chunks", "0_0.bin"));
        Assert.Throws<SaveException>(() => new SaveStore(SaveDir).Load());
    }

    [Fact]
    public void CorruptChunk_Fails()
    {
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        File.WriteAllBytes(Path.Combine(SaveDir, "chunks", "0_0.bin"), [1, 2, 3]);
        Assert.Throws<SaveException>(() => new SaveStore(SaveDir).Load());
    }

    [Fact]
    public void ChunkWithWrongCoordinate_Fails()
    {
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        File.Copy(Path.Combine(SaveDir, "chunks", "0_0.bin"), Path.Combine(SaveDir, "chunks", "1_2.bin"), overwrite: true);
        Assert.Throws<SaveException>(() => new SaveStore(SaveDir).Load());
    }

    [Fact]
    public void GarbageWorldFile_FailsAsSaveException()
    {
        new SaveStore(SaveDir).Save(SampleWorld(), "h");
        File.WriteAllText(Path.Combine(SaveDir, "world.json.gz"), "not gzip");
        Assert.Throws<SaveException>(() => new SaveStore(SaveDir).Load());
    }

    [Fact]
    public void Load_WithoutSave_Throws() => Assert.Throws<FileNotFoundException>(() => new SaveStore(SaveDir).Load());

    [Fact]
    public void ChunkCodec_RoundTrips()
    {
        var c = new Chunk();
        c.Set(15, 15, new Tile(9, 1));
        var (coord, back) = ChunkCodec.Decode(ChunkCodec.Encode(new ChunkCoord(3, 4), c));
        Assert.Equal(new ChunkCoord(3, 4), coord);
        Assert.Equal(new Tile(9, 1), back.Get(15, 15));
        Assert.Equal(ChunkCodec.FileSize, ChunkCodec.Encode(coord, back).Length);
    }

    // ---- M2.5 keepsakes: schema v6 (keepsake_item on workers) ----

    [Fact]
    public void V5Save_LoadsWithNoKeepsakeHeld()
    {
        // A v5 worker has no keepsake_item field at all; the v5->v6 step leaves it absent, which reads as null.
        new SaveStore(SaveDir, new SaveMigrator(5)).Save(SampleWorld(), "h");
        Assert.Equal(5, ReadWorldJson()["schema_version"]!.GetValue<int>());

        var worker = new SaveStore(SaveDir).Load().World.Entities.Single(e => e.Kind == "worker");
        Assert.False(worker.Data!.ContainsKey("keepsake_item"));
        Assert.Null(Workers.GetState(worker).KeepsakeItem);
    }

    [Fact]
    public void HeldKeepsake_SurvivesSaveRoundTrip()
    {
        var w = new World();
        var worker = w.Spawn("worker", "treant", 3, 4);
        Workers.SetState(worker, new WorkerState { Species = "treant", StageId = "sapling", KeepsakeItem = "copper_bar" });
        new SaveStore(SaveDir).Save(w, "h");

        var loaded = new SaveStore(SaveDir).Load().World.Entities.Single(e => e.Kind == "worker");
        Assert.Equal("copper_bar", Workers.GetState(loaded).KeepsakeItem);
    }

    private JsonObject ReadWorldJson()
    {
        using var fs = File.OpenRead(Path.Combine(SaveDir, "world.json.gz"));
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        return (JsonObject)JsonNode.Parse(gz)!;
    }
}
