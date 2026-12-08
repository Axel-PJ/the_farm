using Farm.Protocol.Client;
using Farm.Sim.Content;
using Xunit;

namespace Farm.Sim.Tests;

public sealed class SpriteCoverageTests
{
    private static readonly string SpritesDir = Path.Combine(TestPaths.RepoRoot, "assets", "sprites");
    private static readonly string ExceptionsPath = Path.Combine(SpritesDir, "exceptions.txt");

    private static List<string> ReadExceptions()
    {
        if (!File.Exists(ExceptionsPath)) return [];
        var list = new List<string>();
        foreach (var raw in File.ReadAllLines(ExceptionsPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            list.Add(line);
        }
        return list;
    }

    private static Dictionary<string, string> FindRecipes()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(SpritesDir)) return map;
        foreach (var path in Directory.GetFiles(SpritesDir, "*.json", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(SpritesDir, path)
                .Replace(Path.DirectorySeparatorChar, '/')
                .Replace('\\', '/');
            var key = rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? rel[..^5] : rel;
            map[key] = path;
        }
        return map;
    }

    [Fact]
    public void EveryRequiredSpriteHasRecipeOrException()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var required = SpriteCatalog.Required(db);
        var recipes = FindRecipes();
        var exceptions = new HashSet<string>(ReadExceptions(), StringComparer.Ordinal);

        var missing = required
            .Select(r => r.Key)
            .Where(k => !recipes.ContainsKey(k) && !exceptions.Contains(k))
            .ToList();

        Assert.True(missing.Count == 0,
            "Clés de sprite sans recette ni exception :" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void ExceptionsAreUniqueKnownAndWithoutRecipe()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var required = new HashSet<string>(SpriteCatalog.Required(db).Select(r => r.Key), StringComparer.Ordinal);
        var recipes = FindRecipes();
        var exceptions = ReadExceptions();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        var unknown = new List<string>();
        var alreadyCovered = new List<string>();

        foreach (var key in exceptions)
        {
            if (!seen.Add(key)) duplicates.Add(key);
            if (!required.Contains(key)) unknown.Add(key);
            if (recipes.ContainsKey(key)) alreadyCovered.Add(key);
        }

        Assert.True(duplicates.Count == 0, "Exceptions en double : " + string.Join(", ", duplicates));
        Assert.True(unknown.Count == 0, "Exceptions absentes de Required : " + string.Join(", ", unknown));
        Assert.True(alreadyCovered.Count == 0, "Exceptions ayant déjà une recette : " + string.Join(", ", alreadyCovered));
    }

    [Fact]
    public void ExceptionsListIsEmptyForM3aClosure()
    {
        var exceptions = ReadExceptions();
        Assert.True(exceptions.Count == 0,
            "La liste d'exceptions d'atlas doit être vide pour la clôture M3a (#158) :" + Environment.NewLine + string.Join(Environment.NewLine, exceptions));
    }

    [Fact]
    public void EveryRecipeMatchesRequirementParsesAndHasExpectedAnimations()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var required = SpriteCatalog.Required(db).ToDictionary(r => r.Key, StringComparer.Ordinal);
        var recipes = FindRecipes();

        var unexpected = recipes.Keys.Where(k => !required.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(unexpected.Count == 0, "Recettes sans clé exigée : " + string.Join(", ", unexpected));

        foreach (var (key, path) in recipes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var parsed = SpriteRecipe.Parse(File.ReadAllText(path));
            var anims = new HashSet<string>(parsed.Select(p => p.Animation), StringComparer.Ordinal);
            var req = required[key];
            var missingAnims = req.Animations.Where(a => !anims.Contains(a)).ToList();
            Assert.True(missingAnims.Count == 0,
                $"Recette '{key}' : animations manquantes ({string.Join(", ", missingAnims)}).");
        }
    }

    [Fact]
    public void RequiredContainsCoreEntries()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var required = SpriteCatalog.Required(db).ToDictionary(r => r.Key, StringComparer.Ordinal);

        Assert.Contains("item/wheat", required.Keys);
        Assert.True(required.TryGetValue("crop/wheat", out var wheat));
        Assert.Equal(["stage0", "stage1", "stage2", "stage3"], wheat.Animations);
        Assert.Contains("species/treant_bonsai", required.Keys);
        Assert.Contains("player/farmer", required.Keys);
        Assert.Contains("object/sprinkler_basic", required.Keys);
        Assert.True(required.TryGetValue("light/cave_lantern", out var lantern));
        Assert.Equal(["lit", "dim", "out"], lantern.Animations);
        Assert.True(required.TryGetValue("object/rail", out var rail));
        Assert.Equal(["idle", "vertical"], rail.Animations);
        Assert.True(required.TryGetValue("object/rail_stop", out var railStop));
        Assert.Equal(["idle", "vertical"], railStop.Animations);
    }

    [Fact]
    public void SpeciesKeyResolvesStageBranchAndFallback()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

        Assert.Equal("species/treant_bonsai", SpriteCatalog.SpeciesKey(db, "treant", "bonsai_treant"));
        Assert.Equal("species/treant_elder_oak", SpriteCatalog.SpeciesKey(db, "treant", "elder_oak_treant"));
        Assert.Equal("species/treant_sapling", SpriteCatalog.SpeciesKey(db, "treant", "sapling"));
        Assert.Equal("species/treant", SpriteCatalog.SpeciesKey(db, "treant", "sproutling"));
        Assert.Equal("species/treant", SpriteCatalog.SpeciesKey(db, "treant", "unknown_stage"));
        Assert.Equal("species/unknown_species", SpriteCatalog.SpeciesKey(db, "unknown_species", "bonsai_treant"));
    }
}
