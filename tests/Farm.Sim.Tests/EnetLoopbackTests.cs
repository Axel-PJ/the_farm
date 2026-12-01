using enet;
using Farm.Protocol;
using Farm.Server;
using static enet.ENet;

namespace Farm.Sim.Tests;

/// <summary>Spike 0: xENet client &lt;-&gt; Farm.Server transport with MessagePack payloads over loopback.</summary>
public unsafe class EnetLoopbackTests
{
    [Fact]
    public void Hello_EchoesOverEnetLoopback()
    {
        const ushort port = 27791;
        using var server = new EnetServerTransport(port, bindAddress: "127.0.0.1");
        server.PacketReceived += (p, data, reliable) => server.Send(p, data, reliable);

        enet_initialize();
        ENetAddress addr = default;
        enet_address_set_ip_ipv4(&addr, "127.0.0.1", port);
        ENetHost* client = enet_host_create(null, 1, 2, 0, 0, ENetHostOption.ENET_HOSTOPT_IPV4);
        Assert.True(client != null);
        ENetPeer* peer = enet_host_connect(client, &addr, 2, 0);

        Hello? echoed = null;
        bool sent = false;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (echoed is null && DateTime.UtcNow < deadline)
        {
            server.Poll(0);
            ENetEvent evt;
            if (enet_host_service(client, &evt, 5) <= 0) continue;
            if (evt.type == ENetEventType.ENET_EVENT_TYPE_CONNECT && !sent)
            {
                var bytes = new Hello { DisplayName = "spike" }.Serialize();
                fixed (byte* b = bytes)
                    enet_peer_send(peer, 0, enet_packet_create(b, (nuint)bytes.Length, (uint)ENetPacketFlag.ENET_PACKET_FLAG_RELIABLE));
                sent = true;
            }
            else if (evt.type == ENetEventType.ENET_EVENT_TYPE_RECEIVE)
            {
                echoed = Hello.Deserialize(new ReadOnlySpan<byte>(evt.packet->data, (int)evt.packet->dataLength).ToArray());
                enet_packet_destroy(evt.packet);
            }
        }
        enet_host_destroy(client);
        Assert.NotNull(echoed);
        Assert.Equal("spike", echoed!.DisplayName);
    }
}
