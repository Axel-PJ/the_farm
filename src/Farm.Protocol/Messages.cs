using MessagePack;

namespace Farm.Protocol;

public static class ProtocolInfo
{
    /// <summary>Bumped on any incompatible wire change. v2: Step 5 message set (union envelope, replication).</summary>
    public const int Version = 2;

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
[MessagePackObject]
public abstract class Intent { }

[MessagePackObject] public sealed class TillIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
[MessagePackObject] public sealed class PlantIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } [Key(2)] public string CropId { get; set; } = ""; }
[MessagePackObject] public sealed class WaterIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }
[MessagePackObject] public sealed class HarvestIntent : Intent { [Key(0)] public int X { get; set; } [Key(1)] public int Y { get; set; } }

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
}

/// <summary>Unreliable, superseding snapshot of players in interest (10 Hz). Clients drop any with an older <see cref="Tick"/>.</summary>
[MessagePackObject]
public sealed class EntitySnapshot : NetMessage
{
    [Key(0)] public long Tick { get; set; }
    [Key(1)] public List<PlayerSnapshot> Players { get; set; } = [];
}

[MessagePackObject]
public sealed class InventorySync : NetMessage
{
    [Key(0)] public List<string> Items { get; set; } = [];
    [Key(1)] public List<int> Counts { get; set; } = [];
}
