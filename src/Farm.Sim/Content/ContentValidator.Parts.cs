namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    private static readonly HashSet<string> PartSlotKinds = [PartSlots.Golem];
    private const string GolemPartTag = "golem_part";

    private static void ValidateParts(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.PartsFile;
        foreach (var part in db.Parts.Values)
        {
            var p = part.Id;
            CheckId(f, part.Id, e);
            Enum(f, $"{p}.slot_kind", part.SlotKind, PartSlotKinds, e);
            if (part.StatMods.Count == 0) e.Add(new(f, $"{p}.stat_mods", "at least one stat mod required."));
            foreach (var (stat, value) in part.StatMods)
            {
                if (!PartSlots.PartStatKeys.Contains(stat)) e.Add(new(f, $"{p}.stat_mods.{stat}", $"unknown stat '{stat}'."));
                if (value <= 0) e.Add(new(f, $"{p}.stat_mods.{stat}", "must be > 0."));
            }
            if (!db.Items.TryGetValue(part.Id, out var item) || !item.Tags.Contains(GolemPartTag))
                e.Add(new(f, p, "item with tag golem_part required."));
        }
    }
}
