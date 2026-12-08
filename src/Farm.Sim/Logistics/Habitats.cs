using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>Runtime state of a placed habitat. The lure dwell timer is saved per habitat (ADR-003).</summary>
public sealed class HabitatState
{
    /// <summary>Worker living here (<see cref="EntityId.None"/> = unclaimed).</summary>
    public EntityId Occupant { get; set; }
    /// <summary>A lured creature currently walking in.</summary>
    public EntityId Arriving { get; set; }
    /// <summary>World tick the current dwell began, or -1 when no dwell is running.</summary>
    public long DwellStartTick { get; set; } = -1;
}

public static class Habitats
{
    public const string EntityKind = "habitat";

    public static bool IsHabitat(Entity e) => e.Kind == EntityKind && e.Def is not null;
    public static HabitatState GetState(Entity e) => LogisticsJson.Read<HabitatState>(e);
    public static void SetState(Entity e, HabitatState s) => LogisticsJson.Write(e, s);
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsHabitat);

    /// <summary>Places a habitat (top-left anchor); null when out of bounds, overlapping another structure, or on the wrong indoor/outdoor tiles.</summary>
    public static Entity? Place(World world, ContentDatabase db, string defId, int x, int y)
    {
        var def = db.Habitats[defId];
        var (w, h) = (def.Size[0], def.Size[1]);
        if (!World.InBounds(x, y) || !World.InBounds(x + w - 1, y + h - 1)) return null;
        if (Landmarks.Blocks(world, x, y, w, h)) return null;
        if (Farming.FarmObjects.Blocks(world, x, y, w, h)) return null;
        if (!db.CanBuildOn(world, x, y, w, h)) return null;
        if (Rails.Blocks(world, x, y, w, h)) return null;
        foreach (var o in world.Entities)
        {
            var (ow, oh) = o.Kind switch
            {
                Stockpiles.EntityKind => (Stockpiles.GetState(o).W, Stockpiles.GetState(o).H),
                Habitats.EntityKind => (db.Habitats[o.Def!].Size[0], db.Habitats[o.Def!].Size[1]),
                Workstations.EntityKind => (db.Workstations[o.Def!].Size[0], db.Workstations[o.Def!].Size[1]),
                _ => (0, 0),
            };
            if (ow > 0 && Stockpiles.Overlaps(x, y, w, h, o.X, o.Y, ow, oh)) return null;
        }
        for (var ty = y; ty < y + h; ty++)
            for (var tx = x; tx < x + w; tx++)
            {
                if (world.GetTile(tx, ty).Environment != def.Environment) return null;
            }
        var e = world.Spawn(EntityKind, defId, x, y);
        SetState(e, new HabitatState());
        return e;
    }
}
