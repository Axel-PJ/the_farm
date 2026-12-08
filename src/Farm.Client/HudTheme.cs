using Godot;

namespace Farm.Client;

/// <summary>
/// The HUD skin (ART-BIBLE §7): cream parchment panels in a wooden 9-slice frame, ink text, amber for selection and
/// pink-red for warnings. The frames are painted in memory until there are UI assets; the font is the engine default.
/// </summary>
public static class HudTheme
{
    public const string HotbarSlot = "HotbarSlot", HotbarSlotSelected = "HotbarSlotSelected", Warning = "WarningPanel", CardTitle = "CardTitle";

    private static readonly Color Parchment = new("fff4d6"), Wood = new("8a6142"), DarkWood = new("5e4032"),
        Ink = new("211c2b"), Amber = new("f2a83b"), Rose = new("d1586a");

    public static Theme Build()
    {
        var theme = new Theme { DefaultFontSize = 14 };
        theme.SetColor("font_color", "Label", Ink);
        theme.SetStylebox("panel", "PanelContainer", Frame(Parchment, [DarkWood, Wood, Wood, DarkWood], 10, 6));

        var slot = Frame(Parchment, [DarkWood, Wood], 8, 4);
        var selected = Frame(Amber, [Ink, DarkWood], 8, 4);
        Variation(theme, HotbarSlot, slot);
        Variation(theme, HotbarSlotSelected, selected);
        Variation(theme, Warning, Frame(Parchment, [Rose, Rose, Rose], 6, 3));

        theme.SetTypeVariation(CardTitle, "Label");
        theme.SetFontSize("font_size", CardTitle, 16);

        theme.SetStylebox("normal", "Button", slot);
        theme.SetStylebox("hover", "Button", Frame(Parchment.Lerp(Amber, 0.4f), [DarkWood, Wood], 8, 4));
        theme.SetStylebox("pressed", "Button", selected);
        theme.SetStylebox("disabled", "Button", selected); // the only disabled button is the NPC panel's current tab
        theme.SetStylebox("focus", "Button", new StyleBoxFlat
        {
            DrawCenter = false, BorderColor = Amber,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
        });
        foreach (var color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color", "font_disabled_color" })
            theme.SetColor(color, "Button", Ink);
        return theme;
    }

    private static void Variation(Theme theme, string name, StyleBox panel)
    {
        theme.SetTypeVariation(name, "PanelContainer");
        theme.SetStylebox("panel", name, panel);
    }

    /// <summary>A 9-slice box: one-pixel rings from the outside in, around a flat fill.</summary>
    private static StyleBoxTexture Frame(Color fill, Color[] rings, float padX, float padY)
    {
        var size = rings.Length * 2 + 4;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (var i = 0; i < rings.Length; i++) image.FillRect(new Rect2I(i, i, size - 2 * i, size - 2 * i), rings[i]);
        image.FillRect(new Rect2I(rings.Length, rings.Length, 4, 4), fill);
        var box = new StyleBoxTexture { Texture = ImageTexture.CreateFromImage(image) };
        box.SetTextureMarginAll(rings.Length);
        box.ContentMarginLeft = box.ContentMarginRight = padX;
        box.ContentMarginTop = box.ContentMarginBottom = padY;
        return box;
    }
}
