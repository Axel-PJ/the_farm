using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Mounts;

/// <summary>
/// Mount state &amp; shared speed multiplier rules (ADR-009):
/// <list type="bullet">
/// <item>A mount is a <b>player state</b> (<c>mounted</c> in player <see cref="Entity.Data"/>), never a simulated entity.</item>
/// <item><see cref="EffectiveSpeedMultiplier"/> is called by BOTH server movement integration and client prediction.</item>
/// <item><c>lantern_beetle</c> emits cave light around the mounted player.</item>
/// </list>
/// </summary>
public static class MountRules
{
    public const string MountedKey = "mounted";
    public const string UnlockedMountsKey = "unlocked_mounts";
    public const string CallWhistleItemId = "call_whistle";

    public static string? GetMounted(Entity player)
    {
        var s = player.Data?[MountedKey]?.GetValue<string>();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    public static void SetMounted(Entity player, string? mountId)
    {
        player.Data ??= new JsonObject();
        if (string.IsNullOrEmpty(mountId)) player.Data.Remove(MountedKey);
        else player.Data[MountedKey] = mountId;
    }

    public static IReadOnlyList<string> GetUnlockedMounts(Entity player)
    {
        if (player.Data?[UnlockedMountsKey] is not JsonArray arr) return [];
        var list = new List<string>(arr.Count);
        foreach (var node in arr)
            if (node?.GetValue<string>() is { Length: > 0 } id) list.Add(id);
        return list;
    }

    public static bool HasMount(Entity player, string mountId) =>
        GetUnlockedMounts(player).Contains(mountId, StringComparer.Ordinal);

    public static void GrantMount(Entity player, string mountId)
    {
        player.Data ??= new JsonObject();
        if (player.Data[UnlockedMountsKey] is not JsonArray arr)
            player.Data[UnlockedMountsKey] = arr = new JsonArray();
        foreach (var node in arr)
            if (string.Equals(node?.GetValue<string>(), mountId, StringComparison.Ordinal)) return;
        arr.Add(mountId);
    }

    /// <summary>
    /// Single shared movement speed multiplier used by BOTH <c>GameServer</c> and <c>MovementPredictor</c> / <c>GameSession</c>
    /// (ADR-009 parity invariant).
    /// </summary>
    public static double EffectiveSpeedMultiplier(
        ContentDatabase db,
        double masteryWalkBonus,
        string? mountId,
        ushort tileKind = TerrainKinds.Grass)
    {
        var walkMult = 1.0 + Math.Max(0, masteryWalkBonus);
        if (string.IsNullOrEmpty(mountId) || !db.Mounts.TryGetValue(mountId, out var mount))
            return walkMult;

        var mountMult = Math.Clamp(mount.SpeedMultiplier, 1.6, 2.0);
        if (mount.TrailBonus > 0 && tileKind is TerrainKinds.Dock or TerrainKinds.Bridge)
            mountMult += mount.TrailBonus;
        else if (mount.OffroadBonus > 0 && tileKind is TerrainKinds.Grass or TerrainKinds.Rock)
            mountMult += mount.OffroadBonus;

        // Clamp combined mount speed contribution to a sensible cap while preserving mastery walk bonus.
        return walkMult * Math.Min(2.2, mountMult);
    }

    /// <summary>Cave light radius emitted by the player's active mount (0 when unmounted or non-luminous mount).</summary>
    public static int ActiveCaveLightRadius(ContentDatabase db, Entity player) =>
        ActiveCaveLightRadius(db, GetMounted(player), inCave: true);

    /// <summary>Cave light radius emitted by <paramref name="mountId"/> when <paramref name="inCave"/> is true (0 otherwise).</summary>
    public static int ActiveCaveLightRadius(ContentDatabase db, string? mountId, bool inCave) =>
        inCave && !string.IsNullOrEmpty(mountId) && db.Mounts.TryGetValue(mountId, out var mount)
            ? Math.Max(0, mount.CaveLightRadius)
            : 0;

    public static (bool Ok, string Error) TryBuyMount(World world, ContentDatabase db, Entity player, string mountId)
    {
        if (!db.Mounts.TryGetValue(mountId, out var def))
            return (false, $"Unknown mount '{mountId}'.");
        if (HasMount(player, mountId))
            return (false, $"Mount '{mountId}' is already owned.");
        if (!string.IsNullOrEmpty(def.UnlockTech) && !world.Tech.Contains(def.UnlockTech))
            return (false, $"Requires tech '{def.UnlockTech}'.");
        if (!string.IsNullOrEmpty(def.UnlockMastery))
        {
            var level = PlayerMasteries.GetLevel(db, player, def.UnlockMastery);
            if (level < def.UnlockLevel)
                return (false, $"Requires {def.UnlockMastery} level {def.UnlockLevel}.");
        }
        if (world.Treasury < def.BuyPrice)
            return (false, $"Not enough gold (need {def.BuyPrice}).");

        world.Treasury -= def.BuyPrice;
        GrantMount(player, mountId);
        return (true, "");
    }

    public static (bool Ok, string Error) TryMount(ContentDatabase db, Entity player, Inventory inventory, string mountId)
    {
        if (!db.Mounts.ContainsKey(mountId))
            return (false, $"Unknown mount '{mountId}'.");
        if (inventory.Count(CallWhistleItemId) < 1)
            return (false, "Call whistle is required to summon a mount.");
        if (!HasMount(player, mountId))
            return (false, $"You have not unlocked mount '{mountId}'.");

        SetMounted(player, mountId);
        return (true, "");
    }

    public static void Dismount(Entity player) => SetMounted(player, null);
}
