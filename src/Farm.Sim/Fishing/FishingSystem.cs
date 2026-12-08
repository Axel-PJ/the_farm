using Farm.Sim.Content;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Fishing;

public readonly record struct RodSpec(string ItemId, int Tier, int BaitSlots, int WindowBonus);

/// <summary>Server-side active fishing session for one player (ephemeral; not persisted).</summary>
public sealed record FishingSession(
    EntityId PlayerId,
    long CastTick,
    long BiteTick,
    string FishId,
    ulong GaugeSeed,
    int Difficulty,
    int CaptureWindowBonus,
    string RodId,
    string? BaitId,
    int WaterX,
    int WaterY);

public readonly record struct CastResult(bool Ok, string Error, FishingSession? Session = null);
public readonly record struct ReelResult(bool Ok, string Error, bool Caught = false, string FishId = "");

/// <summary>
/// Server-authoritative fishing rules (ADR-009):
/// <list type="bullet">
/// <item>Server chooses the fish and bite tick deterministically via <see cref="SeedHash"/>.</item>
/// <item>Client plays <see cref="FishingGauge"/> locally and sends inputs at the end.</item>
/// <item>Server verifies distance to water, rod, bait, minimum elapsed time since bite, and replays <see cref="FishingGauge.Evaluate"/>.</item>
/// </list>
/// </summary>
public static class FishingSystem
{
    public const int MaxCastDistanceTiles = 3;
    public const int BaseMinBiteTicks = 40;  // 2.0 s at 20 Hz
    public const int BaseMaxBiteTicks = 120; // 6.0 s at 20 Hz

    public static readonly IReadOnlyDictionary<string, RodSpec> Rods = new Dictionary<string, RodSpec>(StringComparer.Ordinal)
    {
        ["fishing_rod_wood"] = new("fishing_rod_wood", Tier: 1, BaitSlots: 0, WindowBonus: 0),
        ["fishing_rod_copper"] = new("fishing_rod_copper", Tier: 2, BaitSlots: 1, WindowBonus: 20),
        ["fishing_rod_iron"] = new("fishing_rod_iron", Tier: 3, BaitSlots: 2, WindowBonus: 40),
    };

    public static bool TryGetRod(string? rodId, out RodSpec spec)
    {
        if (string.IsNullOrEmpty(rodId)) { spec = default; return false; }
        return Rods.TryGetValue(rodId, out spec);
    }

    /// <summary>Determines the aquatic zone (<c>port</c>, <c>river</c>, <c>waterfall</c>, <c>pond</c>) for a fishable tile.</summary>
    public static string ResolveZone(World world, int x, int y)
    {
        var tile = world.GetTile(x, y);
        if (tile.Kind == TerrainKinds.Waterfall) return "waterfall";
        if (tile.Kind == TerrainKinds.River) return "river";
        // Port sits at the southern coast of Island 1 (y >= 176); inland water is the forest pond.
        return y >= 176 ? "port" : "pond";
    }

    public static bool IsWithinWaterReach(int playerTileX, int playerTileY, int waterX, int waterY)
    {
        var dx = Math.Abs(playerTileX - waterX);
        var dy = Math.Abs(playerTileY - waterY);
        return dx <= MaxCastDistanceTiles && dy <= MaxCastDistanceTiles;
    }

