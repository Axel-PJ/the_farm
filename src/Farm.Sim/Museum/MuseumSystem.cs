using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Museum;

/// <summary>
/// Persisted Museum state on <see cref="World"/> (ADR-009):
/// stores ONLY donated item IDs and claimed reward keys (<c>"{wingId}:{percent}"</c>).
/// Display cases (vitrines) and wing completion percentages are always derived on demand.
/// </summary>
public sealed class MuseumState
{
    public SortedSet<string> DonatedIds { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> ClaimedRewards { get; } = new(StringComparer.Ordinal);

    public static string RewardKey(string wingId, int percent) => $"{wingId}:{percent}";
}

public sealed record MuseumVitrine(string WingId, int SlotIndex, string ItemId, bool Filled);

public sealed record MuseumWingProgress(
    string WingId,
    string Name,
    int DonatedCount,
    int TotalCount,
    int Percent,
    IReadOnlyList<MuseumVitrine> Vitrines,
    IReadOnlyList<int> ClaimedMilestones);

public readonly record struct MuseumDonateResult(
    bool Ok,
    string Error,
    string WingId = "",
    int WingPercent = 0,
    IReadOnlyList<string>? NewlyClaimedRewards = null);

/// <summary>Pure Museum donation rules and derived wing progress / vitrines (ADR-009).</summary>
public static class MuseumSystem
{
    public const string BuiltTechFlag = "museum_built";

    public static MuseumWingDef? FindWingForItem(ContentDatabase db, string itemId)
    {
        foreach (var wing in db.Museum.Wings)
            if (wing.Items.Contains(itemId)) return wing;
        return null;
    }

    /// <summary>Derives completion percentage (0..100) for one wing without persisting it.</summary>
    public static int ComputeWingPercent(MuseumState state, MuseumWingDef wing)
    {
        if (wing.Items.Count == 0) return 0;
        var donated = 0;
        foreach (var id in wing.Items)
            if (state.DonatedIds.Contains(id)) donated++;
        return (int)(donated * 100L / wing.Items.Count);
    }

    /// <summary>Derives all 4 wings' progress, percentages, and vitrine displays from <see cref="MuseumState.DonatedIds"/>.</summary>
    public static IReadOnlyList<MuseumWingProgress> DeriveWings(ContentDatabase db, MuseumState state)
    {
        var result = new List<MuseumWingProgress>(db.Museum.Wings.Count);
        foreach (var wing in db.Museum.Wings)
        {
            var vitrines = new List<MuseumVitrine>(wing.Items.Count);
            var donated = 0;
            for (var i = 0; i < wing.Items.Count; i++)
            {
                var itemId = wing.Items[i];
                var filled = state.DonatedIds.Contains(itemId);
                if (filled) donated++;
                vitrines.Add(new MuseumVitrine(wing.Id, i, itemId, filled));
            }
            var pct = wing.Items.Count == 0 ? 0 : (int)(donated * 100L / wing.Items.Count);
            var claimed = wing.Milestones
                .Where(m => state.ClaimedRewards.Contains(MuseumState.RewardKey(wing.Id, m.Percent)))
                .Select(m => m.Percent)
                .OrderBy(x => x)
                .ToList();
            result.Add(new MuseumWingProgress(wing.Id, wing.Name, donated, wing.Items.Count, pct, vitrines, claimed));
        }
        return result;
    }

    /// <summary>
    /// Donates 1 unit of <paramref name="itemId"/> from <paramref name="inventory"/> into the shared Museum.
    /// Grants any newly reached wing milestones (10, 25, 50, 75, 100 %) strictly once.
    /// </summary>
    public static MuseumDonateResult Donate(World world, ContentDatabase db, Inventory inventory, string itemId, bool requireBuilt = true)
    {
        if (requireBuilt && !world.Tech.Contains(BuiltTechFlag))
            return new(false, "The Museum has not been rebuilt yet.");
        if (string.IsNullOrEmpty(itemId))
            return new(false, "Item id is required.");
        var wing = FindWingForItem(db, itemId);
        if (wing is null)
            return new(false, $"Item '{itemId}' is not accepted by any Museum wing.");
        if (world.Museum.DonatedIds.Contains(itemId))
            return new(false, $"Item '{itemId}' has already been donated.");
        if (inventory.Count(itemId) < 1)
            return new(false, $"Missing '{itemId}' in inventory.");

        inventory.Remove(itemId, 1);
        world.Museum.DonatedIds.Add(itemId);

        var pct = ComputeWingPercent(world.Museum, wing);
        var newlyClaimed = new List<string>();
        foreach (var ms in wing.Milestones.OrderBy(m => m.Percent))
        {
            if (pct < ms.Percent) continue;
            var key = MuseumState.RewardKey(wing.Id, ms.Percent);
            if (!world.Museum.ClaimedRewards.Add(key)) continue;

            newlyClaimed.Add(key);
            foreach (var stack in ms.RewardItems)
                if (stack.N > 0 && db.Items.ContainsKey(stack.Item))
                    inventory.Add(db, stack.Item, stack.N);
            foreach (var unlock in ms.Unlocks)
                world.Tech.Add(unlock);
        }

        return new(true, "", wing.Id, pct, newlyClaimed);
    }
}
