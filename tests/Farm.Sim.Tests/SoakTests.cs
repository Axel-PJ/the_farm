using System.Diagnostics;
using System.Text.Json.Nodes;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Xunit.Abstractions;

namespace Farm.Sim.Tests;

/// <summary>
/// ADR-005 soak: a real server loop (<see cref="ServerHost"/> over xENet loopback) with 4 bot clients for 30 sim-minutes
/// (36,000 ticks at 20 Hz), run as fast as the CPU allows. Mid-run a bot reconnects inside the grace period and another
/// after being parked; saves happen throughout; at the end the server restarts from its save and every bot reconnects.
/// Asserts: no entity/memory/session leaks, p99 server tick &lt; 25 ms, save + reconnect integrity.
/// </summary>
[Collection(TickTimingCollection.Name)]
public sealed class SoakTests(ITestOutputHelper output) : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly string _dir = TestPaths.NewTempDir();
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    private const int Hz = 20;
    private const int SimMinutes = 30;
    private const int TotalTicks = SimMinutes * 60 * Hz; // 36,000
    private const int TicksPerSimMinute = 60 * Hz;
    private const ushort Port = 27830;
    private static string Secret(int i) => $"soak-bot-secret-number-{i:D4}-abcdef";

    /// <summary>A scripted player: random-walks near spawn and cycles till/plant/water/harvest on nearby tiles, plus places structures early.</summary>
    private sealed class Bot(int index)
    {
        private readonly Random _rng = new(1000 + index);
        private int _dx, _dy;
        private int _step;
        public GameClient? Client;
        public int OkAcks, FailedAcks;
        public string Name => $"bot{index}";
        public int Index => index;

        public GameClient Connect(string password)
        {
            Client?.Dispose();
            Client = new GameClient(new EnetClientTransport("127.0.0.1", Port), Db.Hash, Secret(index), Name, password);
            Client.AckReceived += a => { if (a.Status == CommandStatus.Ok) OkAcks++; else FailedAcks++; };
            return Client;
        }

        public void Act(long tick)
        {
            var c = Client!;
            if (c.State != ClientState.Connected) return;
            if (tick % 24 == index) { _dx = _rng.Next(-1, 2); _dy = _rng.Next(-1, 2); }
            c.SendMove(_dx, _dy);
            if (tick % 6 != index % 6) return;
            // keep command traffic modest: one intent every 6th tick per bot
            var tx = Math.Clamp(c.TileX + _rng.Next(-2, 3), 0, WorldConstants.WorldSizeTiles - 1);
            var ty = Math.Clamp(c.TileY + _rng.Next(-2, 3), 0, WorldConstants.WorldSizeTiles - 1);
            switch (_step++ % 6)
            {
                case 0: c.Send(new TillIntent { X = tx, Y = ty }); break;
                case 1: c.Send(new PlantIntent { X = tx, Y = ty, CropId = "wheat" }); break;
                case 2: c.Send(new WaterIntent { X = tx, Y = ty }); break;
                case 3: c.Send(new HarvestIntent { X = tx, Y = ty }); break;
                case 4: if (tick < 600) c.Send(new PlaceStationIntent { Def = "well", X = tx, Y = ty }); break;
                case 5: if (tick < 600) c.Send(new PlaceStockpileIntent { X = tx, Y = ty, W = 2, H = 2 }); break;
            }
            c.Acks.Clear(); // a long-running bot must not accumulate acks forever
        }
    }

    private static (int X, int Y, int Seeds)? Saved(ServerHost host, string secret)
    {
        var hash = GameServer.HashIdentity(secret);
        var p = host.World.Entities.FirstOrDefault(e => e.Kind == GameServer.PlayerKind && e.Data!["id_hash"]!.GetValue<string>() == hash);
        if (p is null) return null;
        var seeds = 0;
        if (p.Data!["inventory"] is JsonObject inv && inv["stacks"] is JsonArray stacks)
            foreach (var st in stacks.OfType<JsonObject>()) if (st["item"]?.GetValue<string>() == "wheat_seed") seeds += st["n"]!.GetValue<int>();
        return (p.Data["px"]!.GetValue<int>(), p.Data["py"]!.GetValue<int>(), seeds);
    }

    private ServerHost NewHost(bool fresh)
    {
        var config = new ServerConfig { SavePath = Path.Combine(_dir, "world"), Port = Port, Bind = "127.0.0.1", MaxPlayers = 4, Password = "soak", AutosaveMinutes = 0, DisconnectGraceSeconds = 30 };
        var opts = new ServerOptions { WorldSeed = 42, StartingItems = [new Sim.Stations.ItemStack("wheat_seed", 400)] };
        _ = fresh;
        return ServerHost.Listen(Db, config, opts);
    }

    [Fact]
    public void FourBots_ThirtySimMinutes_NoLeaks_FastTicks_SaveAndReconnectIntact()
    {
        var bots = Enumerable.Range(0, 4).Select(i => new Bot(i)).ToArray();
        var tickMs = new List<double>(TotalTicks);
        var saveMs = new List<double>();
        long baselineMem = 0;
        int baselineEntities = 0;
        var dropped = new Dictionary<int, (int Slot, int X, int Y, int Seeds)>();
        (int Slot, int X, int Y, int Seeds)? parkedExpect = null;

        using (var host = NewHost(fresh: true))
        {
            var server = host.Server;
            foreach (var b in bots) b.Connect("soak");

            void Pump(long tick)
            {
                foreach (var b in bots) b.Act(tick);
                var sw = Stopwatch.GetTimestamp();
                server.Tick1();
                tickMs.Add(Stopwatch.GetElapsedTime(sw).TotalMilliseconds);
                foreach (var b in bots) b.Client!.Poll();
            }

            // let everyone connect (wall-clock bounded; ENet needs real round trips)
            var until = DateTime.UtcNow.AddSeconds(15);
            long warm = 0;
            while (bots.Any(b => b.Client!.State != ClientState.Connected) && DateTime.UtcNow < until) { Pump(warm++); Thread.Sleep(1); }
            Assert.All(bots, b => Assert.Equal(ClientState.Connected, b.Client!.State));
            Assert.Equal(4, server.ConnectedPlayers);
            tickMs.Clear(); // measure only the steady-state run

            var started = server.Tick;
            for (long t = 1; t <= TotalTicks; t++)
            {
                Pump(t);

                if (t % (5 * TicksPerSimMinute) == 0) // autosave every 5 sim-minutes
                {
                    var sw = Stopwatch.GetTimestamp();
                    Assert.True(host.TrySave());
                    saveMs.Add(Stopwatch.GetElapsedTime(sw).TotalMilliseconds);
                }
                if (t == 6 * TicksPerSimMinute) // warm-up over: take the leak baselines
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    baselineMem = GC.GetTotalMemory(true);
                    baselineEntities = host.World.EntityCount;
                }
                if (t == 10 * TicksPerSimMinute) // bot 2 drops and returns inside the grace period
                {
                    var c = bots[2].Client!;
                    dropped[2] = (c.Slot, c.X, c.Y, c.Inventory.GetValueOrDefault("wheat_seed"));
                    c.Dispose();
                }
                if (t == 10 * TicksPerSimMinute + 5 * Hz) { bots[2].Connect("soak"); }
                if (t == 20 * TicksPerSimMinute) // bot 3 drops and stays away past the grace period (30 s)
                {
                    var c = bots[3].Client!;
                    parkedExpect = (c.Slot, c.X, c.Y, c.Inventory.GetValueOrDefault("wheat_seed"));
                    c.Dispose();
                }
                if (t == 20 * TicksPerSimMinute + 5 * Hz) Assert.Equal(1, server.GraceCharacters);
                if (t == 20 * TicksPerSimMinute + 40 * Hz) { Assert.Equal(0, server.GraceCharacters); bots[3].Connect("soak"); }
            }

            // ---- every bot is back and consistent
            for (var i = 0; i < 400 && bots.Any(b => b.Client!.State != ClientState.Connected); i++) { Pump(TotalTicks + i); Thread.Sleep(1); }
            Assert.All(bots, b => Assert.Equal(ClientState.Connected, b.Client!.State));
            Assert.Equal(dropped[2].Slot, bots[2].Client!.Slot);
            Assert.Equal(parkedExpect!.Value.Slot, bots[3].Client!.Slot);

            // ---- leak checks
            Assert.Equal(4, server.ConnectedPlayers);
            Assert.Equal(0, server.GraceCharacters);
            Assert.Equal(0, server.MalformedPackets);
            Assert.Equal(0, server.RejectedHandshakes);
            Assert.Equal(4, host.World.Entities.Count(e => e.Kind == GameServer.PlayerKind));
            Assert.Equal(baselineEntities, host.World.EntityCount); // structures were placed in the first 30 s only: no entity growth afterwards
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var endMem = GC.GetTotalMemory(true);
            output.WriteLine($"memory baseline {baselineMem / 1024 / 1024} MB -> end {endMem / 1024 / 1024} MB; entities {baselineEntities} -> {host.World.EntityCount}");
            Assert.True(endMem - baselineMem < 48L * 1024 * 1024, $"managed heap grew {(endMem - baselineMem) / 1024 / 1024} MB over 24 sim-minutes");
            Assert.All(bots, b => Assert.Equal(0, b.Client!.MalformedPackets));
            // the load was real: close to a thousand accepted intents per bot, not an idle connection. The long walk crosses Île 1,
            // where tilling sea, river or wall is refused (BadTerrain), hence a floor below the all-meadow figure.
            output.WriteLine("acks ok/failed: " + string.Join(", ", bots.Select(b => $"{b.Name} {b.OkAcks}/{b.FailedAcks}")));
            Assert.All(bots, b => Assert.True(b.OkAcks > 900, $"{b.Name} only had {b.OkAcks} accepted intents"));
            // replicas converged with the authoritative world (no silent desync under load)
            for (var i = 0; i < 20; i++) { server.Tick1(); foreach (var b in bots) b.Client!.Poll(); }
            foreach (var b in bots)
            {
                Assert.NotEmpty(b.Client!.Chunks);
                foreach (var (coord, replica) in b.Client.Chunks)
                {
                    host.World.TryGetChunk(coord, out var chunk);
                    Assert.True(ReplicatedChunk.From(chunk, Db).ContentEquals(replica), $"{b.Name}: chunk {coord} diverged");
                }
            }

            // ---- expected persisted state, captured just before the shutdown save
            var expect = bots.Select(b => (b, Saved(host, Secret(b.Index))!.Value)).ToArray();
            host.TrySave();
            foreach (var b in bots) b.Client!.Dispose();
            for (var i = 0; i < 5; i++) { server.Tick1(); }
            var shutdownExpect = expect.ToDictionary(e => e.b.Index, e => Saved(host, Secret(e.b.Index))!.Value);

            // ---- tick-time budget
            tickMs.Sort();
            var p50 = tickMs[tickMs.Count / 2];
            var p99 = tickMs[(int)(tickMs.Count * 0.99)];
            var max = tickMs[^1];
            output.WriteLine($"ticks {tickMs.Count}: p50 {p50:F3} ms, p99 {p99:F3} ms, max {max:F2} ms; saves {saveMs.Count} (max {saveMs.Max():F1} ms); server ticks run {server.Tick - started}");
            Assert.True(tickMs.Count >= TotalTicks, $"only {tickMs.Count} ticks measured");
            Assert.True(p99 < 25, $"p99 tick time {p99:F2} ms >= 25 ms");

            // restart across this scope: Dispose performs the graceful shutdown save
            _restartExpect = shutdownExpect;
        }

        // ---- server restart: reload the save, every bot reconnects with its original identity
        using var host2 = NewHost(fresh: false);
        foreach (var b in bots) b.Connect("soak");
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (bots.Any(b => b.Client!.State != ClientState.Connected) && DateTime.UtcNow < deadline)
        {
            host2.Server.Tick1();
            foreach (var b in bots) b.Client!.Poll();
            Thread.Sleep(1);
        }
        Assert.All(bots, b => Assert.Equal(ClientState.Connected, b.Client!.State));
        for (var i = 0; i < 30; i++) { host2.Server.Tick1(); foreach (var b in bots) b.Client!.Poll(); }
        Assert.Equal(4, host2.World.Entities.Count(e => e.Kind == GameServer.PlayerKind)); // no duplicate characters
        foreach (var b in bots)
        {
            var (x, y, seeds) = _restartExpect![b.Index];
            Assert.Equal((x, y), (b.Client!.X, b.Client.Y));
            Assert.Equal(seeds, b.Client.Inventory.GetValueOrDefault("wheat_seed"));
        }
        Assert.Equal([0, 1, 2, 3], bots.Select(b => b.Client!.Slot).OrderBy(s => s));
        foreach (var b in bots) b.Client!.Dispose();
    }

    private Dictionary<int, (int X, int Y, int Seeds)>? _restartExpect;
}
