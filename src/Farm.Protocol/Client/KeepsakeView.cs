using Farm.Sim.Content;

namespace Farm.Protocol.Client;

/// <summary>
/// Client view of species keepsakes (M2.5): the held-item tint and the field-guide line. Pure and Godot-free:
/// the client renders whatever this returns.
/// </summary>
public static class KeepsakeView
{
    /// <summary>Metal tint (<c>material</c>, <c>ore</c>): cool silver.</summary>
    private static readonly DayNight.Rgb MetalTint = new(0.72f, 0.78f, 0.86f);
    /// <summary>Food tint (<c>food</c>, <c>food_ingredient</c>, <c>crop</c>): warm amber.</summary>
    private static readonly DayNight.Rgb FoodTint = new(1.0f, 0.72f, 0.4f);
    /// <summary>Anything else, and unknown items: a neutral light grey.</summary>
    private static readonly DayNight.Rgb NeutralTint = new(0.9f, 0.9f, 0.9f);

    private static readonly HashSet<string> MetalTags = ["material", "ore"];
    private static readonly HashSet<string> FoodTags = ["food", "food_ingredient", "crop"];

    /// <summary>Null if nothing is held. Tinted by the item's tags: metal, food, otherwise neutral.</summary>
    public static DayNight.Rgb? Tint(ContentDatabase db, string? heldItem)
    {
        if (string.IsNullOrEmpty(heldItem)) return null;
        if (!db.Items.TryGetValue(heldItem, out var item)) return NeutralTint;
        if (item.Tags.Any(MetalTags.Contains)) return MetalTint;
        if (item.Tags.Any(FoodTags.Contains)) return FoodTint;
        return NeutralTint;
    }

    /// <summary>"Keepsake: Copper Bar (+10% move speed)", or null if the species has no keepsake (or is unknown).</summary>
    public static string? GuideLine(ContentDatabase db, string species)
    {
        if (!db.Species.TryGetValue(species, out var sp) || sp.Keepsake is not { } k) return null;

        var what = k.Item is not null
            ? (db.Items.TryGetValue(k.Item, out var item) ? item.Name : k.Item)
            : $"any {(k.Tag ?? "").Replace('_', ' ')}";

        var (stat, mult) = k.StatMods.First();
        var percent = (int)Math.Round((mult - 1) * 100, MidpointRounding.AwayFromZero);
        return $"Keepsake: {what} (+{percent}% {stat.Replace('_', ' ')})";
    }
}
