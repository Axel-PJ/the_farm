using MessagePack;

namespace Farm.Protocol;

public static class ProtocolInfo
{
    public const int Version = 1;
}

/// <summary>First message a client sends (ADR-002 handshake). Spike 0 uses it to prove MessagePack round-trips over ENet.</summary>
[MessagePackObject]
public sealed class Hello
{
    [Key(0)] public int ProtocolVersion { get; set; } = ProtocolInfo.Version;
    [Key(1)] public string ContentHash { get; set; } = "";
    [Key(2)] public string DisplayName { get; set; } = "";

    public byte[] Serialize() => MessagePackSerializer.Serialize(this);
    public static Hello Deserialize(ReadOnlyMemory<byte> data) => MessagePackSerializer.Deserialize<Hello>(data);
}
