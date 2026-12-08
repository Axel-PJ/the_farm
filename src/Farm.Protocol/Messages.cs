using MessagePack;

namespace Farm.Protocol;

public static class ProtocolInfo
{
    /// <summary>Bumped on any incompatible wire change. v14: M3b (fishing, seal, museum, insects, livestock, mounts).</summary>
    public const int Version = 14;

    /// <summary>Channel semantics (ADR-002): reliable ordered for handshake/commands/deltas, unreliable for entity snapshots.</summary>
    public const bool ReliableDefault = true;
}

/// <summary>MessagePack options for all wire traffic. Peers are untrusted: enables depth/collision hardening.</summary>
public static class Wire
{
    public static readonly MessagePackSerializerOptions Options =
        MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
}

/// <summary>Envelope for every packet. Peers are untrusted: always decode with <see cref="TryDecode"/>.</summary>
[Union(0, typeof(Hello))]
[Union(1, typeof(Welcome))]
[Union(2, typeof(Reject))]
[Union(3, typeof(CommandMsg))]
[Union(4, typeof(CommandAck))]
[Union(5, typeof(ChunkFull))]
[Union(6, typeof(ChunkDelta))]
[Union(7, typeof(ChunkUnload))]
[Union(8, typeof(ResyncRequest))]
[Union(9, typeof(EntitySnapshot))]
[Union(10, typeof(InventorySync))]
[Union(11, typeof(MoveInput))]
[Union(12, typeof(StructureSync))]
[Union(13, typeof(TimeStatus))]
[Union(14, typeof(MorningLedgerMsg))]
[Union(15, typeof(EconomySync))]
[Union(16, typeof(FishingStateMsg))]
[Union(17, typeof(M3bSync))]
[MessagePackObject]
public abstract class NetMessage
{
    public byte[] Serialize() => MessagePackSerializer.Serialize(this, Wire.Options);

    /// <summary>Safe parse for untrusted network bytes: returns false instead of throwing on malformed input.</summary>
    public static bool TryDecode(ReadOnlyMemory<byte> data, out NetMessage? message)
    {
        try { message = MessagePackSerializer.Deserialize<NetMessage>(data, Wire.Options); return message is not null; }
        catch (Exception) { message = null; return false; }
    }
}

// ---------------------------------------------------------------- handshake

/// <summary>First message a client sends (ADR-002 handshake).</summary>
[MessagePackObject]
public sealed class Hello : NetMessage
{
    [Key(0)] public int ProtocolVersion { get; set; } = ProtocolInfo.Version;
    [Key(1)] public string ContentHash { get; set; } = "";
    [Key(2)] public string DisplayName { get; set; } = "";
    /// <summary>Per-install random secret. The server only ever stores its hash.</summary>
    [Key(3)] public string ClientSecret { get; set; } = "";
    [Key(4)] public string? Password { get; set; }

    public static Hello Deserialize(ReadOnlyMemory<byte> data) =>
        TryDeserialize(data, out var h) ? h! : throw new FormatException("Not a Hello message.");

    public static bool TryDeserialize(ReadOnlyMemory<byte> data, out Hello? hello)
    {
        hello = TryDecode(data, out var m) ? m as Hello : null;
        return hello is not null;
    }
}

[MessagePackObject]
public sealed class Welcome : NetMessage
{
    [Key(0)] public int Slot { get; set; }
    [Key(1)] public ulong PlayerEntityId { get; set; }
    [Key(2)] public int TickRateHz { get; set; }
    [Key(3)] public long ServerTick { get; set; }
    /// <summary>Sub-tile units.</summary>
    [Key(4)] public int X { get; set; }
    [Key(5)] public int Y { get; set; }
}

public enum RejectReason { ProtocolMismatch, ContentMismatch, BadPassword, ServerFull, DuplicateIdentity, Malformed, Timeout }

[MessagePackObject]
public sealed class Reject : NetMessage
{
    [Key(0)] public RejectReason Reason { get; set; }
    [Key(1)] public string Message { get; set; } = "";
}

// ---------------------------------------------------------------- client intents (C→S)

