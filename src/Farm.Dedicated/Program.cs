using System.Diagnostics;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Save;

// Dedicated server host (ADR-001/002): plain .NET console, no Godot. Hosts Farm.Server over xENet.
// Usage: Farm.Dedicated [--port N] [--bind IPV4] [--content DIR] [--save DIR] [--password PW] [--smoke]
ushort port = 7777;
string? bind = null, contentDir = null, savePath = null, password = null;
bool smoke = args.Contains("--smoke");
for (int i = 0; i < args.Length - 1; i++)
{
    switch (args[i])
    {
        case "--port": port = ushort.Parse(args[i + 1]); break;
        case "--bind": bind = args[i + 1]; break;
        case "--content": contentDir = args[i + 1]; break;
        case "--save": savePath = args[i + 1]; break;
        case "--password": password = args[i + 1]; break;
    }
}

if (smoke) { Console.WriteLine($"Farm.Dedicated (protocol v{ProtocolInfo.Version})\nsmoke: ok"); return 0; }

// Content: explicit dir, else ./content next to the binary or any parent (dev checkout).
contentDir ??= FindContentDir();
var db = ContentLoader.LoadDirectory(contentDir);
Console.WriteLine($"content: {contentDir} (hash {db.Hash[..12]})");

World world;
SaveStore? store = savePath is null ? null : new SaveStore(savePath);
if (store is { Exists: true })
{
    var loaded = store.Load(db.Config.DaysPerSeason);
    if (loaded.ContentHash != db.Hash) Console.WriteLine("warning: save was written with different content");
    world = loaded.World;
    Console.WriteLine($"loaded save {savePath}");
}
else
{
    world = new World(db.Config.DaysPerSeason);
    Console.WriteLine(store is null ? "no --save given: world is not persisted" : $"new world at {savePath}");
}

var farming = new FarmingSystem(db);
var loop = new TickLoop(world);
loop.AddSystem(farming);
new LogisticsEngine(db, farming).Install(loop);

using var transport = new EnetServerTransport(port, bindAddress: bind);
using var server = new GameServer(transport, loop, db, farming, new ServerOptions { Password = password }) { Log = Console.WriteLine };
transport.PeerConnected += p => Console.WriteLine($"peer {p} connected");
transport.PeerDisconnected += p => Console.WriteLine($"peer {p} disconnected");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
Console.WriteLine($"Farm.Dedicated listening on UDP {port} (protocol v{ProtocolInfo.Version}, {loop.TickRateHz} Hz)");

var clock = Stopwatch.StartNew();
var last = TimeSpan.Zero;
var lastSave = TimeSpan.Zero;
while (!cts.IsCancellationRequested)
{
    var now = clock.Elapsed;
    server.Pump(now - last);
    last = now;
    if (store is not null && now - lastSave > TimeSpan.FromMinutes(5)) { store.Save(world, db.Hash); lastSave = now; }
    Thread.Sleep(5);
}
store?.Save(world, db.Hash);
return 0;

static string FindContentDir()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "content", "items.json"))) return Path.Combine(d.FullName, "content");
    throw new DirectoryNotFoundException("content/ not found; pass --content DIR");
}
