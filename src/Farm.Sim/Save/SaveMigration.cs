using System.Text.Json.Nodes;

namespace Farm.Sim.Save;

public sealed class SaveException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Raw (untyped) save contents handed to migrations, before binding to runtime types.</summary>
public sealed class SaveDocument
{
    public required JsonObject World { get; init; }
    public required JsonObject Entities { get; init; }
    /// <summary>Raw chunk files keyed by coordinate, so a migration may rewrite chunk bytes.</summary>
    public required Dictionary<ChunkCoord, byte[]> Chunks { get; init; }

    public int SchemaVersion => World["schema_version"]?.GetValue<int>() ?? throw new SaveException("world.json.gz has no schema_version.");

    internal void SetVersion(int v)
    {
        World["schema_version"] = v;
        Entities["schema_version"] = v;
    }
}

/// <summary>Upgrades a save from <see cref="FromVersion"/> to <c>FromVersion + 1</c>.</summary>
public interface ISaveMigration
{
    int FromVersion { get; }
    void Migrate(SaveDocument doc);
}

/// <summary>Ordered migration pipeline (ADR-002 / R4): applies each step in turn until the save reaches the current version.</summary>
public sealed class SaveMigrator
{
    private readonly Dictionary<int, ISaveMigration> _byFrom;

    public SaveMigrator(int currentVersion, IEnumerable<ISaveMigration>? migrations = null)
    {
        if (currentVersion < 1) throw new ArgumentOutOfRangeException(nameof(currentVersion));
        CurrentVersion = currentVersion;
        _byFrom = [];
        foreach (var m in migrations ?? [])
            if (!_byFrom.TryAdd(m.FromVersion, m)) throw new ArgumentException($"Duplicate migration from v{m.FromVersion}.", nameof(migrations));
    }

    /// <summary>Migrator for the shipped format. No migration: saves older than v8 are refused (ADR-009).</summary>
    public static SaveMigrator Default { get; } = new(SaveFormat.CurrentVersion);

    public int CurrentVersion { get; }

    /// <summary>True when a save at <paramref name="fromVersion"/> needs no step, or every step up to <see cref="CurrentVersion"/> is registered.</summary>
    public bool CanMigrate(int fromVersion)
    {
        for (var v = fromVersion; v < CurrentVersion; v++)
            if (!_byFrom.ContainsKey(v)) return false;
        return true;
    }

    public void Migrate(SaveDocument doc)
    {
        var v = doc.SchemaVersion;
        if (v > CurrentVersion) throw new SaveException($"Save schema v{v} is newer than this build supports (v{CurrentVersion}).");
        if (v < 1) throw new SaveException($"Invalid schema_version {v}.");
        var entitiesVersion = doc.Entities["schema_version"]?.GetValue<int>();
        if (entitiesVersion != v) throw new SaveException($"entities.json.gz schema_version ({entitiesVersion}) does not match world.json.gz ({v}).");

        while (v < CurrentVersion)
        {
            if (!_byFrom.TryGetValue(v, out var m)) throw new SaveException($"No migration registered from schema v{v}.");
            m.Migrate(doc);
            v++;
            doc.SetVersion(v);
        }
    }
}

public static class SaveFormat
{
    /// <summary>Bump together with a new <see cref="ISaveMigration"/> whenever any persisted shape changes.</summary>
    public const int CurrentVersion = 8; // v8: M3b (seal, museum, unlocked_livestock, livestock/mounts); no migration from v7 or earlier (ADR-009)
    public const string WorldFile = "world.json.gz";
    public const string EntitiesFile = "entities.json.gz";
    public const string ChunksDir = "chunks";
}
