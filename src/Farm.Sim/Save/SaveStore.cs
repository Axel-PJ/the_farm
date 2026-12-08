using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Farm.Sim.Save;

public sealed record SaveStoreOptions
{
    /// <summary>Number of previous saves kept under <c>backups/</c>.</summary>
    public int MaxBackups { get; init; } = 5;

    /// <summary>
    /// Test seam: invoked at each step of <see cref="SaveStore.Save"/> ("staged:&lt;file&gt;", "backup", "live-to-old", "staging-to-live", "done").
    /// Throwing from it simulates a crash at that point.
    /// </summary>
    public Action<string>? Checkpoint { get; init; }
}

public sealed record LoadedSave(World World, string ContentHash);

/// <summary>
/// Server-only versioned save directory (ADR-002):
/// <c>world.json.gz</c> (meta, clock, treasury, tech, ledger), <c>chunks/x_y.bin</c>, <c>entities.json.gz</c>.
/// <para>
/// Crash consistency: a save is written completely (all chunks, entities, world) into a sibling staging directory
/// <c>&lt;path&gt;.staging</c>, then swapped in with directory renames: live -> <c>&lt;path&gt;.old</c>, staging -> live, delete old.
/// A crash at any point leaves either the complete previous save or the complete new save; files from the two are never mixed.
/// If the process dies between the two renames (live missing, <c>.old</c> present) the next <see cref="Load"/>/<see cref="Save"/>
/// restores <c>.old</c> as the live save.
/// </para>
/// <para>
/// The previous save is first copied into the rolling backups at <c>&lt;path&gt;.backups/NNNNNN/</c> (a sibling, so it survives the swap).
/// </para>
/// <para>
/// A save older than the current version with no migration path is refused by both <see cref="Load"/> and <see cref="Save"/>
/// before anything on disk is renamed, deleted or written (ADR-008 §7).
/// </para>
/// </summary>
public sealed partial class SaveStore(string path, SaveMigrator? migrator = null, SaveStoreOptions? options = null)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
    };

    private readonly SaveMigrator _migrator = migrator ?? SaveMigrator.Default;
    private readonly SaveStoreOptions _options = options ?? new();

    public string Path { get; } = path;
    public string StagingPath => Path.TrimEnd('/', '\\') + ".staging";
    public string OldPath => Path.TrimEnd('/', '\\') + ".old";
    public string BackupsPath => Path.TrimEnd('/', '\\') + ".backups";
    public bool Exists => File.Exists(System.IO.Path.Combine(Path, SaveFormat.WorldFile)) || File.Exists(System.IO.Path.Combine(OldPath, SaveFormat.WorldFile));

    // ---- save ----

    public void Save(World world, string contentHash)
    {
        RefuseObsoleteSave();
        RecoverInterruptedSwap();
        var staging = StagingPath;
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        var chunksDir = System.IO.Path.Combine(staging, SaveFormat.ChunksDir);
        Directory.CreateDirectory(chunksDir);

        var chunkNames = new List<string>();
        foreach (var (coord, chunk) in world.NonEmptyChunks())
        {
            var name = $"{coord}.bin";
            chunkNames.Add(name);
            WriteFile(System.IO.Path.Combine(chunksDir, name), ChunkCodec.Encode(coord, chunk));
            Check($"staged:chunks/{name}");
        }

        var entities = new EntitiesFile
        {
            SchemaVersion = _migrator.CurrentVersion,
            Entities = world.Entities.Select(e => new EntityDto(e.Id, e.Kind, e.Def, e.X, e.Y, (JsonObject?)e.Data?.DeepClone())).ToList(),
        };
        WriteFile(System.IO.Path.Combine(staging, SaveFormat.EntitiesFile), Gzip(JsonSerializer.SerializeToUtf8Bytes(entities, Json)));
        Check($"staged:{SaveFormat.EntitiesFile}");

        var meta = new WorldFile
        {
            SchemaVersion = _migrator.CurrentVersion,
            ContentHash = contentHash,
            WorldSeed = world.Seed,
            Clock = new ClockDto(world.Clock.Day, world.Clock.TickOfDay, world.Clock.TickCount),
            DaysPerSeason = world.Clock.DaysPerSeason,
            Treasury = world.Treasury,
            Tech = world.Tech.ToList(),
            Contracts = world.Contracts.Completed.ToList(),
            Ledger = world.Ledger.ToList(),
            LedgerCursor = world.LedgerCursor,
            NextEntityId = world.Ids.Next,
            Chunks = chunkNames,
            M2 = new M2Dto
            {
                Favors = world.Favors.Open.ToDictionary(kv => kv.Key, kv => new FavorDto(new(kv.Value.Delivered), [.. kv.Value.Contributors])),
            },
            M3b = new M3bDto
            {
                Seal = new SealDto(world.Seal.SardinesGiven, world.Seal.ClaimedMilestones.ToList()),
                Museum = new MuseumDto(world.Museum.DonatedIds.ToList(), world.Museum.ClaimedRewards.ToList()),
                UnlockedLivestock = world.UnlockedLivestock.ToList(),
            },
        };
        WriteFile(System.IO.Path.Combine(staging, SaveFormat.WorldFile), Gzip(JsonSerializer.SerializeToUtf8Bytes(meta, Json)));
        Check($"staged:{SaveFormat.WorldFile}");

        if (Exists) { Backup(); Check("backup"); }

        // Swap: live -> old, staging -> live, delete old. See the class remarks for the recovery rule.
        var parent = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        if (Directory.Exists(Path))
        {
            Directory.Move(Path, OldPath);
            Check("live-to-old");
        }
        Directory.Move(staging, Path);
        Check("staging-to-live");
        if (Directory.Exists(OldPath)) Directory.Delete(OldPath, true);
        Check("done");
    }

    private void Check(string stage) => _options.Checkpoint?.Invoke(stage);

    /// <summary>
    /// Read-only: must run before <see cref="RecoverInterruptedSwap"/>, which renames and deletes directories.
    /// An unreadable version is left to the normal load/save paths.
    /// </summary>
    private void RefuseObsoleteSave()
    {
        var file = System.IO.Path.Combine(Path, SaveFormat.WorldFile);
        if (!File.Exists(file)) file = System.IO.Path.Combine(OldPath, SaveFormat.WorldFile);
        if (!File.Exists(file)) return;

        int version;
        try
        {
            if (ReadJson(file)["schema_version"] is not { } node) return;
            version = node.GetValue<int>();
        }
        catch (Exception ex) when (ex is SaveException or JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            return;
        }

        if (version < _migrator.CurrentVersion && !_migrator.CanMigrate(version))
            throw new SaveException($"Save at {Path} uses schema v{version}, older than v{_migrator.CurrentVersion}, and cannot be loaded. The files were left untouched; choose another save path to start a new world.");
    }

    /// <summary>
    /// Heals leftovers of an interrupted <see cref="Save"/>: live missing + <c>.old</c> present => restore <c>.old</c>;
    /// both present => swap completed, drop <c>.old</c>. A stale staging directory is always discarded.
    /// </summary>
    private void RecoverInterruptedSwap()
    {
        var live = Directory.Exists(Path) && File.Exists(System.IO.Path.Combine(Path, SaveFormat.WorldFile));
        if (Directory.Exists(OldPath))
        {
            if (live) Directory.Delete(OldPath, true);
            else
            {
                if (Directory.Exists(Path)) Directory.Delete(Path, true);
                Directory.Move(OldPath, Path);
            }
        }
        if (Directory.Exists(StagingPath)) Directory.Delete(StagingPath, true);
    }

    // ---- load ----

    /// <param name="daysPerSeason">Content-provided season length; overrides the value stored in the save when given.</param>
    public LoadedSave Load(int? daysPerSeason = null)
    {
        RefuseObsoleteSave();
        RecoverInterruptedSwap();
        if (!Exists) throw new FileNotFoundException($"No save found at {Path}.");
        try
        {
            var doc = ReadDocument();
            _migrator.Migrate(doc);
            return Bind(doc, daysPerSeason);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new SaveException($"Save at {Path} is corrupt: {ex.Message}", ex);
        }
    }

    private SaveDocument ReadDocument()
    {
        var world = ReadJson(System.IO.Path.Combine(Path, SaveFormat.WorldFile));
        var entities = ReadJson(System.IO.Path.Combine(Path, SaveFormat.EntitiesFile));
        var chunks = new Dictionary<ChunkCoord, byte[]>();
        var chunkNames = world["chunks"]?.AsArray().Select(n => n!.GetValue<string>()).ToList() ?? [];
        foreach (var name in chunkNames)
        {
            var m = ChunkFileName().Match(name);
            if (!m.Success) throw new SaveException($"Invalid chunk file name '{name}'.");
            var coord = new ChunkCoord(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
            var file = System.IO.Path.Combine(Path, SaveFormat.ChunksDir, name);
            if (!File.Exists(file)) throw new SaveException($"Chunk file {name} listed in world.json.gz is missing.");
            chunks[coord] = File.ReadAllBytes(file);
        }
        return new SaveDocument { World = world, Entities = entities, Chunks = chunks };
    }

    private static LoadedSave Bind(SaveDocument doc, int? daysPerSeasonOverride)
    {
        var meta = doc.World.Deserialize<WorldFile>(Json) ?? throw new SaveException("world.json.gz is empty.");
        var ents = doc.Entities.Deserialize<EntitiesFile>(Json) ?? throw new SaveException("entities.json.gz is empty.");

        var world = new World(daysPerSeasonOverride ?? meta.DaysPerSeason);
        world.Clock.Restore(meta.Clock.Day, meta.Clock.TickOfDay, meta.Clock.TickCount);
        world.Seed = meta.WorldSeed;
        world.Treasury = meta.Treasury;
        foreach (var t in meta.Tech) world.Tech.Add(t);
        foreach (var c in meta.Contracts) world.Contracts.Completed.Add(c);
        foreach (var (id, f) in meta.M2.Favors)
        {
            var progress = world.Favors.GetOrAdd(id);
            foreach (var (item, n) in f.Delivered) progress.Delivered[item] = n;
            progress.Contributors.UnionWith(f.Contributors);
        }
        if (meta.M3b is { } m3b)
        {
            world.Seal.SardinesGiven = Math.Max(0, m3b.Seal.SardinesGiven);
            foreach (var m in m3b.Seal.ClaimedMilestones) world.Seal.ClaimedMilestones.Add(m);
            foreach (var d in m3b.Museum.DonatedIds) world.Museum.DonatedIds.Add(d);
            foreach (var r in m3b.Museum.ClaimedRewards) world.Museum.ClaimedRewards.Add(r);
            foreach (var sp in m3b.UnlockedLivestock) world.UnlockedLivestock.Add(sp);
        }
        world.Ledger.AddRange(meta.Ledger);
        world.LedgerCursor = Math.Clamp(meta.LedgerCursor, 0, world.Ledger.Count);

        foreach (var (coordFromName, bytes) in doc.Chunks)
        {
            var (coord, chunk) = ChunkCodec.Decode(bytes);
            if (coord != coordFromName) throw new SaveException($"Chunk file {coordFromName}.bin contains coordinate {coord}.");
            world.SetChunk(coord, chunk);
        }

        ulong maxId = 0;
        foreach (var d in ents.Entities)
        {
            if (!d.Id.IsValid) throw new SaveException("Entity with invalid id 0.");
            if (!World.InBounds(d.X, d.Y)) throw new SaveException($"Entity {d.Id} at ({d.X},{d.Y}) is outside the world.");
            world.AddRestored(new Entity(d.Id, d.Kind, d.Def, d.X, d.Y) { Data = d.Data });
            maxId = Math.Max(maxId, d.Id.Value);
        }
        if (meta.NextEntityId <= maxId) throw new SaveException($"next_entity_id {meta.NextEntityId} is not above the highest entity id {maxId}.");
        world.Ids.Restore(meta.NextEntityId);
        return new LoadedSave(world, meta.ContentHash);
    }

    // ---- backups ----

    private void Backup()
    {
        var root = BackupsPath;
        Directory.CreateDirectory(root);
        var existing = BackupDirs(root);
        var next = existing.Count == 0 ? 1 : existing[^1].Index + 1;
        var dest = System.IO.Path.Combine(root, next.ToString("D6"));
        var staging = dest + ".tmp";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(System.IO.Path.Combine(staging, SaveFormat.ChunksDir));

        foreach (var name in new[] { SaveFormat.WorldFile, SaveFormat.EntitiesFile })
        {
            var src = System.IO.Path.Combine(Path, name);
            if (File.Exists(src)) File.Copy(src, System.IO.Path.Combine(staging, name));
        }
        var chunks = System.IO.Path.Combine(Path, SaveFormat.ChunksDir);
        if (Directory.Exists(chunks))
            foreach (var f in Directory.EnumerateFiles(chunks, "*.bin"))
                File.Copy(f, System.IO.Path.Combine(staging, SaveFormat.ChunksDir, System.IO.Path.GetFileName(f)));
        Directory.Move(staging, dest);

        var all = BackupDirs(root);
        for (var i = 0; i < all.Count - Math.Max(1, _options.MaxBackups); i++) Directory.Delete(all[i].Dir, true);
    }

    private static List<(int Index, string Dir)> BackupDirs(string root) =>
        Directory.EnumerateDirectories(root)
            .Select(d => (Ok: int.TryParse(System.IO.Path.GetFileName(d), out var i) && System.IO.Path.GetFileName(d).Length == 6, Index: int.TryParse(System.IO.Path.GetFileName(d), out var j) ? j : -1, Dir: d))
            .Where(x => x.Ok).OrderBy(x => x.Index).Select(x => (x.Index, x.Dir)).ToList();

    // ---- io helpers ----

    private static void WriteFile(string path, byte[] data)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        fs.Write(data);
        fs.Flush(flushToDisk: true);
    }

    private static byte[] Gzip(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(data);
        return ms.ToArray();
    }

    private static JsonObject ReadJson(string file)
    {
        if (!File.Exists(file)) throw new SaveException($"Missing save file {System.IO.Path.GetFileName(file)}.");
        using var fs = File.OpenRead(file);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        return JsonNode.Parse(gz) as JsonObject ?? throw new SaveException($"{System.IO.Path.GetFileName(file)} is not a JSON object.");
    }

    [GeneratedRegex(@"^(\d+)_(\d+)\.bin$")]
    private static partial Regex ChunkFileName();

    // ---- DTOs (snake_case on disk) ----

    private sealed record ClockDto(int Day, int TickOfDay, long TickCount);

    private sealed class WorldFile
    {
        public int SchemaVersion { get; set; }
        public string ContentHash { get; set; } = "";
        /// <summary>World generation seed (schema v7).</summary>
        public ulong WorldSeed { get; set; }
        public ClockDto Clock { get; set; } = new(1, 0, 0);
        public int DaysPerSeason { get; set; } = WorldClock.DefaultDaysPerSeason;
        public long Treasury { get; set; }
        public List<string> Tech { get; set; } = [];
        /// <summary>Ids of fulfilled contracts (schema v3).</summary>
        public List<string> Contracts { get; set; } = [];
        public List<LedgerEntry> Ledger { get; set; } = [];
        public int LedgerCursor { get; set; }
        public ulong NextEntityId { get; set; } = 1;
        public List<string> Chunks { get; set; } = [];
        /// <summary>M2 extension slot (schema v4): later M2 steps persist their world-level state here.</summary>
        public M2Dto M2 { get; set; } = new();
        /// <summary>M3b extension slot (schema v8): seal, museum (donated ids + claimed rewards only), unlocked livestock species.</summary>
        public M3bDto M3b { get; set; } = new();
    }

    private sealed class M2Dto
    {
        /// <summary>Partial progress per favor id (schema v5).</summary>
        public Dictionary<string, FavorDto> Favors { get; set; } = [];
    }

    private sealed class M3bDto
    {
        public SealDto Seal { get; set; } = new(0, []);
        public MuseumDto Museum { get; set; } = new([], []);
        public List<string> UnlockedLivestock { get; set; } = [];
    }

    private sealed record SealDto(int SardinesGiven, List<int> ClaimedMilestones);
    private sealed record MuseumDto(List<string> DonatedIds, List<string> ClaimedRewards);

    private sealed record FavorDto(Dictionary<string, int> Delivered, List<string> Contributors);

    private sealed record EntityDto(EntityId Id, string Kind, string? Def, int X, int Y, JsonObject? Data);

    private sealed class EntitiesFile
    {
        public int SchemaVersion { get; set; }
        public List<EntityDto> Entities { get; set; } = [];
    }
}
