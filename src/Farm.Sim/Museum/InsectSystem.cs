using Farm.Sim.Content;
using Farm.Sim.Stations;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Museum;

/// <summary>
/// Ephemeral insect spawn point in the world (ADR-009: NEVER persisted in saves).
/// </summary>
public sealed record TransientInsect(ulong SpawnId, string InsectId, int X, int Y, long ExpiresTick);

public readonly record struct CatchInsectResult(bool Ok, string Error, string InsectId = "");

/// <summary>
/// Manages temporary world insect spawns and bug-net capture (ADR-009).
/// Spawns are held in memory only (<see cref="World.TransientInsects"/>) and never serialized by <c>SaveStore</c>.
/// </summary>
public static class InsectSystem
{
    public const string BugNetItemId = "bug_net";
    public const int MaxActiveInsects = 12;
    public const int SpawnIntervalTicks = 200; // every 10 seconds at 20 Hz
    public const int InsectLifetimeTicks = 2400; // 2 minutes at 20 Hz
    public const int CatchReachTiles = 2;

    /// <summary>Advances transient insect expiry and deterministic spawning on server ticks.</summary>
    public static void Tick(World world, ContentDatabase db)
    {
        if (db.Museum.Insects.Count == 0) return;

        var now = world.Clock.TickCount;
        world.TransientInsects.RemoveAll(i => i.ExpiresTick <= now);

        if (now % SpawnIntervalTicks != 0 || world.TransientInsects.Count >= MaxActiveInsects)
            return;

        var season = world.Clock.Season.ToString().ToLowerInvariant();
        var band = world.Clock.Band == TimeBand.Night ? "night" : "day";
        var candidates = db.Museum.Insects
            .Where(i => (i.Seasons.Count == 0 || i.Seasons.Contains(season))
                        && (i.Bands.Count == 0 || i.Bands.Contains("any") || i.Bands.Contains(band)))
            .OrderBy(i => i.Id, StringComparer.Ordinal)
            .ToList();
        if (candidates.Count == 0) return;

        var h = SeedHash.Hash(world.Seed, 0x1A5EC7UL, (ulong)now);
        var totalWeight = candidates.Sum(c => c.Weight);
        var pick = (int)(h % (ulong)totalWeight);
        var chosen = candidates[0];
        var acc = 0;
        foreach (var c in candidates)
        {
            acc += c.Weight;
            if (pick < acc) { chosen = c; break; }
        }

        // Pick a deterministic walkable outdoor tile within one of the insect's declared regions.
        var targetRegion = chosen.Regions.Count > 0
            ? chosen.Regions[(int)((h >> 16) % (ulong)chosen.Regions.Count)]
            : "";
        var (minX, maxX, minY, maxY) = RegionBounds(targetRegion);
        var spanX = Math.Max(1, maxX - minX);
        var spanY = Math.Max(1, maxY - minY);

        for (var attempt = 0; attempt < 16; attempt++)
        {
            var posHash = SeedHash.Hash(world.Seed, 0x1A5EC7_905UL ^ (ulong)attempt, (ulong)now);
            var x = minX + (int)(posHash % (ulong)spanX);
            var y = minY + (int)((posHash >> 16) % (ulong)spanY);
            if (!World.InBounds(x, y)) continue;
            if (chosen.Regions.Count > 0)
            {
                var actualRegion = IslandGenerator.RegionAt(x, y).ToString().ToLowerInvariant();
                if (!chosen.Regions.Contains(actualRegion)) continue;
            }
            var tile = world.GetTile(x, y);
            if (!db.IsWalkable(tile.Kind) || tile.Cave || tile.Indoor) continue;

            var spawnId = world.NextTransientInsectId();
            world.TransientInsects.Add(new TransientInsect(spawnId, chosen.Id, x, y, now + InsectLifetimeTicks));
            return;
        }
    }

    private static (int MinX, int MaxX, int MinY, int MaxY) RegionBounds(string region) => region switch
    {
        "port" => (20, 236, 190, 236),
        "forest" => (16, 80, 16, 190),
        "mountains" => (80, 240, 16, 80),
        "village" => (80, 240, 80, 190),
        _ => (16, 240, 16, 236),
    };

    /// <summary>Captures a transient insect using the player's <c>bug_net</c>.</summary>
    public static CatchInsectResult Catch(
        World world,
        ContentDatabase db,
        Inventory inventory,
        int playerTileX,
        int playerTileY,
        ulong spawnId)
    {
        if (inventory.Count(BugNetItemId) < 1)
            return new(false, "A bug net is required to catch insects.");

        var idx = world.TransientInsects.FindIndex(i => i.SpawnId == spawnId);
        if (idx < 0)
            return new(false, "That insect is no longer there.");

        var insect = world.TransientInsects[idx];
        if (Math.Abs(playerTileX - insect.X) > CatchReachTiles || Math.Abs(playerTileY - insect.Y) > CatchReachTiles)
            return new(false, "Too far from the insect.");
        if (inventory.Room(db, insect.InsectId) < 1)
            return new(false, "Inventory is full.");

        world.TransientInsects.RemoveAt(idx);
        inventory.Add(db, insect.InsectId, 1);
        return new(true, "", insect.InsectId);
    }
}
