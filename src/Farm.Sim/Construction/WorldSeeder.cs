using Farm.Sim.Content;

namespace Farm.Sim.Construction;

/// <summary>
/// Pre-places the M2 starting town at world creation (ADR-006 Step 3): the run-down Farmhouse (its bed already works) and the
/// three Landmark ruins. Anchors are fixed layout constants (no RNG); the Farmhouse sits beside the default spawn tile, and every site stays inside the resource-node ring (<c>ResourceNodeSeeder.TreeRing</c>).
/// Idempotent: a building that already has a site/building entity is skipped.
/// </summary>
public static class WorldSeeder
{
    /// <summary>Anchor (top-left) of each pre-placed building, plus the bed's offset for the farmhouse.</summary>
    public static readonly IReadOnlyDictionary<string, (int X, int Y)> Layout = new Dictionary<string, (int, int)>
    {
        ["farmhouse_repair"] = (122, 124),
        ["landmark_market"] = (134, 112),
        ["landmark_smithy"] = (134, 138),
        ["landmark_botanical"] = (109, 116),
    };

    /// <summary>Bed tile relative to the farmhouse anchor (inside its interior).</summary>
    public static readonly (int X, int Y) FarmhouseBed = (4, 1);

    public static void Seed(World world, ContentDatabase db)
    {
        foreach (var (id, (x, y)) in Layout.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!db.Buildings.TryGetValue(id, out var def)) continue; // content without M2 buildings
            var r = Construction.Place(world, db, id, x, y, ignoreUnlock: true);
            if (!r.Ok) continue;
            if (id == "farmhouse_repair")
            {
                // Run-down but lived in: the interior is already roof-off indoor floor and the bed works from day 1.
                Construction.StampInterior(world, def, x, y);
                world.Spawn(Beds.EntityKind, Beds.EntityKind, x + FarmhouseBed.X, y + FarmhouseBed.Y);
            }
        }
    }
}
