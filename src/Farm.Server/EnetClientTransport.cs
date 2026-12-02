using enet;
using Farm.Protocol;
using static enet.ENet;

namespace Farm.Server;

/// <summary>xENet client transport for headless bots, tests and tools (the Godot client uses Godot's own ENetConnection with the same channels).</summary>
public sealed unsafe class EnetClientTransport : IClientTransport
{
    private ENetHost* _host;
    private ENetPeer* _peer;
    private static int s_initCount;

    public event Action? Connected;
    public event Action? Disconnected;
    public event Action<byte[], bool>? PacketReceived;

    public bool IsConnected { get; private set; }

    public EnetClientTransport(string ipv4Address, ushort port)
    {
        if (Interlocked.Increment(ref s_initCount) == 1) enet_initialize();
        ENetAddress addr = default;
        enet_address_set_ip_ipv4(&addr, ipv4Address, port);
        _host = enet_host_create(null, 1, 2, 0, 0, ENetHostOption.ENET_HOSTOPT_IPV4);
        if (_host == null) throw new InvalidOperationException("Could not create ENet client host.");
        _peer = enet_host_connect(_host, &addr, 2, 0);
    }

    public void Poll(int timeoutMs = 0)
    {
        if (_host == null) return;
        ENetEvent evt;
        var result = enet_host_service(_host, &evt, (uint)timeoutMs);
        while (result > 0)
        {
            switch (evt.type)
            {
                case ENetEventType.ENET_EVENT_TYPE_CONNECT: IsConnected = true; Connected?.Invoke(); break;
                case ENetEventType.ENET_EVENT_TYPE_DISCONNECT:
                    if (IsConnected) { IsConnected = false; Disconnected?.Invoke(); }
                    break;
                case ENetEventType.ENET_EVENT_TYPE_RECEIVE:
                    var data = new ReadOnlySpan<byte>(evt.packet->data, (int)evt.packet->dataLength).ToArray();
                    var reliable = evt.channelID == EnetServerTransport.ReliableChannel;
                    enet_packet_destroy(evt.packet);
                    PacketReceived?.Invoke(data, reliable);
                    break;
            }
            result = enet_host_check_events(_host, &evt);
        }
    }

    public void Send(byte[] payload, bool reliable)
    {
        if (!IsConnected) return;
        fixed (byte* ptr = payload)
        {
            var packet = enet_packet_create(ptr, (nuint)payload.Length,
                reliable ? (uint)ENetPacketFlag.ENET_PACKET_FLAG_RELIABLE : (uint)ENetPacketFlag.ENET_PACKET_FLAG_UNSEQUENCED);
            enet_peer_send(_peer, reliable ? EnetServerTransport.ReliableChannel : EnetServerTransport.UnreliableChannel, packet);
        }
    }

    public void Disconnect()
    {
        if (_host == null || !IsConnected) return;
        enet_host_flush(_host);
        enet_peer_disconnect_now(_peer, 0);
        IsConnected = false;
        Disconnected?.Invoke();
    }

    public void Dispose()
    {
        if (_host == null) return;
        Disconnect();
        enet_host_destroy(_host);
        _host = null;
        if (Interlocked.Decrement(ref s_initCount) == 0) enet_deinitialize();
    }
}
