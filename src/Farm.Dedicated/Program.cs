using Farm.Protocol;
using Farm.Server;

// Dedicated server host (ADR-001/002): plain .NET console, no Godot.
// Spike 0: accepts a Hello over ENet, deserializes it with MessagePack, echoes it back.
ushort port = 7777;
string? bind = null;
bool smoke = args.Contains("--smoke");
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--port") port = ushort.Parse(args[i + 1]);
    if (args[i] == "--bind") bind = args[i + 1];
}

using var transport = new EnetServerTransport(port, bindAddress: bind);
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

transport.PeerConnected += p => Console.WriteLine($"peer {p.Value} connected");
transport.PeerDisconnected += p => Console.WriteLine($"peer {p.Value} disconnected");
transport.PacketReceived += (p, data, reliable) =>
{
    var hello = Hello.Deserialize(data);
    Console.WriteLine($"hello from {p.Value}: proto={hello.ProtocolVersion} name={hello.DisplayName} reliable={reliable}");
    transport.Send(p, hello.Serialize(), reliable: true);
};

Console.WriteLine($"Farm.Dedicated listening on UDP {port} (protocol v{ProtocolInfo.Version})");
if (smoke) { Console.WriteLine("smoke: ok"); return 0; }

while (!cts.IsCancellationRequested)
    transport.Poll(timeoutMs: 50);
return 0;
