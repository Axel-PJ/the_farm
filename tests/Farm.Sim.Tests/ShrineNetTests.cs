using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>M2 Grove Shrine over the wire: evolve and fit-part intents, ack mapping and parts replication.</summary>
public sealed class ShrineNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig(int spawnX = 124, int spawnY = 129)
        {
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions
            {
                SpawnX = spawnX,
                SpawnY = spawnY,
                StartingItems = [new ItemStack("rich_mulch", 2), new ItemStack("brass_core", 1), new ItemStack("moss_treads", 1)],
            });
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-number-0001-abcdef", "P1");
            for (var i = 0; i < 40 && Client.State != ClientState.Connected; i++) Step();
            Step(3);
        }

        public void Step(int n = 1) { for (var i = 0; i < n; i++) { Server.Tick1(); Net.Advance(); Client.Poll(); } }

        public CommandAck Do(Intent intent)
        {
            var seq = Client.Send(intent);
            for (var i = 0; i < 40 && !Client.Acks.ContainsKey(seq); i++) Step();
            Step(3); // let the inventory sync and the next snapshot arrive
            return Client.Acks[seq];
        }

        public Entity Spawn(string species, int x = 124, int y = 127, string eligible = "")
        {
            var w = Workers.Spawn(World, Db, species, x, y)!;
            var s = Workers.GetState(w);
            s.EligibleStage = eligible;
            Workers.SetState(w, s);
            Step(3);
            return w;
        }

        public WorkerSnapshot Snapshot(Entity w) => Client.Workers.Single(s => s.Id == w.Id.Value);

        public int Count(string item) => Client.Inventory.GetValueOrDefault(item);
    }

    private static void AssertAck(CommandAck ack, CommandStatus status, string error)
    {
        Assert.Equal(status, ack.Status);
        Assert.Equal(error, ack.Error);
    }

    [Fact]
    public void Evolve_EligibleWorker_SpendsTheTreatAndReplicatesTheStage()
    {
        var rig = new Rig();
        var treant = rig.Spawn("treant", eligible: "sapling");
        Assert.Equal(2, rig.Count("rich_mulch"));

        AssertAck(rig.Do(new EvolveIntent { WorkerId = treant.Id.Value }), CommandStatus.Ok, "");

        Assert.Equal(1, rig.Count("rich_mulch"));
        Assert.Equal("sapling", rig.Snapshot(treant).Stage);
        Assert.Equal("", rig.Snapshot(treant).EligibleStage);
    }

    [Fact]
    public void Evolve_Refusals_MapToAckStatusAndConsumeNothing()
    {
        var rig = new Rig();
        var young = rig.Spawn("treant", 123, 127);
        var far = rig.Spawn("treant", 140, 128, "sapling");

        AssertAck(rig.Do(new EvolveIntent { WorkerId = young.Id.Value }), CommandStatus.Rejected, "NotEligible");
        AssertAck(rig.Do(new EvolveIntent { WorkerId = far.Id.Value }), CommandStatus.Rejected, "OutOfRange");
        AssertAck(rig.Do(new EvolveIntent { WorkerId = 999_999 }), CommandStatus.Invalid, "NotAWorker");
        Assert.Equal(2, rig.Count("rich_mulch"));

        // eligible, but the treats are used up by two other treants first
        foreach (var x in new[] { 124, 125 })
            AssertAck(rig.Do(new EvolveIntent { WorkerId = rig.Spawn("treant", x, 127, "sapling").Id.Value }), CommandStatus.Ok, "");
        var hungry = rig.Spawn("treant", 126, 127, "sapling");
        AssertAck(rig.Do(new EvolveIntent { WorkerId = hungry.Id.Value }), CommandStatus.Rejected, "MissingTreat");
        Assert.Equal(0, rig.Count("rich_mulch"));
        Assert.Equal("sapling", Workers.GetState(hungry).EligibleStage);
    }

    [Fact]
    public void Evolve_PlayerAwayFromTheShrine_IsOutOfRange()
    {
        var rig = new Rig(140, 128);
        var treant = rig.Spawn("treant", eligible: "sapling");

        AssertAck(rig.Do(new EvolveIntent { WorkerId = treant.Id.Value }), CommandStatus.Rejected, "OutOfRange");
        Assert.Equal(2, rig.Count("rich_mulch"));
    }

    [Fact]
    public void FitPart_FitsAndSwaps_ReplicatingPartsAndInventory()
    {
        var rig = new Rig();
        var golem = rig.Spawn("cobble_golem");
        Assert.Equal(["", ""], rig.Snapshot(golem).Parts);

        AssertAck(rig.Do(new FitPartIntent { WorkerId = golem.Id.Value, Part = "brass_core", Slot = 0 }), CommandStatus.Ok, "");
        Assert.Equal(["brass_core", ""], rig.Snapshot(golem).Parts);
        Assert.Equal(0, rig.Count("brass_core"));

        AssertAck(rig.Do(new FitPartIntent { WorkerId = golem.Id.Value, Part = "moss_treads", Slot = 0 }), CommandStatus.Ok, "");
        Assert.Equal(["moss_treads", ""], rig.Snapshot(golem).Parts);
        Assert.Equal(1, rig.Count("brass_core"));
        Assert.Equal(0, rig.Count("moss_treads"));
    }

    [Fact]
    public void FitPart_Refusals_MapToAckStatusAndConsumeNothing()
    {
        var rig = new Rig();
        var golem = rig.Spawn("cobble_golem");
        var treant = rig.Spawn("treant", 123, 127);
        Assert.Empty(rig.Snapshot(treant).Parts);

        AssertAck(rig.Do(new FitPartIntent { WorkerId = treant.Id.Value, Part = "brass_core", Slot = 0 }), CommandStatus.Rejected, "NotAConstruct");
        AssertAck(rig.Do(new FitPartIntent { WorkerId = golem.Id.Value, Part = "brass_core", Slot = 2 }), CommandStatus.Invalid, "BadSlot");
        AssertAck(rig.Do(new FitPartIntent { WorkerId = golem.Id.Value, Part = "nope", Slot = 0 }), CommandStatus.Invalid, "UnknownPart");
        AssertAck(rig.Do(new FitPartIntent { WorkerId = golem.Id.Value, Part = null!, Slot = 0 }), CommandStatus.Invalid, "UnknownPart");
        AssertAck(rig.Do(new FitPartIntent { WorkerId = golem.Id.Value, Part = "rune_tank", Slot = 0 }), CommandStatus.Rejected, "MissingPart");

        Assert.Equal(1, rig.Count("brass_core"));
        Assert.Equal(["", ""], rig.Snapshot(golem).Parts);
    }
}
