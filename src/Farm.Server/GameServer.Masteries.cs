using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Server;

/// <summary>
/// Server-side player mastery XP granting, passive bonus application and InventorySync replication (ADR-008 §6, M3a.5).
/// XP is granted strictly to player entities on successful server actions; worker entities never earn XP.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Real sub-tile distance required per <c>walk_10_tiles</c> exploration XP award (10 tiles = 160 sub-tiles).</summary>
    private const int ExplorationStepSubTiles = 10 * WorldConstants.SubTile;

    private bool GrantMasteryAction(Session s, string masteryId, string actionKey, int count = 1)
    {
        if (s.Player is null) return false;
        return PlayerMasteries.GrantAction(_db, s.Player, masteryId, actionKey, count).Applied;
    }

    private void RecordExplorationStep(Session s, int oldX, int oldY, int newX, int newY)
    {
        var dx = newX - oldX;
        var dy = newY - oldY;
        if (dx == 0 && dy == 0) return;
        s.ExplorationSubTiles += (int)Math.Round(Math.Sqrt((double)dx * dx + (double)dy * dy));
        var steps = s.ExplorationSubTiles / ExplorationStepSubTiles;
        if (steps <= 0) return;
        s.ExplorationSubTiles -= steps * ExplorationStepSubTiles;
        if (GrantMasteryAction(s, MasteryIds.Exploration, "walk_10_tiles", steps))
            SendInventory(s);
    }

    private void FillMasteries(Session s, InventorySync m)
    {
        if (s.Player is null) return;
        foreach (var (id, xp) in PlayerMasteries.SnapshotXp(_db, s.Player))
        {
            m.MasteryIds.Add(id);
            m.MasteryXp.Add(xp);
        }
    }

    private static void FillQualityStacks(Session s, InventorySync m)
    {
        foreach (var g in s.Inventory.Stacks
                     .Where(st => CookingQualities.NormalizeTag(st.Quality) is not null)
                     .GroupBy(st => (st.Item, Quality: CookingQualities.NormalizeTag(st.Quality)!))
                     .OrderBy(g => g.Key.Item, StringComparer.Ordinal)
                     .ThenBy(g => g.Key.Quality, StringComparer.Ordinal))
        {
            m.QualityItemIds.Add(g.Key.Item);
            m.QualityTags.Add(g.Key.Quality);
            m.QualityCounts.Add(g.Sum(x => x.N));
        }
    }

    /// <summary>Advances one hands-on workstation run, rolling culinary quality and granting cooking XP on player cook completion.</summary>
    private void AdvanceHandsOnRun(Entity station, WorkstationState st)
    {
        var run = st.Run!;
        var def = _db.Workstations[station.Def!];
        var recipe = _db.Recipes[run.Recipe];
        var effectiveWork = LogisticsEngine.WorkUnitsPerTick;
        if (def.Power is { } pw)
        {
            if (st.Fuel <= 0) return;
            var burnPerUnit = pw.BurnPerHour / StationInteraction.WorkUnitsPerHour;
            if (burnPerUnit > 0) effectiveWork = Math.Min(effectiveWork, st.Fuel / burnPerUnit);
        }

        var willFinish = run.Progress + effectiveWork >= recipe.WorkUnits;
        Entity? cookPlayer = null;
        string? qualityTag = null;
        if (willFinish && recipe.WorkType == "cook" && run.Starter.IsValid
            && World.TryGetEntity(run.Starter, out var starter) && PlayerMasteries.IsPlayer(starter))
        {
            cookPlayer = starter;
            qualityTag = CookingQualities.ToStackTag(PlayerMasteries.RollCookingQuality(World, _db, starter));
        }

        var r = _stations.Work(station, LogisticsEngine.WorkUnitsPerTick, qualityTag);
        if (r.Ok && r.Amount > 0 && cookPlayer is not null)
        {
            var granted = PlayerMasteries.GrantAction(_db, cookPlayer, MasteryIds.Cooking, "cook").Applied;
            if (station.Def == "smoker")
                granted |= PlayerMasteries.GrantAction(_db, cookPlayer, MasteryIds.Fishing, "smoke_fish").Applied;
            if (granted)
            {
                var owner = _sessions.Values.FirstOrDefault(o => o.Authed && o.Player?.Id == cookPlayer.Id);
                if (owner is not null) SendInventory(owner);
            }
        }
    }
}
