using Farm.Sim;
using Farm.Sim.Content;
using Godot;

namespace Farm.Client;

/// <summary>
/// Procedurally generated placeholder art (no asset files yet): a ground atlas and a crop atlas, each wrapped in a
/// <see cref="TileSet"/> so the world renders through <see cref="TileMapLayer"/> only (no per-tile/per-crop Nodes).
/// </summary>
public static class Atlas
{
    public const int TilePx = 16;
    public const int GroundColumns = 6;   // grass0, grass1, tilled0, tilled1, indoor0, indoor1
    public const int CropStages = 4;

    /// <summary>Art Bible §3.1 ground fills for one season, in atlas column order. Indoor is the same all year.</summary>
    private static string[] GroundColours(Season season) => season switch
    {
        Season.Spring => ["#78a64a", "#6f9c44", "#5e4032", "#563a2e", IndoorA, IndoorB],
        Season.Summer => ["#62983f", "#5a8e3a", "#604230", "#583c2c", IndoorA, IndoorB],
        Season.Autumn => ["#a3984c", "#978d46", "#563b2f", "#4f362b", IndoorA, IndoorB],
        Season.Winter => ["#cdd3c4", "#c2c9b8", "#6a5a52", "#615249", IndoorA, IndoorB],
        _ => throw new ArgumentOutOfRangeException(nameof(season), season, null),
    };

    private const string IndoorA = "#b98d5e", IndoorB = "#ad8356";

    public static TileSet BuildGround(Season season)
    {
        var img = Image.CreateEmpty(TilePx * GroundColumns, TilePx, false, Image.Format.Rgba8);
        var baseC = GroundColours(season).Select(h => Color.FromHtml(h)).ToArray();
        for (var c = 0; c < GroundColumns; c++)
        {
            for (var y = 0; y < TilePx; y++)
                for (var x = 0; x < TilePx; x++)
                {
                    var edge = x == 0 || y == 0;
                    var col = baseC[c] * (edge ? 0.92f : 1f);
                    if (c is 2 or 3 && y % 4 == 2) col = col * 0.85f; // furrows
                    if (c is 0 or 1 && (x * 7 + y * 13 + c) % 11 == 0) col = col * 1.08f; // grass speckle
                    col.A = 1;
                    img.SetPixel(c * TilePx + x, y, col);
                }
        }
        return MakeTileSet(img, GroundColumns, 1);
    }

    /// <summary>Rows: 0 growing, 1 dry (needs water), 2 ripe. Columns: cropIndex * 4 + stage.</summary>
    public static TileSet BuildCrops(int cropCount)
    {
        Color[] palette = [new(0.93f, 0.80f, 0.25f), new(0.85f, 0.20f, 0.35f), new(0.35f, 0.85f, 0.95f), new(0.6f, 0.9f, 0.4f), new(0.9f, 0.5f, 0.9f)];
        var cols = Math.Max(1, cropCount) * CropStages;
        var img = Image.CreateEmpty(TilePx * cols, TilePx * 3, false, Image.Format.Rgba8);
        img.Fill(new Color(0, 0, 0, 0));
        for (var crop = 0; crop < cropCount; crop++)
            for (var stage = 0; stage < CropStages; stage++)
                for (var row = 0; row < 3; row++)
                {
                    var ox = (crop * CropStages + stage) * TilePx; var oy = row * TilePx;
                    var col = palette[crop % palette.Length];
                    var stem = row == 1 ? new Color(0.55f, 0.45f, 0.2f) : new Color(0.2f, 0.6f, 0.2f);
                    var h = 3 + stage * 3;
                    for (var y = 0; y < h; y++) img.SetPixel(ox + 7, oy + TilePx - 2 - y, stem);
                    for (var y = 0; y < h; y++) img.SetPixel(ox + 8, oy + TilePx - 2 - y, stem);
                    if (stage >= 2) { img.SetPixel(ox + 5, oy + TilePx - 2 - h + 2, stem); img.SetPixel(ox + 10, oy + TilePx - 2 - h + 2, stem); }
                    var top = oy + TilePx - 2 - h;
                    var topCol = row == 2 ? col : (stage == CropStages - 1 ? col * 0.7f : stem);
                    topCol.A = 1;
                    for (var dx = -1; dx <= 2; dx++) for (var dy = -1; dy <= 1; dy++) if (stage > 0 || dy >= 0) img.SetPixel(ox + 7 + dx, Math.Max(oy, top + dy), topCol);
                    if (row == 2) { img.SetPixel(ox + 7, Math.Max(oy, top - 2), Colors.White); img.SetPixel(ox + 8, Math.Max(oy, top - 2), Colors.White); }
                }
        return MakeTileSet(img, cols, 3);
    }

    private static TileSet MakeTileSet(Image img, int cols, int rows)
    {
        var ts = new TileSet { TileSize = new Vector2I(TilePx, TilePx) };
        var src = new TileSetAtlasSource { Texture = ImageTexture.CreateFromImage(img), TextureRegionSize = new Vector2I(TilePx, TilePx) };
        for (var y = 0; y < rows; y++) for (var x = 0; x < cols; x++) src.CreateTile(new Vector2I(x, y));
        ts.AddSource(src, 0);
        return ts;
    }

    /// <summary>Stable crop id → atlas index mapping (sorted ids, same on every client with the same content hash).</summary>
    public static Dictionary<string, int> CropIndex(ContentDatabase db) =>
        db.Crops.Keys.OrderBy(k => k, StringComparer.Ordinal).Select((k, i) => (k, i)).ToDictionary(t => t.k, t => t.i);
}
