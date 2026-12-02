using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>Net layer over the in-memory transport: handshake, validation, replication, resync, solo (Step 5).</summary>
public sealed class NetTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    /// <summary>Default spawn (tile 128, centred) in sub-tile units.</summary>
    private const int Spawn = 128 * WorldConstants.SubTile + WorldConstants.SubTile / 2;

    private static string Secret(int i) => $"client-secret-number-{i:D4}-abcdef";

    private sealed class Rig : IDisposable
    {
        public readonly InMemoryNetwork Net;
        public readonly World World;
        public readonly GameServer Server;
        public readonly List<GameClient> Clients = [];
        public readonly List<InMemoryNetwork.InMemoryClientTransport> Raws = [];

        public Rig(ServerOptions? options = null, World? world = null, int latency = 0, double loss = 0, int jitter = 0, int seed = 7)
        {
            Net = new InMemoryNetwork(seed) { LatencyTicks = latency, UnreliableLoss = loss, JitterTicks = jitter };
            World = world ?? new World();
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(Net.Server, loop, Db, farming, options ?? Opts());
        }

        public static ServerOptions Opts(string? password = null) => new()
        {
            Password = password,
            StartingItems = [new ItemStack("wheat_seed", 5)],
        };

        /// <summary>A bare transport (no GameClient) for sending hand-crafted packets.</summary>
        public InMemoryNetwork.InMemoryClientTransport Raw()
        {
            var r = Net.CreateClient();
            Raws.Add(r);
            return r;
        }

        public GameClient Add(int i, string? hash = null, int? proto = null, string? password = null, string? secret = null)
        {
            var c = new GameClient(Net.CreateClient(), hash ?? Db.Hash, secret ?? Secret(i), $"P{i}", password, proto ?? ProtocolInfo.Version);
            Clients.Add(c);
            return c;
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                foreach (var c in Clients) c.Poll();
                foreach (var r in Raws) r.Poll();
            }
        }

        /// <summary>Steps until every client is Connected or Rejected/Disconnected.</summary>
        public void Settle(int max = 40)
        {
            for (var i = 0; i < max && Clients.Any(c => c.State is ClientState.Connecting or ClientState.Handshaking); i++) Step();
        }

        /// <summary>Holds a direction for <paramref name="ticks"/> ticks (one MoveInput per tick, like a real client).</summary>
        public void Walk(GameClient c, int dx, int dy, int ticks)
        {
            for (var i = 0; i < ticks; i++) { c.SendMove(dx, dy); Step(); }
        }

        public CommandAck Do(GameClient c, Intent intent, int max = 40)
        {
            var seq = c.Send(intent);
            for (var i = 0; i < max && !c.Acks.ContainsKey(seq); i++) Step();
            return c.Acks[seq];
        }

        public void Dispose() { foreach (var c in Clients) c.Dispose(); Server.Dispose(); }
    }

    // ---------------------------------------------------------------- handshake

    [Fact]
    public void Handshake_Succeeds_AndGrantsSlotAndStartingItems()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        Assert.Equal(ClientState.Connected, c.State);
        Assert.Equal(0, c.Slot);
        Assert.Equal(20, c.TickRateHz);
        rig.Step(2);
        Assert.Equal(5, c.Inventory["wheat_seed"]);
    }

    [Fact]
    public void Handshake_RejectsProtocolMismatch_WithReadableMessage()
    {
        using var rig = new Rig();
        var c = rig.Add(1, proto: ProtocolInfo.Version + 1);
        rig.Settle();
        Assert.Equal(ClientState.Rejected, c.State);
        Assert.Equal(RejectReason.ProtocolMismatch, c.Rejection!.Reason);
        Assert.Contains("mismatch", c.Rejection.Message);
        Assert.Equal(0, rig.Server.ConnectedPlayers);
        Assert.DoesNotContain(rig.World.Entities, e => e.Kind == GameServer.PlayerKind); // no character created for a rejected peer
    }

    [Fact]
    public void Handshake_RejectsContentHashMismatch()
    {
        using var rig = new Rig();
        var c = rig.Add(1, hash: "deadbeef");
        rig.Settle();
        Assert.Equal(ClientState.Rejected, c.State);
        Assert.Equal(RejectReason.ContentMismatch, c.Rejection!.Reason);
        Assert.False(string.IsNullOrWhiteSpace(c.Rejection.Message));
    }

    [Fact]
    public void Handshake_PasswordRequiredWhenSet()
    {
        using var rig = new Rig(Rig.Opts("hunter2"));
        var bad = rig.Add(1, password: "nope");
        var none = rig.Add(2);
        var good = rig.Add(3, password: "hunter2");
        rig.Settle();
        Assert.Equal(RejectReason.BadPassword, bad.Rejection!.Reason);
        Assert.Equal(RejectReason.BadPassword, none.Rejection!.Reason);
        Assert.Equal(ClientState.Connected, good.State);
    }

    [Fact]
    public void Handshake_CapsAtFourPlayers_AndRejectsDuplicateIdentity()
    {
        using var rig = new Rig();
        var four = Enumerable.Range(1, 4).Select(i => rig.Add(i)).ToList();
        rig.Settle();
        Assert.All(four, c => Assert.Equal(ClientState.Connected, c.State));
        Assert.Equal([0, 1, 2, 3], four.Select(c => c.Slot).OrderBy(s => s));

        var fifth = rig.Add(5);
        var dup = rig.Add(1); // same secret as client 1
        rig.Settle();
        Assert.Equal(RejectReason.ServerFull, fifth.Rejection!.Reason);
        Assert.Equal(RejectReason.DuplicateIdentity, dup.Rejection!.Reason);
        Assert.Equal(4, rig.Server.ConnectedPlayers);
    }

    [Fact]
    public void KnownIdentity_ReconnectsToSameCharacter_EvenWhenServerFull()
    {
        using var rig = new Rig();
        var clients = Enumerable.Range(1, 4).Select(i => rig.Add(i)).ToList();
        rig.Settle();
        rig.Walk(clients[2], 1, 0, 8); // 8 ticks x 4 sub-tile units
        var slot = clients[2].Slot;
        clients[2].Dispose();
        rig.Step(3);
        Assert.Equal(3, rig.Server.ConnectedPlayers);

        var back = rig.Add(3);
        rig.Settle();
        Assert.Equal(ClientState.Connected, back.State);
        Assert.Equal(slot, back.Slot);
        Assert.Equal(Spawn + 32, back.X); // position restored from the server-side character
    }

    [Fact]
    public void ServerStoresOnlyAHashOfTheClientSecret()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        var p = rig.World.Entities.Single(e => e.Kind == GameServer.PlayerKind);
        Assert.DoesNotContain(Secret(1), p.Data!.ToJsonString());
        Assert.Contains(GameServer.HashIdentity(Secret(1)), p.Data.ToJsonString());
    }

    [Fact]
    public void Handshake_TimesOutSilentPeers()
    {
        using var rig = new Rig(Rig.Opts() with { HandshakeTimeoutTicks = 10 });
        var raw = rig.Raw();
        rig.Step(3);
        Assert.True(raw.IsConnected);
        rig.Step(30);
        Assert.False(raw.IsConnected);
        Assert.Equal(1, rig.Server.RejectedHandshakes);
    }

    // ---------------------------------------------------------------- hostile peers

    [Fact]
    public void GarbagePackets_DropThePeer_NotTheServer()
    {
        using var rig = new Rig();
        var good = rig.Add(1);
        var raw = rig.Raw();
        rig.Settle();
        rig.Step(2);
        raw.Send([0xC1], true);
        rig.Step(3);
        Assert.False(raw.IsConnected);
        Assert.Equal(1, rig.Server.MalformedPackets);
        Assert.Equal(ClientState.Connected, good.State);
        rig.Walk(good, 0, 1, 3);
        Assert.Equal(Spawn + 12, good.Y);
    }

    [Fact]
    public void CommandBeforeHandshake_AndOversizePackets_AreDropped()
    {
        using var rig = new Rig();
        var a = rig.Raw();
        var b = rig.Raw();
        rig.Step(2);
        a.Send(new CommandMsg { ClientSeq = 1, Command = new TillIntent { X = 129, Y = 128 } }.Serialize(), true);
        b.Send(new byte[5000], true);
        rig.Step(3);
        Assert.False(a.IsConnected);
        Assert.False(b.IsConnected);
        Assert.Equal(2, rig.Server.MalformedPackets);
    }

    [Fact]
    public void ServerToClientMessages_FromAClient_AreProtocolViolations()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        var raw = rig.Clients[0];
        Assert.Equal(ClientState.Connected, raw.State);
        var forged = rig.Raw();
        rig.Step(2);
        forged.Send(new Hello { ContentHash = Db.Hash, ClientSecret = Secret(9) }.Serialize(), true);
        rig.Step(3);
        forged.Send(new ChunkUnload { ChunkX = 0, ChunkY = 0 }.Serialize(), true);
        rig.Step(3);
        Assert.False(forged.IsConnected);
        Assert.Equal(1, rig.Server.MalformedPackets);
    }

    [Fact]
    public void NetMessage_CorruptedBytes_NeverThrow()
    {
        var samples = new NetMessage[]
        {
            new Hello { ContentHash = "abc", ClientSecret = Secret(1), DisplayName = "x" },
            new CommandMsg { ClientSeq = 3, Command = new PlantIntent { X = 1, Y = 2, CropId = "wheat" } },
            new ChunkDelta { Tiles = [new TileChange { Index = 3, Kind = 1, Flags = 2 }], Crops = [new CropChange { Index = 4, Crop = new CropEntry { CropId = "wheat" } }] },
        };
        var rng = new Random(99);
        foreach (var m in samples)
        {
            var good = m.Serialize();
            Assert.True(NetMessage.TryDecode(good, out var back));
            Assert.Equal(m.GetType(), back!.GetType());
            for (var i = 0; i < 1500; i++)
            {
                var bad = (byte[])good.Clone();
                bad[rng.Next(bad.Length)] = (byte)rng.Next(256);
                if (rng.Next(3) == 0) Array.Resize(ref bad, rng.Next(bad.Length));
                NetMessage.TryDecode(bad, out _); // must not throw
            }
        }
    }

    // ---------------------------------------------------------------- command validation

    [Fact]
    public void Commands_AreValidatedServerSide()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();

        Assert.Equal(CommandStatus.Rejected, rig.Do(c, new TillIntent { X = 200, Y = 200 }).Status); // too far
        Assert.Equal(CommandStatus.Invalid, rig.Do(c, new TillIntent { X = -1, Y = 0 }).Status);   // out of bounds
        Assert.Equal(CommandStatus.Invalid, rig.Do(c, new PlantIntent { X = 129, Y = 128, CropId = "nope" }).Status);
        var noTill = rig.Do(c, new PlantIntent { X = 129, Y = 128, CropId = "wheat" });             // not tilled
        Assert.Equal(CommandStatus.Rejected, noTill.Status);
        Assert.Equal(nameof(FarmError.NotTilled), noTill.Error);
        rig.Step(2);
        Assert.Equal(5, c.Inventory["wheat_seed"]); // seed not consumed on failure
        Assert.Equal(CommandStatus.Ok, rig.Do(c, new TillIntent { X = 129, Y = 128 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(c, new TillIntent { X = 129, Y = 128 }).Status); // already tilled
    }

    [Fact]
    public void Movement_SpeedIsCapped_EvenWhenInputsAreFlooded()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(2);
        var start = c.X;
        for (var i = 0; i < 200; i++) c.SendMove(1, 0); // hundreds of inputs at once
        rig.Step(20);
        // 5 tiles/s = 4 units/tick; at most one input is consumed per tick, the rest are dropped.
        Assert.True(c.X - start <= 20 * 4, $"moved {c.X - start} units in 20 ticks");
        Assert.True(c.X > start);
    }

    [Fact]
    public void Movement_RunsAtConfiguredSpeed()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(2);
        rig.Walk(c, 1, 0, 20); // one second
        Assert.Equal(Spawn + 5 * WorldConstants.SubTile, c.X);
        Assert.Equal(Spawn, c.Y);
        Assert.Equal(133, c.TileX);
    }

    [Fact]
    public void Movement_DiagonalIsNotFaster()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        var d = rig.Add(2);
        rig.Settle();
        rig.Step(2);
        var (cx, cy, dx0, dy0) = (c.X, c.Y, d.X, d.Y);
        for (var i = 0; i < 40; i++) { c.SendMove(1, 1); d.SendMove(1, 0); rig.Step(); }
        double diag = Math.Sqrt(Math.Pow(c.X - cx, 2) + Math.Pow(c.Y - cy, 2));
        double straight = d.X - dx0;
        Assert.InRange(diag, straight - 2, straight + 2); // same speed within fixed-point rounding
        Assert.True(c.X - cx < straight); // each axis slower than straight-line
    }

    [Fact]
    public void Movement_IsClampedToWorldBounds()
    {
        using var rig = new Rig(Rig.Opts() with { SpawnX = 0, SpawnY = 255 });
        var c = rig.Add(1);
        rig.Settle();
        rig.Walk(c, -1, 1, 60);
        Assert.Equal(0, c.X);
        Assert.Equal(WorldConstants.WorldSizeSubTiles - 1, c.Y);
        rig.Walk(c, 1, -1, 5);
        Assert.True(c.X > 0 && c.Y < WorldConstants.WorldSizeSubTiles - 1);
    }

    [Fact]
    public void Movement_EchoesLastProcessedSeq_InSnapshots_AndIgnoresReplays()
    {
        using var rig = new Rig(latency: 1);
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(4);
        uint last = 0;
        for (var i = 0; i < 6; i++) { last = c.SendMove(1, 0); rig.Step(); }
        rig.Step(10);
        Assert.Equal(last, c.LastProcessedMoveSeq);
        var x = c.X;
        c.SendMessage(new MoveInput { Seq = 2, DirX = 1 }); // replayed old seq
        rig.Step(6);
        Assert.Equal(x, c.X);
        c.SendMessage(new MoveInput { Seq = last + 1, DirX = 2 }); // illegal direction: protocol violation
        rig.Step(6);
        Assert.Equal(ClientState.Disconnected, c.State);
    }

    [Fact]
    public void CommandFlood_IsRateLimited()
    {
        using var rig = new Rig(Rig.Opts() with { MaxCommandsPerTick = 4 });
        var c = rig.Add(1);
        rig.Settle();
        var seqs = Enumerable.Range(0, 20).Select(_ => c.Send(new TillIntent { X = 129, Y = 128 })).ToList();
        rig.Step(5);
        Assert.Equal(16, seqs.Count(s => c.Acks[s].Status == CommandStatus.RateLimited));
    }

    [Fact]
    public void Farming_RoundTrip_ConsumesSeedAndYieldsHarvest()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        Assert.Equal(CommandStatus.Ok, rig.Do(c, new TillIntent { X = 129, Y = 128 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(c, new PlantIntent { X = 129, Y = 128, CropId = "wheat" }).Status);
        rig.Step(2);
        Assert.Equal(4, c.Inventory["wheat_seed"]);
        Assert.Equal(CommandStatus.Ok, rig.Do(c, new WaterIntent { X = 129, Y = 128 }).Status);
        Assert.Equal(CommandStatus.Rejected, rig.Do(c, new HarvestIntent { X = 129, Y = 128 }).Status); // not ripe
    }

    // ---------------------------------------------------------------- replication

    private static ReplicatedChunk Truth(World w, ChunkCoord c)
    {
        w.TryGetChunk(c, out var chunk);
        return ReplicatedChunk.From(chunk, Db);
    }

    private static void AssertConverged(Rig rig, GameClient c)
    {
        Assert.NotEmpty(c.Chunks);
        foreach (var (coord, replica) in c.Chunks)
            Assert.True(Truth(rig.World, coord).ContentEquals(replica), $"chunk {coord} diverged");
    }

    [Fact]
    public void Join_SendsFullInterestArea_ThenDeltasReachOtherClients()
    {
        using var rig = new Rig(latency: 2);
        var a = rig.Add(1);
        var b = rig.Add(2);
        rig.Settle();
        rig.Step(10);
        Assert.Equal(25, a.Chunks.Count); // 5x5 chunk interest
        AssertConverged(rig, b);

        Assert.Equal(CommandStatus.Ok, rig.Do(a, new TillIntent { X = 130, Y = 129 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(a, new PlantIntent { X = 130, Y = 129, CropId = "wheat" }).Status);
        rig.Step(10);
        var chunk = b.Chunks[ChunkCoord.FromTile(130, 129)];
        var idx = (129 % 16) * 16 + 130 % 16;
        Assert.True(chunk.Cells[idx].Tilled);
        Assert.Equal("wheat", chunk.Crops[idx].CropId);
        AssertConverged(rig, a);
        AssertConverged(rig, b);
    }

    [Fact]
    public void Replication_ConvergesUnderLatencyJitterAndLoss_With4Clients()
    {
        using var rig = new Rig(latency: 3, loss: 0.3, jitter: 3);
        var clients = Enumerable.Range(1, 4).Select(i => rig.Add(i)).ToList();
        rig.Settle();
        rig.Step(20);
        var rng = new Random(5);
        for (var round = 0; round < 40; round++)
        {
            var c = clients[rng.Next(4)];
            var x = 128 + rng.Next(-1, 3); var y = 128 + rng.Next(-1, 3);
            c.Send(new TillIntent { X = x, Y = y });
            c.Send(new PlantIntent { X = x, Y = y, CropId = "wheat" });
            c.Send(new WaterIntent { X = x, Y = y });
            c.SendMove(rng.Next(-1, 2), rng.Next(-1, 2));
            rig.Step(3);
        }
        rig.Step(60); // drain
        foreach (var c in clients) AssertConverged(rig, c);
    }

    [Fact]
    public void EntitySnapshots_AreUnreliable_NewestWins_AndSurviveLoss()
    {
        using var rig = new Rig(latency: 1, loss: 0.5, jitter: 4);
        var a = rig.Add(1);
        var b = rig.Add(2);
        rig.Settle();
        for (var i = 0; i < 18; i++) { a.SendMove(1, 0); rig.Step(); }
        rig.Step(60);
        Assert.Equal(Spawn + 72, a.X);
        var seenByB = b.Players.Single(p => p.Slot == a.Slot);
        Assert.Equal(Spawn + 72, seenByB.X);
        Assert.Equal("P1", seenByB.Name);
    }

    [Fact]
    public void Interest_FollowsThePlayer_AndUnloadsFarChunks()
    {
        var opts = Rig.Opts() with { SpawnX = 8, SpawnY = 8, InterestRadius = 1 };
        using var rig = new Rig(opts);
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(3);
        Assert.Equal(4, c.Chunks.Count); // corner: chunks (0..1, 0..1)
        rig.Walk(c, 1, 0, 128); // 32 tiles
        rig.Step(5);
        Assert.False(c.Chunks.ContainsKey(new ChunkCoord(0, 0)));
        Assert.True(c.Chunks.ContainsKey(new ChunkCoord(3, 0)));
        AssertConverged(rig, c);
    }

    [Fact]
    public void Interest_OutOfRangeChanges_AreNotSent()
    {
        using var rig = new Rig(Rig.Opts() with { SpawnX = 8, SpawnY = 8, InterestRadius = 1 });
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(3);
        rig.World.SetTile(200, 200, new Tile(3, Tile.TilledFlag)); // world change far from the player
        rig.Step(5);
        Assert.False(c.Chunks.ContainsKey(ChunkCoord.FromTile(200, 200)));
        rig.World.SetTile(20, 20, new Tile(3, 0));                 // in interest
        rig.Step(3);
        Assert.Equal(3, c.Chunks[new ChunkCoord(1, 1)].Cells[4 * 16 + 4].Kind);
    }

    [Fact]
    public void ChunkRevision_BumpsOnTileAndCropChanges_ButNotOnReads()
    {
        var chunk = new Chunk();
        var r0 = chunk.Revision;
        _ = chunk.Get(0, 0);
        Assert.Equal(r0, chunk.Revision);
        chunk.Set(1, 1, new Tile(1, 0));
        var r1 = chunk.Revision;
        Assert.True(r1 > r0);
        chunk.SetCrop(2, 2, new CropState("wheat", 0, 0));
        var r2 = chunk.Revision;
        Assert.True(r2 > r1);
        Assert.False(chunk.RemoveCrop(9, 9));
        Assert.Equal(r2, chunk.Revision);
        Assert.True(chunk.RemoveCrop(2, 2));
        Assert.True(chunk.Revision > r2);
        Assert.NotEqual(new Chunk().Revision, new Chunk().Revision);
    }

    // ---------------------------------------------------------------- resync

    [Fact]
    public void LostDelta_IsDetectedByVersionGap_AndRepairedByResync()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(5);
        var drop = true;
        rig.Net.DropFilter = (toServer, _, payload) =>
            !toServer && drop && NetMessage.TryDecode(payload, out var m) && m is ChunkDelta;

        rig.World.SetTile(130, 130, new Tile(4, 0));
        rig.Step(3);                       // this delta is lost in transit
        Assert.NotEqual(4, c.Chunks[ChunkCoord.FromTile(130, 130)].Cells[(130 % 16) * 16 + 130 % 16].Kind);
        drop = false;

        rig.World.SetTile(131, 130, new Tile(5, 0)); // next delta arrives but its version skips one
        rig.Step(30);
        Assert.True(c.ResyncsRequested >= 1);
        AssertConverged(rig, c);
    }

    [Fact]
    public void ExplicitResync_RepairsACorruptedReplica_AndIsRateLimited()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(5);
        var coord = ChunkCoord.FromTile(128, 128);
        c.Chunks[coord].Cells[0] = new Tile(9, 9);          // local corruption
        c.RequestResync(coord);
        rig.Step(5);
        AssertConverged(rig, c);

        // Flooding resync requests must not make the server resend repeatedly.
        var fulls = 0;
        rig.Net.DropFilter = (toServer, _, p) => { if (!toServer && NetMessage.TryDecode(p, out var m) && m is ChunkFull) fulls++; return false; };
        for (var i = 0; i < 20; i++) c.SendMessage(new ResyncRequest { ChunkX = coord.X, ChunkY = coord.Y });
        rig.Step(3);
        Assert.True(fulls <= 1, $"got {fulls} full snapshots");
        Assert.Equal(0, rig.Server.MalformedPackets); // (a client may not send ResyncRequest via Send(Intent), but via transport it is legal)
    }

    [Fact]
    public void FullResync_RestoresEveryChunk()
    {
        using var rig = new Rig();
        var c = rig.Add(1);
        rig.Settle();
        rig.Step(5);
        foreach (var r in c.Chunks.Values) r.Cells[5] = new Tile(7, 7);
        c.RequestFullResync();
        rig.Step(5);
        AssertConverged(rig, c);
    }

    // ---------------------------------------------------------------- solo & persistence

    [Fact]
    public void Solo_RunsEntirelyThroughTheServer_OverInMemoryTransport()
    {
        var world = new World();
        using var solo = new SoloHost(world, Db, Secret(1), "Solo", Rig.Opts());
        for (var i = 0; i < 20 && solo.Client.State != ClientState.Connected; i++) solo.Step();
        Assert.Equal(ClientState.Connected, solo.Client.State);
        Assert.Equal(1, solo.Server.ConnectedPlayers);

        // The client has no World handle: everything below goes as intents over the transport.
        var seq = solo.Client.Send(new TillIntent { X = 128, Y = 129 });
        for (var i = 0; i < 10; i++) solo.Step();
        Assert.Equal(CommandStatus.Ok, solo.Client.Acks[seq].Status);
        Assert.True(world.GetTile(128, 129).Tilled);
        Assert.True(solo.Client.Chunks[ChunkCoord.FromTile(128, 129)].Cells[(129 % 16) * 16 + 128 % 16].Tilled);
    }

    [Fact]
    public void Solo_PumpDrivesRealTimeTicks()
    {
        using var solo = new SoloHost(new World(), Db, Secret(1), "Solo");
        for (var i = 0; i < 20; i++) solo.Pump(TimeSpan.FromMilliseconds(50));
        Assert.Equal(ClientState.Connected, solo.Client.State);
        Assert.Equal(20, solo.Server.Tick);
    }

    [Fact]
    public void Identity_Persists_ThroughSaveAndReload()
    {
        var path = Path.Combine(_dir, "save");
        int slot;
        {
            using var rig = new Rig();
            var c = rig.Add(1);
            rig.Add(2);
            rig.Settle();
            rig.Do(c, new TillIntent { X = 129, Y = 128 });
            rig.Do(c, new PlantIntent { X = 129, Y = 128, CropId = "wheat" });
            rig.Walk(c, 0, 1, 4);
            slot = c.Slot;
            new SaveStore(path).Save(rig.World, Db.Hash);
        }
        var loaded = new SaveStore(path).Load().World;
        using var rig2 = new Rig(world: loaded);
        var back = rig2.Add(1);
        rig2.Settle();
        rig2.Step(3);
        Assert.Equal(ClientState.Connected, back.State);
        Assert.Equal(slot, back.Slot);
        Assert.Equal(Spawn + 16, back.Y);
        Assert.Equal(4, back.Inventory["wheat_seed"]); // inventory persisted with the character
    }

    // ---------------------------------------------------------------- ENet end-to-end

    [Fact]
    public void Enet_HandshakeAndFarming_WorkEndToEnd_AndPeerIdsAreNeverReused()
    {
        const ushort port = 27793;
        var farming = new FarmingSystem(Db);
        var loop = new TickLoop(new World());
        loop.AddSystem(farming);
        using var transport = new EnetServerTransport(port, bindAddress: "127.0.0.1");
        using var server = new GameServer(transport, loop, Db, farming, Rig.Opts());
        var ids = new List<PeerId>();
        transport.PeerConnected += ids.Add;

        void Pump(GameClient c, Func<bool> until)
        {
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (!until() && DateTime.UtcNow < deadline) { server.Tick1(); c.Poll(); Thread.Sleep(2); }
            Assert.True(until(), "timed out");
        }

        using (var first = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(1), "e1"))
        {
            Pump(first, () => first.State == ClientState.Connected);
            var seq = first.Send(new TillIntent { X = 129, Y = 128 });
            Pump(first, () => first.Acks.ContainsKey(seq) && first.Chunks.Count == 25);
            Assert.Equal(CommandStatus.Ok, first.Acks[seq].Status);
        }
        var deadline2 = DateTime.UtcNow.AddSeconds(5);
        while (server.ConnectedPlayers > 0 && DateTime.UtcNow < deadline2) { server.Tick1(); Thread.Sleep(5); }
        Assert.Equal(0, server.ConnectedPlayers);

        using var second = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(1), "e1");
        Pump(second, () => second.State == ClientState.Connected);
        Assert.Equal(2, ids.Count);
        Assert.True(ids[1].Value > ids[0].Value); // same ENet slot, but a fresh identity
    }

    [Fact]
    public void Enet_RejectionReachesTheClient()
    {
        const ushort port = 27794;
        var farming = new FarmingSystem(Db);
        var loop = new TickLoop(new World());
        using var transport = new EnetServerTransport(port, bindAddress: "127.0.0.1");
        using var server = new GameServer(transport, loop, Db, farming, Rig.Opts());
        using var c = new GameClient(new EnetClientTransport("127.0.0.1", port), "wrong-hash", Secret(1), "e1");
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (c.State != ClientState.Rejected && DateTime.UtcNow < deadline) { server.Tick1(); c.Poll(); Thread.Sleep(2); }
        Assert.Equal(RejectReason.ContentMismatch, c.Rejection?.Reason);
    }

    [Fact]
    public void StalePeerId_AfterDisconnect_DoesNotAddressAnotherPeer_InMemory()
    {
        using var rig = new Rig();
        var a = rig.Add(1);
        rig.Settle();
        var stale = rig.Net.CreateClient();
        rig.Step(2);
        var b = rig.Add(2);
        rig.Settle();
        a.Dispose();
        rig.Step(3);
        // A send addressed to the departed peer's id must be a no-op, not reach b.
        var before = b.MalformedPackets;
        rig.Net.Server.Send(new PeerId(1), new Reject { Message = "stale" }.Serialize(), true);
        rig.Step(3);
        Assert.Equal(ClientState.Connected, b.State);
        Assert.Equal(before, b.MalformedPackets);
        GC.KeepAlive(stale);
    }
}
