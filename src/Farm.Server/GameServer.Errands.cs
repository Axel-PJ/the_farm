using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Logistics;

namespace Farm.Server;

public sealed partial class GameServer
{
    private void SendErrand(Session s, CommandMsg msg, SendErrandIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.WorkerId), out var w))
        {
            Ack(s, msg.ClientSeq, CommandStatus.Invalid, nameof(ErrandError.UnknownWorker));
            return;
        }
        var err = Errands.Send(World, _db, w);
        if (err == ErrandError.None)
        {
            Ack(s, msg.ClientSeq, CommandStatus.Ok);
            return;
        }
        var status = err == ErrandError.UnknownWorker ? CommandStatus.Invalid : CommandStatus.Rejected;
        Ack(s, msg.ClientSeq, status, err.ToString());
    }
}
