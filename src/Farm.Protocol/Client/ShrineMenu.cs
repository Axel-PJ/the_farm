using Farm.Sim.Content;
using Farm.Sim.Logistics;

namespace Farm.Protocol.Client;

/// <summary>A nearby organic worker that can evolve at the Grove Shrine right now.</summary>
public sealed record EvolveOption(ulong WorkerId, string Name, string TargetStage, string TreatItem, bool HasTreat);

/// <summary>A nearby Golem and the carried parts it could be fitted with (<see cref="Slots"/> has <see cref="PartSlots.Count"/> entries, "" when empty).</summary>
public sealed record GolemOption(ulong WorkerId, string Name, IReadOnlyList<string> Slots, IReadOnlyList<string> CarriedParts);

/// <summary>
/// Builds what the Grove Shrine panel offers (M2 evolution and golem parts). Pure function over snapshots and content;
/// the server re-validates every intent, so this only decides what the menu shows.
/// </summary>
public static class ShrineMenu
{
    /// <summary>True when a tile lies within the shrine's interaction square (<see cref="EvolveCommand.Range"/> tiles, Chebyshev distance).</summary>
    public static bool InRange(int tileX, int tileY) =>
        Math.Max(Math.Abs(tileX - Landmarks.GroveShrineX), Math.Abs(tileY - Landmarks.GroveShrineY)) <= EvolveCommand.Range;

    /// <summary>Nearby organic workers whose next evolution stage is eligible, ordered by worker id. The treat may be missing (<see cref="EvolveOption.HasTreat"/>).</summary>
    public static IReadOnlyList<EvolveOption> Evolutions(ContentDatabase db, IEnumerable<WorkerSnapshot> workers, IReadOnlyDictionary<string, int> inventory)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(workers);
        ArgumentNullException.ThrowIfNull(inventory);

        var options = new List<EvolveOption>();
        foreach (var w in Nearby(db, workers).OrderBy(w => w.Id))
        {
            if (w.EligibleStage.Length == 0) continue;
            var sp = db.Species[w.Species];
            var next = SpeciesEvolution.NextStage(sp, w.Stage);
            if (next is null || next.Id != w.EligibleStage || string.IsNullOrEmpty(next.TreatItem)) continue;

            var treat = next.TreatItem;
            var target = next.Branches.Any(b => b.Id == w.LeadingBranch) ? w.LeadingBranch : next.Id;
            options.Add(new EvolveOption(w.Id, w.Name, target, treat, inventory.GetValueOrDefault(treat) >= 1));
        }
        return options;
    }

    /// <summary>Nearby Golems with their current part slots and the parts the player carries, ordered by worker id.</summary>
    public static IReadOnlyList<GolemOption> Golems(ContentDatabase db, IEnumerable<WorkerSnapshot> workers, IReadOnlyDictionary<string, int> inventory)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(workers);
        ArgumentNullException.ThrowIfNull(inventory);

        var carried = db.Parts.Keys
            .Where(id => inventory.GetValueOrDefault(id) >= 1)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        var options = new List<GolemOption>();
        foreach (var w in Nearby(db, workers).Where(w => db.Species[w.Species].Kind == "construct").OrderBy(w => w.Id))
        {
            var slots = new string[PartSlots.Count];
            for (var i = 0; i < slots.Length; i++)
                slots[i] = w.Parts is { } parts && i < parts.Count ? parts[i] ?? "" : "";
            options.Add(new GolemOption(w.Id, w.Name, slots, carried));
        }
        return options;
    }

    private static IEnumerable<WorkerSnapshot> Nearby(ContentDatabase db, IEnumerable<WorkerSnapshot> workers) =>
        workers.Where(w => InRange(w.X, w.Y) && db.Species.ContainsKey(w.Species));
}
