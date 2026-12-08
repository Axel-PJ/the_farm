using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Server;

/// <summary>
/// Town Ledger commands (worker priority matrix, bills). Validated like every other intent but intentionally NOT tech-gated
/// (ADR-004 #7: <c>town_ledger</c> is only a view gate; bills and priorities work from day 1).
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Priority per capability work type (default when never set), so clients can draw the full matrix.</summary>
    private List<ItemCount> PriorityCounts(WorkerState ws) =>
        (_db.Species.ContainsKey(ws.Species) ? _db.EffectiveSpecies(ws.Species, ws.StageId).Capabilities.Keys.AsEnumerable() : Enumerable.Empty<string>())
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => new ItemCount { Item = k, N = ws.Priorities.GetValueOrDefault(k, Workers.DefaultPriority) }).ToList();

    private bool TryFindLedgerStation(Session s, CommandMsg msg, ulong id, out Entity station)
    {
        station = null!;
        if (!World.TryGetEntity(new EntityId(id), out var e) || !Workstations.IsStation(e)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown station."); return false; }
        station = e;
        return true;
    }

    private void SetPriority(Session s, CommandMsg msg, SetWorkerPriorityIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.WorkerId), out var w) || !Workers.IsWorker(w) || t.Priority is < 0 or > 4
            || !_db.Species.ContainsKey(w.Def ?? "") || !_db.EffectiveSpecies(w.Def!, Workers.GetState(w).StageId).Capabilities.ContainsKey(t.WorkType ?? ""))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown worker, work type or priority."); return; }
        Workers.SetPriority(w, t.WorkType!, t.Priority);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void AddBill(Session s, CommandMsg msg, AddBillIntent t)
    {
        if (!TryFindLedgerStation(s, msg, t.StationId, out var st)) return;
        if (!CheckMasteryUnlock(s.Player!, t.Recipe ?? "", out var lockErr)) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockErr); return; }
        if (Workstations.GetState(st).Bills.Count >= _opt.MaxBillsPerStation) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Bill limit reached."); return; }
        if (Bills.Add(World, _db, st, t.Recipe ?? "", t.Mode ?? "", Math.Clamp(t.Target, 0, 9999)) is null) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Invalid recipe or mode."); return; }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void ControlBill(Session s, CommandMsg msg, BillControlIntent t)
    {
        if (!TryFindLedgerStation(s, msg, t.StationId, out var st)) return;
        var id = new EntityId(t.BillId);
        var ok = t.Remove ? Bills.Remove(st, id) : Bills.SetPaused(st, id, t.Paused);
        Ack(s, msg.ClientSeq, ok ? CommandStatus.Ok : CommandStatus.Invalid, ok ? "" : "Unknown bill.");
    }

    private void SetStockpilePriority(Session s, CommandMsg msg, SetStockpilePriorityIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.StockpileId), out var e) || !Stockpiles.IsStockpile(e) || t.Priority is < 0 or > 4)
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown stockpile or priority."); return; }
        Stockpiles.Configure(e, priority: t.Priority);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }
}
