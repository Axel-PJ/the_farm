using Farm.Protocol;
using Godot;

namespace Farm.Client;

/// <summary>
/// <see cref="IClientTransport"/> over Godot's own <see cref="ENetConnection"/> (no MultiplayerAPI, ADR-002).
/// Channel 0 = reliable ordered, channel 1 = unreliable, matching the .NET server transport.
/// </summary>
public sealed class GodotEnetClientTransport : IClientTransport
{
    private const int ReliableChannel = 0, UnreliableChannel = 1;
    private readonly ENetConnection _conn = new();
    private readonly ENetPacketPeer _peer;

    public event Action? Connected;
    public event Action? Disconnected;
    public event Action<byte[], bool>? PacketReceived;

    public bool IsConnected { get; private set; }

    public GodotEnetClientTransport(string host, int port)
    {
        _conn.CreateHost(1, 2);
        _peer = _conn.ConnectToHost(host, port, 2);
    }

    public void Poll(int timeoutMs = 0)
    {
        // Drain every pending event this frame.
        for (var guard = 0; guard < 1024; guard++)
        {
            var result = _conn.Service(timeoutMs);
            var evt = (ENetConnection.EventType)(long)result[0];
            if (evt == ENetConnection.EventType.None || evt == ENetConnection.EventType.Error) return;
            switch (evt)
            {
                case ENetConnection.EventType.Connect:
                    IsConnected = true; Connected?.Invoke(); break;
                case ENetConnection.EventType.Disconnect:
                    if (IsConnected) { IsConnected = false; Disconnected?.Invoke(); }
                    return;
                case ENetConnection.EventType.Receive:
                    var peer = (ENetPacketPeer)result[1].AsGodotObject();
                    var channel = (int)result[3];
                    PacketReceived?.Invoke(peer.GetPacket(), channel == ReliableChannel);
                    break;
            }
        }
    }

    public void Send(byte[] payload, bool reliable)
    {
        if (!IsConnected) return;
        _peer.Send(reliable ? ReliableChannel : UnreliableChannel, payload,
            reliable ? (int)ENetPacketPeer.FlagReliable : (int)ENetPacketPeer.FlagUnsequenced);
    }

    public void Disconnect()
    {
        if (!IsConnected) return;
        _peer.PeerDisconnect();
        _conn.Flush();
        IsConnected = false;
        Disconnected?.Invoke();
    }

    public void Dispose()
    {
        Disconnect();
        _conn.Destroy();
    }
}
