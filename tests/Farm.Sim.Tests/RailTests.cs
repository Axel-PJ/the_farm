using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Tests;

public sealed class RailTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"farm-rails-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static World RockWorld()
    {
        var w = new World(1);
        for (var y = 5; y <= 25; y++)
            for (var x = 5; x <= 25; x++)
                w.SetTile(x, y, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
        return w;
    }

    private static Inventory LineMats(int rails = 11, int stops = 2, int carts = 1)
    {
        var inv = new Inventory(20);
        if (rails > 0) { inv.Add(Db, "stone", rails); inv.Add(Db, "wood", rails); }
        if (stops > 0) inv.Add(Db, "plank", stops * 4);
        if (carts > 0) { inv.Add(Db, "plank", carts * 4); inv.Add(Db, "iron_bar", carts * 2); }
        return inv;
    }

    [Fact]
    public void SpecExample_LinePathAndCutRail()
    {
        var w = RockWorld();
        var inv = LineMats(11, 2, 1);

        for (var x = 10; x <= 20; x++)
            Assert.True(Rails.PlaceRail(w, Db, inv, x, 10).Ok);

        var stopA = Rails.PlaceStop(w, Db, inv, 10, 10);
        var stopB = Rails.PlaceStop(w, Db, inv, 20, 10);
        Assert.True(stopA.Ok && stopB.Ok);

        var cart = Rails.PlaceCart(w, Db, inv, stopA.Entity!.Id, stopB.Entity!.Id);
        Assert.True(cart.Ok);
        Assert.Equal((10, 10), (cart.Entity!.X, cart.Entity.Y));
        Assert.Equal(0, inv.Total);

        var path = Rails.FindPath(w, (10, 10), (20, 10));
        Assert.NotNull(path);
        Assert.Equal(10, path!.Count);
        Assert.Equal((11, 10), path[0]);
        Assert.Equal((20, 10), path[^1]);

        var midRail = Rails.AllRails(w).Single(r => r.X == 15 && r.Y == 10);
        Assert.True(Rails.Remove(w, Db, inv, midRail).Ok);
        Assert.Null(Rails.FindPath(w, (10, 10), (20, 10)));
        Assert.Equal(1, inv.Count("stone"));
        Assert.Equal(1, inv.Count("wood"));
    }

    [Fact]
    public void FindPath_WithCorner_AndSameTile()
    {
        var w = RockWorld();
        var inv = LineMats(10, 0, 0);
        for (var x = 10; x <= 13; x++) Assert.True(Rails.PlaceRail(w, Db, inv, x, 10).Ok);
        for (var y = 11; y <= 13; y++) Assert.True(Rails.PlaceRail(w, Db, inv, 13, y).Ok);

        var path = Rails.FindPath(w, (10, 10), (13, 13));
        Assert.NotNull(path);
        Assert.Equal(6, path!.Count);
        Assert.Equal((13, 13), path[^1]);
        Assert.Empty(Rails.FindPath(w, (10, 10), (10, 10))!);
    }

    [Fact]
    public void EveryRailError_IsReturnedWithoutMutation()
    {
        var w = RockWorld();
        var inv = LineMats(20, 4, 2);

        // OutOfBounds
        Assert.Equal(RailError.OutOfBounds, Rails.PlaceRail(w, Db, inv, -1, 10).Error);
        Assert.Equal(RailError.OutOfBounds, Rails.PlaceStop(w, Db, inv, 999, 10).Error);

        // BadTerrain (grass)
        w.SetTile(6, 6, new Tile(TerrainKinds.Grass, 0));
        Assert.Equal(RailError.BadTerrain, Rails.PlaceRail(w, Db, inv, 6, 6).Error);

        // Occupied (resource node, existing rail, existing stop)
        ResourceNodes.Spawn(w, Db, "copper_ore", 7, 7);
        Assert.Equal(RailError.Occupied, Rails.PlaceRail(w, Db, inv, 7, 7).Error);

        Assert.True(Rails.PlaceRail(w, Db, inv, 10, 10).Ok);
        Assert.Equal(RailError.Occupied, Rails.PlaceRail(w, Db, inv, 10, 10).Error);

        // NotOnRail
        Assert.Equal(RailError.NotOnRail, Rails.PlaceStop(w, Db, inv, 11, 10).Error);

        // PlaceStop + Occupied
        var sA = Rails.PlaceStop(w, Db, inv, 10, 10).Entity!;
        Assert.Equal(RailError.Occupied, Rails.PlaceStop(w, Db, inv, 10, 10).Error);

        // NotAStop, SameStop, NotConnected
        var dummy = w.Spawn("player", null, 10, 10);
        Assert.Equal(RailError.NotAStop, Rails.PlaceCart(w, Db, inv, dummy.Id, sA.Id).Error);
        Assert.Equal(RailError.SameStop, Rails.PlaceCart(w, Db, inv, sA.Id, sA.Id).Error);

        Assert.True(Rails.PlaceRail(w, Db, inv, 12, 10).Ok);
        var sB = Rails.PlaceStop(w, Db, inv, 12, 10).Entity!;
        Assert.Equal(RailError.NotConnected, Rails.PlaceCart(w, Db, inv, sA.Id, sB.Id).Error);

        // Connect and place cart, then StopInUse
        Assert.True(Rails.PlaceRail(w, Db, inv, 11, 10).Ok);
        var cart = Rails.PlaceCart(w, Db, inv, sA.Id, sB.Id).Entity!;
        Assert.Equal(RailError.StopInUse, Rails.PlaceCart(w, Db, inv, sA.Id, sB.Id).Error);

        // MissingMaterials
        var empty = new Inventory(5);
        Assert.Equal(RailError.MissingMaterials, Rails.PlaceRail(w, Db, empty, 13, 10).Error);

        // Remove errors: NotARailObject, StopInUse (rail under stop, stop used by cart), CartOnTile, Occupied (cart with rider)
        Assert.Equal(RailError.NotARailObject, Rails.Remove(w, Db, inv, dummy).Error);
        var railAtA = Rails.AllRails(w).Single(r => r.X == 10 && r.Y == 10);
        Assert.Equal(RailError.StopInUse, Rails.Remove(w, Db, inv, railAtA).Error);
        Assert.Equal(RailError.StopInUse, Rails.Remove(w, Db, inv, sA).Error);

        // Move cart onto mid rail (11, 10) -> CartOnTile
        cart.X = 11; cart.Y = 10;
        var midRail = Rails.AllRails(w).Single(r => r.X == 11 && r.Y == 10);
        Assert.Equal(RailError.CartOnTile, Rails.Remove(w, Db, inv, midRail).Error);

        // Rider on cart -> Occupied
        var cs = Rails.GetCart(cart);
        cs.Rider = dummy.Id;
        Rails.SetCart(cart, cs);
        Assert.Equal(RailError.Occupied, Rails.Remove(w, Db, inv, cart).Error);
    }

    [Fact]
    public void RemoveLoadedCart_RefundsCargoAndMaterials_OrInventoryFullLeavesIntact()
    {
        var w = RockWorld();
        var inv = LineMats(2, 2, 1);
        Assert.True(Rails.PlaceRail(w, Db, inv, 10, 10).Ok);
        Assert.True(Rails.PlaceRail(w, Db, inv, 11, 10).Ok);
        var sA = Rails.PlaceStop(w, Db, inv, 10, 10).Entity!;
        var sB = Rails.PlaceStop(w, Db, inv, 11, 10).Entity!;
        var cart = Rails.PlaceCart(w, Db, inv, sA.Id, sB.Id).Entity!;

        var cs = Rails.GetCart(cart);
        cs.Cargo.Add(Db, "coal", 30);
        Rails.SetCart(cart, cs);

        // Full inventory -> refused, cart intact.
        var full = new Inventory(1);
        full.Add(Db, "stone", 99);
        Assert.Equal(RailError.InventoryFull, Rails.Remove(w, Db, full, cart).Error);
        Assert.True(w.TryGetEntity(cart.Id, out _));
        Assert.Equal(30, Rails.GetCart(cart).Cargo.Count("coal"));

        // Spacious inventory -> 30 coal + 4 plank + 2 iron_bar refunded.
        var refund = new Inventory(10);
        Assert.True(Rails.Remove(w, Db, refund, cart).Ok);
        Assert.False(w.TryGetEntity(cart.Id, out _));
        Assert.Equal(30, refund.Count("coal"));
        Assert.Equal(4, refund.Count("plank"));
        Assert.Equal(2, refund.Count("iron_bar"));
    }

    [Fact]
    public void SaveAndLoad_PreservesStopAndCartState()
    {
        var w = RockWorld();
        var inv = LineMats(2, 2, 1);
        Rails.PlaceRail(w, Db, inv, 10, 10);
        Rails.PlaceRail(w, Db, inv, 11, 10);
        var sA = Rails.PlaceStop(w, Db, inv, 10, 10).Entity!;
        var sB = Rails.PlaceStop(w, Db, inv, 11, 10).Entity!;
        var cart = Rails.PlaceCart(w, Db, inv, sA.Id, sB.Id).Entity!;

        var ss = Rails.GetStop(sA);
        ss.Items.Add(Db, "copper_ore", 12);
        Rails.SetStop(sA, ss);

        var cs = Rails.GetCart(cart);
        cs.Cargo.Add(Db, "coal", 15);
        cs.Destination = sB.Id;
        cs.MoveTicks = 1;
        Rails.SetCart(cart, cs);

        var store = new SaveStore(_dir);
        store.Save(w, Db.Hash);
        var back = store.Load().World;

        var backStop = back.Entities.Single(e => e.Id == sA.Id);
        var backCart = back.Entities.Single(e => e.Id == cart.Id);
        Assert.Equal(12, Rails.GetStop(backStop).Items.Count("copper_ore"));
        var backCs = Rails.GetCart(backCart);
        Assert.Equal(15, backCs.Cargo.Count("coal"));
        Assert.Equal(sB.Id, backCs.Destination);
        Assert.Equal(1, backCs.MoveTicks);
    }
}
