using Farm.Protocol;
using Farm.Sim.Economy;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Server;

/// <summary>NPC favor delivery and replication. Sequencing, partial progress and rewards live in <see cref="Favors"/>.</summary>
public sealed partial class GameServer
{
    private static string Describe(FavorError e) => e switch
    {
        FavorError.UnknownFavor => "Unknown favor.",
        FavorError.NpcAbsent => "They have not moved in yet.",
        FavorError.NotYetOpen => "That favor is not open yet.",
        FavorError.AlreadyDone => "Favor already done.",
        FavorError.NothingToDeliver => "Nothing to deliver.",
        FavorError.InventoryFull => "No room for the reward.",
        _ => e.ToString(),
    };

    private void DeliverFavor(Session s, CommandMsg msg, DeliverFavorIntent t)
    {
        if (!_db.Contracts.TryGetValue(t.FavorId ?? "", out var favor) || favor.Giver is not { } npc)
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, Describe(FavorError.UnknownFavor)); return; }
        // Handed over in person, like a construction-site delivery.
        var landmarks = World.Entities.Where(e => Con.IsBuilding(e) && _db.Buildings.TryGetValue(e.Def!, out var b) && b.Npc == npc).ToList();
        if (landmarks.Count > 0 && !landmarks.Any(e => DistanceTo(s, e.X, e.Y, _db.Buildings[e.Def!].Footprint[0], _db.Buildings[e.Def!].Footprint[1]) <= _opt.InteractRange))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        var r = Favors.Deliver(World, _db, favor.Id, s.Inventory, s.Name, t.UseStockpiles);
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, Describe(r.Error)); return; }
        PersistInventory(s);
        if (r.Completed) foreach (var o in _sessions.Values.Where(o => o.Authed)) SendInventory(o); // treasury changed for everyone
        else SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private List<FavorSnapshot> FavorSnapshots() =>
        _db.Npcs.Keys.Order(StringComparer.Ordinal).Where(npc => Favors.NpcPresent(World, _db, npc)).Select(npc =>
        {
            var open = Favors.Next(World, _db, npc);
            return new FavorSnapshot
            {
                Npc = npc,
                OpenId = open?.Id ?? "",
                Delivered = open is null || !World.Favors.Open.TryGetValue(open.Id, out var progress) ? []
                    : progress.Delivered.Select(kv => new ItemCount { Item = kv.Key, N = kv.Value }).ToList(),
                Completed = _db.Contracts.Values.Where(c => c.Giver == npc && World.Contracts.Completed.Contains(c.Id))
                    .Select(c => c.Id).Order(StringComparer.Ordinal).ToList(),
            };
        }).ToList();
}