/// <summary>An intent. The server validates everything; clients never state outcomes.</summary>
[Union(0, typeof(TillIntent))]
[Union(1, typeof(PlantIntent))]
[Union(2, typeof(WaterIntent))]
[Union(3, typeof(HarvestIntent))]
[Union(4, typeof(StationLoadIntent))]
[Union(5, typeof(StationStartIntent))]
[Union(6, typeof(StationCollectIntent))]
[Union(7, typeof(StationRefuelIntent))]
[Union(8, typeof(FetchWaterIntent))]
[Union(9, typeof(StockpileTransferIntent))]
[Union(10, typeof(PlaceStationIntent))]
[Union(11, typeof(PlaceStockpileIntent))]
[Union(12, typeof(HireWorkerIntent))]
[Union(13, typeof(SleepIntent))]
[Union(14, typeof(BuyItemIntent))]
[Union(15, typeof(BuyTechIntent))]
[Union(16, typeof(FulfillContractIntent))]
[Union(17, typeof(SetWorkerPriorityIntent))]
[Union(18, typeof(AddBillIntent))]
[Union(19, typeof(BillControlIntent))]
[Union(20, typeof(SetStockpilePriorityIntent))]
[Union(21, typeof(ApplyCompostIntent))]
[Union(22, typeof(UpgradeToolIntent))]
[Union(23, typeof(AreaTillIntent))]
[Union(24, typeof(AreaPlantIntent))]
[Union(25, typeof(AreaWaterIntent))]
[Union(26, typeof(GatherNodeIntent))]
[Union(27, typeof(PlantSaplingIntent))]
[Union(40, typeof(PlaceSiteIntent))]
[Union(41, typeof(StartSiteIntent))]
[Union(42, typeof(SiteDeliverIntent))]
[Union(43, typeof(SiteBuildIntent))]
[Union(44, typeof(CancelSiteIntent))]
[Union(45, typeof(RespawnIntent))]
[Union(50, typeof(DeliverFavorIntent))]
[Union(60, typeof(EvolveIntent))]
[Union(61, typeof(FitPartIntent))]
[Union(70, typeof(PlaceLightIntent))]
[Union(71, typeof(TendLightIntent))]
[Union(72, typeof(CreateRouteIntent))]
[Union(73, typeof(DeleteRouteIntent))]
[Union(74, typeof(PinRouteIntent))]
[Union(75, typeof(SendErrandIntent))]
[Union(76, typeof(PlaceFarmObjectIntent))]
[Union(77, typeof(RemoveFarmObjectIntent))]
[Union(78, typeof(OpenShortcutIntent))]
[Union(79, typeof(UseBombIntent))]
[Union(80, typeof(PlaceMinecartIntent))]
[Union(81, typeof(RemoveRailObjectIntent))]
[Union(82, typeof(BoardCartIntent))]
[Union(83, typeof(DismountCartIntent))]
[Union(84, typeof(CallCartIntent))]
[Union(90, typeof(CastLineIntent))]
[Union(91, typeof(ReelFishIntent))]
[Union(92, typeof(CancelFishingIntent))]
[Union(93, typeof(FeedSealIntent))]
[Union(94, typeof(DonateMuseumIntent))]
[Union(95, typeof(CatchInsectIntent))]
[Union(96, typeof(TameLivestockIntent))]
[Union(97, typeof(ReleaseCagedLivestockIntent))]
[Union(98, typeof(CompleteLeashIntent))]
[Union(99, typeof(BuyLivestockIntent))]
[Union(100, typeof(PetLivestockIntent))]
[Union(101, typeof(FeedLivestockIntent))]
[Union(102, typeof(CollectLivestockIntent))]
[Union(103, typeof(BuyMountIntent))]
[Union(104, typeof(MountIntent))]
[Union(105, typeof(DismountIntent))]
[MessagePackObject]
public abstract class Intent { }

[MessagePackObject] public sealed class TillIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
[MessagePackObject] public sealed class PlantIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } [Key(2)] public string CropId { get; set; } = ""; }
[MessagePackObject] public sealed class WaterIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
/// <summary>Spends 1 compost from the player's inventory to fertilize a tilled tile (atomic: nothing is lost on refusal).</summary>
/// <summary>Place a blueprint (construction site) of a <c>buildings.json</c> entry at the top-left tile.</summary>
[MessagePackObject] public sealed class PlaceSiteIntent : Intent { [Key(0)] public string Def { get; set; } = ""; [Key(1)] public int X { get; set; } [Key(2)] public int Y { get; set; } }
/// <summary>Pay a landmark's charter fee (treasury) and open its site.</summary>
[MessagePackObject] public sealed class StartSiteIntent : Intent { [Key(0)] public ulong SiteId { get; set; } }
/// <summary>Hand-deliver every needed material the player carries into the site.</summary>
[MessagePackObject] public sealed class SiteDeliverIntent : Intent { [Key(0)] public ulong SiteId { get; set; } }
/// <summary>One hands-on build swing (same work-unit path as workers).</summary>
[MessagePackObject] public sealed class SiteBuildIntent : Intent { [Key(0)] public ulong SiteId { get; set; } }
/// <summary>Cancel a site with a 100% refund of delivered materials (and charter fee).</summary>
[MessagePackObject] public sealed class CancelSiteIntent : Intent { [Key(0)] public ulong SiteId { get; set; } }
/// <summary>Return to the Farmhouse bed (the respawn point).</summary>
[MessagePackObject] public sealed class RespawnIntent : Intent { }
[MessagePackObject] public sealed class ApplyCompostIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
/// <summary>Smithy: buys the next tier of a personal tool (<c>hoe</c>, <c>watering_can</c>, <c>axe</c>, <c>pickaxe</c>); bars + gold, atomic.</summary>
[MessagePackObject] public sealed class UpgradeToolIntent : Intent { [Key(0)] public string Tool { get; set; } = ""; }
/// <summary>Area tools: the final tile list (parallel <see cref="Xs"/>/<see cref="Ys"/>) after any hold-to-charge. All tiles succeed or none do.</summary>
[MessagePackObject] public sealed class AreaTillIntent : Intent { [Key(0)] public List<int> Xs { get; set; } = []; [Key(1)] public List<int> Ys { get; set; } = []; }
[MessagePackObject] public sealed class AreaPlantIntent : Intent { [Key(0)] public List<int> Xs { get; set; } = []; [Key(1)] public List<int> Ys { get; set; } = []; [Key(2)] public string CropId { get; set; } = ""; }
[MessagePackObject] public sealed class AreaWaterIntent : Intent { [Key(0)] public List<int> Xs { get; set; } = []; [Key(1)] public List<int> Ys { get; set; } = []; }
/// <summary>One axe/pickaxe use on a resource node (chop / mine).</summary>
[MessagePackObject] public sealed class GatherNodeIntent : Intent { [Key(0)] public ulong NodeId { get; set; } }
/// <summary>Plants a sapling (spends 1 <c>sapling</c>) so a tree grows back at the tile.</summary>
[MessagePackObject] public sealed class PlantSaplingIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
[MessagePackObject] public sealed class HarvestIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }

