using Farm.Sim.Content;

namespace Farm.Protocol.Client;

/// <summary>
/// Pure, Godot-free view helpers for the Town Ledger "Routes" section.
/// </summary>
public static class RouteView
{
    public static List<ulong> AllEndpoints(
        IReadOnlyList<StockpileSnapshot> stockpiles,
        IReadOnlyList<StationSnapshot> stations,
        IReadOnlyList<RailStopSnapshot>? railStops = null)
    {
        var list = new List<ulong>(stockpiles.Count + stations.Count + (railStops?.Count ?? 0));
        foreach (var z in stockpiles) list.Add(z.Id);
        foreach (var st in stations) list.Add(st.Id);
        if (railStops is not null)
            foreach (var rs in railStops) list.Add(rs.Id);
        return list;
    }

    public static string Endpoint(
        ContentDatabase db,
        ulong id,
        IReadOnlyList<StationSnapshot> stations,
        IReadOnlyList<StockpileSnapshot> stockpiles,
        IReadOnlyList<RailStopSnapshot>? railStops = null)
    {
        foreach (var z in stockpiles)
            if (z.Id == id) return $"Stockpile #{z.Id}";
        foreach (var st in stations)
            if (st.Id == id)
            {
                var name = db.Workstations.TryGetValue(st.Def, out var def) ? def.Name : st.Def;
                return $"{name} ({st.X},{st.Y})";
            }
        if (railStops is not null)
        {
            foreach (var rs in railStops)
                if (rs.Id == id) return $"Rail Stop ({rs.X},{rs.Y})";
        }
        return $"#{id}";
    }

    public static string Line(
        ContentDatabase db,
        RouteSnapshot route,
        IReadOnlyList<StationSnapshot> stations,
        IReadOnlyList<StockpileSnapshot> stockpiles,
        IReadOnlyList<WorkerSnapshot> workers,
        IReadOnlyList<RailStopSnapshot>? railStops = null)
    {
        var src = Endpoint(db, route.SourceId, stations, stockpiles, railStops);
        var dst = Endpoint(db, route.TargetId, stations, stockpiles, railStops);
        var item = string.IsNullOrEmpty(route.Item)
            ? "any item"
            : db.Items.TryGetValue(route.Item, out var def) ? def.Name : route.Item;

        var porters = new List<string>();
        foreach (var w in workers)
            if (w.PinnedRoute == route.Id) porters.Add(w.Name);
        var porterText = porters.Count > 0 ? string.Join(", ", porters) : "none";

        return route.Maintain != 0
            ? $"Route #{route.Id}: {src} -> {dst} | {item} | maintain {route.Maintain} | porters: {porterText}"
            : $"Route #{route.Id}: {src} -> {dst} | {item} | porters: {porterText}";
    }

    public static ulong NextPin(IReadOnlyList<RouteSnapshot> routes, ulong current)
    {
        if (routes.Count == 0) return 0;
        if (current == 0) return routes[0].Id;
        for (var i = 0; i < routes.Count; i++)
        {
            if (routes[i].Id == current)
                return i + 1 < routes.Count ? routes[i + 1].Id : 0;
        }
        return 0;
    }

    public static int NextMaintain(int current) => current switch
    {
        0 => 10,
        10 => 20,
        20 => 40,
        _ => 0,
    };

    public static IReadOnlyList<string> ItemChoices(
        ContentDatabase db,
        ulong sourceId,
        ulong targetId,
        IReadOnlyList<StationSnapshot> stations,
        IReadOnlyList<StockpileSnapshot> stockpiles,
        IReadOnlyList<RailStopSnapshot>? railStops = null)
    {
        StationSnapshot? targetStation = null;
        foreach (var st in stations)
            if (st.Id == targetId) { targetStation = st; break; }

        if (targetStation is not null)
        {
            if (!db.Workstations.TryGetValue(targetStation.Def, out var wd)) return [];
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rid in wd.Recipes)
            {
                if (!db.Recipes.TryGetValue(rid, out var r) || r.HandsOnOnly) continue;
                foreach (var inp in r.Inputs) set.Add(inp.Item);
            }
            var list = set.ToList();
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        var result = new List<string> { "" };
        List<ItemCount>? sourceItems = null;
        foreach (var z in stockpiles)
            if (z.Id == sourceId) { sourceItems = z.Items; break; }
        if (sourceItems is null)
        {
            foreach (var st in stations)
                if (st.Id == sourceId) { sourceItems = st.Output; break; }
        }
        if (sourceItems is null && railStops is not null)
        {
            foreach (var rs in railStops)
                if (rs.Id == sourceId) { sourceItems = rs.Items; break; }
        }

        if (sourceItems is not null)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ic in sourceItems)
                if (ic.N > 0 && !string.IsNullOrEmpty(ic.Item)) set.Add(ic.Item);
            var sorted = set.ToList();
            sorted.Sort(StringComparer.Ordinal);
            result.AddRange(sorted);
        }
        return result;
    }
}
