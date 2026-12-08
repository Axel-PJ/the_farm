using System.Diagnostics;
using System.Text.Json.Nodes;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Fishing;
using Farm.Sim.Livestock;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Mounts;
using Farm.Sim.Museum;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;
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

    /// <summary>
    /// M3a closure soak (#158): 4 bots over real xENet loopback on full generated Île 1 (seed 42) with active caves &amp;
    /// lanterns (tend_light), A-&gt;B transport routes with pinned workers, rails &amp; minecarts hauling ore and carrying a
    /// riding player, and active masteries earning XP. Asserts p99 tick &lt; 25 ms, item conservation, no leaks, and v7 save reload.
    /// </summary>
    [Fact]
    public void FourBots_Island1_M3aSystems_CavesRoutesMinecartsMasteries_FastTicks_NoLeaks()
    {
        const ushort m3aPort = Port + 1;
        const int m3aTicks = 10 * TicksPerSimMinute; // 12,000 ticks (10 sim-minutes)
        const int initialOre = 120;
        var savePath = Path.Combine(_dir, "world-m3a");

        ServerHost NewM3aHost()
        {
            var config = new ServerConfig
            {
                SavePath = savePath,
                Port = m3aPort,
                Bind = "127.0.0.1",
                MaxPlayers = 4,
                Password = "soak",
                AutosaveMinutes = 0,
                DisconnectGraceSeconds = 0,
            };
            var opts = new ServerOptions
            {
                WorldSeed = 42,
                StartingItems =
                [
                    new ItemStack("wheat_seed", 400),
                    new ItemStack("wood", 40),
                    new ItemStack("stone", 40),
                ],
            };
            return ServerHost.Listen(Db, config, opts);
        }

        static GameClient ConnectBot(int idx) =>
            new(new EnetClientTransport("127.0.0.1", m3aPort), Db.Hash, Secret(100 + idx), $"m3a-bot{idx}", "soak");

        static int CountCopperOre(World w, EntityId s1Id, EntityId s2Id, EntityId stopAId, EntityId stopBId, EntityId cartId)
        {
            var sum = 0;
            if (w.TryGetEntity(s1Id, out var s1)) sum += Stockpiles.GetState(s1).Items.Count("copper_ore");
            if (w.TryGetEntity(s2Id, out var s2)) sum += Stockpiles.GetState(s2).Items.Count("copper_ore");
            if (w.TryGetEntity(stopAId, out var a)) sum += Rails.GetStop(a).Items.Count("copper_ore");
            if (w.TryGetEntity(stopBId, out var b)) sum += Rails.GetStop(b).Items.Count("copper_ore");
            if (w.TryGetEntity(cartId, out var c)) sum += Rails.GetCart(c).Cargo.Count("copper_ore");
            foreach (var wk in Workers.All(w))
                if (Workers.GetState(wk).Carry is { Item: "copper_ore" } carry) sum += carry.N;
            return sum;
        }

        var tickMs = new List<double>(m3aTicks);
        var saveMs = new List<double>();
        long baselineMem = 0;
        var observedRiding = false;
        var seenAtStopA = false;
        var seenAtStopB = false;
        var tendLightOkAcks = 0;
        EntityId s1Id, s2Id, stopAId, stopBId, cartId, light1Id, light2Id;
        int expectedRouteCount, expectedLightCount, expectedRailCount;

        using (var host = NewM3aHost())
        {
            var w = host.World;
            var server = host.Server;

            // ---- 1. Seed M3a systems on the real generated Île 1 mine (seed 42)
            var layout = IslandGenerator.Layout(42);
            var caveX = layout.MineX + 3;
            var caveY = IslandGenerator.MineY + 3;

            // Clear a clean cave corridor for stockpiles, rail line, stops and lanterns (all tiles remain Cave + Rock).
            for (var y = caveY - 1; y <= caveY + 3; y++)
            for (var x = caveX - 3; x <= caveX + 18; x++)
            {
                w.SetTile(x, y, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
                if (ResourceNodes.At(w, x, y) is { } rn) w.RemoveEntity(rn.Id);
            }

            // Cave lanterns + lantern_moth worker to tend them.
            var light1 = Lights.Place(w, Db, "cave_lantern", caveX + 1, caveY - 1)!;
            var light2 = Lights.Place(w, Db, "cave_lantern", caveX + 11, caveY - 1)!;
            Assert.NotNull(light1);
            Assert.NotNull(light2);
            light1Id = light1.Id;
            light2Id = light2.Id;
            Workers.Spawn(w, Db, "lantern_moth", caveX + 2, caveY - 1, "MothTender");

            // Rail line (12 tiles), two rail stops, and a minecart.
            var buildInv = new Inventory(20);
            buildInv.Add(Db, "stone", 20);
            buildInv.Add(Db, "wood", 20);
            buildInv.Add(Db, "plank", 20);
            buildInv.Add(Db, "iron_bar", 4);
            for (var x = caveX; x <= caveX + 11; x++)
                Assert.True(Rails.PlaceRail(w, Db, buildInv, x, caveY).Ok);
            var stopA = Rails.PlaceStop(w, Db, buildInv, caveX, caveY).Entity!;
            var stopB = Rails.PlaceStop(w, Db, buildInv, caveX + 11, caveY).Entity!;
            var cart = Rails.PlaceCart(w, Db, buildInv, stopA.Id, stopB.Id).Entity!;
            stopAId = stopA.Id; stopBId = stopB.Id; cartId = cart.Id;

            // Cave stockpiles + A->B routes + pinned golems feeding StopA and draining StopB.
            var s1 = Stockpiles.Create(w, Db, caveX - 3, caveY, 2, 2)!;
            var s2 = Stockpiles.Create(w, Db, caveX + 13, caveY, 2, 2)!;
            Assert.NotNull(s1);
            Assert.NotNull(s2);
            s1Id = s1.Id; s2Id = s2.Id;
            var s1State = Stockpiles.GetState(s1);
            s1State.Items.Add(Db, "copper_ore", initialOre);
            Stockpiles.SetState(s1, s1State);

            var (route1, err1) = Routes.Create(w, Db, s1.Id, stopA.Id, "copper_ore", maintain: 20);
            var (route2, err2) = Routes.Create(w, Db, stopB.Id, s2.Id, "copper_ore");
            Assert.Equal(RouteError.None, err1);
            Assert.Equal(RouteError.None, err2);
            var g1 = Workers.Spawn(w, Db, "cobble_golem", caveX - 1, caveY + 1, "GolemLoad");
            var g2 = Workers.Spawn(w, Db, "cobble_golem", caveX + 12, caveY + 1, "GolemUnload");
            Workers.SetPinnedRoute(g1, route1!.Id);
            Workers.SetPinnedRoute(g2, route2!.Id);

            // Surface route near spawn with a pinned Treant hauling wheat (find two free 2x2 tiles around spawn).
            Entity? surfA = null, surfB = null;
            for (var sy = 132; sy <= 146 && surfB is null; sy += 3)
            for (var sx = 116; sx <= 140 && surfB is null; sx += 3)
            {
                var created = Stockpiles.Create(w, Db, sx, sy, 2, 2);
                if (created is null) continue;
                if (surfA is null) surfA = created;
                else surfB = created;
            }
            Assert.NotNull(surfA);
            Assert.NotNull(surfB);
            var surfAState = Stockpiles.GetState(surfA);
            surfAState.Items.Add(Db, "wheat", 60);
            Stockpiles.SetState(surfA, surfAState);
            var (surfRoute, err3) = Routes.Create(w, Db, surfA.Id, surfB.Id, "wheat");
            Assert.Equal(RouteError.None, err3);
            var treant = Workers.Spawn(w, Db, "treant", surfA.X, surfA.Y + 2, "TreantHaul");
            Workers.SetPinnedRoute(treant, surfRoute!.Id);

            expectedRouteCount = Routes.All(w).Count();
            expectedLightCount = Lights.All(w).Count();
            expectedRailCount = Rails.AllRails(w).Count();

            // ---- 2. Connect 4 bots over real ENet loopback
            var clients = Enumerable.Range(0, 4).Select(ConnectBot).ToArray();

            void WaitConnected()
            {
                var until = DateTime.UtcNow.AddSeconds(15);
                while (clients.Any(c => c.State != ClientState.Connected) && DateTime.UtcNow < until)
                {
                    server.Tick1();
                    foreach (var c in clients) c.Poll();
                    Thread.Sleep(1);
                }
                Assert.All(clients, c => Assert.Equal(ClientState.Connected, c.State));
            }

            WaitConnected();
            Assert.Equal(4, server.ConnectedPlayers);

            // Disconnect bot 3 (with DisconnectGraceSeconds = 0), move its persisted player entity to StopA inside
            // the cave, and reconnect so GameServer initializes its live Session position directly at StopA.
            var playerEntities = Enumerable.Range(0, 4)
                .Select(i => w.Entities.Single(e => e.Kind == GameServer.PlayerKind && e.Data!["id_hash"]!.GetValue<string>() == GameServer.HashIdentity(Secret(100 + i))))
                .ToArray();
            PlayerMasteries.AddXp(Db, playerEntities[3], MasteryIds.Mining, 2000);
            PlayerMasteries.AddXp(Db, playerEntities[0], MasteryIds.Farming, 450);
            PlayerMasteries.AddXp(Db, playerEntities[1], MasteryIds.Logging, 450);
            PlayerMasteries.AddXp(Db, playerEntities[2], MasteryIds.Exploration, 450);

            clients[3].Dispose();
            var dropDeadline = DateTime.UtcNow.AddSeconds(5);
            while (server.ConnectedPlayers > 3 && DateTime.UtcNow < dropDeadline)
            {
                server.Tick1();
                Thread.Sleep(1);
            }
            Assert.Equal(3, server.ConnectedPlayers);

            playerEntities[3].Data!["px"] = caveX * WorldConstants.SubTile + WorldConstants.SubTile / 2;
            playerEntities[3].Data!["py"] = caveY * WorldConstants.SubTile + WorldConstants.SubTile / 2;
            playerEntities[3].X = caveX;
            playerEntities[3].Y = caveY;

            clients[3] = ConnectBot(3);
            var tendSeqs = new HashSet<uint>();
            clients[3].AckReceived += a =>
            {
                if (tendSeqs.Remove(a.ClientSeq) && a.Status == CommandStatus.Ok)
                    tendLightOkAcks++;
            };
            WaitConnected();
            Assert.Equal(4, server.ConnectedPlayers);
            var farmXpBefore = Enumerable.Range(0, 3).Sum(i => PlayerMasteries.GetXp(playerEntities[i], MasteryIds.Farming));

            var rngs = Enumerable.Range(0, 4).Select(i => new Random(2000 + i)).ToArray();
            var dirs = new (int Dx, int Dy)[4];
            var steps = new int[4];

            // ---- 3. Sustained 4-player M3a run
            for (long t = 1; t <= m3aTicks; t++)
            {
                // Bots 0..2 farm near spawn (earning farming mastery XP).
                for (var i = 0; i < 3; i++)
                {
                    var c = clients[i];
                    if (t % 24 == i) dirs[i] = (rngs[i].Next(-1, 2), rngs[i].Next(-1, 2));
                    c.SendMove(dirs[i].Dx, dirs[i].Dy);
                    if (t % 6 == i)
                    {
                        var tx = Math.Clamp(c.TileX + rngs[i].Next(-2, 3), 0, WorldConstants.WorldSizeTiles - 1);
                        var ty = Math.Clamp(c.TileY + rngs[i].Next(-2, 3), 0, WorldConstants.WorldSizeTiles - 1);
                        switch (steps[i]++ % 4)
                        {
                            case 0: c.Send(new TillIntent { X = tx, Y = ty }); break;
                            case 1: c.Send(new PlantIntent { X = tx, Y = ty, CropId = "wheat" }); break;
                            case 2: c.Send(new WaterIntent { X = tx, Y = ty }); break;
                            case 3: c.Send(new HarvestIntent { X = tx, Y = ty }); break;
                        }
                        c.Acks.Clear();
                    }
                }

                // Bot 3 in the cave: tends the nearest cave lantern, summons the minecart if needed, and rides between StopA and StopB.
                var caveBot = clients[3];
                if (t % 40 == 10 && !caveBot.IsRidingCart)
                {
                    var mc = caveBot.Minecarts.FirstOrDefault(m => m.Id == cartId.Value);
                    if (mc is not null && mc.DestinationId == 0)
                    {
                        var atCart = Math.Abs(mc.X - caveBot.TileX) <= 1 && Math.Abs(mc.Y - caveBot.TileY) <= 1;
                        if (atCart)
                            caveBot.Send(new BoardCartIntent { CartId = cartId.Value });
                        else
                            caveBot.Send(new CallCartIntent { CartId = cartId.Value, StopId = (caveBot.TileX <= stopA.X + 2 ? stopAId : stopBId).Value });
                        caveBot.Acks.Clear();
                    }
                }
                else if (t % 200 == 25 && !caveBot.IsRidingCart)
                {
                    var targetLight = caveBot.TileX <= stopA.X + 2 ? light1Id : light2Id;
                    tendSeqs.Add(caveBot.Send(new TendLightIntent { LightId = targetLight.Value }));
                    caveBot.Acks.Clear();
                }

                var sw = Stopwatch.GetTimestamp();
                server.Tick1();
                tickMs.Add(Stopwatch.GetElapsedTime(sw).TotalMilliseconds);
                foreach (var c in clients) c.Poll();

                if (caveBot.IsRidingCart) observedRiding = true;
                if (caveBot.TileX == stopA.X && caveBot.TileY == stopA.Y) seenAtStopA = true;
                if (caveBot.TileX == stopB.X && caveBot.TileY == stopB.Y) seenAtStopB = true;

                if (t % (3 * TicksPerSimMinute) == 0)
                {
                    var ssw = Stopwatch.GetTimestamp();
                    Assert.True(host.TrySave());
                    saveMs.Add(Stopwatch.GetElapsedTime(ssw).TotalMilliseconds);
                }
                if (t == 2 * TicksPerSimMinute)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    baselineMem = GC.GetTotalMemory(true);
                }
            }

            // ---- 4. Assertions: conservation, mastery progression, replication, leaks, p99 < 25 ms
            Assert.Equal(initialOre, CountCopperOre(w, s1Id, s2Id, stopAId, stopBId, cartId));
            Assert.True(Stockpiles.GetState(w.Entities.Single(e => e.Id == s2Id)).Items.Count("copper_ore") > 0,
                "Expected cave route + minecart chain to deliver copper_ore to destination stockpile S2.");
            Assert.True(Stockpiles.GetState(w.Entities.Single(e => e.Id == surfB.Id)).Items.Count("wheat") > 0,
                "Expected surface route to deliver wheat to destination stockpile.");
            Assert.True(observedRiding, $"Expected cave bot to be observed riding the minecart (botPos=({clients[3].TileX},{clients[3].TileY}), stopA=({stopA.X},{stopA.Y}), stopB=({stopB.X},{stopB.Y}), carts={clients[3].Minecarts.Count}, seenA={seenAtStopA}, seenB={seenAtStopB}, tendOk={tendLightOkAcks}).");
            Assert.True(seenAtStopA, "Expected cave bot to be observed on the Stop A tile.");
            Assert.True(seenAtStopB, "Expected cave bot to be observed on the Stop B tile.");
            Assert.True(tendLightOkAcks > 0, "Expected at least one Ok ack for TendLightIntent.");

            var farmXpAfter = Enumerable.Range(0, 3).Sum(i => PlayerMasteries.GetXp(playerEntities[i], MasteryIds.Farming));
            Assert.True(farmXpAfter > farmXpBefore, $"Expected farming mastery XP to grow ({farmXpBefore} -> {farmXpAfter}).");

            Assert.Equal(4, server.ConnectedPlayers);
            Assert.Equal(0, server.MalformedPackets);
            Assert.Equal(0, server.RejectedHandshakes);
            Assert.All(clients, c => Assert.Equal(0, c.MalformedPackets));

            for (var i = 0; i < 20; i++) { server.Tick1(); foreach (var c in clients) c.Poll(); }
            foreach (var c in clients)
            {
                Assert.NotEmpty(c.Chunks);
                foreach (var (coord, replica) in c.Chunks)
                {
                    w.TryGetChunk(coord, out var chunk);
                    Assert.True(ReplicatedChunk.From(chunk, Db).ContentEquals(replica), $"chunk {coord} diverged");
                }
            }

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var endMem = GC.GetTotalMemory(true);
            Assert.True(endMem - baselineMem < 48L * 1024 * 1024, $"managed heap grew {(endMem - baselineMem) / 1024 / 1024} MB");

            tickMs.Sort();
            var p50 = tickMs[tickMs.Count / 2];
            var p99 = tickMs[(int)(tickMs.Count * 0.99)];
            var max = tickMs[^1];
            output.WriteLine($"M3a Île 1 soak ({tickMs.Count} ticks): p50 {p50:F3} ms, p99 {p99:F3} ms, max {max:F2} ms; saves {saveMs.Count} (max {saveMs.Max():F1} ms); farmXP {farmXpBefore}->{farmXpAfter}; ore@S2={Stockpiles.GetState(w.Entities.Single(e => e.Id == s2Id)).Items.Count("copper_ore")}");
            Assert.True(p99 < 25, $"M3a soak p99 tick time {p99:F2} ms >= 25 ms");

            host.TrySave();
            foreach (var c in clients) c.Dispose();
            for (var i = 0; i < 5; i++) server.Tick1();
        }

        // ---- 5. Restart from v7 save: verify M3a state (routes, rails, stops, minecart, lanterns, masteries) persists
        using var reloaded = NewM3aHost();
        Assert.Equal(expectedRouteCount, Routes.All(reloaded.World).Count());
        Assert.Equal(expectedLightCount, Lights.All(reloaded.World).Count());
        Assert.Equal(expectedRailCount, Rails.AllRails(reloaded.World).Count());
        Assert.Single(Rails.AllCarts(reloaded.World));
        Assert.Equal(initialOre, CountCopperOre(reloaded.World, s1Id, s2Id, stopAId, stopBId, cartId));
    }

    /// <summary>
    /// M3b closure soak (#277): 4 bots over real xENet loopback on generated Île 1 (seed 42) exercising Fishing,
    /// Spinning Seal, Museum &amp; transient insects, Livestock (repatriation, worker feed/collect jobs, production &amp;
    /// breeding cap), and Mounts. Asserts p99 tick &lt; 25 ms, CheckInvariants clean, heap &lt; 48 MB, and Save v8 reload.
    /// </summary>
    [Fact]
    public void FourBots_Island1_M3bSystems_FishingSealMuseumLivestockMounts_FastTicks_NoLeaks()
    {
        const ushort m3bPort = Port + 2;
        const int m3bTicks = 5 * TicksPerSimMinute; // 6,000 ticks (5 sim-minutes)
        var savePath = Path.Combine(_dir, "world-m3b");

        ServerHost NewM3bHost()
        {
            var config = new ServerConfig
            {
                SavePath = savePath,
                Port = m3bPort,
                Bind = "127.0.0.1",
                MaxPlayers = 4,
                Password = "soak",
                AutosaveMinutes = 0,
                DisconnectGraceSeconds = 0,
            };
            var opts = new ServerOptions
            {
                WorldSeed = 42,
                StartingTreasury = 5000,
                StartingItems =
                [
                    new ItemStack("fishing_rod_copper", 1),
                    new ItemStack("bait_worm", 40),
                    new ItemStack("sardine", 20),
                    new ItemStack("ammonite_fossil", 2),
                    new ItemStack("bug_net", 1),
                    new ItemStack("transport_cage", 1),
                    new ItemStack("wheat", 20),
                    new ItemStack("hay", 40),
                    new ItemStack("call_whistle", 1),
                ],
            };
            return ServerHost.Listen(Db, config, opts);
        }

        static GameClient ConnectBot(int idx) =>
            new(new EnetClientTransport("127.0.0.1", m3bPort), Db.Hash, Secret(200 + idx), $"m3b-bot{idx}", "soak");

        var tickMs = new List<double>(m3bTicks);
        var saveMs = new List<double>();
        long baselineMem = 0;
        int expectedLivestockCount;
        int expectedSealSardines;
        int expectedMuseumCount;

        using (var host = NewM3bHost())
        {
            var w = host.World;
            var server = host.Server;

            // Rebuild Museum tech flag and place a Coop + Trough stockpile + Worker for livestock feed/collect jobs.
            w.Tech.Add(MuseumSystem.BuiltTechFlag);
            var coop = w.Spawn(Farm.Sim.Construction.Construction.BuildingKind, "coop", 118, 128);
            var trough = Stockpiles.Create(w, Db, 120, 129, 2, 1)!;
            var ts = Stockpiles.GetState(trough);
            ts.Items.Add(Db, "hay", 80);
            Stockpiles.SetState(trough, ts);
            Workers.Spawn(w, Db, "treant", 121, 129);

            // Seed 2 domesticated chickens in the coop + 1 wild chicken nearby for repatriation.
            var ch1 = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
            var ch2 = LivestockSystem.SpawnDomesticated(w, Db, "chicken", coop);
            var ch1s = LivestockSystem.GetState(ch1); ch1s.Happiness = 90; ch1s.FedTicksRemaining = 500; LivestockSystem.SetState(ch1, ch1s);
            var ch2s = LivestockSystem.GetState(ch2); ch2s.Happiness = 90; ch2s.FedTicksRemaining = 500; LivestockSystem.SetState(ch2, ch2s);

            // Ensure a fishable water tile right next to spawn for bot 0 fishing soak.
            w.SetTile(126, 126, new Tile(TerrainKinds.Water, 0));

            var clients = Enumerable.Range(0, 4).Select(ConnectBot).ToArray();
            var connectDeadline = DateTime.UtcNow.AddSeconds(15);
            while (clients.Any(c => c.State != ClientState.Connected) && DateTime.UtcNow < connectDeadline)
            {
                server.Tick1();
                foreach (var c in clients) c.Poll();
                Thread.Sleep(1);
            }
            Assert.All(clients, c => Assert.Equal(ClientState.Connected, c.State));

            for (var i = 0; i < 20; i++) { server.Tick1(); foreach (var c in clients) c.Poll(); }

            var players = clients.Select(c => w.Entities.Single(e => e.Id.Value == c.PlayerEntityId)).ToArray();
            // Grant taming lv 6 to bot 2 so it can buy & ride mounts during soak.
            PlayerMasteries.AddXp(Db, players[2], MasteryIds.Taming, 1200);
            var wildChicken = LivestockSystem.SpawnWild(w, Db, "chicken", players[1].X + 1, players[1].Y);

            // Kick off M3b interactions: Seal, Museum, Mount, Taming (position bots in interact range).
            var sealSpot = IslandGenerator.SpinningSealSpot(w.Seed);
            players[0].X = sealSpot.X; players[0].Y = sealSpot.Y;
            clients[0].Send(new FeedSealIntent { Count = 10 });
            clients[1].Send(new TameLivestockIntent { AnimalId = wildChicken.Id.Value });
            clients[2].Send(new BuyMountIntent { MountId = "mountain_goat" });

            for (var i = 0; i < 20; i++) { server.Tick1(); foreach (var c in clients) c.Poll(); }
            var museumEntity = w.Entities.FirstOrDefault(e => e.Kind == "building" && e.Def == "museum");
            if (museumEntity is not null) { players[0].X = museumEntity.X; players[0].Y = museumEntity.Y; }
            clients[0].Send(new DonateMuseumIntent { ItemId = "ammonite_fossil" });
            players[1].X = coop.X; players[1].Y = coop.Y;
            clients[1].Send(new ReleaseCagedLivestockIntent { CagedItem = "caged_chicken", PenId = coop.Id.Value });
            clients[2].Send(new MountIntent { MountId = "mountain_goat" });
            for (var i = 0; i < 20; i++) { server.Tick1(); foreach (var c in clients) c.Poll(); }

            // Move bot 0 next to fishable tile (126, 126).
            players[0].X = 126; players[0].Y = 127;

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            baselineMem = GC.GetTotalMemory(true);

            var sw = new Stopwatch();
            var fishCaught = 0;
            bool[]? pendingReel = null;
            long reelAtTick = 0;

            for (var t = 1; t <= m3bTicks; t++)
            {
                // Bot 0: continuous deterministic fishing loop
                if (clients[0].FishingState is { Active: true } fs)
                {
                    if (pendingReel is null)
                    {
                        pendingReel = FishingGauge.GenerateOptimalInputs(fs.GaugeSeed, fs.Difficulty, fs.CaptureWindowBonus);
                        reelAtTick = fs.BiteTick + pendingReel.Length + 2;
                    }
                    else if (w.Clock.TickCount >= reelAtTick)
                    {
                        clients[0].Send(new ReelFishIntent { Inputs = [.. pendingReel] });
                        pendingReel = null;
                        fishCaught++;
                    }
                }
                else if (t % 40 == 0)
                {
                    pendingReel = null;
                    clients[0].Send(new CastLineIntent { WaterX = 126, WaterY = 126, RodId = "fishing_rod_copper", BaitId = "bait_worm" });
                }

                // Bot 2 & 3: mounted / on-foot movement
                clients[2].SendMove((t / 120) % 2 == 0 ? 1 : -1, 0);
                clients[3].SendMove(0, (t / 120) % 2 == 0 ? 1 : -1);

                sw.Restart();
                server.Tick1();
                sw.Stop();
                tickMs.Add(sw.Elapsed.TotalMilliseconds);

                foreach (var c in clients) c.Poll();

                if (t % 2000 == 0)
                {
                    sw.Restart();
                    host.TrySave();
                    sw.Stop();
                    saveMs.Add(sw.Elapsed.TotalMilliseconds);
                }
            }

            Assert.True(fishCaught > 0, "Expected bot 0 to complete fishing catches during M3b soak.");
            Assert.True(w.Seal.SardinesGiven >= 10, "Expected Spinning Seal sardines >= 10.");
            Assert.Contains(5, w.Seal.ClaimedMilestones);
            Assert.Contains(10, w.Seal.ClaimedMilestones);
            Assert.Contains("ammonite_fossil", w.Museum.DonatedIds);
            Assert.Contains("chicken", w.UnlockedLivestock);
            Assert.Equal("mountain_goat", MountRules.GetMounted(players[2]));
            Assert.True(LivestockSystem.CountInPen(w, coop.Id.Value) <= LivestockSystem.GetPenCapacity(w, Db, coop),
                "Livestock count in coop must never exceed pen capacity.");
            Assert.Empty(host.Logistics.CheckInvariants(w));

            expectedLivestockCount = LivestockSystem.All(w).Count();
            expectedSealSardines = w.Seal.SardinesGiven;
            expectedMuseumCount = w.Museum.DonatedIds.Count;

            Assert.Equal(4, server.ConnectedPlayers);
            Assert.Equal(0, server.MalformedPackets);
            Assert.Equal(0, server.RejectedHandshakes);
            Assert.All(clients, c => Assert.Equal(0, c.MalformedPackets));

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var endMem = GC.GetTotalMemory(true);
            Assert.True(endMem - baselineMem < 48L * 1024 * 1024, $"managed heap grew {(endMem - baselineMem) / 1024 / 1024} MB");

            tickMs.Sort();
            var p50 = tickMs[tickMs.Count / 2];
            var p99 = tickMs[(int)(tickMs.Count * 0.99)];
            var max = tickMs[^1];
            output.WriteLine($"M3b Île 1 soak ({tickMs.Count} ticks): p50 {p50:F3} ms, p99 {p99:F3} ms, max {max:F2} ms; saves {saveMs.Count} (max {saveMs.Max():F1} ms); fish={fishCaught}, livestock={expectedLivestockCount}");
            Assert.True(p99 < 25, $"M3b soak p99 tick time {p99:F2} ms >= 25 ms");

            host.TrySave();
            foreach (var c in clients) c.Dispose();
            for (var i = 0; i < 5; i++) server.Tick1();
        }

        // ---- Restart from v8 save: verify M3b persisted state & zero saved transient insects
        using var reloaded = NewM3bHost();
        Assert.Equal(expectedSealSardines, reloaded.World.Seal.SardinesGiven);
        Assert.Equal(expectedMuseumCount, reloaded.World.Museum.DonatedIds.Count);
        Assert.Contains("chicken", reloaded.World.UnlockedLivestock);
        Assert.Equal(expectedLivestockCount, LivestockSystem.All(reloaded.World).Count());
        Assert.Empty(reloaded.World.TransientInsects);
    }

    private Dictionary<int, (int X, int Y, int Seeds)>? _restartExpect;
}
