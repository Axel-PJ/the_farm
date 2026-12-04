using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>M2 client 8c (Godot-free): charge timing, area shapes, tile filtering against replicated state, and server acceptance.</summary>
public sealed class AreaToolsClientTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private sealed class Rig
    {
        public readonly SoloHost Host;
        public GameClient Client => Host.Client;
        public World World => Host.Server.World;
        public (int X, int Y) Me => (Client.TileX, Client.TileY);

        public Rig(string hoe = "wood", string can = "wood", int seeds = 12, Action<World, (int X, int Y)>? prep = null)
        {
            var world = new World(Db.Config.DaysPerSeason);
            Host = new SoloHost(world, Db, "client-secret-number-0001-abcdef", "p",
                new ServerOptions { MaxPlayers = 1, StartingItems = [new ItemStack("wheat_seed", seeds)] });
            Step(30);
            Assert.Equal(ClientState.Connected, Client.State);
            Assert.True(World.TryGetEntity(new EntityId(Client.PlayerEntityId), out var player));
            (player.Data ??= [])[PlayerTools.DataKey] = new System.Text.Json.Nodes.JsonObject
            {
                [AreaFarming.Hoe] = new System.Text.Json.Nodes.JsonObject { ["tier"] = hoe },
                [AreaFarming.WateringCan] = new System.Text.Json.Nodes.JsonObject { ["tier"] = can },
            };
            prep?.Invoke(World, Me);
            // The client learns tiers from InventorySync; these tests set them directly on both sides.
            Client.ToolTiers[AreaFarming.Hoe] = hoe;
            Client.ToolTiers[AreaFarming.WateringCan] = can;
            Step(10);
        }

        public void Step(int n = 1) { for (var i = 0; i < n; i++) Host.Step(); }

        public CommandAck Do(Intent intent)
        {
            var seq = Client.Send(intent);
            for (var i = 0; i < 40 && !Client.Acks.ContainsKey(seq); i++) Step();
            var ack = Client.Acks[seq];
            Step(5); // let the chunk delta arrive
            return ack;
        }

        public List<AreaTile> Preview(AreaAction a, (int X, int Y) aim, string? crop = null) => AreaTools.Preview(Client, Db, a, crop, aim, Me);

        public AreaRelease? Hold(AreaAction a, (int X, int Y) pressed, (int X, int Y) aim, double seconds, string? crop = null)
        {
            var charge = new AreaCharge();
            charge.Press(a, crop, pressed, AreaTools.Tier(Client, Db, a)!);
            charge.Advance(seconds);
            return charge.Release(Client, Db, aim, Me);
        }
    }

    [Fact]
    public void Shapes_FollowTheTier_AndFitTheServerFootprint()
    {
        var me = (10, 10);
        Assert.Equal([(12, 10)], AreaTools.Shape("single", (12, 10), me));
        Assert.Equal([(11, 10), (12, 10), (13, 10)], AreaTools.Shape("line3", (12, 10), me));
        Assert.Equal([(10, 11), (10, 12), (10, 13)], AreaTools.Shape("line3", (10, 12), me));
        Assert.Equal([(11, 12), (12, 12), (13, 12)], AreaTools.Shape("line3", (12, 12), me)); // diagonal tie: horizontal
        foreach (var shape in new[] { "single", "line3", "square3", "square5" })
        {
            var tiles = AreaTools.Shape(shape, (10, 12), me);
            Assert.Equal(AreaShapes.MaxTiles(shape), tiles.Count);
            Assert.True(AreaShapes.Fits(shape, tiles), shape);
        }
    }

    [Fact]
    public void OnlyUpgradedHoeAndCanCharge_FasterOnHigherTiers()
    {
        var hoe = Db.Tools[AreaFarming.Hoe].Tiers;
        Assert.False(AreaTools.Charges(hoe[0]));
        Assert.True(AreaTools.Charges(hoe[1]));
        Assert.True(AreaTools.ChargeSeconds(hoe[2]) < AreaTools.ChargeSeconds(hoe[1]));
    }

    [Fact]
    public void ShortPress_IsATapOnThePressedTile_AndReleaseEndsTheCharge()
    {
        var rig = new Rig(hoe: "iron");
        var pressed = (rig.Me.X + 1, rig.Me.Y);
        var charge = new AreaCharge();
        charge.Press(AreaAction.Till, null, pressed, AreaTools.Tier(rig.Client, Db, AreaAction.Till)!);
        charge.Advance(0.05);
        Assert.InRange(charge.Progress, 0.01, 0.99);
        Assert.False(charge.Charged);
        var tap = Assert.IsType<TillIntent>(charge.Release(rig.Client, Db, (rig.Me.X - 2, rig.Me.Y), rig.Me)!.Value.Intent);
        Assert.Equal(pressed, (tap.X, tap.Y));
        Assert.Null(charge.Release(rig.Client, Db, pressed, rig.Me)); // one release, one command
    }

    [Fact]
    public void CancelledCharge_SendsNothing()
    {
        var rig = new Rig(hoe: "iron");
        var charge = new AreaCharge();
        charge.Press(AreaAction.Till, null, rig.Me, AreaTools.Tier(rig.Client, Db, AreaAction.Till)!);
        charge.Advance(5);
        charge.Cancel();
        Assert.Null(charge.Release(rig.Client, Db, rig.Me, rig.Me));
    }

    [Fact]
    public void ChargedIron_SubmitsOneThreeByThreeCommand_ThatTheServerAccepts()
    {
        var rig = new Rig(hoe: "iron");
        var aim = (X: rig.Me.X + 2, Y: rig.Me.Y);
        var till = Assert.IsType<AreaTillIntent>(rig.Hold(AreaAction.Till, aim, aim, 1)!.Value.Intent);
        Assert.Equal(9, till.Xs.Count);
        Assert.Equal(CommandStatus.Ok, rig.Do(till).Status);
        Assert.All(till.Xs.Zip(till.Ys), t => Assert.True(rig.World.GetTile(t.First, t.Second).Tilled));
    }

    [Fact]
    public void UnworkableTiles_AreLeftOut_SoTheAtomicCommandStillLands()
    {
        var rig = new Rig(hoe: "iron", can: "iron", prep: (w, me) =>
        {
            w.SetTile(me.X + 1, me.Y, w.GetTile(me.X + 1, me.Y).WithTilled(true));
            ResourceNodes.Spawn(w, Db, "stone", me.X + 2, me.Y);
        });
        var aim = (X: rig.Me.X + 2, Y: rig.Me.Y);
        var till = Assert.IsType<AreaTillIntent>(rig.Hold(AreaAction.Till, aim, aim, 1)!.Value.Intent);
        Assert.Equal(7, till.Xs.Count); // minus the tilled tile and the one under the rock
        Assert.Equal(CommandStatus.Ok, rig.Do(till).Status);

        Assert.Equal(CommandStatus.Ok, rig.Do(new PlantIntent { X = rig.Me.X + 1, Y = rig.Me.Y, CropId = "wheat" }).Status);
        var water = Assert.IsType<AreaWaterIntent>(rig.Hold(AreaAction.Water, aim, aim, 1)!.Value.Intent);
        Assert.Equal([(rig.Me.X + 1, rig.Me.Y)], water.Xs.Zip(water.Ys));
        Assert.Equal(CommandStatus.Ok, rig.Do(water).Status);
    }

    [Fact]
    public void TilesBeyondReach_AreMarkedAndNotSent()
    {
        var rig = new Rig(hoe: "iron");
        var aim = (X: rig.Me.X + ConstructionView.InteractRange, Y: rig.Me.Y);
        var preview = rig.Preview(AreaAction.Till, aim);
        Assert.Equal(3, preview.Count(t => t.State == AreaTileState.OutOfRange));
        var till = Assert.IsType<AreaTillIntent>(AreaTools.Command(AreaAction.Till, null, preview));
        Assert.Equal(6, till.Xs.Count);
        Assert.Equal(CommandStatus.Ok, rig.Do(till).Status);
    }

    [Fact]
    public void WalkingPlayer_OnlyKeepsTilesInReachOfBothPredictedAndConfirmedPositions()
    {
        var rig = new Rig(hoe: "iron");
        var aim = (X: rig.Me.X + 2, Y: rig.Me.Y);
        var ahead = (rig.Me.X + 1, rig.Me.Y);
        var behind = (rig.Me.X - 1, rig.Me.Y);
        Assert.All(AreaTools.Preview(rig.Client, Db, AreaAction.Till, null, aim, ahead), t => Assert.Equal(AreaTileState.Ok, t.State));
        Assert.Equal(3, AreaTools.Preview(rig.Client, Db, AreaAction.Till, null, aim, behind).Count(t => t.State == AreaTileState.OutOfRange));
    }

    [Fact]
    public void Planting_IsLimitedToTheSeedsCarried_NearestTheAimFirst()
    {
        var rig = new Rig(hoe: "iron", seeds: 2);
        var aim = (X: rig.Me.X + 2, Y: rig.Me.Y);
        Assert.Equal(CommandStatus.Ok, rig.Do(AreaTools.Command(AreaAction.Till, null, rig.Preview(AreaAction.Till, aim))!).Status);
        var preview = rig.Preview(AreaAction.Plant, aim, "wheat");
        Assert.Equal(7, preview.Count(t => t.State == AreaTileState.NoSeed));
        Assert.Equal(AreaTileState.Ok, preview.Single(t => (t.X, t.Y) == aim).State);
        var plant = Assert.IsType<AreaPlantIntent>(AreaTools.Command(AreaAction.Plant, "wheat", preview));
        Assert.Equal(2, plant.Xs.Count);
        Assert.Equal(CommandStatus.Ok, rig.Do(plant).Status);

        var empty = rig.Hold(AreaAction.Plant, aim, aim, 1, "wheat")!.Value;
        Assert.Null(empty.Intent);
        Assert.Equal("Plant area: no seeds left.", empty.Nothing);
    }

    [Fact]
    public void OutOfSeasonCrops_HaveNoWorkableTile()
    {
        var rig = new Rig(hoe: "iron");
        var aim = (X: rig.Me.X + 1, Y: rig.Me.Y);
        Assert.Equal(CommandStatus.Ok, rig.Do(AreaTools.Command(AreaAction.Till, null, rig.Preview(AreaAction.Till, aim))!).Status);
        rig.Client.Inventory["mana_bloom_seed"] = 9; // autumn/winter crop on a spring day
        var r = rig.Hold(AreaAction.Plant, aim, aim, 1, "mana_bloom")!.Value;
        Assert.Null(r.Intent);
        Assert.Equal("Plant area: no suitable tile here.", r.Nothing);
    }
}
