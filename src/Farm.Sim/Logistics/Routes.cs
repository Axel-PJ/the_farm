using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

public sealed class RouteState
{
    public EntityId Source { get; set; }
    public EntityId Target { get; set; }
    public string? Item { get; set; }      // null = tout objet
    public int? Maintain { get; set; }     // null = pas de seuil
}

public enum RouteError
{
    None,
    UnknownSource,
    UnknownTarget,
    SameEndpoint,
    UnknownItem,
    BadMaintain,
    MaintainNeedsItem,
    StationNeedsItem,
    ItemNotUsed,
    Cycle,
}

public static class Routes
{
    public const string EntityKind = "route";
    public const int MaxMaintain = 9999;

    public static bool IsRoute(Entity e) => e.Kind == EntityKind;
    public static RouteState GetState(Entity e) => LogisticsJson.Read<RouteState>(e);
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsRoute);

    private static bool IsEndpoint(Entity e) => Stockpiles.IsStockpile(e) || Workstations.IsStation(e) || Rails.IsStop(e);

    private static bool IsCycleNode(Entity e) => Stockpiles.IsStockpile(e) || Rails.IsStop(e);

    private static bool ItemsCompatible(string? a, string? b) => a is null || b is null || a == b;

    public static (Entity? Route, RouteError Error) Create(
        World world, ContentDatabase db, EntityId source, EntityId target, string? item = null, int? maintain = null)
    {
        if (!world.TryGetEntity(source, out var src) || !IsEndpoint(src))
            return (null, RouteError.UnknownSource);
        if (!world.TryGetEntity(target, out var dst) || !IsEndpoint(dst))
            return (null, RouteError.UnknownTarget);
        if (source == target)
            return (null, RouteError.SameEndpoint);
        if (item is not null && !db.Items.ContainsKey(item))
            return (null, RouteError.UnknownItem);
        if (maintain is < 1 or > MaxMaintain)
            return (null, RouteError.BadMaintain);
        if (maintain is not null && item is null)
            return (null, RouteError.MaintainNeedsItem);
        if (Workstations.IsStation(dst))
        {
            if (item is null)
                return (null, RouteError.StationNeedsItem);
            if (!StationUsesItem(db, dst.Def!, item))
                return (null, RouteError.ItemNotUsed);
        }
        if (IsCycleNode(src) && IsCycleNode(dst) && WouldCycle(world, source, target, item))
            return (null, RouteError.Cycle);

        var e = world.Spawn(EntityKind, null, src.X, src.Y);
        LogisticsJson.Write(e, new RouteState
        {
            Source = source,
            Target = target,
            Item = item,
            Maintain = maintain,
        });
        return (e, RouteError.None);
    }

    public static bool Delete(World world, EntityId routeId)
    {
        if (!world.TryGetEntity(routeId, out var e) || !IsRoute(e))
            return false;
        world.RemoveEntity(routeId);
        foreach (var w in Workers.All(world))
        {
            if (Workers.GetState(w).PinnedRoute == routeId)
                Workers.SetPinnedRoute(w, EntityId.None);
        }
        return true;
    }

    public static IReadOnlyList<EntityId> Orphans(World world)
    {
        var list = new List<EntityId>();
        foreach (var r in All(world))
        {
            var s = GetState(r);
            if (!world.TryGetEntity(s.Source, out var src) || !IsEndpoint(src)
                || !world.TryGetEntity(s.Target, out var dst) || !IsEndpoint(dst))
                list.Add(r.Id);
        }
        return list;
    }

    public static int Amount(int carry, int available, int room, int? maintain, int atTarget, int inTransit)
    {
        long n = Math.Min(carry, Math.Min(available, room));
        if (maintain is { } m)
            n = Math.Min(n, (long)m - atTarget - inTransit);
        return n <= 0 ? 0 : (int)n;
    }

    private static bool StationUsesItem(ContentDatabase db, string stationDef, string item)
    {
        if (!db.Workstations.TryGetValue(stationDef, out var wd)) return false;
        foreach (var rid in wd.Recipes)
        {
            if (db.Recipes.TryGetValue(rid, out var r) && !r.HandsOnOnly && r.Inputs.Any(i => i.Item == item))
                return true;
        }
        return false;
    }

    internal static bool WouldCycle(World world, EntityId source, EntityId target, string? item)
    {
        var edges = new Dictionary<EntityId, List<(EntityId Target, string? Item)>>();
        foreach (var r in All(world))
        {
            var s = GetState(r);
            if (!world.TryGetEntity(s.Source, out var rSrc) || !IsCycleNode(rSrc)) continue;
            if (!world.TryGetEntity(s.Target, out var rDst) || !IsCycleNode(rDst)) continue;
            if (!edges.TryGetValue(s.Source, out var list))
                edges[s.Source] = list = [];
            list.Add((s.Target, s.Item));
        }
        foreach (var c in Rails.AllCarts(world))
        {
            var cs = Rails.GetCart(c);
            if (!edges.TryGetValue(cs.LoadStop, out var list))
                edges[cs.LoadStop] = list = [];
            list.Add((cs.UnloadStop, null));
        }

        var visited = new HashSet<(EntityId Node, string? Item)>();
        var queue = new Queue<(EntityId Node, string? Item)>();
        visited.Add((target, item));
        queue.Enqueue((target, item));

        while (queue.Count > 0)
        {
            var (node, curItem) = queue.Dequeue();
            if (!edges.TryGetValue(node, out var nexts)) continue;
            foreach (var (next, edgeItem) in nexts)
            {
                if (!ItemsCompatible(curItem, edgeItem)) continue;
                if (next == source) return true;
                var nextItem = curItem ?? edgeItem;
                if (visited.Add((next, nextItem)))
                    queue.Enqueue((next, nextItem));
            }
        }
        return false;
    }
}
