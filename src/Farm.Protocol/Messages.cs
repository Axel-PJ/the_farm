using MessagePack;

namespace Farm.Protocol;

public static class ProtocolInfo
{
    public const int Version = 1;
}

/// <summary>MessagePack options for all wire traffic. Peers are untrusted: enables depth/collision hardening.</summary>
public static class Wire
{
    public static readonly MessagePackSerializerOptions Options =
        MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
}

/// <summary>First message a client sends (ADR-002 handshake). Spike 0 uses it to prove MessagePack round-trips over ENet.</summary>
[MessagePackObject]
public sealed class Hello
{
    [Key(0)] public int ProtocolVersion { get; set; } = ProtocolInfo.Version;
    [Key(1)] public string ContentHash { get; set; } = "";
    [Key(2)] public string DisplayName { get; set; } = "";

    public byte[] Serialize() => MessagePackSerializer.Serialize(this, Wire.Options);
    public static Hello Deserialize(ReadOnlyMemory<byte> data) => MessagePackSerializer.Deserialize<Hello>(data, Wire.Options);

    /// <summary>Safe parse for untrusted network bytes: returns false instead of throwing on malformed input.</summary>
    public static bool TryDeserialize(ReadOnlyMemory<byte> data, out Hello? hello)
    {
        try { hello = Deserialize(data); return hello is not null; }
        catch (Exception) { hello = null; return false; }
    }
}