/// <summary>Moves items from the player's inventory into a workstation's input buffer.</summary>
[MessagePackObject] public sealed class StationLoadIntent : Intent { [Key(0)] public ulong StationId { get; set; } [Key(1)] public string Item { get; set; } = ""; [Key(2)] public int N { get; set; } }
/// <summary>Starts a hands-on run; the server then advances it each tick while the player stays in range.</summary>
[MessagePackObject] public sealed class StationStartIntent : Intent { [Key(0)] public ulong StationId { get; set; } [Key(1)] public string Recipe { get; set; } = ""; }
[MessagePackObject] public sealed class StationCollectIntent : Intent { [Key(0)] public ulong StationId { get; set; } }
[MessagePackObject] public sealed class StationRefuelIntent : Intent { [Key(0)] public ulong StationId { get; set; } }
[MessagePackObject] public sealed class FetchWaterIntent : Intent { [Key(0)] public ulong StationId { get; set; } }
/// <summary>Deposit (<see cref="Deposit"/> = true) or withdraw items between the player's inventory and a stockpile zone.</summary>
[MessagePackObject] public sealed class StockpileTransferIntent : Intent { [Key(0)] public ulong StockpileId { get; set; } [Key(1)] public string Item { get; set; } = ""; [Key(2)] public int N { get; set; } [Key(3)] public bool Deposit { get; set; } }
/// <summary>Places a workstation with its top-left tile at (X, Y).</summary>
[MessagePackObject] public sealed class PlaceStationIntent : Intent { [Key(0)] public string Def { get; set; } = ""; [Key(1)] public int X { get; set; } [Key(2)] public int Y { get; set; } }
[MessagePackObject] public sealed class PlaceStockpileIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } [Key(2)] public int W { get; set; } [Key(3)] public int H { get; set; } }
/// <summary>Buys a worker species from the merchant (treasury cost) and spawns it next to the player.</summary>
[MessagePackObject] public sealed class HireWorkerIntent : Intent { [Key(0)] public string Species { get; set; } = ""; }
/// <summary>Get into / out of bed (ADR-002 "sleep on/off"). Sleeping is only possible at night; quorum is decided by the server.</summary>
[MessagePackObject] public sealed class SleepIntent : Intent { [Key(0)] public bool Sleeping { get; set; } }

/// <summary>Buys <see cref="N"/> of an item from the merchant into the player's inventory (treasury cost).</summary>
[MessagePackObject] public sealed class BuyItemIntent : Intent { [Key(0)] public string Item { get; set; } = ""; [Key(1)] public int N { get; set; } }
/// <summary>Buys a tech unlock (e.g. <c>town_ledger</c>) from the merchant.</summary>
[MessagePackObject] public sealed class BuyTechIntent : Intent { [Key(0)] public string Tech { get; set; } = ""; }
/// <summary>Delivers a contract's wanted items from the player's inventory (and, when set, shared stockpiles) for its gold reward.</summary>
[MessagePackObject] public sealed class FulfillContractIntent : Intent { [Key(0)] public string ContractId { get; set; } = ""; [Key(1)] public bool UseStockpiles { get; set; } = true; }
/// <summary>
/// Hands every still-needed item of an open NPC favor to the giver (partial deliveries add up), from the player's inventory
/// first and then, when set, unclaimed stockpile stock. The player must stand by the giver's landmark.
/// </summary>
[MessagePackObject] public sealed class DeliverFavorIntent : Intent { [Key(0)] public string FavorId { get; set; } = ""; [Key(1)] public bool UseStockpiles { get; set; } }
/// <summary>Town Ledger: sets a worker's priority (0 off .. 4 highest) for one work type. Works from day 1; the Ledger only unhides the UI.</summary>
[MessagePackObject] public sealed class SetWorkerPriorityIntent : Intent { [Key(0)] public ulong WorkerId { get; set; } [Key(1)] public string WorkType { get; set; } = ""; [Key(2)] public int Priority { get; set; } }
/// <summary>Town Ledger: adds a standing bill (<c>do_n</c> / <c>until_stock</c> / <c>forever</c>) to a station.</summary>
[MessagePackObject] public sealed class AddBillIntent : Intent { [Key(0)] public ulong StationId { get; set; } [Key(1)] public string Recipe { get; set; } = ""; [Key(2)] public string Mode { get; set; } = ""; [Key(3)] public int Target { get; set; } }
/// <summary>Town Ledger: pauses/resumes (<see cref="Remove"/> false, <see cref="Paused"/>) or removes a bill.</summary>
[MessagePackObject] public sealed class BillControlIntent : Intent { [Key(0)] public ulong StationId { get; set; } [Key(1)] public ulong BillId { get; set; } [Key(2)] public bool Paused { get; set; } [Key(3)] public bool Remove { get; set; } }
/// <summary>Town Ledger: sets a stockpile's haul priority (0..4).</summary>
[MessagePackObject] public sealed class SetStockpilePriorityIntent : Intent { [Key(0)] public ulong StockpileId { get; set; } [Key(1)] public int Priority { get; set; } }

