using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Logistics;

public sealed class RailStopState
{
    public Inventory Items { get; set; } = new();
}

public sealed class MinecartState
{
    public EntityId LoadStop { get; set; }
    public EntityId UnloadStop { get; set; }
    public Inventory Cargo { get; set; } = new();
    /// <summary>Target stop id, or <see cref="EntityId.None"/> when parked.</summary>
    public EntityId Destination { get; set; }
    /// <summary>Player entity currently riding the cart, or <see cref="EntityId.None"/> when empty.</summary>
    public EntityId Rider { get; set; }
    public int MoveTicks { get; set; }
}

public enum RailError
{
    None,
    OutOfBounds,
    BadTerrain,
    Occupied,
    MissingMaterials,
    NotOnRail,
    NotAStop,
    SameStop,
    NotConnected,
    StopInUse,
    CartOnTile,
    InventoryFull,
    NotARailObject,
    Cycle,
}

public readonly record struct RailResult(RailError Error, Entity? Entity = null)
{
    public bool Ok => Error == RailError.None;
}

/// <summary>
/// Mine rails, rail stops, and minecarts (ADR-008 §9). All three are regular world entities persisted via
/// <see cref="Entity.Data"/> so save/load requires no schema change.
/// </summary>
public static class Rails
{
    public const string RailKind = "rail";
    public const string StopKind = "rail_stop";
    public const string CartKind = "minecart";

    public const int StopCapacity = 40;
    public const int CartCapacity = 40;

    public static bool IsRail(Entity e) => e.Kind == RailKind;
    public static bool IsStop(Entity e) => e.Kind == StopKind;
    public static bool IsCart(Entity e) => e.Kind == CartKind;

    public static IEnumerable<Entity> AllRails(World world) => world.Entities.Where(IsRail);
    public static IEnumerable<Entity> AllStops(World world) => world.Entities.Where(IsStop);
    public static IEnumerable<Entity> AllCarts(World world) => world.Entities.Where(IsCart);

    public static RailStopState GetStop(Entity e)
    {
        if (!IsStop(e)) throw new ArgumentException($"Entity {e.Id} is not a rail stop.", nameof(e));
        return LogisticsJson.Read<RailStopState>(e);
    }

    public static void SetStop(Entity e, RailStopState s)
    {
        if (!IsStop(e)) throw new ArgumentException($"Entity {e.Id} is not a rail stop.", nameof(e));
        LogisticsJson.Write(e, s);
    }

    public static MinecartState GetCart(Entity e)
    {
        if (!IsCart(e)) throw new ArgumentException($"Entity {e.Id} is not a minecart.", nameof(e));
        return LogisticsJson.Read<MinecartState>(e);
    }

    public static void SetCart(Entity e, MinecartState s)
    {
        if (!IsCart(e)) throw new ArgumentException($"Entity {e.Id} is not a minecart.", nameof(e));
        LogisticsJson.Write(e, s);
    }

    public static bool HasRail(World world, int x, int y) =>
        world.Entities.Any(e => e.Kind == RailKind && e.X == x && e.Y == y);

    public static bool Blocks(World world, int x, int y, int w, int h) =>
        world.Entities.Any(e => e.Kind == RailKind && e.X >= x && e.X < x + w && e.Y >= y && e.Y < y + h);

    public static RailResult PlaceRail(World world, ContentDatabase db, Inventory inventory, int x, int y)
    {
        if (!World.InBounds(x, y)) return new(RailError.OutOfBounds);
        if (world.GetTile(x, y).Kind != TerrainKinds.Rock) return new(RailError.BadTerrain);
        if (IsTileOccupiedForRail(world, db, x, y)) return new(RailError.Occupied);

        var mats = db.FarmObjects[RailKind].Materials;
        if (!inventory.Has(mats)) return new(RailError.MissingMaterials);

        var e = world.Spawn(RailKind, RailKind, x, y);
        foreach (var m in mats) inventory.Remove(m.Item, m.N);
        return new(RailError.None, e);
    }

    public static RailResult PlaceStop(World world, ContentDatabase db, Inventory inventory, int x, int y)
    {
        if (!World.InBounds(x, y)) return new(RailError.OutOfBounds);
        if (!HasRail(world, x, y)) return new(RailError.NotOnRail);
        if (world.Entities.Any(e => IsStop(e) && e.X == x && e.Y == y)) return new(RailError.Occupied);

        var mats = db.FarmObjects[StopKind].Materials;
        if (!inventory.Has(mats)) return new(RailError.MissingMaterials);

        var e = world.Spawn(StopKind, StopKind, x, y);
        SetStop(e, new RailStopState());
        foreach (var m in mats) inventory.Remove(m.Item, m.N);
        return new(RailError.None, e);
    }

