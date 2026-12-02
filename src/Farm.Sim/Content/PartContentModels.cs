namespace Farm.Sim.Content;

/// <summary>
/// One golem part (<c>parts.json</c>). <c>stat_mods</c> are ABSOLUTE overrides of the named stat
/// (same convention as stage <c>stat_mods</c> in <c>StageEffectsDef</c>), not multipliers or deltas.
/// </summary>
public sealed class PartDef : ContentObject
{
    public string Id { get; set; } = "";
    /// <summary>Slot the part fits into (<see cref="PartSlots.Golem"/> is the only kind for now).</summary>
    public string SlotKind { get; set; } = "";
    public Dictionary<string, double> StatMods { get; set; } = [];
}

/// <summary>Part slot kinds and the stat keys a part may override.</summary>
public static class PartSlots
{
    public const string Golem = "golem";
    public const int Count = 2;

    public static readonly IReadOnlySet<string> PartStatKeys
        = new HashSet<string> { "work_speed", "move_speed", "carry", "tank", "burn_per_hour" };
}