/// <summary>Grove Shrine: evolves an eligible worker, spending the stage's treat item.</summary>
[MessagePackObject] public sealed class EvolveIntent : Intent { [Key(0)] public ulong WorkerId { get; set; } }
/// <summary>Grove Shrine: fits (or swaps) a Golem part from the player's inventory into slot 0 or 1.</summary>
[MessagePackObject] public sealed class FitPartIntent : Intent { [Key(0)] public ulong WorkerId { get; set; } [Key(1)] public string Part { get; set; } = ""; [Key(2)] public int Slot { get; set; } }
/// <summary>Places a cave light source (free, on a walkable cave tile).</summary>
[MessagePackObject] public sealed class PlaceLightIntent : Intent { [Key(0)] public string Def { get; set; } = ""; [Key(1)] public int X { get; set; } [Key(2)] public int Y { get; set; } }
/// <summary>Tends (relights) a cave light source by hand (free, any phase).</summary>
[MessagePackObject] public sealed class TendLightIntent : Intent { [Key(0)] public ulong LightId { get; set; } }

/// <summary>Town Ledger: creates a transport route from source to target with optional item filter and maintain threshold.</summary>
[MessagePackObject] public sealed class CreateRouteIntent : Intent { [Key(0)] public ulong SourceId { get; set; } [Key(1)] public ulong TargetId { get; set; } [Key(2)] public string Item { get; set; } = ""; [Key(3)] public int Maintain { get; set; } }
/// <summary>Town Ledger: deletes a transport route and unpins workers assigned to it.</summary>
[MessagePackObject] public sealed class DeleteRouteIntent : Intent { [Key(0)] public ulong RouteId { get; set; } }
/// <summary>Town Ledger: pins a haul-capable worker to a route (RouteId 0 = unpin).</summary>
[MessagePackObject] public sealed class PinRouteIntent : Intent { [Key(0)] public ulong WorkerId { get; set; } [Key(1)] public ulong RouteId { get; set; } }
/// <summary>Grove Shrine or Town Ledger: sends an eligible idle worker on an overnight errand.</summary>
[MessagePackObject] public sealed class SendErrandIntent : Intent { [Key(0)] public ulong WorkerId { get; set; } }
/// <summary>Places a farm object (sprinkler, decor, or beehive) at (X, Y).</summary>
[MessagePackObject] public sealed class PlaceFarmObjectIntent : Intent { [Key(0)] public string Def { get; set; } = ""; [Key(1)] public int X { get; set; } [Key(2)] public int Y { get; set; } }
/// <summary>Removes a placed farm object (sprinkler, decor, or empty beehive) and refunds its materials.</summary>
[MessagePackObject] public sealed class RemoveFarmObjectIntent : Intent { [Key(0)] public ulong Id { get; set; } }
/// <summary>Opens a natural Island 1 shortcut once its exploration mastery plan is unlocked.</summary>
[MessagePackObject] public sealed class OpenShortcutIntent : Intent { [Key(0)] public string Id { get; set; } = ""; }
/// <summary>Detonates a mining bomb in a 3x3 cave area centered on (X, Y).</summary>
[MessagePackObject] public sealed class UseBombIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
/// <summary>Places a minecart linking a load rail stop and an unload rail stop.</summary>
[MessagePackObject] public sealed class PlaceMinecartIntent : Intent { [Key(0)] public ulong LoadStopId { get; set; } [Key(1)] public ulong UnloadStopId { get; set; } }
/// <summary>Removes a rail, rail stop, or minecart and refunds its materials and contents.</summary>
[MessagePackObject] public sealed class RemoveRailObjectIntent : Intent { [Key(0)] public ulong Id { get; set; } }
/// <summary>Boards a parked minecart as a passenger.</summary>
[MessagePackObject] public sealed class BoardCartIntent : Intent { [Key(0)] public ulong CartId { get; set; } }
/// <summary>Dismounts from the currently ridden minecart.</summary>
[MessagePackObject] public sealed class DismountCartIntent : Intent { }
/// <summary>Calls an empty parked minecart to the given rail stop.</summary>
[MessagePackObject] public sealed class CallCartIntent : Intent { [Key(0)] public ulong CartId { get; set; } [Key(1)] public ulong StopId { get; set; } }

// M3b intents (ADR-009)
[MessagePackObject] public sealed class CastLineIntent : Intent { [Key(0)] public int WaterX { get; set; } [Key(1)] public int WaterY { get; set; } [Key(2)] public string RodId { get; set; } = ""; [Key(3)] public string? BaitId { get; set; } }
[MessagePackObject] public sealed class ReelFishIntent : Intent { [Key(0)] public List<bool> Inputs { get; set; } = []; }
[MessagePackObject] public sealed class CancelFishingIntent : Intent { }
[MessagePackObject] public sealed class FeedSealIntent : Intent { [Key(0)] public int Count { get; set; } = 1; }
[MessagePackObject] public sealed class DonateMuseumIntent : Intent { [Key(0)] public string ItemId { get; set; } = ""; }
[MessagePackObject] public sealed class CatchInsectIntent : Intent { [Key(0)] public ulong SpawnId { get; set; } }
[MessagePackObject] public sealed class TameLivestockIntent : Intent { [Key(0)] public ulong AnimalId { get; set; } }
[MessagePackObject] public sealed class ReleaseCagedLivestockIntent : Intent { [Key(0)] public string CagedItem { get; set; } = ""; [Key(1)] public ulong PenId { get; set; } }
[MessagePackObject] public sealed class CompleteLeashIntent : Intent { [Key(0)] public ulong AnimalId { get; set; } [Key(1)] public ulong PenId { get; set; } }
[MessagePackObject] public sealed class BuyLivestockIntent : Intent { [Key(0)] public string Species { get; set; } = ""; [Key(1)] public ulong PenId { get; set; } }
[MessagePackObject] public sealed class PetLivestockIntent : Intent { [Key(0)] public ulong AnimalId { get; set; } }
[MessagePackObject] public sealed class FeedLivestockIntent : Intent { [Key(0)] public ulong AnimalId { get; set; } }
[MessagePackObject] public sealed class CollectLivestockIntent : Intent { [Key(0)] public ulong AnimalId { get; set; } }
[MessagePackObject] public sealed class BuyMountIntent : Intent { [Key(0)] public string MountId { get; set; } = ""; }
[MessagePackObject] public sealed class MountIntent : Intent { [Key(0)] public string MountId { get; set; } = ""; }
[MessagePackObject] public sealed class DismountIntent : Intent { }

