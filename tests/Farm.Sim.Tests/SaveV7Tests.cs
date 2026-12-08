using System.IO.Compression;
using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Save;

namespace Farm.Sim.Tests;

/// <summary>Save v7 (ADR-008 §7): <c>world_seed</c>, and refusal of v6 and older saves without touching anything on disk.</summary>
public sealed class SaveV7Tests : IDisposable
{
    private readonly string _dir = TestPaths.NewTempDir();
    private string SaveDir => Path.Combine(_dir, "save");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void WorldSeed_RoundTrips()
    {
        var store = new SaveStore(SaveDir);
        store.Save(new World { Seed = 18446744073709551615UL }, "h");

        Assert.Equal(18446744073709551615UL, ReadWorldJson(SaveDir)["world_seed"]!.GetValue<ulong>());
        Assert.Equal(18446744073709551615UL, store.Load().World.Seed);
    }

    [Fact]
    public void PlayerMasteriesXpAndRollCounter_RoundTripInV7_WithoutDerivedFields()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        var world = new World { Seed = 987654321UL };
        var player = world.Spawn("player", null, 12, 14);
        var worker = Workers.Spawn(world, db, "treant", 13, 14);

        PlayerMasteries.AddXp(db, player, MasteryIds.Farming, 450);
        PlayerMasteries.AddXp(db, player, MasteryIds.Mining, 700);
        PlayerMasteries.AddXp(db, worker, MasteryIds.Farming, 500); // ignored for workers
        PlayerMasteries.RollChance(world, player, 0.5, MasteryRollSalts.DoubleOre);
        PlayerMasteries.RollChance(world, player, 0.5, MasteryRollSalts.DoubleOre);
        Assert.Equal(2UL, PlayerMasteries.GetRollCounter(player));

        var store = new SaveStore(SaveDir);
        store.Save(world, db.Hash);

        // Inspect raw saved JSON: only raw XP and roll counter, zero derived fields, zero worker mastery data.
        var entities = ReadEntitiesJson(SaveDir);
        var savedPlayer = entities.Single(e => e!["kind"]!.GetValue<string>() == "player")!.AsObject();
        var playerData = savedPlayer["data"]!.AsObject();
        var masteriesObj = playerData[PlayerMasteries.DataKey]!.AsObject();
        Assert.Equal(450, masteriesObj[MasteryIds.Farming]!.GetValue<int>());
        Assert.Equal(700, masteriesObj[MasteryIds.Mining]!.GetValue<int>());
        Assert.Equal(2UL, playerData[PlayerMasteries.RollCounterKey]!.GetValue<ulong>());
        Assert.Null(playerData["levels"]);
        Assert.Null(playerData["bonuses"]);
        Assert.Null(playerData["unlocks"]);

        var savedWorker = entities.Single(e => e!["kind"]!.GetValue<string>() == Workers.EntityKind)!.AsObject();
        Assert.Null(savedWorker["data"]?[PlayerMasteries.DataKey]);
        Assert.Null(savedWorker["data"]?[PlayerMasteries.RollCounterKey]);

        // Reload and verify deterministic roll sequence continues seamlessly from counter == 2.
        var reloaded = store.Load().World;
        var loadedPlayer = reloaded.Entities.Single(e => e.Kind == "player");
        Assert.Equal(450, PlayerMasteries.GetXp(loadedPlayer, MasteryIds.Farming));
        Assert.Equal(700, PlayerMasteries.GetXp(loadedPlayer, MasteryIds.Mining));
        Assert.Equal(2UL, PlayerMasteries.GetRollCounter(loadedPlayer));

