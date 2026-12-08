using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Masteries;
using Farm.Sim.Tools;

namespace Farm.Server;

/// <summary>M2 Step 4 intents: Smithy tool upgrades, atomic area farming and resource-node gathering. Rules live in <c>Farm.Sim.Tools</c>.</summary>
public sealed partial class GameServer
{
    private void UpgradeTool(Session s, CommandMsg msg, UpgradeToolIntent t)
    {
        var r = PlayerTools.Upgrade(World, _db, s.Player!, s.Inventory, t.Tool ?? "");
        if (!r.Ok) { Ack(s, msg.ClientSeq, r.Error == ToolError.UnknownTool ? CommandStatus.Invalid : CommandStatus.Rejected, r.Error.ToString()); return; }
        PersistInventory(s);
        foreach (var o in _sessions.Values.Where(o => o.Authed)) SendInventory(o); // treasury changed for everyone
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void AreaPlant(Session s, CommandMsg msg, AreaPlantIntent t)
    {
        if (t.Xs is null || t.Ys is null || t.Xs.Count != t.Ys.Count || t.Xs.Count > AreaShapes.AbsoluteMaxTiles)
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Bad tile list."); return; }
        var cropId = t.CropId ?? "";
        if (!_db.Crops.ContainsKey(cropId))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown crop."); return; }
        if (!CheckMasteryUnlock(s.Player!, cropId, out var lockError))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError); return; }
        AreaCommand(s, msg, t.Xs, t.Ys, tiles => AreaFarming.Plant(World, _farming, _db, s.Player!, s.Inventory, cropId, tiles, _opt.InteractRange), true, "plant");
    }

    /// <summary>Validates the wire tile list (untrusted) then runs the all-or-nothing area command.</summary>
    private void AreaCommand(Session s, CommandMsg msg, List<int>? xs, List<int>? ys, Func<List<(int X, int Y)>, AreaResult> run, bool spendsInventory, string? masteryAction = null, Func<int>? masteryCount = null)
    {
        if (xs is null || ys is null || xs.Count != ys.Count || xs.Count > AreaShapes.AbsoluteMaxTiles) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Bad tile list."); return; }
        var r = run(xs.Select((x, i) => (x, ys[i])).ToList());
        if (!r.Ok) { Ack(s, msg.ClientSeq, r.Error is AreaError.UnknownTool or AreaError.NoTiles or AreaError.DuplicateTile ? CommandStatus.Invalid : CommandStatus.Rejected, r.ToString()); return; }
        var xpUnits = masteryCount is not null ? masteryCount() : r.Applied;
        var granted = masteryAction is not null && xpUnits > 0 && GrantMasteryAction(s, MasteryIds.Farming, masteryAction, xpUnits);
        if (spendsInventory) { PersistInventory(s); SendInventory(s); }
        else if (granted) SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void Gather(Session s, CommandMsg msg, GatherNodeIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.NodeId), out var node) || !ResourceNodes.IsNode(node)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown node."); return; }
        if (DistanceTo(s, node.X, node.Y, 1, 1) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        var nodeTool = node.Def is not null && _db.ResourceNodes.TryGetValue(node.Def, out var nd) ? nd.Tool : null;
        var r = ResourceNodes.Hit(World, _db, s.Player!, s.Inventory, node);
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Error.ToString()); return; }
        var granted = false;
        if (nodeTool == "axe")
        {
            granted |= GrantMasteryAction(s, MasteryIds.Logging, "chop_hit");
            if (r.Broke) granted |= GrantMasteryAction(s, MasteryIds.Logging, "chop_break");
        }
        else if (nodeTool == "pickaxe")
        {
            granted |= GrantMasteryAction(s, MasteryIds.Mining, "mine_hit");
            if (r.Broke) granted |= GrantMasteryAction(s, MasteryIds.Mining, "mine_break");
        }
        if (r.Broke) { PersistInventory(s); SendInventory(s); }
        else if (granted) SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PlantSapling(Session s, CommandMsg msg, PlantSaplingIntent t)
    {
        if (!World.InBounds(t.X, t.Y)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Out of bounds."); return; }
        if (Math.Max(Math.Abs(t.X - s.Player!.X), Math.Abs(t.Y - s.Player.Y)) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        var r = ResourceNodes.Plant(World, _db, s.Inventory, "tree", t.X, t.Y);
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Error.ToString()); return; }
        GrantMasteryAction(s, MasteryIds.Logging, "plant_sapling");
        PersistInventory(s); SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void FillToolTiers(Session s, InventorySync m)
    {
        if (s.Player is null) return;
        foreach (var (tool, tier) in PlayerTools.Snapshot(_db, s.Player)) { m.ToolIds.Add(tool); m.ToolTiers.Add(tier); }
    }

    private List<ResourceNodeSnapshot> NodeSnapshots(HashSet<ChunkCoord> interest) =>
        ResourceNodes.All(World).Where(e => interest.Contains(ChunkCoord.FromTile(e.X, e.Y)))
            .Select(e => new ResourceNodeSnapshot { Id = e.Id.Value, Def = e.Def!, X = e.X, Y = e.Y, Hp = ResourceNodes.Hp(e), Ready = ResourceNodes.IsReady(World, e) }).ToList();
}