/// <summary>
/// Per-tick movement input (not an acked command). <see cref="DirX"/>/<see cref="DirY"/> are in -1..1; the server
/// normalises, integrates at its own max speed and echoes the last processed <see cref="Seq"/> in the player's snapshot.
/// Positions on the wire are fixed-point sub-tile units (<see cref="Farm.Sim.WorldConstants.SubTile"/> per tile).
/// </summary>
[MessagePackObject]
public sealed class MoveInput : NetMessage
{
    [Key(0)] public uint Seq { get; set; }
    [Key(1)] public int DirX { get; set; }
    [Key(2)] public int DirY { get; set; }
}

[MessagePackObject]
public sealed class CommandMsg : NetMessage
{
    [Key(0)] public uint ClientSeq { get; set; }
    [Key(1)] public Intent Command { get; set; } = null!;
}

public enum CommandStatus { Ok, Rejected, RateLimited, Invalid }

[MessagePackObject]
public sealed class CommandAck : NetMessage
{
    [Key(0)] public uint ClientSeq { get; set; }
    [Key(1)] public CommandStatus Status { get; set; }
    [Key(2)] public string Error { get; set; } = "";
    /// <summary>Server tick the command was applied on (0 if it never reached the sim).</summary>
    [Key(3)] public long Tick { get; set; }
}

[MessagePackObject]
public sealed class ResyncRequest : NetMessage
{
    /// <summary>True = resend every chunk in interest.</summary>
    [Key(0)] public bool All { get; set; }
    [Key(1)] public int ChunkX { get; set; }
    [Key(2)] public int ChunkY { get; set; }
}

// ---------------------------------------------------------------- replication (S→C)

[MessagePackObject]
public sealed class CropEntry
{
    [Key(0)] public ushort Index { get; set; }
    [Key(1)] public string CropId { get; set; } = "";
    [Key(2)] public byte Stage { get; set; }
    [Key(3)] public bool Dry { get; set; }
    [Key(4)] public bool Ripe { get; set; }
}

[MessagePackObject]
public sealed class TileChange
{
    [Key(0)] public ushort Index { get; set; }
    [Key(1)] public ushort Kind { get; set; }
    [Key(2)] public byte Flags { get; set; }
}

[MessagePackObject]
public sealed class CropChange
{
    [Key(0)] public ushort Index { get; set; }
    /// <summary>Null removes the crop.</summary>
    [Key(1)] public CropEntry? Crop { get; set; }
}

/// <summary>Whole chunk (on interest enter or resync). Resets the per-chunk version stream.</summary>
[MessagePackObject]
public sealed class ChunkFull : NetMessage
{
    [Key(0)] public int ChunkX { get; set; }
    [Key(1)] public int ChunkY { get; set; }
    [Key(2)] public uint Version { get; set; }
    [Key(3)] public long Tick { get; set; }
    /// <summary>256 tiles, 3 bytes each (u16 LE kind, u8 flags), row-major.</summary>
    [Key(4)] public byte[] Tiles { get; set; } = [];
    [Key(5)] public List<CropEntry> Crops { get; set; } = [];
}

/// <summary>Reliable delta; <see cref="Version"/> must equal the client's last version + 1, else the client resyncs.</summary>
[MessagePackObject]
public sealed class ChunkDelta : NetMessage
{
    [Key(0)] public int ChunkX { get; set; }
    [Key(1)] public int ChunkY { get; set; }
    [Key(2)] public uint Version { get; set; }
    [Key(3)] public long Tick { get; set; }
    [Key(4)] public List<TileChange> Tiles { get; set; } = [];
    [Key(5)] public List<CropChange> Crops { get; set; } = [];
}

[MessagePackObject]
public sealed class ChunkUnload : NetMessage
{
    [Key(0)] public int ChunkX { get; set; }
    [Key(1)] public int ChunkY { get; set; }
}

[MessagePackObject]
public sealed class PlayerSnapshot
{
    [Key(0)] public int Slot { get; set; }
    [Key(1)] public string Name { get; set; } = "";
    /// <summary>Sub-tile units.</summary>
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
    /// <summary>Last <see cref="MoveInput.Seq"/> the server applied for this player (for client reconcile).</summary>
    [Key(4)] public uint LastMoveSeq { get; set; }
    /// <summary>Minecart entity id the player is currently riding (0 = on foot; suspends client movement prediction).</summary>
    [Key(5)] public ulong RidingCartId { get; set; }
    /// <summary>Active mount id ("" = on foot; M3b, ADR-009).</summary>
    [Key(6)] public string MountedId { get; set; } = "";
}

