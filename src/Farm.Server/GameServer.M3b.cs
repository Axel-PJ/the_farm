using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Fishing;
using Farm.Sim.Livestock;
using Farm.Sim.Mounts;
using Farm.Sim.Museum;

namespace Farm.Server;

public sealed partial class GameServer
{
    private readonly Dictionary<PeerId, FishingSession> _fishingSessions = [];
    private readonly Dictionary<PeerId, byte[]> _lastM3bBytes = [];

    private void ClearM3bSession(PeerId peer)
    {
        _fishingSessions.Remove(peer);
        _lastM3bBytes.Remove(peer);
    }

    private void SendFishingState(Session s, FishingSession? fs)
    {
        var msg = fs is null
            ? new FishingStateMsg { Active = false }
            : new FishingStateMsg
            {
                Active = true,
                CastTick = fs.CastTick,
                BiteTick = fs.BiteTick,
                GaugeSeed = fs.GaugeSeed,
                Difficulty = fs.Difficulty,
                CaptureWindowBonus = fs.CaptureWindowBonus,
                WaterX = fs.WaterX,
                WaterY = fs.WaterY,
            };
        _transport.Send(s.Peer, msg.Serialize(), reliable: true);
    }

    private void SendM3b(Session s)
    {
        if (s.Player is null) return;
        var msg = new M3bSync
        {
            SealSardines = World.Seal.SardinesGiven,
            SealClaimed = World.Seal.ClaimedMilestones.ToList(),
            MuseumDonated = World.Museum.DonatedIds.ToList(),
            MuseumClaimed = World.Museum.ClaimedRewards.ToList(),
            UnlockedLivestock = World.UnlockedLivestock.ToList(),
            UnlockedMounts = MountRules.GetUnlockedMounts(s.Player).ToList(),
        };
        var bytes = msg.Serialize();
        if (_lastM3bBytes.TryGetValue(s.Peer, out var prev) && prev.AsSpan().SequenceEqual(bytes))
            return;
        _lastM3bBytes[s.Peer] = bytes;
        _transport.Send(s.Peer, bytes, reliable: true);
    }

    private void BroadcastM3b()
    {
        foreach (var o in _sessions.Values.Where(o => o.Authed))
            SendM3b(o);
    }

    private bool ApplyM3bIntent(World world, Session s, CommandMsg msg)
    {
        var p = s.Player!;
        void Fail(string why, CommandStatus st = CommandStatus.Rejected) => Ack(s, msg.ClientSeq, st, why);

        switch (msg.Command)
        {
            case CastLineIntent t:
            {
                if (s.RidingCartId.IsValid) { Fail("Cannot fish while riding a minecart."); return true; }
                if (!string.IsNullOrEmpty(MountRules.GetMounted(p))) { Fail("Dismount before fishing."); return true; }
                var r = FishingSystem.Cast(world, _db, p, s.Inventory, p.X, p.Y, t.WaterX, t.WaterY, t.RodId ?? "", t.BaitId);
                if (!r.Ok || r.Session is null) { Fail(r.Error); return true; }
                _fishingSessions[s.Peer] = r.Session;
                PersistInventory(s);
                SendInventory(s);
                SendFishingState(s, r.Session);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case ReelFishIntent t:
            {
                if (!_fishingSessions.TryGetValue(s.Peer, out var fs)) { Fail("No active fishing line."); return true; }
                var inputs = (t.Inputs ?? []).ToArray();
                var r = FishingSystem.Resolve(world, _db, p, s.Inventory, fs, p.X, p.Y, inputs);
                if (!r.Ok) { Fail(r.Error); return true; }
                _fishingSessions.Remove(s.Peer);
                PersistInventory(s);
                SendInventory(s);
                SendFishingState(s, null);
                Ack(s, msg.ClientSeq, CommandStatus.Ok, r.Caught ? r.FishId : "escaped");
                return true;
            }
            case CancelFishingIntent:
            {
                _fishingSessions.Remove(s.Peer);
                SendFishingState(s, null);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case FeedSealIntent t:
            {
                var r = SpinningSeal.Feed(world, _db, s.Inventory, t.Count);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                BroadcastM3b();
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case DonateMuseumIntent t:
            {
                var r = MuseumSystem.Donate(world, _db, s.Inventory, t.ItemId ?? "", requireBuilt: true);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                BroadcastM3b();
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case CatchInsectIntent t:
            {
                var r = InsectSystem.Catch(world, _db, s.Inventory, p.X, p.Y, t.SpawnId);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                Ack(s, msg.ClientSeq, CommandStatus.Ok, r.InsectId);
                return true;
            }
            case TameLivestockIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.AnimalId), out var animal)) { Fail("Unknown animal.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.TameWild(world, _db, p, s.Inventory, p.X, p.Y, animal);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case ReleaseCagedLivestockIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.PenId), out var pen)) { Fail("Unknown pen.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.ReleaseCaged(world, _db, p, s.Inventory, t.CagedItem ?? "", pen);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                BroadcastM3b();
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case CompleteLeashIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.AnimalId), out var animal) || !world.TryGetEntity(new EntityId(t.PenId), out var pen))
                { Fail("Unknown animal or pen.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.CompleteLeashRepatriation(world, _db, p, animal, pen);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                BroadcastM3b();
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case BuyLivestockIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.PenId), out var pen)) { Fail("Unknown pen.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.BuyLivestock(world, _db, t.Species ?? "", pen);
                if (!r.Ok) { Fail(r.Error); return true; }
                foreach (var o in _sessions.Values.Where(o => o.Authed)) SendInventory(o);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case PetLivestockIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.AnimalId), out var animal)) { Fail("Unknown animal.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.Pet(world, _db, p, animal);
                if (!r.Ok) { Fail(r.Error); return true; }
                SendInventory(s);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case FeedLivestockIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.AnimalId), out var animal)) { Fail("Unknown animal.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.FeedByHand(world, _db, p, s.Inventory, animal);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case CollectLivestockIntent t:
            {
                if (!world.TryGetEntity(new EntityId(t.AnimalId), out var animal)) { Fail("Unknown animal.", CommandStatus.Invalid); return true; }
                var r = LivestockSystem.CollectByHand(world, _db, p, s.Inventory, animal);
                if (!r.Ok) { Fail(r.Error); return true; }
                PersistInventory(s);
                SendInventory(s);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case BuyMountIntent t:
            {
                var (ok, err) = MountRules.TryBuyMount(world, _db, p, t.MountId ?? "");
                if (!ok) { Fail(err); return true; }
                foreach (var o in _sessions.Values.Where(o => o.Authed)) SendInventory(o);
                SendM3b(s);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case MountIntent t:
            {
                if (s.RidingCartId.IsValid) { Fail("Cannot mount while riding a minecart."); return true; }
                if (_fishingSessions.ContainsKey(s.Peer)) { Fail("Cannot mount while fishing."); return true; }
                var (ok, err) = MountRules.TryMount(_db, p, s.Inventory, t.MountId ?? "");
                if (!ok) { Fail(err); return true; }
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            case DismountIntent:
            {
                MountRules.Dismount(p);
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return true;
            }
            default:
                return false;
        }
    }
}
