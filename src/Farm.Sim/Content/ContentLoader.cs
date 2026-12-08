using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Farm.Sim.Content;

/// <summary>
/// Loads <c>content/*.json</c>, validates every ID reference at startup (ADR-003) and computes a deterministic content hash.
/// Unknown fields are errors in strict (dev) mode and warnings otherwise.
/// </summary>
public static class ContentLoader
{
    public const string ItemsFile = "items.json";
    public const string CropsFile = "crops.json";
    public const string WorkstationsFile = "workstations.json";
    public const string RecipesFile = "recipes.json";
    public const string SpeciesFile = "species.json";
    public const string HabitatsFile = "habitats.json";
    public const string LureRulesFile = "lure_rules.json";
    public const string ContractsFile = "contracts.json";
    public const string MerchantFile = "merchant.json";
    public const string ConfigFile = "config.json";
    public const string ToolsFile = "tools.json";
    public const string ResourceNodesFile = "resource_nodes.json";
    public const string BuildingsFile = "buildings.json";
    public const string PartsFile = "parts.json";
    public const string NpcsFile = "npcs.json";
    public const string TerrainFile = "terrain.json";
    public const string LightsFile = "lights.json";
    public const string ErrandLootFile = "errand_loot.json";
    public const string MasteriesFile = "masteries.json";
    public const string FarmObjectsFile = "farm_objects.json";
    public const string FishFile = "fish.json";
    public const string MuseumFile = "museum.json";
    public const string LivestockFile = "livestock.json";
    public const string MountsFile = "mounts.json";