[MessagePackObject]
public sealed class WorkerSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Species { get; set; } = "";
    [Key(2)] public string Name { get; set; } = "";
    /// <summary>Tile coordinates (workers move tile to tile; clients interpolate between tile centres).</summary>
    [Key(3)] public int X { get; set; }
    [Key(4)] public int Y { get; set; }
    /// <summary>One of <c>Farm.Sim.Logistics.Activities</c> (idle, working, napping, ...).</summary>
    [Key(5)] public string Activity { get; set; } = "";
    [Key(6)] public string CarryItem { get; set; } = "";
    [Key(7)] public int CarryN { get; set; }
    /// <summary>Per work type priority 0..4 (<see cref="ItemCount.Item"/> = work type, <see cref="ItemCount.N"/> = priority).</summary>
    [Key(8)] public List<ItemCount> Priorities { get; set; } = [];
    /// <summary>Current evolution stage id (drives the sprite and name tag).</summary>
    [Key(9)] public string Stage { get; set; } = "";
    /// <summary>Stage id the creature may evolve into at the Grove Shrine; non-empty = show the eligibility sparkle.</summary>
    [Key(10)] public string EligibleStage { get; set; } = "";
    /// <summary>Branch the creature is growing toward (tints the sparkle: Oak leaf vs. Bonsai blossom); "" when the next stage does not branch.</summary>
    [Key(11)] public string LeadingBranch { get; set; } = "";
    /// <summary>Constructs: the part item in each slot ("" = empty). Empty list for organics.</summary>
    [Key(12)] public List<string> Parts { get; set; } = [];
    /// <summary>Keepsake item the creature holds ("" = none). Shown on the sprite and in the field guide (M2.5).</summary>
    [Key(13)] public string KeepsakeItem { get; set; } = "";
    /// <summary>Transport route id the creature is pinned to (0 = none).</summary>
    [Key(14)] public ulong PinnedRoute { get; set; }
    /// <summary>True when the creature is currently eligible to be sent on an overnight errand.</summary>
    [Key(15)] public bool CanErrand { get; set; }
}

/// <summary>
/// Unreliable, superseding snapshot of players and workers in interest (10 Hz) plus the world clock.
/// Clients drop any with an older <see cref="Tick"/>.
/// </summary>
[MessagePackObject]
public sealed class EntitySnapshot : NetMessage
{
    [Key(0)] public long Tick { get; set; }
    [Key(1)] public List<PlayerSnapshot> Players { get; set; } = [];
    [Key(2)] public List<WorkerSnapshot> Workers { get; set; } = [];
    /// <summary>World clock (drives day/night lighting): calendar day and tick within the day (24,000 per day).</summary>
    [Key(3)] public int Day { get; set; }
    [Key(4)] public int TickOfDay { get; set; }
    /// <summary>Livestock entities in interest (M3b, ADR-009).</summary>
    [Key(5)] public List<LivestockSnapshot> Livestock { get; set; } = [];
    /// <summary>Transient insect spawns in interest (M3b, ADR-009; never persisted).</summary>
    [Key(6)] public List<InsectSnapshot> Insects { get; set; } = [];
}

[MessagePackObject]
public sealed class LivestockSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Species { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
    [Key(4)] public bool Wild { get; set; }
    [Key(5)] public bool Rare { get; set; }
    [Key(6)] public ulong PenId { get; set; }
    [Key(7)] public bool Fed { get; set; }
    [Key(8)] public int StoredProduce { get; set; }
    [Key(9)] public ulong LeashedToPlayerId { get; set; }
}

[MessagePackObject]
public sealed class InsectSnapshot
{
    [Key(0)] public ulong SpawnId { get; set; }
    [Key(1)] public string InsectId { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
}

/// <summary>Server-authoritative fishing state sent to the fishing player so the client can play the deterministic gauge locally.</summary>
[MessagePackObject]
public sealed class FishingStateMsg : NetMessage
{
    [Key(0)] public bool Active { get; set; }
    [Key(1)] public long CastTick { get; set; }
    [Key(2)] public long BiteTick { get; set; }
    [Key(3)] public ulong GaugeSeed { get; set; }
    [Key(4)] public int Difficulty { get; set; }
    [Key(5)] public int CaptureWindowBonus { get; set; }
    [Key(6)] public int WaterX { get; set; }
    [Key(7)] public int WaterY { get; set; }
    [Key(8)] public bool Biting { get; set; }
}

/// <summary>Shared M3b progression state (Spinning Seal, Museum, unlocked livestock species) plus the player's owned mounts.</summary>
[MessagePackObject]
public sealed class M3bSync : NetMessage
{
    [Key(0)] public int SealSardines { get; set; }
    [Key(1)] public List<int> SealClaimed { get; set; } = [];
    [Key(2)] public List<string> MuseumDonated { get; set; } = [];
    [Key(3)] public List<string> MuseumClaimed { get; set; } = [];
    [Key(4)] public List<string> UnlockedLivestock { get; set; } = [];
    [Key(5)] public List<string> UnlockedMounts { get; set; } = [];
    [Key(6)] public ulong WorldSeed { get; set; }
}

[MessagePackObject]
public sealed class ItemCount
{
    [Key(0)] public string Item { get; set; } = "";
    [Key(1)] public int N { get; set; }
}

[MessagePackObject]
public sealed class BillSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Recipe { get; set; } = "";
    [Key(2)] public string Mode { get; set; } = "";
    [Key(3)] public int Target { get; set; }
    [Key(4)] public int Done { get; set; }
    [Key(5)] public bool Paused { get; set; }
    [Key(6)] public int Block { get; set; }
}

