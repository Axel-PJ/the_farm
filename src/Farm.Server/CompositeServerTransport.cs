using Farm.Protocol;

namespace Farm.Server;

/// <summary>
/// Fans several <see cref="IServerTransport"/>s into one, for host-from-save: the local player rides the in-memory transport
/// while LAN/direct-IP friends arrive over ENet, all into the same <see cref="GameServer"/>. Inner peer ids collide across
/// transports (each counts from 1), so every inner peer gets a fresh composite <see cref="PeerId"/> (monotonic, never reused).
/// </summary>
public sealed class CompositeServerTransport : IServerTransport
{
    private readonly IServerTransport[] _inner;
    private readonly Dictionary<PeerId, (int Index, PeerId Inner)> _outer = [];
    private readonly Dictionary<(int Index, PeerId Inner), PeerId> _byInner = [];
    private ulong _next = 1;

    public CompositeServerTransport(params IServerTransport[] inner)
    {
        _inner = inner;
        for (var i = 0; i < inner.Length; i++)
        {
            var index = i;
            inner[i].PeerConnected += p => { var id = new PeerId(_next++); _outer[id] = (index, p); _byInner[(index, p)] = id; PeerConnected?.Invoke(id); };
            inner[i].PeerDisconnected += p =>
            {
                if (!_byInner.Remove((index, p), out var id)) return;
                _outer.Remove(id);
                PeerDisconnected?.Invoke(id);
            };
            inner[i].PacketReceived += (p, data, reliable) => { if (_byInner.TryGetValue((index, p), out var id)) PacketReceived?.Invoke(id, data, reliable); };
        }
    }

    public event Action<PeerId>? PeerConnected;
    public event Action<PeerId>? PeerDisconnected;
    public event Action<PeerId, byte[], bool>? PacketReceived;

    public void Poll(int timeoutMs = 0)
    {
        foreach (var t in _inner) t.Poll(timeoutMs);
    }

    public void Send(PeerId peer, byte[] payload, bool reliable)
    {
        if (_outer.TryGetValue(peer, out var o)) _inner[o.Index].Send(o.Inner, payload, reliable);
    }

    public void Disconnect(PeerId peer)
    {
        if (_outer.TryGetValue(peer, out var o)) _inner[o.Index].Disconnect(o.Inner);
    }

    public void Dispose()
    {
        foreach (var t in _inner) t.Dispose();
    }
}
