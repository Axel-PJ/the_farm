using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class CartTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    private static (World World, Entity StopA, Entity StopB, Entity Cart) Line(int length = 11)
    {
        var w = new World(1);
        for (var x = 10; x < 10 + length; x++)
            w.SetTile(x, 10, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
        var inv = new Inventory(20);
        inv.Add(Db, "stone", length);
        inv.Add(Db, "wood", length);
        inv.Add(Db, "plank", 12);
        inv.Add(Db, "iron_bar", 2);
        for (var x = 10; x < 10 + length; x++)
            Assert.True(Rails.PlaceRail(w, Db, inv, x, 10).Ok);
        var a = Rails.PlaceStop(w, Db, inv, 10, 10).Entity!;
        var b = Rails.PlaceStop(w, Db, inv, 10 + length - 1, 10).Entity!;
        var cart = Rails.PlaceCart(w, Db, inv, a.Id, b.Id).Entity!;
        return (w, a, b, cart);
    }

    [Fact]
    public void SpecExample_LoadsOnTick1_DeliversOnTick21_AndBatchMatchesStepByStep()
    {
        var (w1, a1, b1, c1) = Line(11);
        var (w2, a2, b2, c2) = Line(11);
        var sa1 = Rails.GetStop(a1); sa1.Items.Add(Db, "coal", 30); Rails.SetStop(a1, sa1);
        var sa2 = Rails.GetStop(a2); sa2.Items.Add(Db, "coal", 30); Rails.SetStop(a2, sa2);

        for (var tick = 1; tick <= 20; tick++)
        {
            Carts.Advance(w1, Db, c1, 1);
            var total = Rails.GetStop(a1).Items.Count("coal") + Rails.GetCart(c1).Cargo.Count("coal") + Rails.GetStop(b1).Items.Count("coal");
            Assert.Equal(30, total);
        }

        // At tick 20: cart is at (19, 10), still carrying 30 coal.
        Assert.Equal(19, c1.X);
        Assert.Equal(30, Rails.GetCart(c1).Cargo.Count("coal"));
        Assert.Equal(0, Rails.GetStop(b1).Items.Count("coal"));

        // Tick 21: arrives at B (20, 10), unloads all 30 coal, parks.
        Carts.Advance(w1, Db, c1, 1);
        Assert.Equal(20, c1.X);
        Assert.Equal(0, Rails.GetCart(c1).Cargo.Count("coal"));
        Assert.Equal(30, Rails.GetStop(b1).Items.Count("coal"));
        Assert.Equal(EntityId.None, Rails.GetCart(c1).Destination);

        // Advance(21) matches 21 calls to Advance(1).
        Carts.Advance(w2, Db, c2, 21);
        Assert.Equal((c1.X, c1.Y), (c2.X, c2.Y));
        Assert.Equal(Rails.GetStop(b1).Items.Count("coal"), Rails.GetStop(b2).Items.Count("coal"));
        Assert.Equal(Rails.GetCart(c1).Destination, Rails.GetCart(c2).Destination);
    }

    [Fact]
    public void LineCount_SumsBothStopsAndCartCargo()
    {
        var (w, a, b, c) = Line(11);
        var sa = Rails.GetStop(a); sa.Items.Add(Db, "coal", 5); Rails.SetStop(a, sa);
        var cs = Rails.GetCart(c); cs.Cargo.Add(Db, "coal", 30); Rails.SetCart(c, cs);
        var sb = Rails.GetStop(b); sb.Items.Add(Db, "coal", 7); Rails.SetStop(b, sb);

        Assert.Equal(42, Carts.LineCount(w, a.Id, "coal"));
        Assert.Equal(42, Carts.LineCount(w, b.Id, "coal"));
    }

    [Fact]
    public void CutRailMidTrip_ConservesCargoFor1000Ticks_ThenResumesWhenRepaired()
    {
        var (w, a, b, c) = Line(11);
        var sa = Rails.GetStop(a); sa.Items.Add(Db, "coal", 20); Rails.SetStop(a, sa);

        Carts.Advance(w, Db, c, 5); // loaded + moved 2 tiles to x=12
        Assert.Equal(12, c.X);
        Assert.Equal(20, Rails.GetCart(c).Cargo.Count("coal"));

        // Cut rail at (15, 10).
        var midRail = Rails.AllRails(w).Single(r => r.X == 15 && r.Y == 10);
        var inv = new Inventory(10);
        Assert.True(Rails.Remove(w, Db, inv, midRail).Ok);
        Assert.False(Carts.HasPendingMove(w, c));

        Carts.Advance(w, Db, c, 1000);
        Assert.Equal(12, c.X);
        Assert.Equal(20, Rails.GetCart(c).Cargo.Count("coal"));
        Assert.Equal(b.Id, Rails.GetCart(c).Destination);

        // Repair rail at (15, 10) -> delivery completes.
        Assert.True(Rails.PlaceRail(w, Db, inv, 15, 10).Ok);
        Assert.True(Carts.HasPendingMove(w, c));
        Carts.Advance(w, Db, c, 30);
        Assert.Equal(20, c.X);
        Assert.Equal(20, Rails.GetStop(b).Items.Count("coal"));
        Assert.Equal(0, Rails.GetCart(c).Cargo.Count("coal"));
    }

    [Fact]
    public void PartialUnload_WaitsUntilUnloadStopHasRoom()
    {
        var (w, a, b, c) = Line(4);
        var sb = Rails.GetStop(b); sb.Items.Add(Db, "coal", 35); Rails.SetStop(b, sb);
        var sa = Rails.GetStop(a); sa.Items.Add(Db, "coal", 15); Rails.SetStop(a, sa);

        Carts.Advance(w, Db, c, 20);
        Assert.Equal(13, c.X);
        Assert.Equal(40, Rails.GetStop(b).Items.Count("coal"));
        Assert.Equal(10, Rails.GetCart(c).Cargo.Count("coal"));
        Assert.Equal(b.Id, Rails.GetCart(c).Destination);
        Assert.False(Carts.HasPendingMove(w, c));

        // Empty B -> remaining 10 unloaded on next tick.
        sb = Rails.GetStop(b); sb.Items.Remove("coal", 40); Rails.SetStop(b, sb);
        Assert.True(Carts.HasPendingMove(w, c));
        Carts.Advance(w, Db, c, 1);
        Assert.Equal(10, Rails.GetStop(b).Items.Count("coal"));
        Assert.Equal(0, Rails.GetCart(c).Cargo.Count("coal"));
        Assert.Equal(EntityId.None, Rails.GetCart(c).Destination);
    }

    [Fact]
    public void Board_Dismount_AndCall_Rules()
    {
        var (w, a, b, c) = Line(6);
        var p1 = w.Spawn("player", null, 10, 10);
        var p2 = w.Spawn("player", null, 10, 10);

        // Too far (Chebyshev 2) -> refused.
        Assert.False(Carts.Board(w, c, p1.Id, 12, 10));

        // Board at A -> rides empty to B, Rider cleared on arrival.
        Assert.True(Carts.Board(w, c, p1.Id, 11, 10));
        Assert.Equal(p1.Id, Rails.GetCart(c).Rider);
        Assert.Equal(b.Id, Rails.GetCart(c).Destination);

        // Already occupied / in transit -> refused.
        Assert.False(Carts.Board(w, c, p2.Id, 10, 10));

        Carts.Advance(w, Db, c, 10);
        Assert.Equal((b.X, b.Y), (c.X, c.Y));
        Assert.Equal(EntityId.None, Rails.GetCart(c).Rider);
        Assert.Equal(EntityId.None, Rails.GetCart(c).Destination);

        // Call empty cart back to A.
        Assert.False(Carts.Call(w, c, b.Id)); // already at B
        Assert.True(Carts.Call(w, c, a.Id));
        Carts.Advance(w, Db, c, 10);
        Assert.Equal((a.X, a.Y), (c.X, c.Y));
        Assert.Equal(EntityId.None, Rails.GetCart(c).Destination);

        // Dismount mid-trip: cart continues to B.
        Assert.True(Carts.Board(w, c, p1.Id, 10, 10));
        Carts.Advance(w, Db, c, 2);
        Carts.Dismount(c);
        Assert.Equal(EntityId.None, Rails.GetCart(c).Rider);
        Carts.Advance(w, Db, c, 10);
        Assert.Equal((b.X, b.Y), (c.X, c.Y));
    }
}
