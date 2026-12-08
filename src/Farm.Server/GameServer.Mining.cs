using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Server;

/// <summary>Server-side mining mastery handlers: bombs, minecarts, riding, rail removal and replication.</summary>
public sealed partial class GameServer
{
    private void ClearAllCartRiders()
    {
        foreach (var c in Rails.AllCarts(World))
            Carts.Dismount(c);
    }

    private void DismountSessionCart(Session s)
    {
        if (!s.RidingCartId.IsValid) return;
        if (World.TryGetEntity(s.RidingCartId, out var cart) && Rails.IsCart(cart))
            Carts.Dismount(cart);
        s.RidingCartId = EntityId.None;
    }

    private void SnapToTileCenter(Session s, int tx, int ty)
    {
        const int Sub = WorldConstants.SubTile;
        s.PosX = tx * Sub + Sub / 2;
        s.PosY = ty * Sub + Sub / 2;
        s.FracX = s.FracY = 0;
        SyncPosition(s);
    }

    private void SyncCartRiders()
    {
        foreach (var s in _sessions.Values)
        {
            if (!s.Authed || s.Player is null || !s.RidingCartId.IsValid) continue;
            if (!World.TryGetEntity(s.RidingCartId, out var cart) || !Rails.IsCart(cart))
            {
                s.RidingCartId = EntityId.None;
                continue;
            }
            SnapToTileCenter(s, cart.X, cart.Y);
            if (Rails.GetCart(cart).Rider != s.Player.Id)
                s.RidingCartId = EntityId.None;
        }
    }

