namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    private static void ValidateErrandLoot(ContentDatabase db, List<ContentIssue> e)
    {
        if (db.ErrandLoot.Count == 0) return;

        var f = ContentLoader.ErrandLootFile;
        var lureItems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var lure in db.LureRules.Values)
            foreach (var req in lure.RequiresStocked)
                lureItems.Add(req.Item);

        var seenItems = new HashSet<string>(StringComparer.Ordinal);
        var coveredSeasons = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < db.ErrandLoot.Count; i++)
        {
            var entry = db.ErrandLoot[i];
            var p = string.IsNullOrEmpty(entry.Item) ? $"[{i}]" : entry.Item;

            if (Ref(f, $"{p}.item", "item", entry.Item, db.Items, e))
            {
                if (!seenItems.Add(entry.Item))
                    e.Add(new(f, $"{p}.item", $"duplicate errand loot item '{entry.Item}'."));

                var item = db.Items[entry.Item];
                var allowed = item.Tags.Contains("seed")
                    || item.Tags.Contains("trinket")
                    || lureItems.Contains(entry.Item);
                if (!allowed)
                    e.Add(new(f, $"{p}.item", $"item '{entry.Item}' is not eligible for night errands (must have tag 'seed' or 'trinket', or appear in lure_rules.json)."));
            }

            if (entry.Weight is < 1 or > 1000)
                e.Add(new(f, $"{p}.weight", "weight must be within 1..1000."));

            if (entry.Min < 1 || entry.Max < entry.Min || entry.Max > 3)
                e.Add(new(f, $"{p}.min", "requires 1 <= min <= max <= 3."));

            foreach (var s in entry.Seasons)
                Enum(f, $"{p}.seasons", s, Seasons, e);

            if (entry.Seasons.Count == 0)
            {
                foreach (var s in SeasonNames) coveredSeasons.Add(s);
            }
            else
            {
                foreach (var s in entry.Seasons)
                    if (Seasons.Contains(s)) coveredSeasons.Add(s);
            }
        }

        foreach (var season in SeasonNames)
        {
            if (!coveredSeasons.Contains(season))
                e.Add(new(f, "seasons", $"no errand loot entry available for season '{season}'."));
        }
    }
}
