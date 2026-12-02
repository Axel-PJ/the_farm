using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>Step 6: station/transfer/placement intents and worker/structure/clock replication over the solo host.</summary>
public sealed class ClientReplicationTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private static SoloHost NewHost()
    {
        var opt = new ServerOptions
        {
            StartingTreasury = 500,
            StartingItems = [new ItemStack("wheat", 4), new ItemStack("sunberry", 4), new ItemStack("mana_bloom", 4), new ItemStack("wheat_seed", 3)],
        };
        var h = new SoloHost(new World(Db.Config.DaysPerSeason), Db, "client-secret-number-0001-abcdef", "tester", opt);
        for (var i = 0; i < 10 && h.Client.State != ClientState.Connected; i++) h.Step();
        return h;
    }

    private static uint Send(SoloHost h, Intent i)
    {
        var seq = h.Client.Send(i);
        for (var n = 0; n < 6 && !h.Client.Acks.ContainsKey(seq); n++) h.Step();
        return seq;
    }

    [Fact]
    public void HandsOn_Crafting_WorksOverTheWire_AtAllStations()
    {
        using var h = NewHost();
        var recipes = new[] { ("mill", "flour_from_wheat", "wheat"), ("press", "jam_from_sunberry", "sunberry"), ("infuser", "fuel_from_mana_bloom", "mana_bloom") };
        var x = 126;
        foreach (var (def, recipe, item) in recipes)
        {
            Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new PlaceStationIntent { Def = def, X = x, Y = 128 })].Status);
            x += 2;
            for (var i = 0; i < 4; i++) h.Step();
            var st = h.Client.Stations.First(s => s.Def == def);
            Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new StationLoadIntent { StationId = st.Id, Item = item, N = 2 })].Status);
            Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new StationStartIntent { StationId = st.Id, Recipe = recipe })].Status);
            for (var i = 0; i < 400 && h.Client.Stations.First(s => s.Id == st.Id).Output.Count == 0; i++) h.Step();
            for (var i = 0; i < 4; i++) h.Step();
            Assert.NotEmpty(h.Client.Stations.First(s => s.Id == st.Id).Output);
            Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new StationCollectIntent { StationId = st.Id })].Status);
        }
        Assert.True(h.Client.Inventory.GetValueOrDefault("flour") >= 1);
        Assert.True(h.Client.Inventory.GetValueOrDefault("sunberry_jam") >= 1);
        Assert.True(h.Client.Inventory.GetValueOrDefault("mana_fuel") >= 1);

        // Hearth: tart from flour + jam.
        Send(h, new PlaceStationIntent { Def = "hearth", X = 126, Y = 130 });
        for (var i = 0; i < 4; i++) h.Step();
        var hearth = h.Client.Stations.First(s => s.Def == "hearth");
        Send(h, new StationLoadIntent { StationId = hearth.Id, Item = "flour", N = 1 });
        Send(h, new StationLoadIntent { StationId = hearth.Id, Item = "sunberry_jam", N = 1 });
        Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new StationStartIntent { StationId = hearth.Id, Recipe = "tart_from_flour_jam" })].Status);
        for (var i = 0; i < 400 && h.Client.Stations.First(s => s.Id == hearth.Id).Output.Count == 0; i++) h.Step();
        Send(h, new StationCollectIntent { StationId = hearth.Id });
        Assert.True(h.Client.Inventory.GetValueOrDefault("sunberry_tart") >= 1);

        // Well: fetch water.
        Send(h, new PlaceStationIntent { Def = "well", X = 128, Y = 130 });
        for (var i = 0; i < 4; i++) h.Step();
        var well = h.Client.Stations.First(s => s.Def == "well");
        Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new FetchWaterIntent { StationId = well.Id })].Status);
    }

    [Fact]
    public void StationIntents_RejectFarAndUnknownTargets()
    {
        using var h = NewHost();
        Assert.Equal(CommandStatus.Rejected, h.Client.Acks[Send(h, new PlaceStationIntent { Def = "mill", X = 140, Y = 140 })].Status);
        Assert.Equal(CommandStatus.Invalid, h.Client.Acks[Send(h, new StationCollectIntent { StationId = 9999 })].Status);
        Assert.Equal(CommandStatus.Invalid, h.Client.Acks[Send(h, new PlaceStationIntent { Def = "nope", X = 128, Y = 128 })].Status);
    }

    [Fact]
    public void Stockpile_Transfer_And_Worker_Replication()
    {
        using var h = NewHost();
        Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new PlaceStockpileIntent { X = 129, Y = 129, W = 2, H = 2 })].Status);
        for (var i = 0; i < 4; i++) h.Step();
        var sp = Assert.Single(h.Client.Stockpiles);
        Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new StockpileTransferIntent { StockpileId = sp.Id, Item = "wheat", N = 3, Deposit = true })].Status);
        for (var i = 0; i < 4; i++) h.Step();
        Assert.Equal(3, Assert.Single(h.Client.Stockpiles).Items.Single(i => i.Item == "wheat").N);
        Assert.Equal(1, h.Client.Inventory["wheat"]);
        Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new StockpileTransferIntent { StockpileId = sp.Id, Item = "wheat", N = 2, Deposit = false })].Status);
        Assert.Equal(3, h.Client.Inventory["wheat"]);

        Assert.Equal(CommandStatus.Ok, h.Client.Acks[Send(h, new HireWorkerIntent { Species = "cobble_golem" })].Status);
        for (var i = 0; i < 6; i++) h.Step();
        Assert.Equal("cobble_golem", Assert.Single(h.Client.Workers).Species);
        Assert.Equal(0, h.Client.Treasury);
        Assert.Equal(CommandStatus.Rejected, h.Client.Acks[Send(h, new HireWorkerIntent { Species = "cobble_golem" })].Status);
        Assert.InRange(h.Client.ClockTickOfDay, 6000, 6100); // new world starts Day 1, 06:00
    }
}
