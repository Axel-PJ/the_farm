using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Content;
using Godot;

namespace Farm.Client;

/// <summary>
/// Construit les <see cref="TileSet"/> du sol (autotiling via <see cref="TerrainPainter"/>) et des cultures (depuis
/// <see cref="SpriteAtlas"/> quand une recette existe, sinon dessin procédural + repère de sprite manquant).
/// </summary>
public static class Atlas
{
    public const int TilePx = 16;
    public const int CropStages = 4;
    private const int GroundMasks = 16;
    private static readonly int GroundVisualCount = Enum.GetValues<TerrainVisual>().Length;

    /// <summary>Coordonnées dans l'atlas du sol : colonnes = masque 0..15, rangées = (int)TerrainVisual * 2 + variant.</summary>
    public static Vector2I GroundCoords(TerrainVisual visual, int mask, int variant) =>
        new(mask & 15, (int)visual * 2 + (variant & 1));

    /// <summary>Construit le <see cref="TileSet"/> du sol pour une saison donnée à partir de <see cref="TerrainPainter"/>.</summary>
    public static TileSet BuildGround(Season season)
    {
        var cols = GroundMasks;
        var rows = GroundVisualCount * 2;
        var imgWidth = cols * TilePx;
        var imgHeight = rows * TilePx;
        var pixels = new uint[imgWidth * imgHeight];

        foreach (var visual in Enum.GetValues<TerrainVisual>())
        {
            for (var variant = 0; variant < 2; variant++)
            {
                var row = (int)visual * 2 + variant;
                for (var mask = 0; mask < GroundMasks; mask++)
                {
                    var tile = TerrainPainter.Paint(visual, mask, season, variant);
                    var ox = mask * TilePx;
                    var oy = row * TilePx;
                    for (var y = 0; y < TilePx; y++)
                        Array.Copy(tile, y * TilePx, pixels, (oy + y) * imgWidth + ox, TilePx);
                }
            }
        }

        var img = SpriteStore.PixelsToImage(imgWidth, imgHeight, pixels);
        return MakeTileSet(img, cols, rows);
    }

    /// <summary>
    /// Rows: 0 growing, 1 dry (needs water), 2 ripe. Columns: cropIndex * 4 + stage.
    /// Utilise la recette <c>crop/&lt;id&gt;</c> (<c>stage&lt;n&gt;</c>) si disponible, sinon le dessin procédural + repère 8×8.
    /// </summary>
    public static TileSet BuildCrops(ContentDatabase db, SpriteAtlas? sprites = null)
    {
        var cropIds = db.Crops.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Color[] palette = [new(0.93f, 0.80f, 0.25f), new(0.85f, 0.20f, 0.35f), new(0.35f, 0.85f, 0.95f), new(0.6f, 0.9f, 0.4f), new(0.9f, 0.5f, 0.9f)];
        var cols = Math.Max(1, cropIds.Length) * CropStages;
        var img = Image.CreateEmpty(TilePx * cols, TilePx * 3, false, Image.Format.Rgba8);
        img.Fill(new Color(0, 0, 0, 0));

        for (var crop = 0; crop < cropIds.Length; crop++)
        {
            var key = $"crop/{cropIds[crop]}";
            for (var stage = 0; stage < CropStages; stage++)
            {
                var anim = $"stage{stage}";
                var hasSprite = sprites is not null && sprites.Has(key) && sprites.Region(key, anim) != sprites.Marker;
                var reg = hasSprite ? sprites!.Region(key, anim) : default;

                for (var row = 0; row < 3; row++)
                {
                    var ox = (crop * CropStages + stage) * TilePx;
                    var oy = row * TilePx;

                    if (hasSprite)
                    {
                        BlitRegion(img, ox, oy, sprites!, reg);
                        if (row == 1) DrawThirstyDroplet(img, ox, oy);
                        else if (row == 2) DrawRipeSparkle(img, ox, oy);
                    }
                    else
                    {
                        DrawProceduralCrop(img, ox, oy, palette[crop % palette.Length], stage, row);
                        DrawMarkerInto(img, ox, oy, sprites);
                    }
                }
            }
        }

        return MakeTileSet(img, cols, 3);
    }