    /// <summary>
    /// Validates cast conditions (water tile, distance, rod, optional bait slot &amp; item) and deterministically picks
    /// the fish, bite tick, and gauge seed using <see cref="SeedHash"/>.
    /// </summary>
    public static CastResult Cast(
        World world,
        ContentDatabase db,
        Entity player,
        Inventory inventory,
        int playerTileX,
        int playerTileY,
        int waterX,
        int waterY,
        string rodId,
        string? baitId = null)
    {
        if (!World.InBounds(waterX, waterY))
            return new(false, "Target tile is outside the world.");
        if (!db.IsFishable(world.GetTile(waterX, waterY).Kind))
            return new(false, "Target tile is not fishable water.");
        if (!IsWithinWaterReach(playerTileX, playerTileY, waterX, waterY))
            return new(false, "Too far from the water.");
        if (!TryGetRod(rodId, out var rod))
            return new(false, $"Unknown fishing rod '{rodId}'.");
        if (inventory.Count(rodId) < 1)
            return new(false, $"Missing fishing rod '{rodId}'.");

        string? consumedBait = null;
        if (!string.IsNullOrEmpty(baitId))
        {
            if (rod.BaitSlots < 1)
                return new(false, $"Rod '{rodId}' has no bait slot.");
            if (!db.Items.TryGetValue(baitId, out var baitDef) || (!baitDef.Tags.Contains("bait") && !baitDef.Tags.Contains("lure")))
                return new(false, $"'{baitId}' is not a valid bait or lure.");
            if (inventory.Count(baitId) < 1)
                return new(false, $"Missing bait '{baitId}'.");
            consumedBait = baitId;
        }

        var zone = ResolveZone(world, waterX, waterY);
        var season = world.Clock.Season.ToString().ToLowerInvariant();
        var band = world.Clock.Band == TimeBand.Night ? "night" : "day";

        var candidates = db.Fish.Values
            .Where(f => f.Zones.Contains(zone)
                        && (f.Seasons.Count == 0 || f.Seasons.Contains(season))
                        && (f.Bands.Count == 0 || f.Bands.Contains("any") || f.Bands.Contains(band)))
            .OrderBy(f => f.Id, StringComparer.Ordinal)
            .ToList();

        // Fallback to any fish in the zone if season/band filter left empty (never soft-lock fishing).
        if (candidates.Count == 0)
            candidates = db.Fish.Values.Where(f => f.Zones.Contains(zone)).OrderBy(f => f.Id, StringComparer.Ordinal).ToList();
        if (candidates.Count == 0)
            return new(false, $"No fish available in zone '{zone}'.");

        // Consume bait only after all validation passes (lures are reusable; baits are consumed).
        if (consumedBait is not null && db.Items[consumedBait].Tags.Contains("bait"))
            inventory.Remove(consumedBait, 1);

        var drawSalt = (ulong)world.Clock.TickCount ^ ((ulong)waterX << 16) ^ (ulong)waterY;
        var rollCounter = PlayerMasteries.GetRollCounter(player);
        var fishHash = SeedHash.Hash(world.Seed, player.Id.Value ^ MasteryRollSalts.FishingDraw ^ drawSalt, rollCounter);
        var totalWeight = 0;
        foreach (var c in candidates)
            totalWeight += c.Weight + (consumedBait is not null && c.PreferredBait == consumedBait ? c.Weight * 2 : 0);

        var pick = (int)(fishHash % (ulong)totalWeight);
        FishDef chosen = candidates[0];
        var acc = 0;
        foreach (var c in candidates)
        {
            acc += c.Weight + (consumedBait is not null && c.PreferredBait == consumedBait ? c.Weight * 2 : 0);
            if (pick < acc) { chosen = c; break; }
        }

        var bonuses = PlayerMasteries.ComputeBonuses(db, player);
        var waitSpan = BaseMaxBiteTicks - BaseMinBiteTicks + 1;
        var rawWait = BaseMinBiteTicks + (int)(SeedHash.Hash(world.Seed, player.Id.Value ^ 0xB17EUL, (ulong)world.Clock.TickCount) % (ulong)waitSpan);
        var baitSpeedMult = consumedBait is not null ? 0.8 : 1.0;
        var masteryWaitMult = Math.Max(0.25, 1.0 - bonuses.BiteWaitReduction);
        var waitTicks = Math.Max(10, (int)Math.Round(rawWait * masteryWaitMult * baitSpeedMult));

        var gaugeSeed = SeedHash.Hash(world.Seed, player.Id.Value ^ 0x6A06EUL, (ulong)(world.Clock.TickCount + waitTicks));
        var windowBonus = rod.WindowBonus + (int)Math.Round(bonuses.CaptureWindowBonus);

        var session = new FishingSession(
            PlayerId: player.Id,
            CastTick: world.Clock.TickCount,
            BiteTick: world.Clock.TickCount + waitTicks,
            FishId: chosen.Id,
            GaugeSeed: gaugeSeed,
            Difficulty: chosen.Difficulty,
            CaptureWindowBonus: windowBonus,
            RodId: rodId,
            BaitId: consumedBait,
            WaterX: waterX,
            WaterY: waterY);

        return new(true, "", session);
    }

    /// <summary>
    /// Authoritatively resolves a fishing session by checking water reach, rod possession, minimum elapsed time since bite
    /// (at least <c>inputs.Length</c> ticks), and replaying <see cref="FishingGauge.Evaluate"/>.
    /// </summary>
    public static ReelResult Resolve(
        World world,
        ContentDatabase db,
        Entity player,
        Inventory inventory,
        FishingSession session,
        int playerTileX,
        int playerTileY,
        ReadOnlySpan<bool> inputs)
    {
        if (session.PlayerId != player.Id)
            return new(false, "Fishing session belongs to another player.");
        if (!IsWithinWaterReach(playerTileX, playerTileY, session.WaterX, session.WaterY))
            return new(false, "Moved too far from the water.");
        if (inventory.Count(session.RodId) < 1)
            return new(false, $"Missing fishing rod '{session.RodId}'.");
        if (world.Clock.TickCount < session.BiteTick)
            return new(false, "No fish has bitten yet.");
        if (inputs.Length == 0 || inputs.Length > FishingGaugeState.MaxSteps)
            return new(false, "Invalid fishing gauge input length.");

        // Server verifies that at least the duration of the played gauge has elapsed since the bite.
        var minResolveTick = session.BiteTick + inputs.Length;
        if (world.Clock.TickCount < minResolveTick)
            return new(false, "Resolved too early for the submitted gauge duration.");

        var eval = FishingGauge.Evaluate(session.GaugeSeed, session.Difficulty, inputs, session.CaptureWindowBonus);
        if (!eval.Success)
            return new(true, "", Caught: false, FishId: "");

        if (inventory.Room(db, session.FishId) < 1)
            return new(false, "Inventory is full.");

        inventory.Add(db, session.FishId, 1);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Fishing, "catch_fish");
        return new(true, "", Caught: true, FishId: session.FishId);
    }
}
