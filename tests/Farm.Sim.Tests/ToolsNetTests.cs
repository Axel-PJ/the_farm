using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 4 over the wire: Smithy upgrade, atomic area intents, node gathering and node/tool-tier replication.</summary>
public sealed class ToolsNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig(Action<World>? prep = null)
        {
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions
            {
                StartingTreasury = 500,
                StartingItems = [new ItemStack("copper_bar", 5), new ItemStack("wheat_seed", 4)],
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
            return Client.Acks[seq];
        }
    }

    [Fact]
    public void UpgradeIntent_IsGatedByTechThenSpendsBarsAndGold_AndReplicatesTheTier()
    {
        var rig = new Rig();
        Assert.Equal(CommandStatus.Rejected, rig.Do(new UpgradeToolIntent { Tool = "hoe" }).Status); // no Smithy yet
        Assert.Equal(5, rig.Client.Inventory["copper_bar"]);

        rig.World.Tech.Add(PlayerTools.SmithyTech);
        Assert.Equal(CommandStatus.Invalid, rig.Do(new UpgradeToolIntent { Tool = "nope" }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new UpgradeToolIntent { Tool = "hoe" }).Status);
        rig.Step(3);
        Assert.False(rig.Client.Inventory.ContainsKey("copper_bar"));
        Assert.Equal(400, rig.Client.Treasury);
        Assert.Equal("copper", rig.Client.ToolTiers["hoe"]);
        Assert.Equal("wood", rig.Client.ToolTiers["axe"]);
    }

    [Fact]
    public void AreaIntents_AreAtomicAndAcceptOnlyWhatTheTierAllows()
    {
        var rig = new Rig();
        var row = new AreaTillIntent { Xs = [128, 129, 130], Ys = [128, 128, 128] };
        Assert.Equal(CommandStatus.Rejected, rig.Do(row).Status); // wood hoe: single tile only
        Assert.False(rig.World.GetTile(128, 128).Tilled);

        rig.World.Tech.Add(PlayerTools.SmithyTech);
        Assert.Equal(CommandStatus.Ok, rig.Do(new UpgradeToolIntent { Tool = "hoe" }).Status);
        Assert.Equal(CommandStatus.Invalid, rig.Do(new AreaTillIntent { Xs = [128, 129], Ys = [128] }).Status); // ragged list
        Assert.Equal(CommandStatus.Ok, rig.Do(row).Status);
        Assert.All(new[] { 128, 129, 130 }, x => Assert.True(rig.World.GetTile(x, 128).Tilled));

        // one bad tile (already tilled) sinks the whole plant command and keeps every seed
        Assert.Equal(CommandStatus.Ok, rig.Do(new TillIntent { X = 128, Y = 127 }).Status);
        var bad = rig.Do(new AreaPlantIntent { Xs = [128, 129, 130], Ys = [127, 128, 128], CropId = "wheat" });
        Assert.Equal(CommandStatus.Rejected, bad.Status);
        Assert.Equal(4, rig.Client.Inventory["wheat_seed"]);
        Assert.False(rig.World.TryGetCrop(129, 128, out _));

        Assert.Equal(CommandStatus.Ok, rig.Do(new AreaPlantIntent { Xs = [128, 129, 130], Ys = [128, 128, 128], CropId = "wheat" }).Status);
        rig.Step(3);
        Assert.Equal(1, rig.Client.Inventory["wheat_seed"]);
    }

    [Fact]
    public void NodesReplicateAndGatherIsRangeCheckedAndSyncsInventory()
    {
        var rig = new Rig(w => { ResourceNodes.Spawn(w, Db, "tree", 129, 128); ResourceNodes.Spawn(w, Db, "stone", 200, 200); });
        rig.Step(5);
        var tree = rig.Client.ResourceNodes.Single(n => n.Def == "tree");
        Assert.Equal((129, 128, 3, true), (tree.X, tree.Y, tree.Hp, tree.Ready));
        Assert.Equal(CommandStatus.Invalid, rig.Do(new GatherNodeIntent { NodeId = 999_999 }).Status);

        Assert.Equal(CommandStatus.Ok, rig.Do(new GatherNodeIntent { NodeId = tree.Id }).Status);
        rig.Step(3);
        Assert.Equal(2, rig.Client.ResourceNodes.Single(n => n.Def == "tree").Hp);
        Assert.Equal(CommandStatus.Ok, rig.Do(new GatherNodeIntent { NodeId = tree.Id }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new GatherNodeIntent { NodeId = tree.Id }).Status);
        rig.Step(3);
        Assert.InRange(rig.Client.Inventory["wood"], 4, 6);
        Assert.DoesNotContain(rig.Client.ResourceNodes, n => n.Def == "tree");

        Assert.Equal(CommandStatus.Ok, rig.Do(new PlantSaplingIntent { X = 129, Y = 128 }).Status);
        rig.Step(3);
        Assert.False(rig.Client.ResourceNodes.Single(n => n.Def == "tree").Ready); // sapling is growing
    }

}