    private static void BlitRegion(Image dst, int ox, int oy, SpriteAtlas atlas, SpriteRegion reg)
    {
        var dx = (TilePx - reg.W) / 2;
        var dy = TilePx - reg.H;
        for (var y = 0; y < reg.H; y++)
        {
            var ty = dy + y;
            if (ty < 0 || ty >= TilePx) continue;
            for (var x = 0; x < reg.W; x++)
            {
                var tx = dx + x;
                if (tx < 0 || tx >= TilePx) continue;
                var rgba = atlas.Pixels[(reg.Y + y) * atlas.Width + (reg.X + x)];
                if ((rgba & 0xFF) == 0) continue;
                dst.SetPixel(ox + tx, oy + ty, new Color(rgba));
            }
        }
    }

    /// <summary>Goutte d'eau bleu-sarcelle (hors cyan mana) dans le coin supérieur droit pour signaler une culture qui a soif.</summary>
    private static void DrawThirstyDroplet(Image img, int ox, int oy)
    {
        var ink = new Color(0x211C2BFFu);
        var dark = new Color(0x3A6F8FFFu);
        var light = new Color(0xA9C9D8FFu);
        // Petite goutte 3×4 avec liseré d'encre en haut à droite de la tuile (x=11..15, y=0..5).
        img.SetPixel(ox + 13, oy + 0, ink);
        img.SetPixel(ox + 12, oy + 1, ink); img.SetPixel(ox + 13, oy + 1, light); img.SetPixel(ox + 14, oy + 1, ink);
        img.SetPixel(ox + 11, oy + 2, ink); img.SetPixel(ox + 12, oy + 2, light); img.SetPixel(ox + 13, oy + 2, dark); img.SetPixel(ox + 14, oy + 2, ink);
        img.SetPixel(ox + 11, oy + 3, ink); img.SetPixel(ox + 12, oy + 3, dark); img.SetPixel(ox + 13, oy + 3, dark); img.SetPixel(ox + 14, oy + 3, ink);
        img.SetPixel(ox + 12, oy + 4, ink); img.SetPixel(ox + 13, oy + 4, ink);
    }

    /// <summary>Étincelle crème en haut de la tuile pour confirmer la maturité.</summary>
    private static void DrawRipeSparkle(Image img, int ox, int oy)
    {
        var cream = new Color(0xFFF4D6FFu);
        img.SetPixel(ox + 7, oy + 1, cream);
        img.SetPixel(ox + 8, oy + 1, cream);
        img.SetPixel(ox + 7, oy + 0, cream);
    }

    private static void DrawProceduralCrop(Image img, int ox, int oy, Color col, int stage, int row)
    {
        var stem = row == 1 ? new Color(0.55f, 0.45f, 0.2f) : new Color(0.2f, 0.6f, 0.2f);
        var h = 3 + stage * 3;
        for (var y = 0; y < h; y++) img.SetPixel(ox + 7, oy + TilePx - 2 - y, stem);
        for (var y = 0; y < h; y++) img.SetPixel(ox + 8, oy + TilePx - 2 - y, stem);
        if (stage >= 2) { img.SetPixel(ox + 5, oy + TilePx - 2 - h + 2, stem); img.SetPixel(ox + 10, oy + TilePx - 2 - h + 2, stem); }
        var top = oy + TilePx - 2 - h;
        var topCol = row == 2 ? col : (stage == CropStages - 1 ? col * 0.7f : stem);
        topCol.A = 1;
        for (var dx = -1; dx <= 2; dx++)
            for (var dy = -1; dy <= 1; dy++)
                if (stage > 0 || dy >= 0) img.SetPixel(ox + 7 + dx, Math.Max(oy, top + dy), topCol);
        if (row == 2) { img.SetPixel(ox + 7, Math.Max(oy, top - 2), Colors.White); img.SetPixel(ox + 8, Math.Max(oy, top - 2), Colors.White); }
    }

    private static void DrawMarkerInto(Image img, int ox, int oy, SpriteAtlas? sprites)
    {
        for (var y = 0; y < SpriteAtlas.MarkerSize; y++)
            for (var x = 0; x < SpriteAtlas.MarkerSize; x++)
            {
                var rgba = sprites is not null
                    ? sprites.Pixels[(sprites.Marker.Y + y) * sprites.Width + (sprites.Marker.X + x)]
                    : ((x / 2 + y / 2) % 2 == 0 ? 0xD1586AFFu : 0x211C2BFFu);
                img.SetPixel(ox + x, oy + y, new Color(rgba));
            }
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
