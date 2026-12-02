using enet;
using Farm.Protocol;
using static enet.ENet;

namespace Farm.Server;

/// <summary>
/// ENet server transport on xENet (pure-managed port of upstream ENet 1.3.x; no native binaries, no Godot).
/// Wire-compatible with Godot's built-in ENet (verified in Spike 0; nxrighthere's ENet-CSharp fork is NOT).
/// </summary>
public sealed unsafe class EnetServerTransport : IServerTransport
{
    /// <summary>Channel 0 = reliable ordered, channel 1 = unreliable (snapshots), per ADR-002.</summary>
    public const byte ReliableChannel = 0, UnreliableChannel = 1;

    private ENetHost* _host;
    // PeerIds are monotonic and never reused: ENet recycles peer *slots*, so a slot index must never be an identity.
    private readonly Dictionary<PeerId, nint> _peers = new();
    private readonly Dictionary<uint, PeerId> _slotToId = new();
    private ulong _nextPeerId = 1;
    private static int s_initCount;

    public event Action<PeerId>? PeerConnected;
    public event Action<PeerId>? PeerDisconnected;
    public event Action<PeerId, byte[], bool>? PacketReceived;

    public EnetServerTransport(ushort port, int maxPeers = 4, string? bindAddress = null)
    {
        if (Interlocked.Increment(ref s_initCount) == 1) enet_initialize();
        ENetAddress address = default;
        if (bindAddress is null) enet_address_set_ip_ipv6(&address, "::", port, 0);
        else enet_address_set_ip_ipv4(&address, bindAddress, port);
        var option = bindAddress is null ? ENetHostOption.ENET_HOSTOPT_IPV6_DUALMODE : ENetHostOption.ENET_HOSTOPT_IPV4;
        _host = enet_host_create(&address, (nuint)maxPeers, 2, 0, 0, option);
        if (_host == null) throw new InvalidOperationException($"Could not bind ENet host on port {port}");
    }

    public void Poll(int timeoutMs = 0)
    {
        ENetEvent evt;
        int result = enet_host_service(_host, &evt, (uint)timeoutMs);
        while (result > 0)
        {
            var slot = (uint)evt.peer->incomingPeerID;
            switch (evt.type)
            {
                case ENetEventType.ENET_EVENT_TYPE_CONNECT:
                {
                    var id = new PeerId(_nextPeerId++);
                    _peers[id] = (nint)evt.peer;
                    _slotToId[slot] = id;
                    PeerConnected?.Invoke(id);
                    break;
                }
                case ENetEventType.ENET_EVENT_TYPE_DISCONNECT:
                    // Already removed (and PeerDisconnected raised) if we initiated the drop.
                    if (_slotToId.Remove(slot, out var gone) && _peers.Remove(gone)) PeerDisconnected?.Invoke(gone);
                    break;
                case ENetEventType.ENET_EVENT_TYPE_RECEIVE:
                {
                    var data = new ReadOnlySpan<byte>(evt.packet->data, (int)evt.packet->dataLength).ToArray();
                    bool reliable = evt.channelID == ReliableChannel;
                    enet_packet_destroy(evt.packet);
                    if (_slotToId.TryGetValue(slot, out var rid)) PacketReceived?.Invoke(rid, data, reliable);
                    break;
                }
            }
            result = enet_host_check_events(_host, &evt);
        }
    }

    public void Send(PeerId peer, byte[] payload, bool reliable)
    {
        if (!_peers.TryGetValue(peer, out var p)) return;
        fixed (byte* ptr = payload)
        {
            var packet = enet_packet_create(ptr, (nuint)payload.Length,
                reliable ? (uint)ENetPacketFlag.ENET_PACKET_FLAG_RELIABLE : (uint)ENetPacketFlag.ENET_PACKET_FLAG_UNSEQUENCED);
            enet_peer_send((ENetPeer*)p, reliable ? ReliableChannel : UnreliableChannel, packet);
        }
    }

    public void Disconnect(PeerId peer)
    {
        if (!_peers.TryGetValue(peer, out var p)) return;
        var slot = (uint)((ENetPeer*)p)->incomingPeerID;
        enet_host_flush(_host); // let a just-queued Reject reach the peer before the hard drop
        enet_peer_disconnect_now((ENetPeer*)p, 0);
        _peers.Remove(peer);
        _slotToId.Remove(slot);
        PeerDisconnected?.Invoke(peer);
    }

    public void Dispose()
    {
        if (_host == null) return;
        enet_host_flush(_host);
        enet_host_destroy(_host);
        _host = null;
        if (Interlocked.Decrement(ref s_initCount) == 0) enet_deinitialize();
    }
}
