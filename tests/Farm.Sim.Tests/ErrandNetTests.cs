using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

public sealed class ErrandNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(11);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig(int startTickOfDay = WorldClock.DayBandStartTick, Action<World>? prep = null)
        {
            World.Clock.Restore(1, startTickOfDay, 0);
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            var engine = new LogisticsEngine(Db, farming);
            engine.Install(loop);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions { StartingTreasury = 500 });
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-number-0003-errands", "P1");
            for (var i = 0; i < 40 && Client.State != ClientState.Connected; i++) Step();
            Step(3);
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++) { Server.Tick1(); Net.Advance(); Client.Poll(); }
        }

        public CommandAck Do(Intent intent)
        {
            var seq = Client.Send(intent);
            for (var i = 0; i < 40 && !Client.Acks.ContainsKey(seq); i++) Step();
            return Client.Acks[seq];
        }
    }

    [Fact]
    public void DaytimeGolem_CanErrandTrueThenFalse_AndNightRejected()
    {
        Entity golem = null!;
        var rig = new Rig(prep: w =>
        {
            golem = Workers.Spawn(w, Db, "cobble_golem", 128, 130);
        });

        Assert.True(rig.Client.Workers.Single(w => w.Id == golem.Id.Value).CanErrand);

        var ack = rig.Do(new SendErrandIntent { WorkerId = golem.Id.Value });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        rig.Step(4);
        Assert.False(rig.Client.Workers.Single(w => w.Id == golem.Id.Value).CanErrand);

        // Sending again -> Rejected AlreadyAway
        var dup = rig.Do(new SendErrandIntent { WorkerId = golem.Id.Value });
        Assert.Equal(CommandStatus.Rejected, dup.Status);
        Assert.Equal(nameof(ErrandError.AlreadyAway), dup.Error);

        // Sending at 21:00 -> Rejected NotInDaytime
        Entity nightGolem = null!;
        var nightRig = new Rig(startTickOfDay: 21 * WorldClock.TicksPerHour, prep: w =>
        {
            nightGolem = Workers.Spawn(w, Db, "cobble_golem", 128, 130);
        });
        Assert.False(nightRig.Client.Workers.Single(w => w.Id == nightGolem.Id.Value).CanErrand);
        var nightAck = nightRig.Do(new SendErrandIntent { WorkerId = nightGolem.Id.Value });
        Assert.Equal(CommandStatus.Rejected, nightAck.Status);
        Assert.Equal(nameof(ErrandError.NotInDaytime), nightAck.Error);
    }

    [Fact]
    public void UnknownWorker_Invalid_AndDistantWorker_Accepted()
    {
        Entity farGolem = null!;
        var rig = new Rig(prep: w =>
        {
            // Player spawns at (128, 128); place golem far away at (10, 10)
            farGolem = Workers.Spawn(w, Db, "cobble_golem", 10, 10);
        });

        var unknown = rig.Do(new SendErrandIntent { WorkerId = 99999 });
        Assert.Equal(CommandStatus.Invalid, unknown.Status);

        var farAck = rig.Do(new SendErrandIntent { WorkerId = farGolem.Id.Value });
        Assert.Equal(CommandStatus.Ok, farAck.Status);
    }

    [Fact]
    public void ClientSeesErrandAwayActivity()
    {
        Entity golem = null!;
        var rig = new Rig(prep: w =>
        {
            // Place golem near west edge and within player interest by spawning at (128, 130) with wall blocking west
            // so it becomes errand_away right in view of the player
            for (var y = 0; y < WorldConstants.WorldSizeTiles; y++)
                w.SetTile(125, y, new Tile(4, 0));
            golem = Workers.Spawn(w, Db, "cobble_golem", 128, 130);
        });

        Assert.Equal(CommandStatus.Ok, rig.Do(new SendErrandIntent { WorkerId = golem.Id.Value }).Status);
        rig.Step(10);

        var snap = rig.Client.Workers.Single(w => w.Id == golem.Id.Value);
        Assert.Equal(Activities.ErrandAway, snap.Activity);
    }
}
