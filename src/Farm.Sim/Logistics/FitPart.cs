using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

public enum FitPartStatus
{
    Ok,
    NotAWorker,
    NotAShrine,
    NoPlayer,
    OutOfRange,
    NotAConstruct,
    UnknownPart,
    BadSlot,
    MissingPart,
    InventoryFull,
}

public readonly record struct FitPartResult(FitPartStatus Status, string? Replaced = null)
{
    public bool Ok => Status == FitPartStatus.Ok;
}

/// <summary>
/// Fits a golem part from the player's inventory into one of a construct's two part slots at the Grove Shrine (M2 Step 6).
/// The player and the construct must both stand within <see cref="EvolveCommand.Range"/> tiles of the shrine (same rule as
/// the evolution ritual). Every check runs before anything is mutated; the part already in the slot, if any, goes back to
/// the inventory. Applied inside the single-threaded ApplyCommands phase, so the swap is atomic.
/// </summary>
public sealed record FitPartCommand(ContentDatabase Db, EntityId Player, EntityId Worker, EntityId Shrine, string PartItem, int Slot,
    Inventory Source, Action<FitPartResult>? OnResult = null) : ISimCommand
{
    // Run unconditionally: `OnResult?.Invoke(Run(world))` would skip the swap entirely when no callback is attached.
    public void Apply(World world)
    {
        var result = Run(world);
        OnResult?.Invoke(result);
    }

    private FitPartResult Run(World world)
    {
        if (!world.TryGetEntity(Shrine, out var shrine) || !Landmarks.IsGroveShrine(shrine)) return new(FitPartStatus.NotAShrine);
        if (!world.TryGetEntity(Worker, out var w) || !Workers.IsWorker(w) || !Db.Species.TryGetValue(w.Def!, out var sp)) return new(FitPartStatus.NotAWorker);
        if (!world.TryGetEntity(Player, out var player)) return new(FitPartStatus.NoPlayer);
        if (!Near(player, shrine) || !Near(w, shrine)) return new(FitPartStatus.OutOfRange);
        if (sp.Kind != "construct") return new(FitPartStatus.NotAConstruct);
        if (!Db.Parts.ContainsKey(PartItem)) return new(FitPartStatus.UnknownPart);
        if (Slot is not (0 or 1)) return new(FitPartStatus.BadSlot);
        if (Source.Count(PartItem) < 1) return new(FitPartStatus.MissingPart);

        var s = Workers.GetState(w);
        var parts = new string[PartSlots.Count];
        for (var i = 0; i < parts.Length; i++) parts[i] = s.Parts is { } current && i < current.Length ? current[i] ?? "" : "";
        s.Parts = parts;
        var old = parts[Slot];

        Source.Remove(PartItem, 1);
        if (old != "" && Source.Add(Db, old, 1) < 1)
        {
            Source.Add(Db, PartItem, 1); // roll back: the state has not been touched yet
            return new(FitPartStatus.InventoryFull);
        }

        s.Parts[Slot] = PartItem;
        var tank = WorkerStatsCalc.Compute(Db, s.Species, s.StageId, s.Parts).Tank;
        if (s.Fuel is { } f && f > tank) s.Fuel = tank;
        Workers.SetState(w, s);
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.Evolved, $"{s.Name} fitted {PartItem}.", PartItem, w.Id.Value));
        return new(FitPartStatus.Ok, old == "" ? null : old);
    }

    private static bool Near(Entity a, Entity b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= EvolveCommand.Range;
}
