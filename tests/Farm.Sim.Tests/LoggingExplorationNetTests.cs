using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

public sealed class LoggingExplorationNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World;
        public readonly LogisticsEngine Engine;
        public readonly GameServer Server;
        public readonly GameClient Client;
        private readonly List<GameClient> _clients = [];

        public Rig(
            List<ItemStack>? startingItems = null,
            Action<World>? prep = null,
            ulong seed = 42UL,
            bool island = false,
            int maxFarmObjects = 512,
            int maxStations = 64)
        {
            World = new World { Seed = seed };
            World.Clock.Restore(1, WorldClock.DayBandStartTick, 0);
            if (island) IslandGenerator.Generate(World, seed);
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Engine = new LogisticsEngine(Db, farming);
            Engine.Install(loop);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions
            {
                StartingItems = startingItems ?? [],
                StartingTreasury = 500,
                MaxFarmObjects = maxFarmObjects,
                MaxStations = maxStations,
            });
            Client = ConnectClient("client-secret-number-0227-player1", "P1");
        }

        public GameClient ConnectClient(string secret, string name)
        {
            var c = new GameClient(Net.CreateClient(), Db.Hash, secret, name);
            _clients.Add(c);
            for (var i = 0; i < 40 && c.State != ClientState.Connected; i++) Step();
            Step(4);
            return c;
        }

        public Entity Player(int slot = 0) =>
            World.Entities.Single(e => e.Kind == "player" && e.Data?["slot"]?.GetValue<int>() == slot);

        public void MovePlayerTo(int tileX, int tileY, GameClient? client = null)
        {
            client ??= Client;
            var bed = World.Spawn(Farm.Sim.Construction.Beds.EntityKind, null, tileX, tileY);
            var ack = Do(new RespawnIntent(), client);
            Assert.Equal(CommandStatus.Ok, ack.Status);
            World.RemoveEntity(bed.Id);
            Step(4);
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                foreach (var c in _clients) c.Poll();
            }
        }

        public CommandAck Do(Intent intent, GameClient? client = null)
        {
            client ??= Client;
            var seq = client.Send(intent);
            for (var i = 0; i < 40 && !client.Acks.ContainsKey(seq); i++) Step();
            return client.Acks[seq];
        }

        public static ushort ReplicatedTileKind(GameClient c, int tx, int ty)
        {
            var cc = ChunkCoord.FromTile(tx, ty);
            Assert.True(c.Chunks.TryGetValue(cc, out var chunk), $"Chunk {cc} not replicated.");
            var idx = (ty % WorldConstants.ChunkSize) * WorldConstants.ChunkSize + (tx % WorldConstants.ChunkSize);
            return chunk.Cells[idx].Kind;
        }
    }

    [Fact]
    public void StationLocks_SawmillCharcoalKiln_AndSapTapperRefusedAsStation()
    {
        var rig = new Rig(
            startingItems: [new("plank", 4), new("copper_bar", 1)],
            prep: w => ResourceNodes.Spawn(w, Db, "tree", 131, 128));

        // Sawmill locked at logging L1, unlocked at L2 (100 XP)
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "sawmill", X = 129, Y = 129 }).Status);
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Logging, 100);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceStationIntent { Def = "sawmill", X = 129, Y = 129 }).Status);

        // Charcoal kiln locked at logging L2, unlocked at L6 (1000 XP total)
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceStationIntent { Def = "charcoal_kiln", X = 125, Y = 129 }).Status);
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Logging, 900);
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceStationIntent { Def = "charcoal_kiln", X = 125, Y = 129 }).Status);

        // Sap tapper is ALWAYS rejected via PlaceStationIntent even at L8
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Logging, 900); // 1900 XP = L8
        var asStation = rig.Do(new PlaceStationIntent { Def = "sap_tapper", X = 130, Y = 128 });
        Assert.Equal(CommandStatus.Rejected, asStation.Status);
        Assert.Contains("farm object", asStation.Error, StringComparison.OrdinalIgnoreCase);

        // Sap tapper succeeds via PlaceFarmObjectIntent next to tree
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "sap_tapper", X = 130, Y = 128 }).Status);
        rig.Step(4);
        Assert.Contains(rig.Client.Stations, st => st.Def == "sap_tapper" && st.X == 130 && st.Y == 128);
    }

    [Fact]
    public void BridgePlacement_IgnoresMaxFarmObjects_ReplicatesToBothClients_AndPredictorCrossesWithoutCorrection()
    {
        var rig = new Rig(
            startingItems: [new("plank", 6)],
            prep: w =>
            {
                for (var y = 120; y <= 140; y++)
                    for (var x = 130; x <= 132; x++)
                        w.SetTile(x, y, new Tile(TerrainKinds.River, 0));
            },
            maxFarmObjects: 0);

        var p2 = rig.ConnectClient("client-secret-number-0227-player2", "P2");

        // Locked at logging L1
        Assert.Equal(CommandStatus.Rejected, rig.Do(new PlaceFarmObjectIntent { Def = "bridge", X = 130, Y = 128 }).Status);

        // Unlock logging L4 (450 XP)
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Logging, 450);

        // Place 3 bridge tiles even with maxFarmObjects == 0
        for (var x = 130; x <= 132; x++)
        {
            rig.MovePlayerTo(x - 1, 128);
            Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "bridge", X = x, Y = 128 }).Status);
        }
        rig.Step(5);

        // Both clients see Bridge tiles
        for (var x = 130; x <= 132; x++)
        {
            Assert.Equal(TerrainKinds.Bridge, Rig.ReplicatedTileKind(rig.Client, x, 128));
            Assert.Equal(TerrainKinds.Bridge, Rig.ReplicatedTileKind(p2, x, 128));
        }

        // Cannot remove a bridge
        Assert.Equal(CommandStatus.Rejected, rig.Do(new RemoveFarmObjectIntent { Id = 999999 }).Status);

        // MovementPredictor using client replicated chunks crosses cleanly without server correction
        rig.MovePlayerTo(129, 128);
        bool ClientPassable(int tx, int ty)
        {
            var cc = ChunkCoord.FromTile(tx, ty);
            if (!rig.Client.Chunks.TryGetValue(cc, out var ch)) return true;
            var idx = (ty % WorldConstants.ChunkSize) * WorldConstants.ChunkSize + (tx % WorldConstants.ChunkSize);
            return Db.IsWalkable(ch.Cells[idx].Kind);
        }

        var predictor = new MovementPredictor(20, passable: ClientPassable);
        predictor.Reset(rig.Client.X, rig.Client.Y);
        rig.Client.SnapshotReceived += _ => predictor.Reconcile(rig.Client.X, rig.Client.Y, rig.Client.LastProcessedMoveSeq);

        for (var i = 0; i < 30; i++)
        {
            var seq = rig.Client.SendMove(1, 0);
            predictor.Apply(seq, 1, 0);
            rig.Step();
        }
        rig.Step(5);

        Assert.True(rig.Client.X >= 133 * WorldConstants.SubTile, $"Expected player to cross bridge, X={rig.Client.X}");
        Assert.Equal(0.0, predictor.MaxCorrection);
    }

    [Fact]
    public void OpenShortcut_ChecksErrorsMasteryRange_GrantsXp_AndReplicatesToBothClients()
    {
        var rig = new Rig(seed: 42UL, island: true);
        var p2 = rig.ConnectClient("client-secret-number-0227-player2", "P2");
        var fallenLog = IslandShortcuts.For(42UL)[0]; // (42,170), (43,170), (44,170)

        // Unknown shortcut -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new OpenShortcutIntent { Id = "no_such" }).Status);

        // Too far away -> Rejected
        Assert.Equal(CommandStatus.Rejected, rig.Do(new OpenShortcutIntent { Id = fallenLog.Id }).Status);

        // Move both players next to fallen log
        rig.MovePlayerTo(41, 170, rig.Client);
        rig.MovePlayerTo(41, 170, p2);

        // Exploration L1 -> Rejected
        var locked = rig.Do(new OpenShortcutIntent { Id = fallenLog.Id });
        Assert.Equal(CommandStatus.Rejected, locked.Status);
        Assert.Contains("level 4", locked.Error, StringComparison.OrdinalIgnoreCase);

        // Unlock Exploration L4 (450 XP)
        PlayerMasteries.AddXp(Db, rig.Player(0), MasteryIds.Exploration, 450);
        var xpBefore = PlayerMasteries.GetXp(rig.Player(0), MasteryIds.Exploration);

        Assert.Equal(CommandStatus.Ok, rig.Do(new OpenShortcutIntent { Id = fallenLog.Id }).Status);
        rig.Step(5);

        // Grants 40 exploration XP
        Assert.Equal(xpBefore + 40, PlayerMasteries.GetXp(rig.Player(0), MasteryIds.Exploration));

        // Second attempt -> Rejected (already open)
        Assert.Equal(CommandStatus.Rejected, rig.Do(new OpenShortcutIntent { Id = fallenLog.Id }).Status);

        // Both clients see Bridge tiles and Open == true in Shortcuts
        foreach (var (tx, ty) in fallenLog.Tiles)
        {
            Assert.Equal(TerrainKinds.Bridge, Rig.ReplicatedTileKind(rig.Client, tx, ty));
            Assert.Equal(TerrainKinds.Bridge, Rig.ReplicatedTileKind(p2, tx, ty));
        }
        Assert.Contains(rig.Client.Shortcuts, s => s.Id == fallenLog.Id && s.Open);
        Assert.Contains(p2.Shortcuts, s => s.Id == fallenLog.Id && s.Open);

        // Player 2 (still exploration L1) can walk across the opened shortcut
        var p2StartX = p2.X;
        for (var i = 0; i < 30; i++)
        {
            p2.SendMove(1, 0);
            rig.Step();
        }
        Assert.True(p2.X > 44 * WorldConstants.SubTile, $"Expected teammate to cross opened shortcut (start={p2StartX}, end={p2.X}).");
    }

    [Fact]
    public void LogisticsWorker_HaulsAcrossRiverAfterBridgeBuilt_AndCraftsPlanksAndCoal()
    {
        Entity sawmill = null!;
        Entity kiln = null!;
        var rig = new Rig(
            startingItems: [new("plank", 6)],
            prep: w =>
            {
                for (var y = 0; y < WorldConstants.WorldSizeTiles; y++)
                    for (var x = 132; x <= 134; x++)
                        w.SetTile(x, y, new Tile(TerrainKinds.River, 0));

                // West side: stockpile with wood + sawmill + charcoal kiln + treant (mill, haul) + cobble_golem (smelt, haul)
                var westStock = Stockpiles.Create(w, Db, 126, 126, 2, 2)!;
                var wst = Stockpiles.GetState(westStock);
                wst.Items.Add(Db, "wood", 20);
                Stockpiles.SetState(westStock, wst);

                sawmill = Workstations.Place(w, Db, "sawmill", 129, 126)!;
                kiln = Workstations.Place(w, Db, "charcoal_kiln", 129, 129)!;

                Workers.Spawn(w, Db, "treant", 128, 127);
                Workers.Spawn(w, Db, "cobble_golem", 128, 130);

                // East side (across the river): high-priority stockpile accepting planks and coal
                var eastStock = Stockpiles.Create(w, Db, 136, 127, 2, 2)!;
                var est = Stockpiles.GetState(eastStock);
                est.Priority = 9;
                est.Filter.AllowTags = ["material"];
                Stockpiles.SetState(eastStock, est);
            });

        Assert.Equal(CommandStatus.Ok, rig.Do(new AddBillIntent { StationId = sawmill.Id.Value, Recipe = "saw_plank", Mode = BillModes.DoN, Target = 1 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new AddBillIntent { StationId = kiln.Id.Value, Recipe = "burn_coal", Mode = BillModes.DoN, Target = 1 }).Status);

        // Tick before bridge: workers craft plank and coal on west side, east stockpile unreachable (still 0)
        rig.Step(400);

        var east = Stockpiles.All(rig.World).Single(s => s.X == 136);
        var west = Stockpiles.All(rig.World).Single(s => s.X == 126);
        var totalPlanksBefore = Stockpiles.GetState(west).Items.Count("plank")
            + Workstations.All(rig.World).Where(e => e.Def == "sawmill").Sum(e => Workstations.GetState(e).Output.Count("plank"));
        var totalCoalBefore = Stockpiles.GetState(west).Items.Count("coal")
            + Workstations.All(rig.World).Where(e => e.Def == "charcoal_kiln").Sum(e => Workstations.GetState(e).Output.Count("coal"));
        Assert.True(totalPlanksBefore >= 1, $"Expected worker to saw planks on sawmill (got {totalPlanksBefore}).");
        Assert.True(totalCoalBefore >= 2, $"Expected worker to burn coal on charcoal_kiln (got {totalCoalBefore}).");
        Assert.Equal(0, Stockpiles.GetState(east).Items.Total);

        // Now player unlocks logging L4 and places a 3-tile bridge across the river at y = 128
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Logging, 450);
        for (var x = 132; x <= 134; x++)
        {
            rig.MovePlayerTo(x - 1, 128);
            Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "bridge", X = x, Y = 128 }).Status);
        }

        // Tick after bridge: workers resume/pick up haul jobs across the bridge to the high-priority east stockpile
        rig.Step(900);

        var eastItems = Stockpiles.GetState(east).Items;
        Assert.True(eastItems.Count("plank") >= 1 && eastItems.Count("coal") >= 1,
            $"Expected workers to haul both planks and coal across the newly built bridge (plank={eastItems.Count("plank")}, coal={eastItems.Count("coal")}).");
    }

    [Fact]
    public void BridgePlacement_DoesNotBreakInFlightHaulJobOrReservations()
    {
        Entity worker = null!;
        Entity east = null!;
        var rig = new Rig(
            startingItems: [new("plank", 6)],
            prep: w =>
            {
                for (var y = 0; y < WorldConstants.WorldSizeTiles; y++)
                    for (var x = 132; x <= 134; x++)
                        w.SetTile(x, y, new Tile(TerrainKinds.River, 0));

                // Distant ford at y = 148 so the east stockpile is reachable by a long detour before the bridge is built.
                for (var x = 132; x <= 134; x++)
                    w.SetTile(x, 148, new Tile(TerrainKinds.Rock, 0));

                var westStock = Stockpiles.Create(w, Db, 126, 127, 2, 2)!;
                var wst = Stockpiles.GetState(westStock);
                wst.Items.Add(Db, "plank", 4);
                Stockpiles.SetState(westStock, wst);

                east = Stockpiles.Create(w, Db, 136, 127, 2, 2)!;
                var est = Stockpiles.GetState(east);
                est.Priority = 9;
                est.Filter.AllowTags = ["material"];
                Stockpiles.SetState(east, est);

                worker = Workers.Spawn(w, Db, "treant", 127, 127)!;
            });

        // Unlock logging L4 and position player near the river before the worker finishes the detour.
        PlayerMasteries.AddXp(Db, rig.Player(), MasteryIds.Logging, 450);
        rig.MovePlayerTo(131, 128);

        // Advance until the worker has picked up the haul job and is actively carrying planks toward the east stockpile.
        WorkerState? inFlight = null;
        for (var i = 0; i < 200; i++)
        {
            rig.Step();
            var st = Workers.GetState(worker);
            if (st.Job is { Kind: JobKind.Haul } && st.Carry is { Item: "plank", N: > 0 })
            {
                inFlight = st;
                break;
            }
        }
        Assert.NotNull(inFlight);
        var jobKeyBefore = inFlight!.Job!.Key;
        var carryBefore = inFlight.Carry!;
        var claimsBefore = inFlight.Job.Claims.ToList();
        Assert.NotEmpty(claimsBefore);
        foreach (var claim in claimsBefore)
            Assert.True(rig.Engine.Reservations.Get(claim.Key) >= claim.N, $"Expected claim {claim.Key} to be held before bridge placement.");

        // Place the 3 bridge tiles across the river while the haul is in flight.
        for (var x = 132; x <= 134; x++)
            Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceFarmObjectIntent { Def = "bridge", X = x, Y = 128 }).Status);

        // Immediately after placement: same job, same carried items, same reservations still held.
        var afterBridge = Workers.GetState(worker);
        Assert.NotNull(afterBridge.Job);
        Assert.Equal(jobKeyBefore, afterBridge.Job!.Key);
        Assert.Equal(carryBefore, afterBridge.Carry);
        foreach (var claim in claimsBefore)
            Assert.True(rig.Engine.Reservations.Get(claim.Key) >= claim.N, $"Expected claim {claim.Key} to remain held right after bridge placement.");

        // Advance until the full quantity is delivered to the east stockpile.
        for (var i = 0; i < 600 && (Stockpiles.GetState(east).Items.Count("plank") < 4 || Workers.GetState(worker).Job is not null); i++)
            rig.Step();

        Assert.Equal(4, Stockpiles.GetState(east).Items.Count("plank"));
        Assert.DoesNotContain(rig.World.Ledger, e => e.Kind == LedgerKinds.ItemLost);
        foreach (var claim in claimsBefore)
            Assert.Equal(0, rig.Engine.Reservations.Get(claim.Key));
        Assert.Empty(rig.Engine.Reservations.Held);
    }
}
