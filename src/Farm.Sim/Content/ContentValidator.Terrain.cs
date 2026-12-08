namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    /// <summary>Kind every non-empty terrain table must define: the default ground (grass), walkable and buildable.</summary>
    private const int DefaultTerrainKind = 0;

    private static void ValidateTerrain(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.TerrainFile;
        foreach (var t in db.Terrain.Values)
        {
            var p = t.Id;
            CheckId(f, t.Id, e);
            if (t.Kind is < 0 or > ushort.MaxValue) e.Add(new(f, $"{p}.kind", "kind must be within 0..65535."));
        }

        foreach (var dup in db.Terrain.Values.GroupBy(t => t.Kind).Where(g => g.Count() > 1))
            foreach (var t in dup)
                e.Add(new(f, t.Id, $"kind {dup.Key} is shared by several terrain types."));

        if (db.Terrain.Count == 0) return;
        var ground = db.Terrain.Values.FirstOrDefault(t => t.Kind == DefaultTerrainKind);
        if (ground is null)
            e.Add(new(f, "", $"kind {DefaultTerrainKind} (default ground) is required."));
        else if (!ground.Walkable || !ground.Buildable)
            e.Add(new(f, ground.Id, "the default ground (kind 0) must be walkable and buildable."));
    }
}