        var expectedNext = PlayerMasteries.RollChance(world, player, 0.5, MasteryRollSalts.DoubleOre);
        var loadedNext = PlayerMasteries.RollChance(reloaded, loadedPlayer, 0.5, MasteryRollSalts.DoubleOre);
        Assert.Equal(expectedNext, loadedNext);
        Assert.Equal(3UL, PlayerMasteries.GetRollCounter(loadedPlayer));
    }

    [Fact]
    public void WorkerCarryingFineDish_SurvivesSaveLoadWithQuality()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        var world = new World { Seed = 42UL };
        var worker = Workers.Spawn(world, db, "cobble_golem", 10, 10);
        var ws = Workers.GetState(worker);
        ws.Carry = new Farm.Sim.Stations.ItemStack("sunberry_tart", 1, CookingQualities.FineTag);
        Workers.SetState(worker, ws);

        var store = new SaveStore(SaveDir);
        store.Save(world, db.Hash);

        var reloaded = store.Load().World;
        var loadedWorker = reloaded.Entities.Single(e => e.Kind == Workers.EntityKind);
        var loadedCarry = Workers.GetState(loadedWorker).Carry;
        Assert.NotNull(loadedCarry);
        Assert.Equal("sunberry_tart", loadedCarry.Item);
        Assert.Equal(1, loadedCarry.N);
        Assert.Equal(CookingQualities.FineTag, loadedCarry.Quality);
    }

    [Fact]
    public void GoldenV3Save_IsRefused_AndLeftUntouched()
    {
        var golden = Path.Combine(TestPaths.RepoRoot, "tests", "Farm.Sim.Tests", "Golden", "save_m1_v3");
        foreach (var f in Directory.GetFiles(golden, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(SaveDir, Path.GetRelativePath(golden, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }

        AssertRefusedUntouched(3);
    }

    [Fact]
    public void V7Save_IsRefused_AndLeftUntouched()
    {
        WriteSaveAtVersion(SaveDir, 7);
        AssertRefusedUntouched(7);
    }

    [Fact]
    public void V6Save_IsRefused_AndStaleStagingSurvives()
    {
        WriteSaveAtVersion(SaveDir, 6);
        Directory.CreateDirectory(SaveDir + ".staging");
        File.WriteAllText(Path.Combine(SaveDir + ".staging", "leftover"), "x");

        AssertRefusedUntouched(6);
        Assert.True(File.Exists(Path.Combine(SaveDir + ".staging", "leftover")));
    }

    [Fact]
    public void V6SaveOnlyInOld_IsRefused_AndNotRestored()
    {
        WriteSaveAtVersion(SaveDir, 6);
        Directory.Move(SaveDir, SaveDir + ".old");

        AssertRefusedUntouched(6);
        Assert.False(Directory.Exists(SaveDir));
    }

    private void AssertRefusedUntouched(int version)
    {
        var before = Snapshot();
        var store = new SaveStore(SaveDir);
        var expected = $"Save at {SaveDir} uses schema v{version}, older than v{SaveFormat.CurrentVersion}, and cannot be loaded. "
            + "The files were left untouched; choose another save path to start a new world.";

        Assert.Equal(expected, Assert.Throws<SaveException>(() => store.Load()).Message);
        Assert.Equal(expected, Assert.Throws<SaveException>(() => store.Save(new World(), "h")).Message);
        Assert.Equal(before, Snapshot());
    }

    /// <summary>Every directory and file (with its bytes) under the temp dir, so new siblings like <c>.backups</c> show up too.</summary>
    private List<string> Snapshot() =>
        Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(_dir, p) + (File.Exists(p) ? ":" + Convert.ToHexString(File.ReadAllBytes(p)) : "/"))
            .ToList();

    private static void WriteSaveAtVersion(string path, int version)
    {
        new SaveStore(path, new SaveMigrator(version)).Save(new World(), "h");
        Assert.Equal(version, ReadWorldJson(path)["schema_version"]!.GetValue<int>());
    }

    private static JsonObject ReadWorldJson(string path)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(path, SaveFormat.WorldFile)), CompressionMode.Decompress);
        return JsonNode.Parse(gz)!.AsObject();
    }

    private static JsonArray ReadEntitiesJson(string path)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(path, SaveFormat.EntitiesFile)), CompressionMode.Decompress);
        return JsonNode.Parse(gz)!.AsObject()["entities"]!.AsArray();
    }
}
