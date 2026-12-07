using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

/// <summary>M2.5 ticket E: <c>WorkerSnapshot.KeepsakeItem</c> replicates from the server to the client.</summary>
public sealed class KeepsakeNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(11);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig()
        {
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions { SpawnX = 124, SpawnY = 129 });
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-number-0002-abcdef", "P2");
            for (var i = 0; i < 40 && Client.State != ClientState.Connected; i++) Step();
            Step(3);
        }

        public void Step(int n = 1) { for (var i = 0; i < n; i++) { Server.Tick1(); Net.Advance(); Client.Poll(); } }

        public WorkerSnapshot Snapshot(Entity w) => Client.Workers.Single(s => s.Id == w.Id.Value);
    }

    [Fact]
    public void KeepsakeItem_ReplicatesEmptyThenHeld()
    {
        var rig = new Rig();
        var w = Workers.Spawn(rig.World, Db, "treant", 124, 127)!;
        rig.Step(3);
        Assert.Equal("", rig.Snapshot(w).KeepsakeItem);

        var s = Workers.GetState(w);
        s.KeepsakeItem = "copper_bar";
        Workers.SetState(w, s);
        rig.Step(3);
        Assert.Equal("copper_bar", rig.Snapshot(w).KeepsakeItem);

        s = Workers.GetState(w);
        s.KeepsakeItem = null;
        Workers.SetState(w, s);
        rig.Step(3);
        Assert.Equal("", rig.Snapshot(w).KeepsakeItem);
    }
}
