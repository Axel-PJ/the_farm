namespace Farm.Protocol;

/// <summary>
/// Server-side identity of one connection. Ids come from a monotonic counter and are never reused within a process,
/// so a stale id (held after a disconnect) can never address a different peer that reused an ENet slot.
/// </summary>
public readonly record struct PeerId(ulong Value)
{
    public override string ToString() => Value.ToString();
}

/// <summary>Server-side transport abstraction (ADR-002). ENet for network, in-memory for solo.</summary>
public interface IServerTransport : IDisposable
{
    event Action<PeerId>? PeerConnected;
    event Action<PeerId>? PeerDisconnected;
    event Action<PeerId, byte[], bool>? PacketReceived; // peer, payload, reliable

    /// <summary>Pump network events; call once per tick.</summary>
    void Poll(int timeoutMs = 0);
    void Send(PeerId peer, byte[] payload, bool reliable);

    /// <summary>Drop a peer (e.g. after a malformed packet). Raises <see cref="PeerDisconnected"/> exactly once per peer.</summary>
    void Disconnect(PeerId peer);
}

/// <summary>Client-side transport: one connection to a server. Same reliable-ordered / unreliable split as the server side.</summary>
public interface IClientTransport : IDisposable
{
    event Action? Connected;
    event Action? Disconnected;
    event Action<byte[], bool>? PacketReceived; // payload, reliable

    bool IsConnected { get; }
    void Poll(int timeoutMs = 0);
    void Send(byte[] payload, bool reliable);
    void Disconnect();
}
