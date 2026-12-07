using Farm.Protocol;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;

namespace Farm.Server;

/// <summary>Economy intents (merchant, contracts) and treasury/tech/contract replication. Validation lives in <c>Farm.Sim.Economy</c>.</summary>
public sealed partial class GameServer
{
    private byte[]? _economyCache;

    private string Describe(EconomyError e) => e switch
    {
        EconomyError.NotForSale => "Not for sale.",
        EconomyError.BadQuantity => "Bad quantity.",
        EconomyError.InsufficientFunds => "Not enough coins.",
        EconomyError.InventoryFull => "Inventory full.",
        EconomyError.AlreadyOwned => "Already unlocked.",
        EconomyError.UnknownContract => "Unknown contract.",
        EconomyError.ContractDone => "Contract already fulfilled.",
        EconomyError.ContractExpired => "Contract expired.",
        EconomyError.MissingItems => "Missing required items.",
        EconomyError.MerchantAway => $"The merchant is away. Next visit: day {MerchantSchedule.NextVisitDay(World.Clock, World.Tech, _db.Merchant)}.",
        EconomyError.ContractUnavailable => "Contract not available this season.",
        _ => e.ToString(),
    };

    private void AckEconomy(Session s, CommandMsg msg, EconomyResult r)
    {
        if (!r.Ok)
        {
            Ack(s, msg.ClientSeq, r.Error is EconomyError.BadQuantity or EconomyError.UnknownContract ? CommandStatus.Invalid : CommandStatus.Rejected, Describe(r.Error));
            return;
        }
        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void BuyItem(Session s, CommandMsg msg, BuyItemIntent t) =>
        AckEconomy(s, msg, Merchant.BuyItem(World, _db, s.Inventory, t.Item ?? "", t.N));

    private void BuyTech(Session s, CommandMsg msg, BuyTechIntent t) => AckEconomy(s, msg, Merchant.BuyTech(World, _db, t.Tech ?? ""));

    private void FulfillContract(Session s, CommandMsg msg, FulfillContractIntent t) =>
        AckEconomy(s, msg, Contracts.Fulfill(World, _db, t.ContractId ?? "", s.Inventory, t.UseStockpiles));

    private byte[] EconomyBytes()
    {
        if (_economyCache is { } b) return b;
        var m = new EconomySync { Treasury = World.Treasury, Tech = World.Tech.ToList() };
        foreach (var c in _db.Contracts.Values.Where(c => c.Giver is null && ContractPools.IsAvailable(World, _db, c)).OrderBy(c => c.Id, StringComparer.Ordinal))
            m.Contracts.Add(new ContractSnapshot { Id = c.Id, Status = (int)Contracts.StatusOf(World, c) });
        m.Favors = FavorSnapshots();
        return _economyCache = m.Serialize();
    }

    private void SendEconomy(Session s, bool force = false)
    {
        var bytes = EconomyBytes();
        if (!force && s.LastEconomy is not null && bytes.AsSpan().SequenceEqual(s.LastEconomy)) return;
        s.LastEconomy = bytes;
        _transport.Send(s.Peer, bytes, reliable: true);
    }
}