[MessagePackObject]
public sealed class StationSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Def { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
    [Key(4)] public List<ItemCount> Input { get; set; } = [];
    [Key(5)] public List<ItemCount> Output { get; set; } = [];
    /// <summary>Active recipe id, empty when idle.</summary>
    [Key(6)] public string Run { get; set; } = "";
    /// <summary>Run progress 0..1 (quantised to 1/100 on the wire so idle stations don't churn).</summary>
    [Key(7)] public int RunPercent { get; set; }
    [Key(8)] public int Fuel { get; set; }
    [Key(9)] public List<ulong> Workers { get; set; } = [];
    [Key(10)] public List<BillSnapshot> Bills { get; set; } = [];
}

[MessagePackObject]
public sealed class StockpileSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public int X { get; set; }
    [Key(2)] public int Y { get; set; }
    [Key(3)] public int W { get; set; }
    [Key(4)] public int H { get; set; }
    [Key(5)] public int Priority { get; set; }
    [Key(6)] public List<ItemCount> Items { get; set; } = [];
}

/// <summary>
/// Reliable full state of every workstation and stockpile in the player's interest. Sent only when it changed since
/// the last one this client received (structures are sparse and slow-moving, so a full resend is cheap and loss-proof).
/// </summary>
[MessagePackObject]
public sealed class StructureSync : NetMessage
{
    [Key(0)] public long Tick { get; set; }
    [Key(1)] public List<StationSnapshot> Stations { get; set; } = [];
    [Key(2)] public List<StockpileSnapshot> Stockpiles { get; set; } = [];
    /// <summary>Resource nodes (trees, rocks, ore) in interest.</summary>
    [Key(3)] public List<ResourceNodeSnapshot> Nodes { get; set; } = [];
    // M2 Step 3 (high key numbers keep parallel schema work from colliding).
    [Key(10)] public List<SiteSnapshot> Sites { get; set; } = [];
    [Key(11)] public List<BedSnapshot> Beds { get; set; } = [];
    /// <summary>Completed buildings in interest (roof-off rendering). High key: parallel M2 schema work.</summary>
    [Key(20)] public List<BuildingSnapshot> Buildings { get; set; } = [];
    /// <summary>Cave light sources in interest (3 discrete phases; never continuous brightness).</summary>
    [Key(30)] public List<LightSnapshot> Lights { get; set; } = [];
    /// <summary>Town-wide transport routes, sorted by id.</summary>
    [Key(31)] public List<RouteSnapshot> Routes { get; set; } = [];
    /// <summary>Placed farm objects (sprinklers and decor; beehives and tappers replicate via <see cref="Stations"/>) in interest.</summary>
    [Key(32)] public List<FarmObjectSnapshot> FarmObjects { get; set; } = [];
    /// <summary>Island 1 natural shortcuts and their open state.</summary>
    [Key(33)] public List<ShortcutSnapshot> Shortcuts { get; set; } = [];
    /// <summary>Mine rails in interest.</summary>
    [Key(34)] public List<RailSnapshot> Rails { get; set; } = [];
    /// <summary>Mine rail stops in interest (with stored contents).</summary>
    [Key(35)] public List<RailStopSnapshot> RailStops { get; set; } = [];
    /// <summary>Minecarts in interest (position, cargo, destination, rider).</summary>
    [Key(36)] public List<MinecartSnapshot> Minecarts { get; set; } = [];
}

[MessagePackObject]
public sealed class RailSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public int X { get; set; }
    [Key(2)] public int Y { get; set; }
}

[MessagePackObject]
public sealed class RailStopSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public int X { get; set; }
    [Key(2)] public int Y { get; set; }
    [Key(3)] public List<ItemCount> Items { get; set; } = [];
}

[MessagePackObject]
public sealed class MinecartSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public int X { get; set; }
    [Key(2)] public int Y { get; set; }
    [Key(3)] public ulong LoadStopId { get; set; }
    [Key(4)] public ulong UnloadStopId { get; set; }
    [Key(5)] public ulong DestinationId { get; set; }
    [Key(6)] public ulong RiderId { get; set; }
    [Key(7)] public List<ItemCount> Cargo { get; set; } = [];
}

[MessagePackObject]
public sealed class ShortcutSnapshot
{
    [Key(0)] public string Id { get; set; } = "";
    [Key(1)] public int X { get; set; }
    [Key(2)] public int Y { get; set; }
    [Key(3)] public bool Open { get; set; }
}

[MessagePackObject]
public sealed class FarmObjectSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Def { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
}

[MessagePackObject]
public sealed class LightSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Def { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
    /// <summary>Discrete <c>(int)LightPhase</c>: 0 Lit, 1 Dim, 2 Out.</summary>
    [Key(4)] public int Phase { get; set; }
}

[MessagePackObject]
public sealed class RouteSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public ulong SourceId { get; set; }
    [Key(2)] public ulong TargetId { get; set; }
    [Key(3)] public string Item { get; set; } = "";
    [Key(4)] public int Maintain { get; set; }
}

[MessagePackObject]
public sealed class ResourceNodeSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Def { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
    [Key(4)] public int Hp { get; set; }
    /// <summary>False while the node is depleted or a sapling is still growing.</summary>
    [Key(5)] public bool Ready { get; set; } = true;
}

