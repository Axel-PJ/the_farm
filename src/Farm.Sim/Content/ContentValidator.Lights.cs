namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    private static void ValidateLights(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.LightsFile;
        foreach (var l in db.Lights.Values)
        {
            var p = l.Id;
            CheckId(f, l.Id, e);
            if (l.Radius is < 1 or > 32) e.Add(new(f, $"{p}.radius", "radius must be within 1..32."));
            if (l.BurnTicks < 1) e.Add(new(f, $"{p}.burn_ticks", "burn_ticks must be >= 1."));
            if (double.IsNaN(l.TendThreshold) || l.TendThreshold is <= 0 or >= 1)
                e.Add(new(f, $"{p}.tend_threshold", "tend_threshold must be strictly between 0 and 1."));
            if (double.IsNaN(l.WorkUnits) || l.WorkUnits <= 0)
                e.Add(new(f, $"{p}.work_units", "work_units must be > 0."));
        }
    }
}
