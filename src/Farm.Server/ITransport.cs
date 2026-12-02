namespace Farm.Server;

public readonly record struct PeerId(uint Value);

/// <summary>Server-side transport abstraction (ADR-002). ENet for network, in-memory for solo.</summary>
public interface IServerTransport : IDisposable
{
    event Action<PeerId>? PeerConnected;
    event Action<PeerId>? PeerDisconnected;
    event Action<PeerId, byte[], bool>? PacketReceived; // peer, payload, reliable

    /// <summary>Pump network events; call once per tick.</summary>
    void Poll(int timeoutMs = 0);
    void Send(PeerId peer, byte[] payload, bool reliable);

    /// <summary>Drop a misbehaving peer (e.g. after a malformed packet).</summary>
    void Disconnect(PeerId peer);
}