[MessagePackObject]
public sealed class SiteSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Def { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
    [Key(4)] public int W { get; set; }
    [Key(5)] public int H { get; set; }
    /// <summary>False for an unpaid landmark ruin.</summary>
    [Key(6)] public bool Started { get; set; }
    /// <summary>Materials still missing (item, amount).</summary>
    [Key(7)] public List<ItemCount> Missing { get; set; } = [];
    [Key(8)] public int ProgressPercent { get; set; }
    [Key(9)] public long CharterFee { get; set; }
}

/// <summary>A finished building; its footprint and interior come from the <c>buildings.json</c> def.</summary>
[MessagePackObject]
public sealed class BuildingSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public string Def { get; set; } = "";
    [Key(2)] public int X { get; set; }
    [Key(3)] public int Y { get; set; }
}

[MessagePackObject]
public sealed class BedSnapshot
{
    [Key(0)] public ulong Id { get; set; }
    [Key(1)] public int X { get; set; }
    [Key(2)] public int Y { get; set; }
}

[MessagePackObject]
public sealed class InventorySync : NetMessage
{
    [Key(0)] public List<string> Items { get; set; } = [];
    [Key(1)] public List<int> Counts { get; set; } = [];
    /// <summary>Shared town treasury (coins).</summary>
    [Key(2)] public long Treasury { get; set; }
    /// <summary>The receiving player's tool tiers (parallel lists: tool id, current tier id).</summary>
    [Key(3)] public List<string> ToolIds { get; set; } = [];
    [Key(4)] public List<string> ToolTiers { get; set; } = [];
    /// <summary>The receiving player's raw mastery XP (parallel lists: mastery id, xp). Levels/bonuses are derived client-side from masteries.json.</summary>
    [Key(5)] public List<string> MasteryIds { get; set; } = [];
    [Key(6)] public List<int> MasteryXp { get; set; } = [];
    /// <summary>Non-normal quality stacks in the receiving player's inventory (parallel lists: item id, quality tag, count).</summary>
    [Key(7)] public List<string> QualityItemIds { get; set; } = [];
    [Key(8)] public List<string> QualityTags { get; set; } = [];
    [Key(9)] public List<int> QualityCounts { get; set; } = [];
}

// ---------------------------------------------------------------- time (S→C)

/// <summary>Sent whenever the sleep/skip state changes. Clients fade the screen while <see cref="Skipping"/>.</summary>
[MessagePackObject]
public sealed class TimeStatus : NetMessage
{
    /// <summary>True while the server is fast-forwarding to morning.</summary>
    [Key(0)] public bool Skipping { get; set; }
    [Key(1)] public int Sleeping { get; set; }
    [Key(2)] public int Online { get; set; }
    [Key(3)] public int Day { get; set; }
    /// <summary>Tick within the day (0..23,999).</summary>
    [Key(4)] public int TickOfDay { get; set; }    /// <summary>Calendar season 0..3 (spring, summer, autumn, winter; <c>Farm.Sim.Season</c>).</summary>
    [Key(5)] public int Season { get; set; }
    /// <summary>1-based calendar year.</summary>
    [Key(6)] public int Year { get; set; } = 1;
}

/// <summary>The Morning Town Ledger recap, sent to the first player to join after an offline period.</summary>
[MessagePackObject]
public sealed class MorningLedgerMsg : NetMessage
{
    [Key(0)] public long FromTick { get; set; }
    [Key(1)] public long ToTick { get; set; }
    [Key(2)] public List<string> ProducedItems { get; set; } = [];
    [Key(3)] public List<int> ProducedCounts { get; set; } = [];
    [Key(4)] public List<string> FuelItems { get; set; } = [];
    [Key(5)] public List<double> FuelAmounts { get; set; } = [];
    [Key(6)] public List<string> Lures { get; set; } = [];
    [Key(7)] public List<string> BlockedBills { get; set; } = [];
    [Key(8)] public List<string> BlockedReasons { get; set; } = [];
    /// <summary>Pre-rendered text (same as <c>MorningLedger.Render()</c>) for UIs that just show a panel.</summary>
    [Key(9)] public string Text { get; set; } = "";
}

[MessagePackObject]
public sealed class ContractSnapshot
{
    [Key(0)] public string Id { get; set; } = "";
    /// <summary>0 = active, 1 = completed, 2 = expired (<c>Farm.Sim.Economy.ContractStatus</c>).</summary>
    [Key(1)] public int Status { get; set; }
}

/// <summary>An arrived NPC's favor chain; wants, rewards and backstory come from content.</summary>
[MessagePackObject]
public sealed class FavorSnapshot
{
    [Key(0)] public string Npc { get; set; } = "";
    /// <summary>The favor open for delivery; empty when the chain is finished.</summary>
    [Key(1)] public string OpenId { get; set; } = "";
    /// <summary>Units already handed over to the open favor.</summary>
    [Key(2)] public List<ItemCount> Delivered { get; set; } = [];
    /// <summary>Ids of this NPC's completed favors (backstory and price modifiers derive from these).</summary>
    [Key(3)] public List<string> Completed { get; set; } = [];
}

/// <summary>Reliable town-wide economy state (treasury, tech unlocks, contract board, favors). Sent on join and whenever it changes.</summary>
[MessagePackObject]
public sealed class EconomySync : NetMessage
{
    [Key(0)] public long Treasury { get; set; }
    [Key(1)] public List<string> Tech { get; set; } = [];
    [Key(2)] public List<ContractSnapshot> Contracts { get; set; } = [];
    /// <summary>One entry per NPC that has arrived, town-wide.</summary>
    [Key(3)] public List<FavorSnapshot> Favors { get; set; } = [];
}
