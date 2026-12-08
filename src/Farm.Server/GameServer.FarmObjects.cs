using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Server;

/// <summary>Server-side farm object placement, removal, mastery unlock checks and replication.</summary>
public sealed partial class GameServer
{
    private bool TryGetRequiredMasteryUnlock(string planId, out string masteryId, out int level)
    {
        foreach (var id in PlayerMasteries.OrderedIds(_db))
        {
            var def = _db.Masteries[id];
            foreach (var ms in def.Milestones.OrderBy(m => m.Level))
            {
                if (ms.Unlocks.Contains(planId))
                {
                    masteryId = id;
                    level = ms.Level;
                    return true;
                }
            }
        }
        masteryId = "";
        level = 0;
        return false;
    }

    private bool CheckMasteryUnlock(Entity player, string planId, out string error)
    {
        if (World.Tech.Contains($"plan_{planId}"))
        {
            error = "";
            return true;
        }
        if (TryGetRequiredMasteryUnlock(planId, out var masteryId, out var level)
            && !PlayerMasteries.HasUnlock(_db, player, planId))
        {
            var masteryName = _db.Masteries.TryGetValue(masteryId, out var def) && !string.IsNullOrEmpty(def.Name)
                ? def.Name
                : masteryId;
            error = $"Requires {masteryName} level {level}.";
            return false;
        }
        error = "";
        return true;
    }

    private bool IsStationFarmObject(Entity e) =>
        Workstations.IsStation(e) && e.Def is not null
        && _db.FarmObjects.TryGetValue(e.Def, out var fd) && fd.Kind is "hive" or "tapper" or "drill" or "fish_pond";

    private int CountFarmObjects() =>
        World.Entities.Count(e => FarmObjects.IsFarmObject(e) || IsStationFarmObject(e));

    private void PlaceFarmObject(Session s, CommandMsg msg, PlaceFarmObjectIntent t)
    {
        if (string.IsNullOrEmpty(t.Def) || !_db.FarmObjects.TryGetValue(t.Def, out var def) || !World.InBounds(t.X, t.Y))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown farm object or bad position."); return; }
        if (DistanceTo(s, t.X, t.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (!CheckMasteryUnlock(s.Player!, t.Def, out var lockError))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError); return; }

        if (def.Kind == "rail")
        {
            if (Rails.AllRails(World).Count() >= _opt.MaxRails)
            { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Rail limit reached."); return; }
            var rr = Rails.PlaceRail(World, _db, s.Inventory, t.X, t.Y);
            if (!rr.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, RailErrorMessage(rr.Error)); return; }
            PersistInventory(s); SendInventory(s);
            Ack(s, msg.ClientSeq, CommandStatus.Ok);
            return;
        }
        if (def.Kind == "rail_stop")
        {
            var sr = Rails.PlaceStop(World, _db, s.Inventory, t.X, t.Y);
            if (!sr.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, RailErrorMessage(sr.Error)); return; }
            PersistInventory(s); SendInventory(s);
            Ack(s, msg.ClientSeq, CommandStatus.Ok);
            return;
        }
        if (def.Kind == "minecart")
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Use PlaceMinecartIntent to place a minecart."); return; }

        if (def.Kind != "bridge" && CountFarmObjects() >= _opt.MaxFarmObjects)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Farm object limit reached."); return; }

        var res = FarmObjects.Place(World, _db, s.Inventory, t.Def, t.X, t.Y);
        if (!res.Ok)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, FarmObjectErrorMessage(res.Error)); return; }

        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void RemoveFarmObject(Session s, CommandMsg msg, RemoveFarmObjectIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.Id), out var entity))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Farm object not found."); return; }
        if (DistanceTo(s, entity.X, entity.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }

        var res = FarmObjects.Remove(World, _db, s.Inventory, entity);
        if (!res.Ok)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, FarmObjectErrorMessage(res.Error)); return; }

        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private static string FarmObjectErrorMessage(FarmObjectError err) => err switch
    {
        FarmObjectError.Unknown => "Unknown farm object.",
        FarmObjectError.OutOfBounds => "Out of bounds.",
        FarmObjectError.BadTerrain => "Cannot place on this terrain.",
        FarmObjectError.Occupied => "Tile is occupied.",
        FarmObjectError.MissingMaterials => "Missing materials.",
        FarmObjectError.InventoryFull => "Inventory full.",
        FarmObjectError.NotEmpty => "Farm object is not empty.",
        FarmObjectError.NotAFarmObject => "Not a farm object.",
        FarmObjectError.NoTree => "Requires an adjacent tree.",
        FarmObjectError.NoVein => "Requires an ore vein.",
        _ => err.ToString(),
    };

    private List<FarmObjectSnapshot> FarmObjectSnapshots(HashSet<ChunkCoord> interest) =>
        World.Entities
            .Where(e => FarmObjects.IsFarmObject(e) && interest.Contains(ChunkCoord.FromTile(e.X, e.Y)))
            .OrderBy(e => e.Id.Value)
            .Select(e => new FarmObjectSnapshot { Id = e.Id.Value, Def = e.Def!, X = e.X, Y = e.Y })
            .ToList();
}
