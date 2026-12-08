using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Logistics;

namespace Farm.Server;

public sealed partial class GameServer
{
    private void CreateRoute(Session s, CommandMsg msg, CreateRouteIntent t)
    {
        if (Routes.All(World).Count() >= _opt.MaxRoutes)
        {
            Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Route limit reached.");
            return;
        }
        var item = string.IsNullOrEmpty(t.Item) ? null : t.Item;
        int? maintain = t.Maintain == 0 ? null : t.Maintain;
        var (_, err) = Routes.Create(World, _db, new EntityId(t.SourceId), new EntityId(t.TargetId), item, maintain);
        if (err != RouteError.None)
        {
            Ack(s, msg.ClientSeq, CommandStatus.Invalid, $"Invalid route: {err}.");
            return;
        }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void DeleteRoute(Session s, CommandMsg msg, DeleteRouteIntent t)
    {
        var ok = Routes.Delete(World, new EntityId(t.RouteId));
        Ack(s, msg.ClientSeq, ok ? CommandStatus.Ok : CommandStatus.Invalid, ok ? "" : "Unknown route.");
    }

    private void PinRoute(Session s, CommandMsg msg, PinRouteIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.WorkerId), out var w) || !Workers.IsWorker(w)
            || !_db.Species.ContainsKey(w.Def ?? "")
            || !_db.EffectiveSpecies(w.Def!, Workers.GetState(w).StageId).Capabilities.ContainsKey("haul"))
        {
            Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown worker or worker cannot haul.");
            return;
        }
        var routeId = new EntityId(t.RouteId);
        if (t.RouteId != 0 && (!World.TryGetEntity(routeId, out var r) || !Routes.IsRoute(r)))
        {
            Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown route.");
            return;
        }
        Workers.SetPinnedRoute(w, routeId);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private List<RouteSnapshot> RouteSnapshots() =>
        Routes.All(World)
            .OrderBy(e => e.Id.Value)
            .Select(e =>
            {
                var rs = Routes.GetState(e);
                return new RouteSnapshot
                {
                    Id = e.Id.Value,
                    SourceId = rs.Source.Value,
                    TargetId = rs.Target.Value,
                    Item = rs.Item ?? "",
                    Maintain = rs.Maintain ?? 0,
                };
            })
            .ToList();
}