    public static RailResult PlaceCart(World world, ContentDatabase db, Inventory inventory, EntityId loadStop, EntityId unloadStop)
    {
        if (!world.TryGetEntity(loadStop, out var ls) || !IsStop(ls)
            || !world.TryGetEntity(unloadStop, out var us) || !IsStop(us))
            return new(RailError.NotAStop);
        if (loadStop == unloadStop) return new(RailError.SameStop);

        foreach (var c in AllCarts(world))
        {
            var cs = GetCart(c);
            if (cs.LoadStop == loadStop || cs.UnloadStop == loadStop
                || cs.LoadStop == unloadStop || cs.UnloadStop == unloadStop)
                return new(RailError.StopInUse);
        }

        if (FindPath(world, (ls.X, ls.Y), (us.X, us.Y)) is null)
            return new(RailError.NotConnected);

        if (Routes.WouldCycle(world, loadStop, unloadStop, null))
            return new(RailError.Cycle);

        var mats = db.FarmObjects[CartKind].Materials;
        if (!inventory.Has(mats)) return new(RailError.MissingMaterials);

        var e = world.Spawn(CartKind, CartKind, ls.X, ls.Y);
        SetCart(e, new MinecartState { LoadStop = loadStop, UnloadStop = unloadStop });
        foreach (var m in mats) inventory.Remove(m.Item, m.N);
        return new(RailError.None, e);
    }

    /// <summary>
    /// 4-connected BFS over rail tiles in deterministic neighbor order (up, left, right, down).
    /// Excludes <paramref name="from"/> and includes <paramref name="to"/>; empty when <c>from == to</c>; null when disconnected.
    /// </summary>
    public static IReadOnlyList<(int X, int Y)>? FindPath(World world, (int X, int Y) from, (int X, int Y) to)
    {
        if (from == to) return [];

        var rails = new HashSet<(int X, int Y)>();
        foreach (var e in world.Entities)
            if (e.Kind == RailKind) rails.Add((e.X, e.Y));

        if (!rails.Contains(from) || !rails.Contains(to)) return null;

        ReadOnlySpan<(int Dx, int Dy)> dirs = [(0, -1), (-1, 0), (1, 0), (0, 1)];
        var parent = new Dictionary<(int X, int Y), (int X, int Y)>();
        var queue = new Queue<(int X, int Y)>();
        parent[from] = from;
        queue.Enqueue(from);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var (dx, dy) in dirs)
            {
                var next = (cur.X + dx, cur.Y + dy);
                if (!rails.Contains(next) || parent.ContainsKey(next)) continue;
                parent[next] = cur;
                if (next == to)
                {
                    var path = new List<(int X, int Y)>();
                    var p = to;
                    while (p != from)
                    {
                        path.Add(p);
                        p = parent[p];
                    }
                    path.Reverse();
                    return path;
                }
                queue.Enqueue(next);
            }
        }

        return null;
    }

    public static RailResult Remove(World world, ContentDatabase db, Inventory inventory, Entity entity)
    {
        if (!IsRail(entity) && !IsStop(entity) && !IsCart(entity))
            return new(RailError.NotARailObject);

        List<ItemStack> extra = [];
        if (IsRail(entity))
        {
            if (world.Entities.Any(e => IsStop(e) && e.X == entity.X && e.Y == entity.Y))
                return new(RailError.StopInUse);
            if (world.Entities.Any(e => IsCart(e) && e.X == entity.X && e.Y == entity.Y))
                return new(RailError.CartOnTile);
        }
        else if (IsStop(entity))
        {
            foreach (var c in AllCarts(world))
            {
                var cs = GetCart(c);
                if (cs.LoadStop == entity.Id || cs.UnloadStop == entity.Id)
                    return new(RailError.StopInUse);
            }
            extra = GetStop(entity).Items.Stacks.ToList();
        }
        else if (IsCart(entity))
        {
            var cs = GetCart(entity);
            if (cs.Rider.IsValid) return new(RailError.Occupied);
            extra = cs.Cargo.Stacks.ToList();
        }

        var mats = db.FarmObjects[entity.Kind].Materials;
        var copy = new Inventory(inventory.MaxSlots) { Stacks = inventory.Stacks.ToList() };
        foreach (var m in mats)
        {
            if (copy.Add(db, m.Item, m.N) != m.N)
                return new(RailError.InventoryFull);
        }
        foreach (var s in extra)
        {
            if (copy.Add(db, s.Item, s.N, s.Quality) != s.N)
                return new(RailError.InventoryFull);
        }

        foreach (var m in mats) inventory.Add(db, m.Item, m.N);
        foreach (var s in extra) inventory.Add(db, s.Item, s.N, s.Quality);
        world.RemoveEntity(entity.Id);
        return new(RailError.None, entity);
    }

    private static bool IsTileOccupiedForRail(World world, ContentDatabase db, int x, int y)
    {
        if (HasRail(world, x, y)) return true;
        if (ResourceNodes.At(world, x, y) is not null) return true;
        if (Lights.All(world).Any(l => l.X == x && l.Y == y)) return true;
        if (Workstations.All(world).Any(st => Workstations.Covers(db, st, x, y))) return true;
        if (Stockpiles.All(world).Any(s =>
            {
                var st = Stockpiles.GetState(s);
                return Stockpiles.Overlaps(x, y, 1, 1, s.X, s.Y, st.W, st.H);
            })) return true;
        if (Habitats.All(world).Any(h =>
            {
                var hd = db.Habitats[h.Def!];
                return Stockpiles.Overlaps(x, y, 1, 1, h.X, h.Y, hd.Size[0], hd.Size[1]);
            })) return true;
        if (FarmObjects.Blocks(world, x, y, 1, 1)) return true;
        if (Construction.Construction.BlocksFootprint(world, x, y, 1, 1)) return true;
        if (Landmarks.Blocks(world, x, y, 1, 1)) return true;
        return false;
    }
}
