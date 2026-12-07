namespace Farm.Protocol.Client;

/// <summary>Which evolution icon a worker shows above its head (M2 creature evolution, §1 and §3.1).</summary>
public enum EvolutionIcon { None, Sparkle, OakLeaf, BonsaiBlossom }

/// <summary>
/// Picks the evolution icon and its tint from the replicated <c>EligibleStage</c> / <c>LeadingBranch</c> fields.
/// Pure and Godot-free: the client renders whatever this returns.
/// </summary>
public static class EvolutionIcons
{
    private const string ElderOakBranch = "elder_oak_treant";
    private const string BonsaiBranch = "bonsai_treant";

    /// <summary>
    /// No icon until the creature is eligible (the branch is tracked earlier, so it is ignored then).
    /// Eligible: green leaf for the Elder Oak branch, pink blossom for Bonsai, otherwise a sparkle.
    /// </summary>
    public static EvolutionIcon For(string? eligibleStage, string? leadingBranch)
    {
        if (string.IsNullOrEmpty(eligibleStage)) return EvolutionIcon.None;
        if (leadingBranch == ElderOakBranch) return EvolutionIcon.OakLeaf;
        if (leadingBranch == BonsaiBranch) return EvolutionIcon.BonsaiBlossom;
        return EvolutionIcon.Sparkle;
    }

    /// <summary>The icon's tint colour.</summary>
    public static DayNight.Rgb Tint(EvolutionIcon icon) => icon switch
    {
        EvolutionIcon.Sparkle => new DayNight.Rgb(1.0f, 0.85f, 0.3f),
        EvolutionIcon.OakLeaf => new DayNight.Rgb(0.35f, 0.8f, 0.3f),
        EvolutionIcon.BonsaiBlossom => new DayNight.Rgb(1.0f, 0.6f, 0.75f),
        _ => new DayNight.Rgb(0f, 0f, 0f),
    };
}
