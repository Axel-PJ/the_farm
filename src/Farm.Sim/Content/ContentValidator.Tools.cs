namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    private static readonly HashSet<string> ToolShapes = ["single", "line3", "square3", "square5"];

    private static void ValidateTools(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.ToolsFile;
        foreach (var t in db.Tools.Values)
        {
            var p = t.Id;
            CheckId(f, t.Id, e);
            if (t.Tiers.Count == 0) { e.Add(new(f, $"{p}.tiers", "at least one tier required.")); continue; }
            var seen = new HashSet<string>();
            for (var i = 0; i < t.Tiers.Count; i++)
            {
                var tier = t.Tiers[i]; var tp = $"{p}.tiers[{i}]";
                CheckId(f, tier.Id, e, $"{tp}.id");
                if (!seen.Add(tier.Id)) e.Add(new(f, tp, $"duplicate tier id '{tier.Id}'."));
                Enum(f, $"{tp}.shape", tier.Shape, ToolShapes, e);
                if (tier.UseSpeed <= 0) e.Add(new(f, $"{tp}.use_speed", "must be > 0."));
                if (tier.Power < 1) e.Add(new(f, $"{tp}.power", "must be >= 1."));
                if (i == 0 && tier.Upgrade is not null) e.Add(new(f, tp, "the starter tier has no upgrade cost."));
                if (i > 0)
                {
                    if (tier.Upgrade is null) e.Add(new(f, tp, "upgrade cost required for every tier after the first."));
                    else
                    {
                        Stacks(db, f, $"{tp}.upgrade.items", tier.Upgrade.Items, e);
                        if (tier.Upgrade.Gold < 0) e.Add(new(f, $"{tp}.upgrade.gold", "must be >= 0."));
                    }
                }
            }
        }

        var nf = ContentLoader.ResourceNodesFile;
        foreach (var n in db.ResourceNodes.Values)
        {
            var p = n.Id;
            CheckId(nf, n.Id, e);
            if (Ref(nf, $"{p}.tool", "tool", n.Tool, db.Tools, e) && !db.Tools[n.Tool].Tiers.Any(t => t.Id == n.MinTier))
                e.Add(new(nf, $"{p}.min_tier", $"'{n.MinTier}' is not a tier of tool '{n.Tool}'."));
            if (n.Hp < 1) e.Add(new(nf, $"{p}.hp", "must be >= 1."));
            if (n.Yields.Count == 0) e.Add(new(nf, $"{p}.yields", "at least one yield required."));
            for (var i = 0; i < n.Yields.Count; i++)
            {
                Ref(nf, $"{p}.yields[{i}].item", "item", n.Yields[i].Item, db.Items, e);
                if (n.Yields[i].Min < 1 || n.Yields[i].Max < n.Yields[i].Min) e.Add(new(nf, $"{p}.yields[{i}]", "yield requires 1 <= min <= max."));
            }
            if (n.RegenDaysMin < 0 || n.RegenDaysMax < n.RegenDaysMin) e.Add(new(nf, p, "regen days require 0 <= min <= max."));
            if (n.ReplantItem is not null) Ref(nf, $"{p}.replant_item", "item", n.ReplantItem, db.Items, e);
            if (n.GrowDays < 0) e.Add(new(nf, $"{p}.grow_days", "must be >= 0."));
        }
    }
}
