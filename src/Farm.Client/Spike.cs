using Farm.Protocol;
using Godot;

namespace Farm.Client;

/// <summary>
/// Spike 0 entry point. Proves Godot's built-in ENet (via <see cref="ENetConnection"/>, no MultiplayerAPI)
/// interoperates with the plain .NET dedicated server (handshake is rejected on purpose: wrong content hash). Run with: godot --headless -- --spike-connect 127.0.0.1:7777
/// Future: wrapped behind the client-side ITransport adapter (ADR-002).
/// </summary>
public partial class Spike : Node
{
    private ENetConnection? _conn;
    private ENetPacketPeer? _peer;
    private bool _sent;
    private double _elapsed;
    private bool _spike;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--spike-connect");
        if (i < 0 || i + 1 >= args.Length) return;
        _spike = true;
        var parts = args[i + 1].Split(':');
        _conn = new ENetConnection();
        _conn.CreateHost(1, 2);
        _peer = _conn.ConnectToHost(parts[0], int.Parse(parts[1]), 2);
    }

    public override void _Process(double delta)
    {
        if (!_spike || _conn is null || _peer is null) return;
        _elapsed += delta;
        if (_elapsed > 10) { GD.PrintErr("SPIKE FAIL: timeout"); GetTree().Quit(1); return; }

        var result = _conn.Service();
        var evt = (ENetConnection.EventType)(long)result[0];
        if (evt == ENetConnection.EventType.Connect && !_sent)
        {
            _peer.Send(0, new Hello { DisplayName = "godot-client", ContentHash = "spike", ClientSecret = "spike-secret-0123456789" }.Serialize(), (int)ENetPacketPeer.FlagReliable);
            _sent = true;
        }
        else if (evt == ENetConnection.EventType.Receive)
        {
            // The server cannot accept a spike client (wrong content hash), so a decodable Reject proves
            // MessagePack envelope interop in both directions.
            if (!NetMessage.TryDecode(_peer.GetPacket(), out var msg) || msg is not Reject reject)
            {
                GD.PrintErr("SPIKE FAIL: expected Reject reply");
                GetTree().Quit(1);
                return;
            }
            GD.Print($"SPIKE OK: server replied {reject.Reason}: {reject.Message}");
            _peer.PeerDisconnect();
            _conn.Flush();
            GetTree().Quit(0);
        }
    }
}
