using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Logistics;

namespace Farm.Server;

/// <summary>M3a cave light intents (place, hand-tend) and discrete 3-phase replication.</summary>
public sealed partial class GameServer
{
    private void PlaceLight(Session s, CommandMsg msg, PlaceLightIntent t)
    {
        if (!_db.Lights.ContainsKey(t.Def ?? "") || !World.InBounds(t.X, t.Y))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown light type or bad position."); return; }
        if (DistanceTo(s, t.X, t.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (Lights.All(World).Count() >= _opt.MaxLights)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Lantern limit reached."); return; }
        if (Lights.Place(World, _db, t.Def!, t.X, t.Y) is null)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Cannot place here."); return; }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void TendLight(Session s, CommandMsg msg, TendLightIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.LightId), out var e) || !Lights.IsLight(e))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown light."); return; }
        if (DistanceTo(s, e.X, e.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        Lights.Tend(e, World.Clock.TickCount);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private List<LightSnapshot> LightSnapshots(HashSet<ChunkCoord> interest)
    {
        var now = World.Clock.TickCount;
        var list = new List<LightSnapshot>();
        foreach (var e in Lights.All(World))
        {
            if (!interest.Contains(ChunkCoord.FromTile(e.X, e.Y))) continue;
            if (!_db.Lights.TryGetValue(e.Def!, out var def)) continue;
            list.Add(new LightSnapshot
            {
                Id = e.Id.Value,
                Def = e.Def!,
                X = e.X,
                Y = e.Y,
                Phase = (int)Lights.PhaseAt(def, Lights.GetState(e).TendedTick, now),
            });
        }
        return list;
    }
}
