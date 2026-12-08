using System.IO.Compression;
using System.Text.Json.Nodes;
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
    public void V6Save_IsRefused_AndStaleStagingSurvives()
    {
        WriteV6Save(SaveDir);
        Directory.CreateDirectory(SaveDir + ".staging");
        File.WriteAllText(Path.Combine(SaveDir + ".staging", "leftover"), "x");

        AssertRefusedUntouched(6);
        Assert.True(File.Exists(Path.Combine(SaveDir + ".staging", "leftover")));
    }

    [Fact]
    public void V6SaveOnlyInOld_IsRefused_AndNotRestored()
    {
        WriteV6Save(SaveDir);
        Directory.Move(SaveDir, SaveDir + ".old");

        AssertRefusedUntouched(6);
        Assert.False(Directory.Exists(SaveDir));
    }

    private void AssertRefusedUntouched(int version)
    {
        var before = Snapshot();
        var store = new SaveStore(SaveDir);
        var expected = $"Save at {SaveDir} uses schema v{version}, older than v7, and cannot be loaded. "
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

    private static void WriteV6Save(string path)
    {
        new SaveStore(path, new SaveMigrator(6)).Save(new World(), "h");
        Assert.Equal(6, ReadWorldJson(path)["schema_version"]!.GetValue<int>());
    }

    private static JsonObject ReadWorldJson(string path)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(path, SaveFormat.WorldFile)), CompressionMode.Decompress);
        return JsonNode.Parse(gz)!.AsObject();
    }
}
