namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    private static readonly HashSet<string> FarmObjectKinds = ["sprinkler", "decor", "hive", "bridge", "tapper", "drill", "rail", "rail_stop", "minecart", "fish_pond", "auto_collector"];
    private static readonly HashSet<string> SprinklerPatterns = ["cross4", "ring8"];

    private static void ValidateFarmObjects(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.FarmObjectsFile;
        foreach (var def in db.FarmObjects.Values)
        {
            var p = def.Id;
            CheckId(f, def.Id, e);
            Enum(f, $"{p}.kind", def.Kind, FarmObjectKinds, e);

            if (def.Kind == "sprinkler")
                Enum(f, $"{p}.pattern", def.Pattern, SprinklerPatterns, e);
            else if (!string.IsNullOrEmpty(def.Pattern))
                e.Add(new(f, $"{p}.pattern", "pattern is only allowed for sprinkler objects."));

            if (def.Materials.Count == 0)
                e.Add(new(f, $"{p}.materials", "needs at least one material."));
            Stacks(db, f, $"{p}.materials", def.Materials, e);

            if (def.Kind is "hive" or "tapper" or "fish_pond")
            {
                if (def.Outputs.Count == 0)
                    e.Add(new(f, $"{p}.outputs", $"{def.Kind} requires at least one output."));
                Stacks(db, f, $"{p}.outputs", def.Outputs, e);
                Ref(f, p, "workstation", def.Id, db.Workstations, e);
            }
            else if (def.Outputs.Count > 0)
            {
                e.Add(new(f, $"{p}.outputs", "outputs are only allowed for hive, tapper, or fish_pond objects."));
            }

            if (def.Kind == "drill")
                Ref(f, p, "workstation", def.Id, db.Workstations, e);

            if (def.Kind is "bridge" or "drill" or "rail" or "rail_stop" or "minecart" && def.Seasons.Count > 0)
                e.Add(new(f, $"{p}.seasons", $"seasons are not allowed for {def.Kind} objects."));

            foreach (var s in def.Seasons) Enum(f, $"{p}.seasons", s, Seasons, e);
            if (def.Seasons.Distinct().Count() != def.Seasons.Count)
                e.Add(new(f, $"{p}.seasons", "duplicate season."));
        }
    }
}
