using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

/// <summary>M3a cave lights over the wire: placement, hand-tending, discrete 3-phase replication and no-churn StructureSync.</summary>
public sealed class LightNetTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly InMemoryNetwork Net = new(11);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly GameClient Client;

        public Rig(Action<World>? prep = null, int maxLights = 256)
        {
            World.Clock.Restore(1, 1000, 1000);
            prep?.Invoke(World);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(Net.Server, loop, Db, farming, new ServerOptions { MaxLights = maxLights });
            Client = new GameClient(Net.CreateClient(), Db.Hash, "client-secret-lights-0001-abcdef", "P1");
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
    public void PlaceLight_ValidatesCaveRangeAndLimit()
    {
        var rig = new Rig(w =>
        {
            w.SetTile(129, 128, new Tile(3, Tile.CaveFlag));
            w.SetTile(130, 128, new Tile(3, Tile.CaveFlag));
            w.SetTile(140, 128, new Tile(3, Tile.CaveFlag));
        }, maxLights: 1);

        // Unknown def / out of bounds -> Invalid
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PlaceLightIntent { Def = "unknown", X = 129, Y = 128 }).Status);
        Assert.Equal(CommandStatus.Invalid, rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = -1, Y = 0 }).Status);

        // Outside cave -> Rejected
        var outside = rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = 128, Y = 129 });
        Assert.Equal(CommandStatus.Rejected, outside.Status);
        Assert.Equal("Cannot place here.", outside.Error);

        // Too far away -> Rejected
        var far = rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = 140, Y = 128 });
        Assert.Equal(CommandStatus.Rejected, far.Status);
        Assert.Equal("Too far away.", far.Error);

        // Valid cave tile in range -> Ok (free)
        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = 129, Y = 128 }).Status);
        rig.Step(4);
        var light = Assert.Single(rig.Client.Lights);
        Assert.Equal(("cave_lantern", 129, 128, (int)LightPhase.Lit), (light.Def, light.X, light.Y, light.Phase));

        // Limit reached -> Rejected
        var over = rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = 130, Y = 128 });
        Assert.Equal(CommandStatus.Rejected, over.Status);
        Assert.Equal("Lantern limit reached.", over.Error);
    }

    [Fact]
    public void PhasesReplicateWithoutChurn_AndHandTendRelightsOutLantern()
    {
        var rig = new Rig(w =>
        {
            w.SetTile(129, 128, new Tile(3, Tile.CaveFlag));
            w.SetTile(140, 128, new Tile(3, Tile.CaveFlag));
        });

        Assert.Equal(CommandStatus.Ok, rig.Do(new PlaceLightIntent { Def = "cave_lantern", X = 129, Y = 128 }).Status);
        rig.Step(4);
        var placed = Assert.Single(rig.Client.Lights);
        Assert.Equal((int)LightPhase.Lit, placed.Phase);

        var entity = Lights.All(rig.World).Single();
        var tended = Lights.GetState(entity).TendedTick;

        // Advance within the same Lit phase: StructureSync is NOT resent (Client.Lights reference stays identical)
        var beforeRef = rig.Client.Lights;
        rig.World.Clock.Restore(1, 5000, tended + 5000);
        rig.Step(6);
        Assert.Same(beforeRef, rig.Client.Lights);
        Assert.Equal((int)LightPhase.Lit, rig.Client.Lights.Single().Phase);

        // Cross into Dim (< 0.25): StructureSync updates Phase to 1
        rig.World.Clock.Restore(1, 10001, tended + 9001);
        rig.Step(4);
        Assert.Equal((int)LightPhase.Dim, rig.Client.Lights.Single().Phase);

        // Cross into Out (0.0): StructureSync updates Phase to 2
        rig.World.Clock.Restore(1, 13000, tended + 12000);
        rig.Step(4);
        Assert.Equal((int)LightPhase.Out, rig.Client.Lights.Single().Phase);

        // Invalid id & too far away
        Assert.Equal(CommandStatus.Invalid, rig.Do(new TendLightIntent { LightId = 999_999 }).Status);
        var farLantern = Lights.Place(rig.World, Db, "cave_lantern", 140, 128)!;
        var farAck = rig.Do(new TendLightIntent { LightId = farLantern.Id.Value });
        Assert.Equal(CommandStatus.Rejected, farAck.Status);
        Assert.Equal("Too far away.", farAck.Error);

        // Hand-tend the out lantern -> back to Phase 0 (Lit)
        Assert.Equal(CommandStatus.Ok, rig.Do(new TendLightIntent { LightId = placed.Id }).Status);
        rig.Step(4);
        Assert.Equal((int)LightPhase.Lit, rig.Client.Lights.Single(l => l.Id == placed.Id).Phase);
    }
}
