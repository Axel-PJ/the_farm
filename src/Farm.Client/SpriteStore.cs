using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>
/// Charge l'atlas unique de sprites (<see cref="SpriteAtlas"/>) et l'ombre douce (<see cref="SoftShadow"/>) en deux
/// <see cref="ImageTexture"/> Godot. Aucun redimensionnement ni rotation à l'affichage.
/// </summary>
public sealed class SpriteStore
{
    private readonly ImageTexture _texture;
    private readonly ImageTexture _shadow;

    public SpriteAtlas Atlas { get; }

    private SpriteStore(SpriteAtlas atlas, ImageTexture texture, ImageTexture shadow)
    {
        Atlas = atlas;
        _texture = texture;
        _shadow = shadow;
    }

    public static SpriteStore Load(string spritesDir)
    {
        var atlas = SpriteAtlas.Load(spritesDir);
        var texture = ImageTexture.CreateFromImage(PixelsToImage(atlas.Width, atlas.Height, atlas.Pixels));
        var shadow = ImageTexture.CreateFromImage(PixelsToImage(SoftShadow.Width, SoftShadow.Height, SoftShadow.Pixels()));
        return new SpriteStore(atlas, texture, shadow);
    }

    /// <summary>Vrai si la clé (et l'animation éventuelle) existe dans l'atlas.</summary>
    public bool Has(string key, string? animation = null)
    {
        if (!Atlas.Has(key)) return false;
        return animation is null || Atlas.Region(key, animation) != Atlas.Marker;
    }

    /// <summary>Dessine le sprite, ancré en bas au centre de <paramref name="footprint"/>. Retourne false s'il manque (rien n'est dessiné).</summary>
    public bool TryDraw(CanvasItem on, string key, Rect2 footprint, string? animation = null, Color? modulate = null)
    {
        if (!Atlas.Has(key)) return false;
        var region = Atlas.Region(key, animation);
        if (region == Atlas.Marker) return false;

        var destPos = new Vector2(
            Mathf.Round(footprint.Position.X + (footprint.Size.X - region.W) / 2f),
            Mathf.Round(footprint.End.Y - region.H));
        var dest = new Rect2(destPos, new Vector2(region.W, region.H));
        var src = new Rect2(region.X, region.Y, region.W, region.H);
        on.DrawTextureRectRegion(_texture, dest, src, modulate ?? Colors.White);
        return true;
    }

    /// <summary>Dessine le repère 8×8 de sprite manquant en <paramref name="topLeft"/>.</summary>
    public void DrawMarker(CanvasItem on, Vector2 topLeft)
    {
        var m = Atlas.Marker;
        var dest = new Rect2(new Vector2(Mathf.Round(topLeft.X), Mathf.Round(topLeft.Y)), new Vector2(m.W, m.H));
        var src = new Rect2(m.X, m.Y, m.W, m.H);
        on.DrawTextureRectRegion(_texture, dest, src);
    }

    /// <summary>Dessine l'ombre douce au sol, centrée sur <paramref name="feet"/> et décalée de (1, 1) px vers le bas droit.</summary>
    public void DrawShadow(CanvasItem on, Vector2 feet)
    {
        var topLeft = new Vector2(
            Mathf.Round(feet.X - SoftShadow.Width / 2f) + 1f,
            Mathf.Round(feet.Y - SoftShadow.Height / 2f) + 1f);
        on.DrawTexture(_shadow, topLeft);
    }

    internal static Image PixelsToImage(int width, int height, uint[] pixels)
    {
        var data = new byte[pixels.Length * 4];
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            var o = i * 4;
            data[o] = (byte)(p >> 24);
            data[o + 1] = (byte)(p >> 16);
            data[o + 2] = (byte)(p >> 8);
            data[o + 3] = (byte)p;
        }
        return Image.CreateFromData(width, height, false, Image.Format.Rgba8, data);
    }
}
