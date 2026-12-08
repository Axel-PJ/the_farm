using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>Item filter for a stockpile zone (ADR-003). Both allow lists empty = accept everything not denied.</summary>
public sealed class StockpileFilter
{
    public List<string> AllowTags { get; set; } = [];
    public List<string> AllowItems { get; set; } = [];
    public List<string> DenyItems { get; set; } = [];
}

/// <summary>Runtime state of a stockpile zone. Anchor (x, y) is the entity position; the rect is <c>[X, Y, W, H]</c>.</summary>
public sealed class StockpileState
{
    public int W { get; set; } = 1;
    public int H { get; set; } = 1;
    public StockpileFilter Filter { get; set; } = new();
    public int Priority { get; set; } = 2;
    public int CapacityPerTile { get; set; } = 1;
    public Inventory Items { get; set; } = new();
}

/// <summary>Stockpile zones. All zones are shared by every player (shared town economy).</summary>
public static class Stockpiles
{
    public const string EntityKind = "stockpile";

    public static bool IsStockpile(Entity e) => e.Kind == EntityKind;
    public static StockpileState GetState(Entity e) => LogisticsJson.Read<StockpileState>(e);
    public static void SetState(Entity e, StockpileState s) => LogisticsJson.Write(e, s);
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsStockpile);

    /// <summary>Creates a zone; returns null when out of bounds or overlapping a station/another stockpile.</summary>
    public static Entity? Create(World world, ContentDatabase db, int x, int y, int w, int h,
        StockpileFilter? filter = null, int priority = 2, int capacityPerTile = 1)
    {
        if (w < 1 || h < 1 || capacityPerTile < 1) return null;
        if (!World.InBounds(x, y) || !World.InBounds(x + w - 1, y + h - 1)) return null;
        if (Construction.Construction.BlocksFootprint(world, x, y, w, h)) return null;
        if (Landmarks.Blocks(world, x, y, w, h)) return null;
        if (Farming.FarmObjects.Blocks(world, x, y, w, h)) return null;
        if (Rails.Blocks(world, x, y, w, h)) return null;
        if (!db.CanBuildOn(world, x, y, w, h)) return null;
        foreach (var other in world.Entities)
        {
            if (other.Kind == EntityKind)
            {
                var s = GetState(other);
                if (Overlaps(x, y, w, h, other.X, other.Y, s.W, s.H)) return null;
            }
            else if (Workstations.IsStation(other))
            {
                var d = db.Workstations[other.Def!];
                if (Overlaps(x, y, w, h, other.X, other.Y, d.Size[0], d.Size[1])) return null;
            }
        }
        var e = world.Spawn(EntityKind, null, x, y);
        SetState(e, new StockpileState
        {
            W = w, H = h, Filter = filter ?? new StockpileFilter(), Priority = priority, CapacityPerTile = capacityPerTile,
            Items = new Inventory(w * h * capacityPerTile),
        });
        return e;
    }

    /// <summary>Changes the filter/priority of a zone (items that no longer match are re-hauled by workers).</summary>
    public static void Configure(Entity e, StockpileFilter? filter = null, int? priority = null)
    {
        var s = GetState(e);
        if (filter is not null) s.Filter = filter;
        if (priority is { } p) s.Priority = p;
        SetState(e, s);
    }

    public static bool Accepts(ContentDatabase db, StockpileState s, string item)
    {
        var f = s.Filter;
        if (f.DenyItems.Contains(item)) return false;
        if (f.AllowItems.Count == 0 && f.AllowTags.Count == 0) return true;
        if (f.AllowItems.Contains(item)) return true;
        return db.Items.TryGetValue(item, out var def) && def.Tags.Any(f.AllowTags.Contains);
    }

    /// <summary>How many of <paramref name="item"/> (with optional <paramref name="quality"/>) still fit (0 when the zone doesn't accept it).</summary>
    public static int Room(ContentDatabase db, StockpileState s, string item, string? quality = null) =>
        Accepts(db, s, item) ? s.Items.Room(db, item, quality) : 0;

    /// <summary>Drops <paramref name="n"/> of <paramref name="item"/> into the nearest stockpiles that accept it, nearest-first (ties by zone id). Returns the amount actually stored.</summary>
    public static int StoreNearest(World world, ContentDatabase db, int x, int y, string item, int n, string? quality = null)
    {
        if (!db.Items.ContainsKey(item)) return 0;
        var left = n;
        foreach (var z in All(world).OrderBy(z => Snapshot.Manhattan(z.X, z.Y, x, y)).ThenBy(z => z.Id.Value))
        {
            if (left <= 0) break;
            var st = GetState(z);
            var put = Math.Min(left, Room(db, st, item, quality));
            if (put <= 0) continue;
            left -= st.Items.Add(db, item, put, quality);
            SetState(z, st);
        }
        return n - left;
    }

    public static bool Overlaps(int ax, int ay, int aw, int ah, int bx, int by, int bw, int bh) =>
        ax < bx + bw && bx < ax + aw && ay < by + bh && by < ay + ah;
}

