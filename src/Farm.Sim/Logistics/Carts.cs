using Farm.Sim.Content;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>
/// Minecart runtime logic (ADR-008 §9): tick-by-tick movement along rails, loading/unloading at stops,
/// player riding, calling, and line-wide item accounting for "maintain N" routes.
/// </summary>
public static class Carts
{
    /// <summary>Ticks spent per rail tile (10 tiles/s at 20 Hz).</summary>
    public const int TicksPerTile = 2;

    public static void AdvanceAll(World world, ContentDatabase db, int ticks)
    {
        if (ticks <= 0) return;
        for (var i = 0; i < ticks; i++)
        {
            foreach (var cart in Rails.AllCarts(world).ToList())
                StepOne(world, db, cart);
        }
    }

    public static void Advance(World world, ContentDatabase db, Entity cart, int ticks)
    {
        if (ticks <= 0 || !Rails.IsCart(cart)) return;
        for (var i = 0; i < ticks; i++)
            StepOne(world, db, cart);
    }

    private static void StepOne(World world, ContentDatabase db, Entity cart)
    {
        var s = Rails.GetCart(cart);
        if (!s.Destination.IsValid)
        {
            if (world.TryGetEntity(s.LoadStop, out var ls) && Rails.IsStop(ls) && cart.X == ls.X && cart.Y == ls.Y)
            {
                var stopState = Rails.GetStop(ls);
                if (stopState.Items.Total > 0)
                {
                    TransferUpTo(db, stopState.Items, s.Cargo, Rails.CartCapacity);
                    Rails.SetStop(ls, stopState);
                    s.Destination = s.UnloadStop;
                    s.MoveTicks = 0;
                    Rails.SetCart(cart, s);
                }
            }
            else if (world.TryGetEntity(s.UnloadStop, out var us) && Rails.IsStop(us) && cart.X == us.X && cart.Y == us.Y)
            {
                if (world.TryGetEntity(s.LoadStop, out var ls2) && Rails.IsStop(ls2) && Rails.GetStop(ls2).Items.Total > 0)
                {
                    s.Destination = s.LoadStop;
                    s.MoveTicks = 0;
                    Rails.SetCart(cart, s);
                }
            }
            return;
        }

        if (!world.TryGetEntity(s.Destination, out var dst) || !Rails.IsStop(dst))
        {
            s.Destination = EntityId.None;
            s.MoveTicks = 0;
            Rails.SetCart(cart, s);
            return;
        }

        if (cart.X != dst.X || cart.Y != dst.Y)
        {
            s.MoveTicks++;
            if (s.MoveTicks >= TicksPerTile)
            {
                s.MoveTicks = 0;
                var path = Rails.FindPath(world, (cart.X, cart.Y), (dst.X, dst.Y));
                if (path is { Count: > 0 })
                {
                    cart.X = path[0].X;
                    cart.Y = path[0].Y;
                }
            }
        }

        if (cart.X == dst.X && cart.Y == dst.Y)
        {
            s.Rider = EntityId.None;
            s.MoveTicks = 0;
            if (s.Destination == s.UnloadStop)
            {
                var dstState = Rails.GetStop(dst);
                if (s.Cargo.Total > 0 && dstState.Items.Total < Rails.StopCapacity)
                {
                    TransferUpTo(db, s.Cargo, dstState.Items, Rails.StopCapacity);
                    Rails.SetStop(dst, dstState);
                }
                if (s.Cargo.Total == 0)
                    s.Destination = EntityId.None;
            }
            else
            {
                s.Destination = EntityId.None;
            }
        }

        Rails.SetCart(cart, s);
    }

    public static bool Board(World world, Entity cart, EntityId rider, int riderTileX, int riderTileY)
    {
        if (!Rails.IsCart(cart) || !rider.IsValid) return false;
        var s = Rails.GetCart(cart);
        if (s.Rider.IsValid || s.Destination.IsValid) return false;
        if (Math.Max(Math.Abs(riderTileX - cart.X), Math.Abs(riderTileY - cart.Y)) > 1) return false;

        if (world.TryGetEntity(s.LoadStop, out var ls) && Rails.IsStop(ls) && cart.X == ls.X && cart.Y == ls.Y)
        {
            var stopState = Rails.GetStop(ls);
            if (stopState.Items.Total > 0)
            {
                TransferUpToNoDb(stopState.Items, s.Cargo, Rails.CartCapacity);
                Rails.SetStop(ls, stopState);
            }
            s.Destination = s.UnloadStop;
        }
        else if (world.TryGetEntity(s.UnloadStop, out var us) && Rails.IsStop(us) && cart.X == us.X && cart.Y == us.Y)
        {
            s.Destination = s.LoadStop;
        }
        else
        {
            return false;
        }

        s.Rider = rider;
        s.MoveTicks = 0;
        Rails.SetCart(cart, s);
        return true;
    }

    public static void Dismount(Entity cart)
    {
        if (!Rails.IsCart(cart)) return;
        var s = Rails.GetCart(cart);
        if (!s.Rider.IsValid) return;
        s.Rider = EntityId.None;
        Rails.SetCart(cart, s);
    }

