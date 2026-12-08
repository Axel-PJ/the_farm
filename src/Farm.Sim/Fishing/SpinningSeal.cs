using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Fishing;

/// <summary>Shared world state for the Spinning Seal at the Port (ADR-009).</summary>
public sealed class SealState
{
    public int SardinesGiven { get; set; }
    public SortedSet<int> ClaimedMilestones { get; } = [];
}

public sealed record SealMilestoneDef(int Threshold, string? RewardItem, int RewardCount, string? UnlockTech);

public readonly record struct SealFeedResult(
    bool Ok,
    string Error,
    int TotalSardines,
    IReadOnlyList<int> NewlyClaimedMilestones);

/// <summary>
/// Shared co-op sardine counter for <c>npc_spinning_seal</c> at the Port (ADR-009).
/// Milestones (5, 10, 50, 100, 250) are claimed strictly once per world.
/// </summary>
public static class SpinningSeal
{
    public const string NpcId = "npc_spinning_seal";
    public const string SardineItemId = "sardine";

    public static readonly IReadOnlyList<SealMilestoneDef> Milestones =
    [
        new(5, RewardItem: "bait_rare", RewardCount: 5, UnlockTech: null),
        new(10, RewardItem: "seal_hat", RewardCount: 1, UnlockTech: null),
        new(50, RewardItem: null, RewardCount: 0, UnlockTech: "plan_smoker"),
        new(100, RewardItem: null, RewardCount: 0, UnlockTech: "plan_fish_pond"),
        new(250, RewardItem: "marine_relic", RewardCount: 1, UnlockTech: null),
    ];

    public static SealFeedResult Feed(World world, ContentDatabase db, Inventory inventory, int count)
    {
        if (count < 1)
            return new(false, "Must feed at least 1 sardine.", world.Seal.SardinesGiven, []);
        if (!db.Items.ContainsKey(SardineItemId))
            return new(false, "Sardine item is not defined in content.", world.Seal.SardinesGiven, []);
        if (inventory.Count(SardineItemId) < count)
            return new(false, "Not enough sardines in inventory.", world.Seal.SardinesGiven, []);

        inventory.Remove(SardineItemId, count);
        world.Seal.SardinesGiven += count;

        var newlyClaimed = new List<int>();
        foreach (var ms in Milestones)
        {
            if (world.Seal.SardinesGiven < ms.Threshold) continue;
            if (!world.Seal.ClaimedMilestones.Add(ms.Threshold)) continue;

            newlyClaimed.Add(ms.Threshold);
            if (!string.IsNullOrEmpty(ms.RewardItem) && ms.RewardCount > 0 && db.Items.ContainsKey(ms.RewardItem))
                inventory.Add(db, ms.RewardItem, ms.RewardCount);
            if (!string.IsNullOrEmpty(ms.UnlockTech))
                world.Tech.Add(ms.UnlockTech);
        }

        return new(true, "", world.Seal.SardinesGiven, newlyClaimed);
    }
}
