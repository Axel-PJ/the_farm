using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Farm.Sim.Save;

public sealed record SaveStoreOptions
{
    /// <summary>Number of previous saves kept under <c>backups/</c>.</summary>
    public int MaxBackups { get; init; } = 5;
}

public sealed record LoadedSave(World World, string ContentHash);

/// <summary>
/// Server-only versioned save directory (ADR-002):
/// <c>world.json.gz</c> (meta, clock, treasury, tech, ledger), <c>chunks/x_y.bin</c>, <c>entities.json.gz</c>.
/// Every file is written temp + rename; <c>world.json.gz</c> is written last and lists the chunks, so it acts as the commit marker.
/// The previous save is copied into a rolling <c>backups/NNNNNN/</c> first.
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
    public bool Exists => File.Exists(System.IO.Path.Combine(Path, SaveFormat.WorldFile));

    // ---- save ----

    public void Save(World world, string contentHash)
    {
        Directory.CreateDirectory(Path);
        var chunksDir = System.IO.Path.Combine(Path, SaveFormat.ChunksDir);
        Directory.CreateDirectory(chunksDir);

        if (Exists) Backup();

        var chunkNames = new List<string>();
        foreach (var (coord, chunk) in world.NonEmptyChunks())
        {
            var name = $"{coord}.bin";
            chunkNames.Add(name);
            AtomicWrite(System.IO.Path.Combine(chunksDir, name), ChunkCodec.Encode(coord, chunk));
        }

        var entities = new EntitiesFile
        {
            SchemaVersion = _migrator.CurrentVersion,
            Entities = world.Entities.Select(e => new EntityDto(e.Id, e.Kind, e.Def, e.X, e.Y, (JsonObject?)e.Data?.DeepClone())).ToList(),
        };
        AtomicWrite(System.IO.Path.Combine(Path, SaveFormat.EntitiesFile), Gzip(JsonSerializer.SerializeToUtf8Bytes(entities, Json)));

        var meta = new WorldFile
        {
            SchemaVersion = _migrator.CurrentVersion,
            ContentHash = contentHash,
            Clock = new ClockDto(world.Clock.Day, world.Clock.TickOfDay, world.Clock.TickCount),
            Treasury = world.Treasury,
            Tech = world.Tech.ToList(),
            Ledger = world.Ledger.ToList(),
            NextEntityId = world.Ids.Next,
            Chunks = chunkNames,
        };
        AtomicWrite(System.IO.Path.Combine(Path, SaveFormat.WorldFile), Gzip(JsonSerializer.SerializeToUtf8Bytes(meta, Json)));

        // Cleanup after the commit marker: stale chunks (now empty/removed) and orphaned temp files.
        var keep = chunkNames.ToHashSet(StringComparer.Ordinal);
        foreach (var f in Directory.EnumerateFiles(chunksDir))
        {
            var n = System.IO.Path.GetFileName(f);
            if (n.EndsWith(".tmp", StringComparison.Ordinal) || (n.EndsWith(".bin", StringComparison.Ordinal) && !keep.Contains(n))) File.Delete(f);
        }
        foreach (var f in Directory.EnumerateFiles(Path, "*.tmp")) File.Delete(f);
    }

    // ---- load ----

    public LoadedSave Load()
    {
        if (!Exists) throw new FileNotFoundException($"No save found at {Path}.");
        try
        {
            var doc = ReadDocument();
            _migrator.Migrate(doc);
            return Bind(doc);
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

    private static LoadedSave Bind(SaveDocument doc)
    {
        var meta = doc.World.Deserialize<WorldFile>(Json) ?? throw new SaveException("world.json.gz is empty.");
        var ents = doc.Entities.Deserialize<EntitiesFile>(Json) ?? throw new SaveException("entities.json.gz is empty.");

        var world = new World();
        world.Clock.Restore(meta.Clock.Day, meta.Clock.TickOfDay, meta.Clock.TickCount);
        world.Treasury = meta.Treasury;
        foreach (var t in meta.Tech) world.Tech.Add(t);
        world.Ledger.AddRange(meta.Ledger);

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
        var root = System.IO.Path.Combine(Path, SaveFormat.BackupsDir);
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

    private static void AtomicWrite(string path, byte[] data)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(data);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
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
        public ClockDto Clock { get; set; } = new(1, 0, 0);
        public long Treasury { get; set; }
        public List<string> Tech { get; set; } = [];
        public List<LedgerEntry> Ledger { get; set; } = [];
        public ulong NextEntityId { get; set; } = 1;
        public List<string> Chunks { get; set; } = [];
    }

    private sealed record EntityDto(EntityId Id, string Kind, string? Def, int X, int Y, JsonObject? Data);

    private sealed class EntitiesFile
    {
        public int SchemaVersion { get; set; }
        public List<EntityDto> Entities { get; set; } = [];
    }
}