    public static bool Call(World world, Entity cart, EntityId stop)
    {
        if (!Rails.IsCart(cart)) return false;
        var s = Rails.GetCart(cart);
        if (s.Destination.IsValid || s.Rider.IsValid || s.Cargo.Total > 0) return false;
        if (stop != s.LoadStop && stop != s.UnloadStop) return false;
        if (!world.TryGetEntity(stop, out var st) || !Rails.IsStop(st)) return false;
        if (cart.X == st.X && cart.Y == st.Y) return false;

        s.Destination = stop;
        s.MoveTicks = 0;
        Rails.SetCart(cart, s);
        return true;
    }

    public static bool HasPendingMove(World world, Entity cart)
    {
        if (!Rails.IsCart(cart)) return false;
        var s = Rails.GetCart(cart);
        if (!s.Destination.IsValid)
        {
            if (world.TryGetEntity(s.LoadStop, out var ls) && Rails.IsStop(ls))
            {
                var hasLoad = Rails.GetStop(ls).Items.Total > 0;
                if (cart.X == ls.X && cart.Y == ls.Y) return hasLoad;
                if (world.TryGetEntity(s.UnloadStop, out var us) && Rails.IsStop(us) && cart.X == us.X && cart.Y == us.Y)
                    return hasLoad;
            }
            return false;
        }

        if (!world.TryGetEntity(s.Destination, out var dst) || !Rails.IsStop(dst)) return false;
        if (cart.X != dst.X || cart.Y != dst.Y)
            return Rails.FindPath(world, (cart.X, cart.Y), (dst.X, dst.Y)) is { Count: > 0 };

        if (s.Destination == s.UnloadStop)
            return s.Cargo.Total == 0 || Rails.GetStop(dst).Items.Total < Rails.StopCapacity;
        return true;
    }

    public static int LineCount(World world, EntityId stop, string item)
    {
        if (!world.TryGetEntity(stop, out var stopEntity) || !Rails.IsStop(stopEntity)) return 0;
        var total = Rails.GetStop(stopEntity).Items.Count(item);
        var cart = CartForStop(world, stop);
        if (cart is null) return total;

        var cs = Rails.GetCart(cart);
        total += cs.Cargo.Count(item);
        var otherId = cs.LoadStop == stop ? cs.UnloadStop : cs.LoadStop;
        if (world.TryGetEntity(otherId, out var other) && Rails.IsStop(other))
            total += Rails.GetStop(other).Items.Count(item);
        return total;
    }

    internal static Entity? CartForStop(World world, EntityId stop)
    {
        foreach (var c in Rails.AllCarts(world))
        {
            var cs = Rails.GetCart(c);
            if (cs.LoadStop == stop || cs.UnloadStop == stop) return c;
        }
        return null;
    }

    internal static EntityId OtherStop(World world, EntityId stop)
    {
        var cart = CartForStop(world, stop);
        if (cart is null) return EntityId.None;
        var cs = Rails.GetCart(cart);
        return cs.LoadStop == stop ? cs.UnloadStop : cs.LoadStop;
    }

    private static void TransferUpTo(ContentDatabase db, Inventory src, Inventory dst, int dstCapacity)
    {
        var room = dstCapacity - dst.Total;
        if (room <= 0) return;

        var items = src.Stacks
            .Select(st => st.Item)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        foreach (var item in items)
        {
            if (room <= 0) break;
            var qualities = src.Stacks
                .Where(st => st.Item == item)
                .Select(st => CookingQualities.NormalizeTag(st.Quality))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            foreach (var q in qualities)
            {
                if (room <= 0) break;
                var take = Math.Min(room, src.Count(item, q));
                if (take <= 0) continue;
                var added = dst.Add(db, item, take, q);
                if (added > 0)
                {
                    src.RemoveQuality(item, added, q);
                    room -= added;
                }
            }
        }
    }

    private static void TransferUpToNoDb(Inventory src, Inventory dst, int dstCapacity)
    {
        var room = dstCapacity - dst.Total;
        if (room <= 0) return;

        var items = src.Stacks
            .Select(st => st.Item)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        foreach (var item in items)
        {
            if (room <= 0) break;
            var qualities = src.Stacks
                .Where(st => st.Item == item)
                .Select(st => CookingQualities.NormalizeTag(st.Quality))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            foreach (var q in qualities)
            {
                if (room <= 0) break;
                var take = Math.Min(room, src.Count(item, q));
                if (take <= 0) continue;
                src.RemoveQuality(item, take, q);
                var existing = dst.Stacks.FindIndex(st => st.Item == item && CookingQualities.NormalizeTag(st.Quality) == q);
                if (existing >= 0)
                    dst.Stacks[existing] = dst.Stacks[existing] with { N = dst.Stacks[existing].N + take };
                else
                    dst.Stacks.Add(new ItemStack(item, take, q));
                room -= take;
            }
        }
    }
}
