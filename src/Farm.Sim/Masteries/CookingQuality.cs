namespace Farm.Sim.Masteries;

/// <summary>
/// Culinary quality tier for player-cooked dishes (M3a.5 / Studio Director Decision A):
/// <see cref="Normal"/> is the default (stored as <c>null</c> on <c>ItemStack</c> for full compatibility),
/// while <see cref="Fine"/> and <see cref="Masterwork"/> boost sale value in M3a and dish effects in M3c.
/// </summary>
public enum CookingQuality
{
    Normal = 0,
    Fine = 1,
    Masterwork = 2,
}

public static class CookingQualities
{
    public const string NormalTag = "normal";
    public const string FineTag = "fine";
    public const string MasterworkTag = "masterwork";

    /// <summary>Canonical tag stored on <c>ItemStack.Quality</c> (<c>null</c> for normal).</summary>
    public static string? ToStackTag(CookingQuality quality) => quality switch
    {
        CookingQuality.Fine => FineTag,
        CookingQuality.Masterwork => MasterworkTag,
        _ => null,
    };

    /// <summary>Normalises a raw quality string to the canonical stack tag (<c>null</c> for normal/empty).</summary>
    public static string? NormalizeTag(string? tag) => tag?.Trim().ToLowerInvariant() switch
    {
        FineTag => FineTag,
        MasterworkTag => MasterworkTag,
        _ => null,
    };

    public static CookingQuality FromTag(string? tag) => NormalizeTag(tag) switch
    {
        FineTag => CookingQuality.Fine,
        MasterworkTag => CookingQuality.Masterwork,
        _ => CookingQuality.Normal,
    };

    public static string DisplayName(CookingQuality quality) => quality switch
    {
        CookingQuality.Fine => "Fine",
        CookingQuality.Masterwork => "Masterwork",
        _ => "Normal",
    };

    /// <summary>Sort rank used so <c>Inventory.Remove</c> consumes lower quality stacks first (zero malus).</summary>
    public static int Rank(string? tag) => (int)FromTag(tag);

    /// <summary>Sale value multiplier applied to cooked dishes in M3a (Decision A).</summary>
    public static double ValueMultiplier(CookingQuality quality) => quality switch
    {
        CookingQuality.Fine => 1.25,
        CookingQuality.Masterwork => 1.50,
        _ => 1.0,
    };

    public static double ValueMultiplier(string? tag) => ValueMultiplier(FromTag(tag));
}
