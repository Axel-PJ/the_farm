using System.Text.Json;

namespace Farm.Protocol.Client;

/// Pixels : ligne par ligne, 0xRRGGBBAA ; 0 = transparent. Longueur Width * Height.
public sealed record SpriteImage(int Width, int Height, uint[] Pixels);

/// Lit une recette JSON de sprite (atelier Pixel art) et la rend en pixels RGBA.
public static class SpriteRecipe
{
    public static IReadOnlyList<(string Animation, SpriteImage Image)> Parse(string json)
    {
        try
        {
            return ParseInternal(json);
        }
        catch (FormatException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new FormatException("Invalid sprite recipe.");
        }
    }

    private static IReadOnlyList<(string Animation, SpriteImage Image)> ParseInternal(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("recipe must be a JSON object.");

        var width = GetInt(root, "width", 1, 32);
        var height = GetInt(root, "height", 1, 32);

        var outlineEl = GetProp(root, "outline");
        if (outlineEl.ValueKind != JsonValueKind.True && outlineEl.ValueKind != JsonValueKind.False)
            throw new FormatException("outline must be a boolean.");
        var outline = outlineEl.GetBoolean();

        var paletteEl = GetProp(root, "palette");
        if (paletteEl.ValueKind != JsonValueKind.Object)
            throw new FormatException("palette must be an object.");
        var palette = new Dictionary<char, uint>();
        foreach (var p in paletteEl.EnumerateObject())
        {
            if (p.Name.Length != 1 || p.Name[0] == '.')
                throw new FormatException("palette key must be a single character other than '.'.");
            if (p.Value.ValueKind != JsonValueKind.String || !IsHexColor(p.Value.GetString()))
                throw new FormatException("palette value must be a '#rrggbb' string.");
            palette[p.Name[0]] = ParseHexColor(p.Value.GetString()!);
        }

        if (outline && !palette.ContainsKey('i'))
            throw new FormatException("outline requires palette key 'i'.");

        var partsEl = GetProp(root, "parts");
        if (partsEl.ValueKind != JsonValueKind.Object)
            throw new FormatException("parts must be an object.");
        var parts = new Dictionary<string, List<string>>();
        foreach (var p in partsEl.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array)
                throw new FormatException("part must be an array of strings.");
            var rows = new List<string>();
            foreach (var r in p.Value.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.String)
                    throw new FormatException("part row must be a string.");
                rows.Add(r.GetString()!);
            }
            if (rows.Count == 0)
                throw new FormatException("part must have at least one row.");
            var rowLen = rows[0].Length;
            if (rowLen == 0)
                throw new FormatException("part row must not be empty.");
            foreach (var r in rows)
            {
                if (r.Length != rowLen)
                    throw new FormatException("part rows must have the same length.");
            }
            foreach (var row in rows)
            {
                foreach (var ch in row)
                {
                    if (ch == '.') continue;
                    if (!palette.ContainsKey(ch))
                        throw new FormatException($"unknown palette key '{ch}'.");
                }
            }
            parts[p.Name] = rows;
        }

        var animationsEl = GetProp(root, "animations");
        if (animationsEl.ValueKind != JsonValueKind.Object)
            throw new FormatException("animations must be an object.");
        var result = new List<(string Animation, SpriteImage Image)>();
        var count = 0;
        foreach (var anim in animationsEl.EnumerateObject())
        {
            if (anim.Value.ValueKind != JsonValueKind.Array)
                throw new FormatException("animation must be an array of images.");
            if (anim.Value.GetArrayLength() == 0)
                throw new FormatException("animation must have at least one image.");
            count++;
            var first = RenderImage(anim.Value[0], parts, palette, width, height, outline);
            for (var i = 1; i < anim.Value.GetArrayLength(); i++)
                RenderImage(anim.Value[i], parts, palette, width, height, outline);
            result.Add((anim.Name, first));
        }
        if (count == 0)
            throw new FormatException("animations must not be empty.");

        return result;
    }

    private static SpriteImage RenderImage(JsonElement imageEl, Dictionary<string, List<string>> parts, Dictionary<char, uint> palette, int width, int height, bool outline)
    {
        if (imageEl.ValueKind != JsonValueKind.Object)
            throw new FormatException("image must be an object.");
        if (GetProp(imageEl, "ms").ValueKind != JsonValueKind.Number)
            throw new FormatException("image 'ms' must be a number.");

        var layersEl = GetProp(imageEl, "layers");
        if (layersEl.ValueKind != JsonValueKind.Array)
            throw new FormatException("image 'layers' must be an array.");

        var pixels = new uint[width * height];
        var margin = outline ? 1 : 0;

        foreach (var layerEl in layersEl.EnumerateArray())
        {
            if (layerEl.ValueKind != JsonValueKind.Object)
                throw new FormatException("layer must be an object.");
            var partNameEl = GetProp(layerEl, "part");
            if (partNameEl.ValueKind != JsonValueKind.String)
                throw new FormatException("layer 'part' must be a string.");
            var partName = partNameEl.GetString()!;
            if (!parts.TryGetValue(partName, out var partRows))
                throw new FormatException($"unknown part '{partName}'.");
            var xEl = GetProp(layerEl, "x");
            var yEl = GetProp(layerEl, "y");
            if (xEl.ValueKind != JsonValueKind.Number || !xEl.TryGetInt32(out var x))
                throw new FormatException("layer 'x' must be an integer.");
            if (yEl.ValueKind != JsonValueKind.Number || !yEl.TryGetInt32(out var y))
                throw new FormatException("layer 'y' must be an integer.");

            var partWidth = partRows[0].Length;
            var partHeight = partRows.Count;
            if (x < margin || y < margin || x > width - margin - partWidth || y > height - margin - partHeight)
                throw new FormatException("part out of bounds.");

            for (var r = 0; r < partHeight; r++)
            {
                var row = partRows[r];
                for (var c = 0; c < row.Length; c++)
                {
                    var ch = row[c];
                    if (ch == '.') continue;
                    if (!palette.TryGetValue(ch, out var color))
                        throw new FormatException($"unknown palette key '{ch}'.");
                    pixels[(y + r) * width + (x + c)] = color;
                }
            }
        }

        if (outline)
        {
            var outlineColor = palette['i'];
            var outlinePixels = new bool[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var idx = y * width + x;
                    if (pixels[idx] != 0) continue;
                    if (x > 0 && pixels[idx - 1] != 0) outlinePixels[idx] = true;
                    else if (x < width - 1 && pixels[idx + 1] != 0) outlinePixels[idx] = true;
                    else if (y > 0 && pixels[idx - width] != 0) outlinePixels[idx] = true;
                    else if (y < height - 1 && pixels[idx + width] != 0) outlinePixels[idx] = true;
                }
            }
            for (var i = 0; i < pixels.Length; i++)
                if (outlinePixels[i]) pixels[i] = outlineColor;
        }

        return new SpriteImage(width, height, pixels);
    }

    private static JsonElement GetProp(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v))
            throw new FormatException($"missing required field '{name}'.");
        return v;
    }

    private static int GetInt(JsonElement root, string name, int min, int max)
    {
        var el = GetProp(root, name);
        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out var n) || n < min || n > max)
            throw new FormatException($"field '{name}' must be an integer between {min} and {max}.");
        return n;
    }

    private static bool IsHexColor(string? s)
    {
        if (s is null || s.Length != 7 || s[0] != '#') return false;
        for (var i = 1; i < s.Length; i++)
        {
            var c = s[i];
            if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F')) return false;
        }
        return true;
    }

    private static uint ParseHexColor(string s)
    {
        var value = 0u;
        for (var i = 1; i < s.Length; i++)
        {
            var c = s[i];
            var digit = c switch
            {
                >= '0' and <= '9' => (uint)(c - '0'),
                >= 'a' and <= 'f' => (uint)(c - 'a' + 10),
                >= 'A' and <= 'F' => (uint)(c - 'A' + 10),
                _ => throw new FormatException("invalid hex color."),
            };
            value = value * 16 + digit;
        }
        return (value << 8) | 0xFF;
    }
}
