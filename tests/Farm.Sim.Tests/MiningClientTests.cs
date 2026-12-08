using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public sealed class MiningClientTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void MovementPredictor_SuspendsOnCart_AndResumesWithoutCorrectionSpike()
    {
        var pred = new MovementPredictor(20);
        const int Sub = WorldConstants.SubTile;
        pred.Reset(10 * Sub + Sub / 2, 10 * Sub + Sub / 2);

        // Enter cart: suspend prediction.
        pred.SetSuspended(true, 10 * Sub + Sub / 2, 10 * Sub + Sub / 2);
        Assert.True(pred.Suspended);

        // Local inputs while riding are ignored; server moves player along the rail.
        pred.Apply(1, -1, 0);
        Assert.Equal(0, pred.PendingCount);
        pred.Reconcile(15 * Sub + Sub / 2, 10 * Sub + Sub / 2, 1);
        Assert.Equal(15 * Sub + Sub / 2, pred.X);
        Assert.Equal(0, pred.OffsetX);
        Assert.Equal(0, pred.MaxCorrection);

        // Dismount at (20, 10): resume prediction with zero correction spike.
        pred.SetSuspended(false, 20 * Sub + Sub / 2, 10 * Sub + Sub / 2);
        Assert.False(pred.Suspended);
        pred.Reconcile(20 * Sub + Sub / 2, 10 * Sub + Sub / 2, 1);
        Assert.Equal(0, pred.OffsetX);
        Assert.Equal(0, pred.MaxCorrection);

        // Prediction works normally again after resume.
        pred.Apply(2, 1, 0);
        Assert.True(pred.X > 20 * Sub + Sub / 2);
    }

    [Fact]
    public void RouteView_ListsRailStopsAsEndpointsAndReadsTheirItems()
    {
        var stocks = new List<StockpileSnapshot> { new() { Id = 1, X = 5, Y = 5 } };
        var stations = new List<StationSnapshot>();
        var stops = new List<RailStopSnapshot>
        {
            new() { Id = 10, X = 10, Y = 10, Items = [new ItemCount { Item = "coal", N = 12 }] },
            new() { Id = 11, X = 20, Y = 10 },
        };

        var endpoints = RouteView.AllEndpoints(stocks, stations, stops);
        Assert.Equal([1UL, 10UL, 11UL], endpoints);
        Assert.Equal("Rail Stop (10,10)", RouteView.Endpoint(Db, 10, stations, stocks, stops));

        var line = RouteView.Line(Db, new RouteSnapshot { Id = 99, SourceId = 1, TargetId = 10, Item = "coal", Maintain = 20 },
            stations, stocks, [], stops);
        Assert.Contains("Stockpile #1 -> Rail Stop (10,10)", line);
        Assert.Contains("maintain 20", line);

        var choices = RouteView.ItemChoices(Db, 10, 1, stations, stocks, stops);
        Assert.Contains("coal", choices);
    }

    [Fact]
    public void MiningView_RailMask_BombPreview_AndAnvilGate()
    {
        var rails = new HashSet<(int X, int Y)> { (10, 10), (11, 10), (10, 9) };
        Assert.Equal(MiningView.North | MiningView.East, MiningView.RailMask(10, 10, rails));
        Assert.Equal(MiningView.West, MiningView.RailMask(11, 10, rails));

        // Bomb preview: empty outside cave, 3x3 inside cave.
        Assert.Empty(MiningView.BombPreviewTiles(10, 10, (_, _) => false));
        var caveTiles = MiningView.BombPreviewTiles(10, 10, (x, y) => x >= 10 && y >= 10);
        Assert.Equal(4, caveTiles.Count); // (10,10), (11,10), (10,11), (11,11)

        // Anvil gate label on steel tier.
        var steel = Db.Tools["pickaxe"].Tiers.Single(t => t.Id == "steel");
        Assert.Equal("Enclume requise", MiningView.UpgradeGateLabel(steel, _ => false));
        Assert.Null(MiningView.UpgradeGateLabel(steel, tech => tech == "anvil_installed"));
    }
}
