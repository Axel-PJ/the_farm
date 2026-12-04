using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Logistics;

namespace Farm.Server;

/// <summary>M2 Grove Shrine intents: evolve a worker, fit or swap a Golem part. Rules live in the sim commands.</summary>
public sealed partial class GameServer
{
    private void Evolve(Session s, CommandMsg msg, EvolveIntent t)
    {
        if (Landmarks.FindGroveShrine(World) is not { } shrine) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, nameof(EvolveStatus.NotAShrine)); return; }
        EvolveResult result = default;
        new EvolveCommand(_db, s.Player!.Id, new EntityId(t.WorkerId), shrine.Id, s.Inventory, PlayerName: s.Name, OnResult: r => result = r).Apply(World);
        FinishShrine(s, msg, result.Ok, result.Status == EvolveStatus.NotAWorker, result.Status.ToString());
    }

    private void FitPart(Session s, CommandMsg msg, FitPartIntent t)
    {
        if (Landmarks.FindGroveShrine(World) is not { } shrine) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, nameof(FitPartStatus.NotAShrine)); return; }
        FitPartResult result = default;
        new FitPartCommand(_db, s.Player!.Id, new EntityId(t.WorkerId), shrine.Id, t.Part ?? "", t.Slot, s.Inventory, r => result = r).Apply(World);
        FinishShrine(s, msg, result.Ok, result.Status is FitPartStatus.NotAWorker or FitPartStatus.UnknownPart or FitPartStatus.BadSlot, result.Status.ToString());
    }

    private void FinishShrine(Session s, CommandMsg msg, bool ok, bool invalid, string status)
    {
        if (!ok) { Ack(s, msg.ClientSeq, invalid ? CommandStatus.Invalid : CommandStatus.Rejected, status); return; }
        PersistInventory(s); SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    /// <summary>Replicated part slots: exactly <see cref="PartSlots.Count"/> entries ("" = empty) for constructs, none for organics.</summary>
    private List<string> PartSnapshot(string species, WorkerState state) =>
        _db.Species.TryGetValue(species, out var sp) && sp.Kind == "construct"
            ? Enumerable.Range(0, PartSlots.Count).Select(i => state.Parts is { } p && i < p.Length ? p[i] ?? "" : "").ToList()
            : [];
}
