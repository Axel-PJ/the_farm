namespace Farm.Protocol.Client;

public readonly record struct SpriteRegion(int X, int Y, int W, int H);

public sealed class SpriteAtlas
{
    public const int Cell = 32, Columns = 16, MarkerSize = 8;

    private sealed record SpriteEntry(SpriteRegion First, Dictionary<string, SpriteRegion> Animations);

    private readonly Dictionary<string, SpriteEntry> _entries;

    public int Width { get; }          // toujours Cell * Columns
    public int Height { get; }         // Cell * nombre de rangées utilisées
    public uint[] Pixels { get; }      // 0xRRGGBBAA, ligne par ligne
    public SpriteRegion Marker { get; }

    private SpriteAtlas(int width, int height, uint[] pixels, SpriteRegion marker, Dictionary<string, SpriteEntry> entries)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
        Marker = marker;
        _entries = entries;
    }

    /// <summary>spritesDir absent : atlas contenant seulement le repère.</summary>
    public static SpriteAtlas Load(string spritesDir)
    {
        var marker = new SpriteRegion(0, 0, MarkerSize, MarkerSize);
        var entries = new Dictionary<string, SpriteEntry>(StringComparer.Ordinal);
        var placements = new List<(SpriteRegion Region, SpriteImage Image)>();
        var entryIndex = 1;

        if (Directory.Exists(spritesDir))
        {
            var files = new List<(string Key, string Path)>();
            foreach (var path in Directory.GetFiles(spritesDir, "*.json", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(spritesDir, path)
                    .Replace(Path.DirectorySeparatorChar, '/')
                    .Replace('\\', '/');
                var key = rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? rel[..^5] : rel;
                files.Add((key, path));
            }

            files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));

            foreach (var (key, path) in files)
            {
                IReadOnlyList<(string Animation, SpriteImage Image)> parsed;
                try
                {
                    parsed = SpriteRecipe.Parse(File.ReadAllText(path));
                }
                catch (FormatException ex)
                {
                    throw new FormatException($"Sprite '{key}': {ex.Message}", ex);
                }

                SpriteRegion? first = null;
                var animations = new Dictionary<string, SpriteRegion>(StringComparer.Ordinal);
                foreach (var (animation, image) in parsed)
                {
                    var x = (entryIndex % Columns) * Cell;
                    var y = (entryIndex / Columns) * Cell;
                    var region = new SpriteRegion(x, y, image.Width, image.Height);
                    first ??= region;
                    animations[animation] = region;
                    placements.Add((region, image));
                    entryIndex++;
                }

                entries[key] = new SpriteEntry(first!.Value, animations);
            }
        }

        var rows = (entryIndex + Columns - 1) / Columns;
        var width = Cell * Columns;
        var height = Cell * rows;
        var pixels = new uint[width * height];

        for (var y = 0; y < MarkerSize; y++)
        {
            for (var x = 0; x < MarkerSize; x++)
            {
                pixels[y * width + x] = ((x / 2 + y / 2) % 2 == 0) ? 0xD1586AFFu : 0x211C2BFFu;
            }
        }

        foreach (var (region, image) in placements)
        {
            for (var y = 0; y < image.Height; y++)
            {
                Array.Copy(image.Pixels, y * image.Width, pixels, (region.Y + y) * width + region.X, image.Width);
            }
        }

        return new SpriteAtlas(width, height, pixels, marker, entries);
    }

    public bool Has(string key) => key is not null && _entries.ContainsKey(key);

    /// <summary>animation null = première animation du fichier. Clé ou animation absente : Marker.</summary>
    public SpriteRegion Region(string key, string? animation = null)
    {
        if (key is null || !_entries.TryGetValue(key, out var entry))
            return Marker;

        if (animation is null)
            return entry.First;

        return entry.Animations.TryGetValue(animation, out var region) ? region : Marker;
    }
}
