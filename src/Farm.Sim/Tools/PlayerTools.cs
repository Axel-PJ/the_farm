using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Stations;

namespace Farm.Sim.Tools;

public enum ToolError { None, UnknownTool, MaxTier, SmithyNotBuilt, MissingItems, InsufficientFunds, AnvilNotBuilt }

public readonly record struct ToolResult(ToolError Error, string? NewTier = null)
{
    public bool Ok => Error == ToolError.None;
}

/// <summary>
/// Per-player tool tier state (ADR-006 "Tools"), stored in the player entity's data as
/// <c>tools: { hoe: { tier, ver } }</c>. A missing entry means the free starter tier; <c>ver</c> counts upgrades so the
/// state is versioned for sync. It rides the entity save, so no save-schema bump is needed.
/// </summary>
public static class PlayerTools
{
    public const string DataKey = "tools";

    /// <summary>Tech flag set when the Smithy landmark is rebuilt (#36 owns the flag); gates every upgrade purchase.</summary>
    public const string SmithyTech = "smithy_built";

    public static int TierIndex(ContentDatabase db, Entity player, string toolId)
    {
        if (!db.Tools.TryGetValue(toolId, out var def)) return -1;
        var id = (player.Data?[DataKey] as JsonObject)?[toolId]?["tier"]?.GetValue<string>();
        var i = id is null ? 0 : def.Tiers.FindIndex(t => t.Id == id);
        return Math.Max(i, 0);
    }

    public static ToolTierDef? Tier(ContentDatabase db, Entity player, string toolId) =>
        TierIndex(db, player, toolId) is var i and >= 0 ? db.Tools[toolId].Tiers[i] : null;

    public static int Version(Entity player, string toolId) =>
        (player.Data?[DataKey] as JsonObject)?[toolId]?["ver"]?.GetValue<int>() ?? 0;

    /// <summary>Every known tool with the player's current tier id, in deterministic order.</summary>
    public static IEnumerable<(string Tool, string Tier)> Snapshot(ContentDatabase db, Entity player) =>
        db.Tools.Keys.Order(StringComparer.Ordinal).Select(t => (t, db.Tools[t].Tiers[TierIndex(db, player, t)].Id));

    private static void SetTier(Entity player, string toolId, string tier)
    {
        player.Data ??= new JsonObject();
        if (player.Data[DataKey] is not JsonObject tools) player.Data[DataKey] = tools = new JsonObject();
        tools[toolId] = new JsonObject { ["tier"] = tier, ["ver"] = Version(player, toolId) + 1 };
    }

    /// <summary>
    /// Smithy upgrade purchase: bars from <paramref name="inventory"/> plus gold from the shared treasury, one tier up.
    /// Everything is checked before anything is spent, so a refusal never costs the player anything.
    /// </summary>
    public static ToolResult Upgrade(World world, ContentDatabase db, Entity player, Inventory inventory, string toolId)
    {
        if (!db.Tools.TryGetValue(toolId, out var def)) return new(ToolError.UnknownTool);
        var next = TierIndex(db, player, toolId) + 1;
        if (next >= def.Tiers.Count) return new(ToolError.MaxTier);
        if (!world.Tech.Contains(SmithyTech)) return new(ToolError.SmithyNotBuilt);
        var tier = def.Tiers[next];
        if (tier.RequiresTech is not null && !world.Tech.Contains(tier.RequiresTech)) return new(ToolError.AnvilNotBuilt);
        var cost = tier.Upgrade ?? new ToolUpgradeDef();
        // Favor discounts (M2 spec §3) apply to the gold price only; the bars are the same.
        var gold = Favors.Discount(cost.Gold, Favors.PriceMult(world, db, "tool_upgrades"));
        if (!inventory.Has(cost.Items)) return new(ToolError.MissingItems);
        if (world.Treasury < gold) return new(ToolError.InsufficientFunds);
        foreach (var s in cost.Items) inventory.Remove(s.Item, s.N);
        world.Treasury -= gold;
        SetTier(player, toolId, tier.Id);
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, "tool", $"{def.Name} upgraded to {tier.Id}.", toolId, 1));
        return new(ToolError.None, tier.Id);
    }
}
