using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>Step 10: dropped-client grace period, reconnect, slot reassignment, autosave/shutdown save, host-from-save over ENet.</summary>
public sealed class HostingTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly string _dir = TestPaths.NewTempDir();
    private static string Secret(int i) => $"client-secret-number-{i:D4}-abcdef";
    private string SavePath => Path.Combine(_dir, "world");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    private static ServerOptions Opts(double graceSeconds = 2) => new()
    {
        StartingItems = [new ItemStack("wheat_seed", 5)],
        DisconnectGraceSeconds = graceSeconds,
    };

    /// <summary>A server host over the in-memory network, stepped deterministically.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly InMemoryNetwork Net = new(3);
        public readonly ServerHost Host;
        public readonly List<GameClient> Clients = [];
        public GameServer Server => Host.Server;

        public Rig(ServerConfig config, ServerOptions? options = null) =>
            Host = new ServerHost(Db, config, Net.Server, options ?? Opts(config.DisconnectGraceSeconds));

        public GameClient Add(int i, string? name = null)
        {
            var c = new GameClient(Net.CreateClient(), Db.Hash, Secret(i), name ?? $"P{i}");
            Clients.Add(c);
            return c;
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Server.Tick1();
                Net.Advance();
                foreach (var c in Clients.ToList()) c.Poll();
            }
        }

        public void Settle(int max = 40)
        {
            for (var i = 0; i < max && Clients.Any(c => c.State is ClientState.Connecting or ClientState.Handshaking); i++) Step();
            Step(3);
        }

        public void Walk(GameClient c, int dx, int dy, int ticks)
        {
            for (var i = 0; i < ticks; i++) { c.SendMove(dx, dy); Step(); }
        }

        public CommandAck Do(GameClient c, Intent intent)
        {
            var seq = c.Send(intent);
            for (var i = 0; i < 40 && !c.Acks.ContainsKey(seq); i++) Step();
            return c.Acks[seq];
        }

        public void Dispose() { foreach (var c in Clients) c.Dispose(); Host.Dispose(); }
    }

    private static ServerConfig Cfg(string? save = null, int max = 4, double grace = 2, double autosave = 0, string? password = null) =>
        new() { SavePath = save, MaxPlayers = max, DisconnectGraceSeconds = grace, AutosaveMinutes = autosave, Password = password };

    // ------------------------------------------------------------ grace period & reconnect

    [Fact]
    public void DroppedPlayer_StaysVisibleDuringGrace_ThenIsParked_AndWorldKeepsTheCharacter()
    {
        using var rig = new Rig(Cfg(grace: 2)); // 2 s = 40 ticks
        var a = rig.Add(1); var b = rig.Add(2);
        rig.Settle();
        rig.Walk(a, 1, 0, 10);
        var slotA = a.Slot;
        a.Dispose();
        rig.Step(3);

        Assert.Equal(1, rig.Server.ConnectedPlayers);
        Assert.Equal(1, rig.Server.GraceCharacters);
        Assert.Contains(b.Players, p => p.Slot == slotA); // still standing in the world for B
        Assert.Equal(2, rig.Host.World.Entities.Count(e => e.Kind == GameServer.PlayerKind));

        rig.Step(45);
        Assert.Equal(0, rig.Server.GraceCharacters);
        Assert.DoesNotContain(b.Players, p => p.Slot == slotA); // parked: gone from the live view
        Assert.Equal(2, rig.Host.World.Entities.Count(e => e.Kind == GameServer.PlayerKind)); // ...but the character (saved state) remains
    }

    [Theory]
    [InlineData(10)]  // reconnect inside the grace window
    [InlineData(80)]  // reconnect after the character was parked
    public void Reconnect_WithSameId_RestoresSlotPositionAndInventory(int waitTicks)
    {
        using var rig = new Rig(Cfg(grace: 2));
        var a = rig.Add(1);
        rig.Settle();
        Assert.Equal(CommandStatus.Ok, rig.Do(a, new TillIntent { X = 129, Y = 128 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(a, new PlantIntent { X = 129, Y = 128, CropId = "wheat" }).Status); // consumes a seed
        rig.Walk(a, 0, 1, 12);
        rig.Step(6); // let the last snapshot land so the client's view is the server's
        var (slot, x, y, seeds) = (a.Slot, a.X, a.Y, a.Inventory["wheat_seed"]);
        Assert.Equal(4, seeds);
        a.Dispose();
        rig.Step(waitTicks);

        var back = rig.Add(1);
        rig.Settle();
        Assert.Equal(ClientState.Connected, back.State);
        Assert.Equal(slot, back.Slot);
        Assert.Equal((x, y), (back.X, back.Y));
        Assert.Equal(seeds, back.Inventory["wheat_seed"]);
        Assert.Equal(0, rig.Server.GraceCharacters); // the reconnect consumed the grace entry
        Assert.Equal(1, rig.Host.World.Entities.Count(e => e.Kind == GameServer.PlayerKind));
    }

    [Fact]
    public void DuplicateId_WhileConnected_RejectsNewcomer_AndKeepsTheOriginal()
    {
        using var rig = new Rig(Cfg());
        var first = rig.Add(1);
        rig.Settle();
        var dupe = rig.Add(1, "imposter");
        rig.Settle();
        rig.Step(10);
        Assert.Equal(ClientState.Rejected, dupe.State);
        Assert.Equal(RejectReason.DuplicateIdentity, dupe.Rejection!.Reason);
        Assert.Equal(ClientState.Connected, first.State);
        Assert.Equal(1, rig.Server.ConnectedPlayers);
    }

    [Fact]
    public void ZeroGrace_ParksImmediately()
    {
        using var rig = new Rig(Cfg(grace: 0));
        var a = rig.Add(1);
        rig.Settle();
        a.Dispose();
        rig.Step(3);
        Assert.Equal(0, rig.Server.GraceCharacters);
    }

    // ------------------------------------------------------------ host admin: slot reassignment

    private static string HashOf(int i) => GameServer.HashIdentity(Secret(i));

    [Fact]
    public void Reassign_GivesLostSlotToNewIdentity_KeepingItsCharacter()
    {
        using var rig = new Rig(Cfg(max: 2, grace: 0));
        var a = rig.Add(1); var b = rig.Add(2);
        rig.Settle();
        Assert.Equal(CommandStatus.Ok, rig.Do(a, new TillIntent { X = 129, Y = 128 }).Status);
        rig.Walk(a, 1, 0, 8);
        rig.Step(6);
        var (slot, x, y) = (a.Slot, a.X, a.Y);
        a.Dispose(); // player 1's PC dies; their secret is lost
        rig.Step(3);

        var newcomer = rig.Add(9, "NewPC");
        rig.Settle();
        Assert.Equal(RejectReason.ServerFull, newcomer.Rejection!.Reason);
        Assert.Single(rig.Server.Candidates);
        Assert.Equal(HashOf(9), rig.Server.Candidates[0].IdHash);

        Assert.Contains("now belongs", rig.Host.Execute($"reassign {slot} #0"));
        Assert.Empty(rig.Server.Candidates);
        newcomer.Dispose();
        var claimed = rig.Add(9, "NewPC");
        rig.Settle();
        Assert.Equal(ClientState.Connected, claimed.State);
        Assert.Equal(slot, claimed.Slot);
        Assert.Equal((x, y), (claimed.X, claimed.Y));
        Assert.Equal(5, claimed.Inventory["wheat_seed"]);

        var old = rig.Add(1);  // the old identity no longer owns anything (server is full again)
        rig.Settle();
        Assert.Equal(RejectReason.ServerFull, old.Rejection!.Reason);
        GC.KeepAlive(b);
    }

    [Fact]
    public void Reassign_Guards_InvalidHash_UnknownSlot_InUse_AndOnlineOwner()
    {
        using var rig = new Rig(Cfg(max: 2));
        var a = rig.Add(1); var b = rig.Add(2);
        rig.Settle();
        var s = rig.Server;
        Assert.Equal(GameServer.ReassignResult.InvalidHash, s.ReassignSlot(a.Slot, "not-a-hash"));
        Assert.Equal(GameServer.ReassignResult.NoSuchSlot, s.ReassignSlot(3, HashOf(9)));
        Assert.Equal(GameServer.ReassignResult.HashInUse, s.ReassignSlot(a.Slot, HashOf(2)));
        Assert.Equal(GameServer.ReassignResult.SlotConnected, s.ReassignSlot(a.Slot, HashOf(9)));
        Assert.Equal(ClientState.Connected, a.State);

        Assert.Equal(GameServer.ReassignResult.Ok, s.ReassignSlot(a.Slot, HashOf(9), force: true)); // kicks the online owner
        rig.Step(5);
        Assert.Equal(ClientState.Disconnected, a.State);
        Assert.Equal(0, s.GraceCharacters); // a kicked identity gets no grace character
        Assert.Equal(1, s.ConnectedPlayers);
        GC.KeepAlive(b);
    }

    [Fact]
    public void AdminCommands_ListPlayersAndReportBadInput()
    {
        using var rig = new Rig(Cfg(max: 1));
        var a = rig.Add(1, "Ada");
        rig.Settle();
        var list = rig.Host.Execute("players");
        Assert.Contains("Ada", list);
        Assert.Contains("online", list);
        Assert.Contains(HashOf(1), list);
        Assert.Contains("no candidates", rig.Host.Execute("candidates"));
        Assert.Contains("usage", rig.Host.Execute("reassign 0"));
        Assert.Contains("no such candidate", rig.Host.Execute("reassign 0 #3"));
        Assert.Contains("64 hex", rig.Host.Execute("reassign 0 abc"));
        Assert.Contains("unknown command", rig.Host.Execute("frobnicate"));
        Assert.False(rig.Host.StopRequested);
        rig.Host.Execute("stop");
        Assert.True(rig.Host.StopRequested);
        GC.KeepAlive(a);
    }

    // ------------------------------------------------------------ autosave, shutdown save, restart

    [Fact]
    public void Autosave_RunsEveryConfiguredPeriod_AndShutdownSavesOnce()
    {
        var rig = new Rig(Cfg(SavePath, autosave: 1));
        var a = rig.Add(1);
        rig.Settle();
        rig.Host.AdvanceAutosave(TimeSpan.FromSeconds(59));
        Assert.Equal(0, rig.Host.Autosaves);
        Assert.False(File.Exists(Path.Combine(SavePath, "world.json.gz")));
        rig.Host.AdvanceAutosave(TimeSpan.FromSeconds(2));
        Assert.Equal(1, rig.Host.Autosaves);
        Assert.True(File.Exists(Path.Combine(SavePath, "world.json.gz")));
        rig.Host.AdvanceAutosave(TimeSpan.FromSeconds(120));
        Assert.Equal(2, rig.Host.Autosaves); // one save per due period, never a burst
        Assert.Equal(0, rig.Host.FailedSaves);

        var stamp = File.GetLastWriteTimeUtc(Path.Combine(SavePath, "world.json.gz"));
        Thread.Sleep(20);
        rig.Dispose(); // graceful shutdown save
        Assert.True(File.GetLastWriteTimeUtc(Path.Combine(SavePath, "world.json.gz")) >= stamp);
        GC.KeepAlive(a);
    }

    [Fact]
    public void Save_Failure_IsLoggedAndCounted_NotThrown()
    {
        var blocker = Path.Combine(_dir, "file");
        File.WriteAllText(blocker, "x");
        var logs = new List<string>();
        using var host = new ServerHost(Db, Cfg(Path.Combine(blocker, "sub", "world")), new InMemoryNetwork().Server, log: logs.Add);
        Assert.False(host.TrySave());
        Assert.Equal(1, host.FailedSaves);
        Assert.Contains(logs, l => l.StartsWith("SAVE FAILED"));
    }

    [Fact]
    public void ServerRestart_RestoresWorldAndPlayers_ForReconnectingClients()
    {
        int slot, x, y;
        {
            using var rig = new Rig(Cfg(SavePath));
            var a = rig.Add(1);
            rig.Settle();
            Assert.Equal(CommandStatus.Ok, rig.Do(a, new TillIntent { X = 129, Y = 128 }).Status);
            Assert.Equal(CommandStatus.Ok, rig.Do(a, new PlantIntent { X = 129, Y = 128, CropId = "wheat" }).Status);
            rig.Walk(a, 1, 1, 15);
            rig.Step(6);
            (slot, x, y) = (a.Slot, a.X, a.Y);
            rig.Step(20);
        } // shutdown save (no graceful client disconnect before it)

        using var rig2 = new Rig(Cfg(SavePath));
        var back = rig2.Add(1);
        rig2.Settle();
        Assert.Equal(ClientState.Connected, back.State);
        Assert.Equal(slot, back.Slot);
        Assert.Equal((x, y), (back.X, back.Y));
        Assert.Equal(4, back.Inventory["wheat_seed"]);
        Assert.True(rig2.Host.World.TryGetCrop(129, 128, out var crop));
        Assert.Equal("wheat", crop.CropId);
        Assert.Equal(1, rig2.Host.World.Entities.Count(e => e.Kind == GameServer.PlayerKind)); // not duplicated

        var stranger = rig2.Add(7);
        rig2.Settle();
        Assert.Equal(1, stranger.Slot); // unknown id still gets the next free slot
    }

    // ------------------------------------------------------------ host-from-save over real ENet

    [Fact]
    public void LanHost_LocalPlayerAndRemoteFriends_ShareOneWorld_UpToMaxPlayers()
    {
        const ushort port = 27820;
        var config = Cfg(SavePath, max: 3, password: "pw") with { Port = port, Bind = "127.0.0.1" };
        using var lan = new LanHost(Db, config, Secret(1), "Host", Opts());
        using var f1 = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(2), "F1", "pw");
        using var f2 = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(3), "F2", "pw");
        using var wrongPw = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(4), "Nope", "bad");
        var all = new[] { lan.Client, f1, f2, wrongPw };

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && (lan.Server.ConnectedPlayers < 3 || wrongPw.State != ClientState.Rejected || f1.Players.Count < 3))
        {
            lan.Step();
            f1.Poll(); f2.Poll(); wrongPw.Poll();
            Thread.Sleep(2);
        }
        Assert.All(new[] { lan.Client, f1, f2 }, c => Assert.Equal(ClientState.Connected, c.State));
        Assert.Equal(RejectReason.BadPassword, wrongPw.Rejection!.Reason);
        Assert.Equal([0, 1, 2], new[] { lan.Client.Slot, f1.Slot, f2.Slot }.OrderBy(s => s));
        Assert.Equal(3, f1.Players.Count); // friends see the host (in-memory) and each other (ENet) in one snapshot

        // A fourth identity with the right password is turned away: max_players counts the host.
        using var f3 = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(5), "F3", "pw");
        deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && f3.State != ClientState.Rejected) { lan.Step(); f3.Poll(); Thread.Sleep(2); }
        Assert.Equal(RejectReason.ServerFull, f3.Rejection?.Reason);
        GC.KeepAlive(all);
    }

    [Fact]
    public void LanHost_SavesOnDispose_AndFriendReconnectsToTheRestartedHost()
    {
        const ushort port = 27821;
        var config = Cfg(SavePath, max: 4) with { Port = port, Bind = "127.0.0.1" };
        int slot, x, y;
        using (var lan = new LanHost(Db, config, Secret(1), "Host", Opts()))
        using (var friend = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(2), "F", null))
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && friend.State != ClientState.Connected) { lan.Step(); friend.Poll(); Thread.Sleep(2); }
            Assert.Equal(ClientState.Connected, friend.State);
            for (var i = 0; i < 20; i++) { friend.SendMove(1, 0); lan.Step(); friend.Poll(); Thread.Sleep(1); }
            for (var i = 0; i < 10; i++) { lan.Step(); friend.Poll(); Thread.Sleep(1); }
            (slot, x, y) = (friend.Slot, friend.X, friend.Y);
            Assert.True(x > 128 * WorldConstants.SubTile + WorldConstants.SubTile / 2);
        } // LanHost disposed -> shutdown save, listener closed

        using var lan2 = new LanHost(Db, config, Secret(1), "Host", Opts());
        using var again = new GameClient(new EnetClientTransport("127.0.0.1", port), Db.Hash, Secret(2), "F", null);
        var dl = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < dl && again.State != ClientState.Connected) { lan2.Step(); again.Poll(); Thread.Sleep(2); }
        Assert.Equal(ClientState.Connected, again.State);
        Assert.Equal(slot, again.Slot);
        Assert.Equal((x, y), (again.X, again.Y));
    }
}