/// <summary>Shared town inventory: the sum of every stockpile (zone-scoped queries via <c>count_in</c>).</summary>
public static class Town
{
    /// <summary>Total of <paramref name="item"/> in zones matched by <paramref name="countIn"/> (<c>stockpile:any</c> or <c>stockpile:&lt;zoneId&gt;</c>).</summary>
    public static int Count(World world, string item, string countIn = "stockpile:any")
    {
        var total = 0;
        foreach (var z in Zones(world, countIn)) total += Stockpiles.GetState(z).Items.Count(item);
        return total;
    }

    public static IEnumerable<Entity> Zones(World world, string countIn)
    {
        const string prefix = "stockpile:";
        var scope = countIn.StartsWith(prefix, StringComparison.Ordinal) ? countIn[prefix.Length..] : "any";
        if (scope == "any") return Stockpiles.All(world);
        return ulong.TryParse(scope, out var id) && world.TryGetEntity(new EntityId(id), out var e) && Stockpiles.IsStockpile(e) ? [e] : [];
    }

    public static bool IsValidCountIn(string countIn) =>
        countIn == "stockpile:any" || (countIn.StartsWith("stockpile:", StringComparison.Ordinal) && ulong.TryParse(countIn["stockpile:".Length..], out _));

    /// <summary>Removes up to <paramref name="n"/> from stockpiles (lowest entity id first); returns the amount removed.</summary>
    public static int Take(World world, string item, int n)
    {
        var left = n;
        foreach (var z in Stockpiles.All(world))
        {
            if (left <= 0) break;
            var s = Stockpiles.GetState(z);
            var take = Math.Min(left, s.Items.Count(item));
            if (take <= 0 || !s.Items.Remove(item, take)) continue;
            Stockpiles.SetState(z, s);
            left -= take;
        }
        return n - left;
    }

    /// <summary>Stock of <paramref name="item"/> no job has claimed for pickup (<paramref name="claims"/> = the live job claims).</summary>
    public static int CountUnreserved(World world, string item, Reservations claims) =>
        Stockpiles.All(world).Sum(z => Unreserved(z, Stockpiles.GetState(z), item, claims));

    /// <summary>Like <see cref="Take"/>, but never touches units a job has claimed, so in-flight hauls still find their goods.</summary>
    public static int TakeUnreserved(World world, string item, int n, Reservations claims)
    {
        var left = n;
        foreach (var z in Stockpiles.All(world))
        {
            if (left <= 0) break;
            var s = Stockpiles.GetState(z);
            var take = Math.Min(left, Unreserved(z, s, item, claims));
            if (take <= 0 || !s.Items.Remove(item, take)) continue;
            Stockpiles.SetState(z, s);
            left -= take;
        }
        return n - left;
    }

    private static int Unreserved(Entity zone, StockpileState s, string item, Reservations claims) =>
        Math.Max(0, s.Items.Count(item) - claims.Get(Keys.Src(zone.Id, item)));

    /// <summary>Hand-delivers items into the best accepting stockpile (highest priority); returns the amount stored.</summary>
    public static int Store(World world, ContentDatabase db, string item, int n)
    {
        var left = n;
        foreach (var z in Stockpiles.All(world).OrderByDescending(z => Stockpiles.GetState(z).Priority).ThenBy(z => z.Id.Value))
        {
            if (left <= 0) break;
            var s = Stockpiles.GetState(z);
            var put = Math.Min(left, Stockpiles.Room(db, s, item));
            if (put <= 0) continue;
            left -= s.Items.Add(db, item, put);
            Stockpiles.SetState(z, s);
        }
        return n - left;
    }
}
