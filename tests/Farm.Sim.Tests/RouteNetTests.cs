using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class RouteNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(7);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig(ServerOptions? opt = null, Action<World>? prep = null)
        {
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(Net.Server, loop, Db, farming, opt ?? new ServerOptions { StartingTreasury = 500 });
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-number-0002-routes", "P1");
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
    public void CreatePinAndDelete_ReplicateToClient()
    {
        Entity a = null!, b = null!, golem = null!;
        var rig = new Rig(prep: w =>
        {
            a = Stockpiles.Create(w, Db, 124, 128, 3, 3)!;
            b = Stockpiles.Create(w, Db, 132, 128, 3, 3)!;
            golem = Workers.Spawn(w, Db, "cobble_golem", 128, 130);
        });

        // Create route A -> B ("wood", maintain 40)
        var ack = rig.Do(new CreateRouteIntent { SourceId = a.Id.Value, TargetId = b.Id.Value, Item = "wood", Maintain = 40 });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        rig.Step(4);

        var r = Assert.Single(rig.Client.Routes);
        Assert.Equal((a.Id.Value, b.Id.Value, "wood", 40), (r.SourceId, r.TargetId, r.Item, r.Maintain));

        // Pin golem to route
        ack = rig.Do(new PinRouteIntent { WorkerId = golem.Id.Value, RouteId = r.Id });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        rig.Step(4);
        Assert.Equal(r.Id, rig.Client.Workers.Single(w => w.Id == golem.Id.Value).PinnedRoute);

        // Unpin with 0
        ack = rig.Do(new PinRouteIntent { WorkerId = golem.Id.Value, RouteId = 0 });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        rig.Step(4);
        Assert.Equal(0UL, rig.Client.Workers.Single(w => w.Id == golem.Id.Value).PinnedRoute);

        // Pin again, then delete route -> list empty and worker unpinned
        Assert.Equal(CommandStatus.Ok, rig.Do(new PinRouteIntent { WorkerId = golem.Id.Value, RouteId = r.Id }).Status);
        rig.Step(4);
        Assert.Equal(r.Id, rig.Client.Workers.Single(w => w.Id == golem.Id.Value).PinnedRoute);

        ack = rig.Do(new DeleteRouteIntent { RouteId = r.Id });
        Assert.Equal(CommandStatus.Ok, ack.Status);
        rig.Step(4);
        Assert.Empty(rig.Client.Routes);
        Assert.Equal(0UL, rig.Client.Workers.Single(w => w.Id == golem.Id.Value).PinnedRoute);

        // Deleting unknown route -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new DeleteRouteIntent { RouteId = r.Id }).Status);
    }

    [Fact]
    public void Validation_RejectsBadMaintainLimitAndInvalidPins()
    {
        Entity a = null!, b = null!, c = null!, golem = null!, unknownSpecies = null!;
        var rig = new Rig(opt: new ServerOptions { MaxRoutes = 2 }, prep: w =>
        {
            a = Stockpiles.Create(w, Db, 124, 128, 3, 3)!;
            b = Stockpiles.Create(w, Db, 132, 128, 3, 3)!;
            c = Stockpiles.Create(w, Db, 124, 134, 3, 3)!;
            golem = Workers.Spawn(w, Db, "cobble_golem", 128, 130);
            unknownSpecies = w.Spawn(Workers.EntityKind, "unknown_species", 129, 130);
        });

        // Maintain without item -> Invalid with MaintainNeedsItem
        var ack = rig.Do(new CreateRouteIntent { SourceId = a.Id.Value, TargetId = b.Id.Value, Item = "", Maintain = 10 });
        Assert.Equal(CommandStatus.Invalid, ack.Status);
        Assert.Contains(nameof(RouteError.MaintainNeedsItem), ack.Error);

        // Negative maintain -> Invalid with BadMaintain
        ack = rig.Do(new CreateRouteIntent { SourceId = a.Id.Value, TargetId = b.Id.Value, Item = "wood", Maintain = -1 });
        Assert.Equal(CommandStatus.Invalid, ack.Status);
        Assert.Contains(nameof(RouteError.BadMaintain), ack.Error);

        // Route limit reached -> Rejected
        Assert.Equal(CommandStatus.Ok, rig.Do(new CreateRouteIntent { SourceId = a.Id.Value, TargetId = b.Id.Value, Item = "wood", Maintain = 0 }).Status);
        Assert.Equal(CommandStatus.Ok, rig.Do(new CreateRouteIntent { SourceId = a.Id.Value, TargetId = c.Id.Value, Item = "copper_ore", Maintain = 10 }).Status);
        ack = rig.Do(new CreateRouteIntent { SourceId = b.Id.Value, TargetId = c.Id.Value, Item = "wheat", Maintain = 0 });
        Assert.Equal(CommandStatus.Rejected, ack.Status);
        Assert.Equal("Route limit reached.", ack.Error);

        rig.Step(4);
        var routeId = rig.Client.Routes[0].Id;

        // Pin unknown species -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PinRouteIntent { WorkerId = unknownSpecies.Id.Value, RouteId = routeId }).Status);
        // Pin unknown worker -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PinRouteIntent { WorkerId = 999_999, RouteId = routeId }).Status);
        // Pin unknown route -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PinRouteIntent { WorkerId = golem.Id.Value, RouteId = 999_999 }).Status);
    }
}