    /// <summary>All known files in canonical (hash) order.</summary>
    public static readonly IReadOnlyList<string> KnownFiles =
        [ItemsFile, CropsFile, WorkstationsFile, RecipesFile, SpeciesFile, HabitatsFile, LureRulesFile, ContractsFile, MerchantFile, ConfigFile, ToolsFile, ResourceNodesFile, BuildingsFile, PartsFile, NpcsFile, TerrainFile, LightsFile, ErrandLootFile, MasteriesFile, FarmObjectsFile, FishFile, MuseumFile, LivestockFile, MountsFile];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    public static ContentDatabase LoadDirectory(string dir, bool strict = true)
    {
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException($"Content directory not found: {dir}");
        var sources = new Dictionary<string, string>();
        foreach (var name in KnownFiles)
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path)) sources[name] = File.ReadAllText(path, Encoding.UTF8);
        }
        return Load(sources, strict);
    }

    /// <summary>Loads from in-memory sources (file name → JSON text). Missing files are treated as empty.</summary>
    public static ContentDatabase Load(IReadOnlyDictionary<string, string> sources, bool strict = true)
    {
        var errors = new List<ContentIssue>();
        var warnings = new List<ContentIssue>();

        foreach (var name in sources.Keys.Where(k => !KnownFiles.Contains(k)))
            warnings.Add(new(name, "", "Unrecognised content file ignored."));

        var items = ReadList<ItemDef>(sources, ItemsFile, errors, warnings, strict);
        var crops = ReadList<CropDef>(sources, CropsFile, errors, warnings, strict);
        var stations = ReadList<WorkstationDef>(sources, WorkstationsFile, errors, warnings, strict);
        var recipes = ReadList<RecipeDef>(sources, RecipesFile, errors, warnings, strict);
        var species = ReadList<SpeciesDef>(sources, SpeciesFile, errors, warnings, strict);
        var habitats = ReadList<HabitatDef>(sources, HabitatsFile, errors, warnings, strict);
        var lures = ReadList<LureRuleDef>(sources, LureRulesFile, errors, warnings, strict);
        var contracts = ReadList<ContractDef>(sources, ContractsFile, errors, warnings, strict);
        var tools = ReadList<ToolDef>(sources, ToolsFile, errors, warnings, strict);
        var nodes = ReadList<ResourceNodeDef>(sources, ResourceNodesFile, errors, warnings, strict);
        var buildings = ReadList<BuildingDef>(sources, BuildingsFile, errors, warnings, strict);
        var parts = ReadList<PartDef>(sources, PartsFile, errors, warnings, strict);
        var npcs = ReadList<NpcDef>(sources, NpcsFile, errors, warnings, strict);
        var terrain = ReadList<TerrainDef>(sources, TerrainFile, errors, warnings, strict);
        var lights = ReadList<LightDef>(sources, LightsFile, errors, warnings, strict);
        var errandLoot = ReadList<ErrandLootDef>(sources, ErrandLootFile, errors, warnings, strict);
        var masteries = ReadList<MasteryDef>(sources, MasteriesFile, errors, warnings, strict);
        var farmObjects = ReadList<FarmObjectDef>(sources, FarmObjectsFile, errors, warnings, strict);
        var fish = ReadList<FishDef>(sources, FishFile, errors, warnings, strict);
        var museum = ReadObject<MuseumDef>(sources, MuseumFile, errors, warnings, strict) ?? new MuseumDef();
        var livestock = ReadList<LivestockSpeciesDef>(sources, LivestockFile, errors, warnings, strict);
        var mounts = ReadList<MountDef>(sources, MountsFile, errors, warnings, strict);
        var merchant = ReadObject<MerchantDef>(sources, MerchantFile, errors, warnings, strict) ?? new MerchantDef();

        var config = ReadObject<ConfigDef>(sources, ConfigFile, errors, warnings, strict) ?? new ConfigDef();

        var db = new ContentDatabase
        {
            Items = Index(items, i => i.Id, ItemsFile, errors),
            Crops = Index(crops, c => c.Id, CropsFile, errors),
            Workstations = Index(stations, s => s.Id, WorkstationsFile, errors),
            Recipes = Index(recipes, r => r.Id, RecipesFile, errors),
            Species = Index(species, s => s.Id, SpeciesFile, errors),
            Habitats = Index(habitats, h => h.Id, HabitatsFile, errors),
            LureRules = Index(lures, l => l.Id, LureRulesFile, errors),
            Contracts = Index(contracts, c => c.Id, ContractsFile, errors),
            Tools = Index(tools, t => t.Id, ToolsFile, errors),
            ResourceNodes = Index(nodes, n => n.Id, ResourceNodesFile, errors),
            Buildings = Index(buildings, b => b.Id, BuildingsFile, errors),
            Parts = Index(parts, p => p.Id, PartsFile, errors),
            Npcs = Index(npcs, n => n.Id, NpcsFile, errors),
            Terrain = Index(terrain, t => t.Id, TerrainFile, errors),
            Lights = Index(lights, l => l.Id, LightsFile, errors),
            ErrandLoot = errandLoot,
            Masteries = Index(masteries, m => m.Id, MasteriesFile, errors),
            FarmObjects = Index(farmObjects, o => o.Id, FarmObjectsFile, errors),
            Fish = Index(fish, f => f.Id, FishFile, errors),
            Museum = museum,
            Livestock = Index(livestock, l => l.Id, LivestockFile, errors),
            Mounts = Index(mounts, m => m.Id, MountsFile, errors),
            Merchant = merchant,
            Config = config,
            Hash = ComputeHash(sources),
            Warnings = warnings,
        };

        ContentValidator.Validate(db, errors);
        if (errors.Count > 0) throw new ContentValidationException(errors);
        return db;
    }

    // ---- reading ----

    private static List<T> ReadList<T>(IReadOnlyDictionary<string, string> sources, string file,
        List<ContentIssue> errors, List<ContentIssue> warnings, bool strict) where T : ContentObject
    {
        if (!sources.TryGetValue(file, out var json)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<T>>(json, JsonOptions);
            if (list is null) { errors.Add(new(file, "", "Expected a JSON array.")); return []; }
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is null) { errors.Add(new(file, $"[{i}]", "Null entry.")); continue; }
                CollectUnknown(list[i], file, $"[{i}]", strict ? errors : warnings, strict);
            }
            return list.Where(x => x is not null).ToList();
        }
        catch (JsonException ex)
        {
            errors.Add(new(file, ex.Path ?? "", ex.Message));
            return [];
        }
    }

    private static T? ReadObject<T>(IReadOnlyDictionary<string, string> sources, string file,
        List<ContentIssue> errors, List<ContentIssue> warnings, bool strict) where T : ContentObject
    {
        if (!sources.TryGetValue(file, out var json)) return null;
        try
        {
            var obj = JsonSerializer.Deserialize<T>(json, JsonOptions);
            if (obj is null) { errors.Add(new(file, "", "Expected a JSON object.")); return null; }
            CollectUnknown(obj, file, "$", strict ? errors : warnings, strict);
            return obj;
        }
        catch (JsonException ex)
        {
            errors.Add(new(file, ex.Path ?? "", ex.Message));
            return null;
        }
    }

    private static Dictionary<string, T> Index<T>(List<T> list, Func<T, string> id, string file, List<ContentIssue> errors)
    {
        var map = new Dictionary<string, T>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var key = id(list[i]);
            if (string.IsNullOrEmpty(key)) continue; // reported by the validator
            if (!map.TryAdd(key, list[i])) errors.Add(new(file, $"[{i}]", $"Duplicate id '{key}'."));
        }
        return map;
    }

    /// <summary>Walks a content object graph reporting every unknown (unmapped) field.</summary>
    private static void CollectUnknown(object? node, string file, string path, List<ContentIssue> sink, bool strict)
    {
        if (node is null) return;
        if (node is ContentObject co && co.Unknown is { Count: > 0 } unknown)
            foreach (var key in unknown.Keys.Order(StringComparer.Ordinal))
                sink.Add(new(file, $"{path}.{key}", strict ? "Unknown field." : "Unknown field (ignored)."));

        foreach (var p in node.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || p.PropertyType == typeof(string) || p.Name == nameof(ContentObject.Unknown)) continue;
            var value = p.GetValue(node);
            var name = JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name);
            switch (value)
            {
                case ContentObject child:
                    CollectUnknown(child, file, $"{path}.{name}", sink, strict);
                    break;
                case System.Collections.IDictionary dict:
                    foreach (System.Collections.DictionaryEntry e in dict) CollectUnknown(e.Value, file, $"{path}.{name}.{e.Key}", sink, strict);
                    break;
                case System.Collections.IEnumerable seq when value is not string:
                    var idx = 0;
                    foreach (var e in seq) CollectUnknown(e, file, $"{path}.{name}[{idx++}]", sink, strict);
                    break;
            }
        }
    }

    // ---- hashing ----

    /// <summary>
    /// SHA-256 over (file name, canonical JSON) pairs in fixed file order. Canonical = object keys sorted ordinally,
    /// no insignificant whitespace, so formatting / key order / line endings never change the hash.
    /// </summary>
    public static string ComputeHash(IReadOnlyDictionary<string, string> sources)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var name in KnownFiles)
        {
            if (!sources.TryGetValue(name, out var json)) continue;
            byte[] canonical;
            try { canonical = Canonicalize(json); }
            catch (JsonException) { continue; } // parse error already reported by the reader
            sha.AppendData(Encoding.UTF8.GetBytes(name + "\n"));
            sha.AppendData(canonical);
            sha.AppendData("\n"u8);
        }
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    private static byte[] Canonicalize(string json)
    {
        using var doc = JsonDocument.Parse(json);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) WriteCanonical(w, doc.RootElement);
        return ms.ToArray();
    }

    private static void WriteCanonical(Utf8JsonWriter w, JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    w.WritePropertyName(p.Name);
                    WriteCanonical(w, p.Value);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var x in e.EnumerateArray()) WriteCanonical(w, x);
                w.WriteEndArray();
                break;
            case JsonValueKind.String: w.WriteStringValue(e.GetString()); break;
            case JsonValueKind.Number: w.WriteRawValue(e.GetRawText()); break;
            case JsonValueKind.True: w.WriteBooleanValue(true); break;
            case JsonValueKind.False: w.WriteBooleanValue(false); break;
            default: w.WriteNullValue(); break;
        }
    }
}
