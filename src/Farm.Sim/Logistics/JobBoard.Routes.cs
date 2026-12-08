using Farm.Sim.Masteries;

namespace Farm.Sim.Logistics;

internal static partial class JobBoard
{
    private static IEnumerable<Offer> RouteOffers(Snapshot snap, WorkerInfo w)
    {
        var routeId = w.State.PinnedRoute;
        if (!routeId.IsValid || !snap.World.TryGetEntity(routeId, out var routeEntity) || !Routes.IsRoute(routeEntity))
            yield break;

        var rs = Routes.GetState(routeEntity);
        var srcStock = snap.Stockpile(rs.Source);
        var srcStation = srcStock is null ? snap.Stations.FirstOrDefault(s => s.Entity.Id == rs.Source) : null;
        if (srcStock is null && srcStation is null) yield break;

        var dstStock = snap.Stockpile(rs.Target);
        var dstStation = dstStock is null ? snap.Stations.FirstOrDefault(s => s.Entity.Id == rs.Target) : null;
        if (dstStock is null && dstStation is null) yield break;

        var srcEntity = srcStock?.Entity ?? srcStation!.Entity;
        var dstEntity = dstStock?.Entity ?? dstStation!.Entity;
        var srcInv = srcStock?.State.Items ?? srcStation!.State.Output;
        var dstInv = dstStock?.State.Items ?? dstStation!.State.Input;

        IEnumerable<string> items = rs.Item is not null
            ? [rs.Item]
            : srcInv.Stacks.Select(x => x.Item).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal);

        var res = snap.Res;
        var carry = w.Species.Stats.Carry;

        foreach (var item in items)
        {
            var srcCount = srcInv.Count(item);
            var available = srcCount - res.Get(Keys.Src(rs.Source, item));
            if (available <= 0) continue;

            var atTarget = dstInv.Count(item);
            var inTransit = res.Get(Keys.In(rs.Target, item));
            var inCap = rs.Maintain is { } m ? Math.Max(0, m - atTarget) : int.MaxValue;

            if (dstStock is not null)
            {
                var qualities = srcInv.Stacks
                    .Where(st => st.Item == item)
                    .Select(st => CookingQualities.NormalizeTag(st.Quality))
                    .Distinct();
                foreach (var q in qualities)
                {
                    var availQ = Math.Min(available, srcInv.Count(item, q));
                    if (availQ <= 0) continue;
                    var rawRoom = Stockpiles.Room(snap.Db, dstStock.State, item, q);
                    var room = rawRoom - res.Get(Keys.Room(rs.Target));
                    var n = Routes.Amount(carry, availQ, room, rs.Maintain, atTarget, inTransit);
                    if (n <= 0) continue;
                    yield return BuildRouteOffer(snap, w, routeId, rs, srcEntity, dstEntity, item, n, srcCount, inCap, Keys.Room(rs.Target), rawRoom);
                }
            }
            else
            {
                var rawRoom = Math.Max(0, dstStation!.Def.InputBuffer - dstStation.State.Input.Total);
                var room = rawRoom - res.Get(Keys.InTotal(rs.Target));
                var n = Routes.Amount(carry, available, room, rs.Maintain, atTarget, inTransit);
                if (n <= 0) continue;
                yield return BuildRouteOffer(snap, w, routeId, rs, srcEntity, dstEntity, item, n, srcCount, inCap, Keys.InTotal(rs.Target), rawRoom);
            }
        }
    }

    private static Offer BuildRouteOffer(Snapshot snap, WorkerInfo w, EntityId routeId, RouteState rs,
        Entity srcEntity, Entity dstEntity, string item, int n, int srcCount, int inCap, string roomKey, int rawRoom)
    {
        var job = new JobState
        {
            Kind = JobKind.Haul,
            WorkType = "haul",
            Route = routeId,
            Key = $"route:{routeId}:{item}",
            Stops =
            [
                new Stop { Action = StopAction.PickUp, Entity = rs.Source, Item = item, N = n },
                new Stop { Action = StopAction.DropOff, Entity = rs.Target, Item = item, N = n },
            ],
        };

        return new Offer
        {
            Job = job,
            WorkType = "haul",
            Route = routeId,
            Envs = [EnvAt(snap.World, srcEntity.X, srcEntity.Y), EnvAt(snap.World, dstEntity.X, dstEntity.Y)],
            Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, srcEntity.X, srcEntity.Y),
            Wants =
            [
                (Keys.Src(rs.Source, item), n, srcCount),
                (Keys.In(rs.Target, item), n, inCap),
                (roomKey, n, rawRoom),
            ],
        };
    }

    private static bool HeldByRoute(Snapshot snap, EntityId zone, string item)
    {
        foreach (var r in Routes.All(snap.World))
        {
            var rs = Routes.GetState(r);
            if (rs.Target != zone) continue;
            if (rs.Item is not null && rs.Item != item) continue;
            if (snap.Crew.Any(w => w.State.PinnedRoute == r.Id)) return true;
        }
        return false;
    }

    internal static bool HasRouteWork(Snapshot snap, WorkerInfo w) =>
        RouteOffers(snap, w).Any(o => Eligible(snap, w, o));
}