    private void UseBomb(Session s, CommandMsg msg, UseBombIntent t)
    {
        if (!World.InBounds(t.X, t.Y))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Out of bounds."); return; }
        if (DistanceTo(s, t.X, t.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (!CheckMasteryUnlock(s.Player!, MiningBombs.BombItem, out var lockError))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError); return; }

        var r = MiningBombs.Use(World, _db, s.Player!, s.Inventory, t.X, t.Y);
        if (!r.Ok)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Error.ToString()); return; }

        if (r.NodesBroken > 0)
        {
            var bonuses = PlayerMasteries.ComputeBonuses(_db, s.Player!);
            if (bonuses.DoubleOreChance > 0 && r.VeinYields is { Count: > 0 })
            {
                foreach (var veinYield in r.VeinYields)
                {
                    if (PlayerMasteries.RollChance(World, s.Player!, bonuses.DoubleOreChance, MasteryRollSalts.DoubleOre)
                        && s.Inventory.FitsAll(_db, veinYield))
                    {
                        foreach (var stack in veinYield)
                            s.Inventory.Add(_db, stack.Item, stack.N);
                    }
                }
            }
            GrantMasteryAction(s, MasteryIds.Mining, "mine_break", r.NodesBroken);
        }

        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PlaceMinecart(Session s, CommandMsg msg, PlaceMinecartIntent t)
    {
        var loadId = new EntityId(t.LoadStopId);
        var unloadId = new EntityId(t.UnloadStopId);
        if (!World.TryGetEntity(loadId, out var ls) || !Rails.IsStop(ls))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, RailErrorMessage(RailError.NotAStop)); return; }
        if (DistanceTo(s, ls.X, ls.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (!CheckMasteryUnlock(s.Player!, Rails.CartKind, out var lockError))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError); return; }
        if (Rails.AllCarts(World).Count() >= _opt.MaxMinecarts)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Minecart limit reached."); return; }

        var r = Rails.PlaceCart(World, _db, s.Inventory, loadId, unloadId);
        if (!r.Ok)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, RailErrorMessage(r.Error)); return; }

        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void RemoveRailObject(Session s, CommandMsg msg, RemoveRailObjectIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.Id), out var entity))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Rail object not found."); return; }
        if (DistanceTo(s, entity.X, entity.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }

        var r = Rails.Remove(World, _db, s.Inventory, entity);
        if (!r.Ok)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, RailErrorMessage(r.Error)); return; }

        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void BoardCart(Session s, CommandMsg msg, BoardCartIntent t)
    {
        if (s.RidingCartId.IsValid)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Already riding a minecart."); return; }
        if (!World.TryGetEntity(new EntityId(t.CartId), out var cart) || !Rails.IsCart(cart))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown minecart."); return; }
        if (DistanceTo(s, cart.X, cart.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }

        if (!Carts.Board(World, cart, s.Player!.Id, s.Player.X, s.Player.Y))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Cannot board minecart."); return; }

        s.RidingCartId = cart.Id;
        s.MoveQueue.Clear();
        SnapToTileCenter(s, cart.X, cart.Y);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void DismountCart(Session s, CommandMsg msg)
    {
        if (!s.RidingCartId.IsValid)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Not riding a minecart."); return; }

        DismountSessionCart(s);
        s.MoveQueue.Clear();
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void CallCart(Session s, CommandMsg msg, CallCartIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.CartId), out var cart) || !Rails.IsCart(cart))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown minecart."); return; }
        if (!World.TryGetEntity(new EntityId(t.StopId), out var stop) || !Rails.IsStop(stop))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown rail stop."); return; }
        if (DistanceTo(s, stop.X, stop.Y, 1, 1) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }

        if (!Carts.Call(World, cart, stop.Id))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Cannot call minecart."); return; }

        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private static string RailErrorMessage(RailError err) => err switch
    {
        RailError.OutOfBounds => "Out of bounds.",
        RailError.BadTerrain => "Rails can only be placed on rock.",
        RailError.Occupied => "Tile is occupied.",
        RailError.MissingMaterials => "Missing materials.",
        RailError.NotOnRail => "Must be placed on a rail.",
        RailError.NotAStop => "Not a rail stop.",
        RailError.SameStop => "Load and unload stops must differ.",
        RailError.NotConnected => "Stops are not connected by rails.",
        RailError.StopInUse => "Rail stop is in use.",
        RailError.CartOnTile => "Minecart is on this tile.",
        RailError.InventoryFull => "Inventory full.",
        RailError.NotARailObject => "Not a rail object.",
        RailError.Cycle => "Minecart would close a route cycle.",
        _ => err.ToString(),
    };

    private static List<ItemCount> ItemCountsOf(Inventory inv) =>
        inv.Stacks.GroupBy(x => x.Item).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ItemCount { Item = g.Key, N = g.Sum(x => x.N) }).ToList();

    private List<RailSnapshot> RailSnapshots(HashSet<ChunkCoord> interest) =>
        Rails.AllRails(World)
            .Where(e => interest.Contains(ChunkCoord.FromTile(e.X, e.Y)))
            .OrderBy(e => e.Id.Value)
            .Select(e => new RailSnapshot { Id = e.Id.Value, X = e.X, Y = e.Y })
            .ToList();

    private List<RailStopSnapshot> RailStopSnapshots(HashSet<ChunkCoord> interest) =>
        Rails.AllStops(World)
            .Where(e => interest.Contains(ChunkCoord.FromTile(e.X, e.Y)))
            .OrderBy(e => e.Id.Value)
            .Select(e => new RailStopSnapshot { Id = e.Id.Value, X = e.X, Y = e.Y, Items = ItemCountsOf(Rails.GetStop(e).Items) })
            .ToList();

    private List<MinecartSnapshot> MinecartSnapshots(HashSet<ChunkCoord> interest) =>
        Rails.AllCarts(World)
            .Where(e => interest.Contains(ChunkCoord.FromTile(e.X, e.Y)))
            .OrderBy(e => e.Id.Value)
            .Select(e =>
            {
                var cs = Rails.GetCart(e);
                return new MinecartSnapshot
                {
                    Id = e.Id.Value,
                    X = e.X,
                    Y = e.Y,
                    LoadStopId = cs.LoadStop.Value,
                    UnloadStopId = cs.UnloadStop.Value,
                    DestinationId = cs.Destination.Value,
                    RiderId = cs.Rider.Value,
                    Cargo = ItemCountsOf(cs.Cargo),
                };
            })
            .ToList();
}
