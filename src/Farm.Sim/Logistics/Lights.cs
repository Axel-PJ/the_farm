using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>Saved state of a placed light source (ADR-008 §3): only <c>tended_tick</c> is persisted.</summary>
public sealed class LightState
{
    public long TendedTick { get; set; }
}

public enum LightPhase { Lit, Dim, Out }

public sealed record LightSource(Entity Entity, LightDef Def, long TendedTick);

/// <summary>
/// Pure rules for cave light sources (ADR-008 §3): brightness is always derived from <c>tended_tick</c>, never stored per tile.
/// A lantern at 0.0 goes out without ever breaking or disappearing.
/// </summary>
public static class Lights
{
    public const string EntityKind = "light";

    public static bool IsLight(Entity e) => e.Kind == EntityKind && e.Def is not null;
    public static LightState GetState(Entity e) => LogisticsJson.Read<LightState>(e);
    public static void SetState(Entity e, LightState s) => LogisticsJson.Write(e, s);
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsLight);

    public static double Brightness(LightDef def, long tendedTick, long now) =>
        Math.Clamp(1.0 - (now - tendedTick) / (double)def.BurnTicks, 0.0, 1.0);

    public static bool NeedsTending(LightDef def, long tendedTick, long now) =>
        Brightness(def, tendedTick, now) < def.TendThreshold;

    public static LightPhase PhaseAt(LightDef def, long tendedTick, long now)
    {
        var b = Brightness(def, tendedTick, now);
        if (b <= 0.0) return LightPhase.Out;
        return b < def.TendThreshold ? LightPhase.Dim : LightPhase.Lit;
    }

    public static IReadOnlyList<LightSource> Sources(World world, ContentDatabase db)
    {
        var list = new List<LightSource>();
        foreach (var e in world.Entities)
        {
            if (IsLight(e) && db.Lights.TryGetValue(e.Def!, out var def))
                list.Add(new LightSource(e, def, GetState(e).TendedTick));
            else if (e.Kind == "player")
            {
                var mountRadius = Farm.Sim.Mounts.MountRules.ActiveCaveLightRadius(db, e);
                if (mountRadius > 0)
                    list.Add(new LightSource(e, new LightDef { Id = "mount_light", Name = "Mount Light", Radius = mountRadius, BurnTicks = int.MaxValue, TendThreshold = 0, WorkUnits = 0 }, world.Clock.TickCount));
            }
        }
        return list;
    }

    /// <summary>True when any source has <c>Brightness &gt; 0</c> and covers (x, y) within its disc radius (walls do not block light).</summary>
    public static bool IsLit(IReadOnlyList<LightSource> sources, int x, int y, long now)
    {
        foreach (var s in sources)
        {
            if (Brightness(s.Def, s.TendedTick, now) <= 0.0) continue;
            long dx = x - s.Entity.X;
            long dy = y - s.Entity.Y;
            long r = s.Def.Radius;
            if (dx * dx + dy * dy <= r * r) return true;
        }
        return false;
    }

    /// <summary>Places a light on a walkable cave tile free of blocking structures (workers and players do not block).</summary>
    public static Entity? Place(World world, ContentDatabase db, string defId, int x, int y)
    {
        if (!db.Lights.ContainsKey(defId) || !World.InBounds(x, y)) return null;
        var tile = world.GetTile(x, y);
        if (!tile.Cave || !db.IsWalkable(tile.Kind)) return null;
        if (Construction.Construction.BlocksFootprint(world, x, y, 1, 1)) return null;
        if (Rails.HasRail(world, x, y)) return null;

        foreach (var o in world.Entities)
        {
            if (o.Kind != Workers.EntityKind && o.Kind != "player" && o.X == x && o.Y == y) return null;
            if (Stockpiles.IsStockpile(o))
            {
                var zs = Stockpiles.GetState(o);
                if (Stockpiles.Overlaps(x, y, 1, 1, o.X, o.Y, zs.W, zs.H)) return null;
            }
            else if (Workstations.IsStation(o) && Workstations.Covers(db, o, x, y))
            {
                return null;
            }
        }

        var e = world.Spawn(EntityKind, defId, x, y);
        SetState(e, new LightState { TendedTick = world.Clock.TickCount });
        return e;
    }

    /// <summary>Refreshes the lantern's <c>tended_tick</c> to <paramref name="now"/> (free, works even from 0.0).</summary>
    public static void Tend(Entity light, long now) => SetState(light, new LightState { TendedTick = now });
}
