using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>Client side of the Landmark NPCs: buildings and favors on the wire, arrival detection and shop prices.</summary>
public sealed class LandmarkNpcClientTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    [Fact]
    public void FinishedLandmark_ReplacesItsSiteOnTheWire_AndIsOneArrival()
    {
        var net = new InMemoryNetwork(7);
        var world = new World();
        var farming = new FarmingSystem(Db);
        var loop = new TickLoop(world);
        loop.AddSystem(farming);
        var server = new GameServer(net.Server, loop, Db, farming, new ServerOptions { StartingTreasury = 500 });
        var def = Db.Buildings["landmark_smithy"];
        var site = Con.Place(world, Db, def.Id, 130, 130, ignoreUnlock: true).Entity!;
        var client = new GameClient(net.CreateClient(), Db.Hash, "client-secret-number-0001-abcdef", "P1");
        void Step(int n) { for (var i = 0; i < n; i++) { server.Tick1(); net.Advance(); client.Poll(); } }
        for (var i = 0; i < 40 && !(client.State == ClientState.Connected && client.HasEconomy); i++) Step(1);
        Step(3);

        var arrivals = new ArrivalTracker();
        Assert.Empty(arrivals.Observe(Db, client.Tech));
        Assert.Empty(client.Buildings);
        Assert.Contains(client.Sites, s => s.Id == site.Id.Value);

        var bill = new Inventory();
        foreach (var (item, n) in def.Materials) bill.Add(Db, item, n);
        Assert.True(Con.Start(world, Db, site).Ok);
        Assert.True(Con.Deliver(Db, site, bill).Ok);
        Assert.True(Con.AddWork(world, Db, site, def.BuildWorkUnits).Completed);
        Step(3);

        var building = Assert.Single(client.Buildings);
        Assert.Equal((def.Id, 130, 130), (building.Def, building.X, building.Y));
        Assert.DoesNotContain(client.Sites, s => s.Id == site.Id.Value);
        Assert.Equal(def.Id, Assert.Single(arrivals.Observe(Db, client.Tech)).Id);
        Assert.Empty(arrivals.Observe(Db, client.Tech));
    }

    private sealed class Rig
    {
        private readonly InMemoryNetwork _net = new(7);
        public readonly World World = new();
        public readonly GameServer Server;
        public readonly List<GameClient> Clients = [];

        /// <summary>The smithy stands at (<paramref name="x"/>, 130); players spawn at the world centre (128, 128).</summary>
        public Rig(int x, params ItemStack[] items)
        {
            World.Spawn(Con.BuildingKind, "landmark_smithy", x, 130);
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(World);
            loop.AddSystem(farming);
            Server = new GameServer(_net.Server, loop, Db, farming, new ServerOptions { StartingItems = [.. items] });
        }

        public GameClient Join(string name)
        {
            var client = new GameClient(_net.CreateClient(), Db.Hash, $"client-secret-number-{name}-abcdefgh", name);
            Clients.Add(client);
            for (var i = 0; i < 40 && !(client.State == ClientState.Connected && client.HasEconomy); i++) Step();
            Step(3);
            return client;
        }

        public void Step(int n = 1) { for (var i = 0; i < n; i++) { Server.Tick1(); _net.Advance(); foreach (var c in Clients) c.Poll(); } }

        public CommandAck Do(GameClient c, Intent intent)
        {
            var seq = c.Send(intent);
            for (var i = 0; i < 40 && !c.Acks.ContainsKey(seq); i++) Step();
            Step(3);
            return c.Acks[seq];
        }
    }

    [Fact]
    public void FavorDelivery_IsPartialAndTownWide_AndReplicatesToEveryPlayer()
    {
        var rig = new Rig(129, new ItemStack("stone", 12), new ItemStack("mana_fuel", 2));
        var ada = rig.Join("ada");
        var bob = rig.Join("bob");
        var open = Assert.Single(bob.Favors);
        Assert.Equal(("retired_blacksmith", "favor_blacksmith_1"), (open.Npc, open.OpenId));
        Assert.Empty(open.Delivered);

        Assert.Equal(CommandStatus.Ok, rig.Do(ada, new DeliverFavorIntent { FavorId = open.OpenId }).Status);
        Assert.Equal([("mana_fuel", 2), ("stone", 12)], Assert.Single(bob.Favors).Delivered.Select(d => (d.Item, d.N)));
        Assert.False(ada.Inventory.ContainsKey("stone"));
        Assert.Equal("Nothing to deliver.", rig.Do(ada, new DeliverFavorIntent { FavorId = open.OpenId }).Error);

        Assert.Equal(CommandStatus.Ok, rig.Do(bob, new DeliverFavorIntent { FavorId = open.OpenId }).Status);
        foreach (var c in rig.Clients)
        {
            var chain = Assert.Single(c.Favors);
            Assert.Equal("favor_blacksmith_2", chain.OpenId);
            Assert.Empty(chain.Delivered);
            Assert.Equal(["favor_blacksmith_1"], chain.Completed);
            Assert.Equal(100, c.Treasury);
        }
        Assert.Equal(4, bob.Inventory["stone"]); // only what was still missing
    }

    [Fact]
    public void FavorDelivery_NeedsAKnownOpenFavorAndStandingByTheLandmark()
    {
        var rig = new Rig(160, new ItemStack("stone", 20));
        var c = rig.Join("ada");
        Assert.Equal(CommandStatus.Invalid, rig.Do(c, new DeliverFavorIntent { FavorId = "nope" }).Status);
        Assert.Equal(CommandStatus.Invalid, rig.Do(c, new DeliverFavorIntent { FavorId = "contract_flour_starter" }).Status);
        Assert.Equal("Too far away.", rig.Do(c, new DeliverFavorIntent { FavorId = "favor_blacksmith_1" }).Error);
        Assert.Equal("They have not moved in yet.", rig.Do(c, new DeliverFavorIntent { FavorId = "favor_merchant_1" }).Error);
        Assert.Equal(20, c.Inventory["stone"]);
        Assert.Empty(rig.World.Favors.Open);
    }

    [Fact]
    public void LandmarkNpc_OpensFromItsSprite_ItsFootprint_AndTheUseKey()
    {
        var rig = new Rig(129);
        var c = rig.Join("ada");
        var building = Assert.Single(c.Buildings);
        var target = new InteractTarget(TargetKind.Npc, building.Id);
        var (x, y) = Townsfolk.Spot(Db.Buildings[building.Def], building.X, building.Y);
        Assert.Equal(target, Townsfolk.At(c, Db, x, y));
        Assert.Equal(target, Townsfolk.At(c, Db, x, y - 1));
        Assert.Null(Townsfolk.At(c, Db, building.X, building.Y)); // left click elsewhere on the landmark still uses the tool
        Assert.Equal(target, Interaction.At(c, Db, building.X, building.Y));
        Assert.Contains(target, Interaction.Reachable(c, Db));
    }

    [Fact]
    public void ShopPricesAndDressing_FollowCompletedFavors()
    {
        var none = new HashSet<string>();
        var done = new HashSet<string> { "favor_merchant_3", "favor_blacksmith_3" };
        var seed = Db.Merchant.Sells.First(s => s.Item == "mana_bloom_seed");
        Assert.Equal(seed.Price, Townsfolk.BuyPrice(Db, none, seed.Item!, seed.Price, Season.Spring));
        Assert.Equal(9, Townsfolk.BuyPrice(Db, done, seed.Item!, 10, Season.Spring));
        Assert.Equal(25, Townsfolk.BuyPrice(Db, done, "copper_bar", 25, Season.Spring)); // not a seed
        Assert.Equal(85, Townsfolk.UpgradeGold(Db, done, 100));

        Assert.Empty(Townsfolk.Dressing(Db, "traveling_merchant", none));
        Assert.Equal(["market_awning"], Townsfolk.Dressing(Db, "traveling_merchant", new HashSet<string> { "market_awning", "bonsai_pot" }));
    }

    [Fact]
    public void ArrivalTracker_TreatsLandmarksBuiltBeforeJoiningAsBaseline()
    {
        var arrivals = new ArrivalTracker();
        var tech = new HashSet<string> { Farm.Sim.Economy.Tech.MarketBuilt };
        Assert.Empty(arrivals.Observe(Db, tech));
        tech.Add(Farm.Sim.Economy.Tech.BotanicalBuilt);
        Assert.Equal("landmark_botanical", Assert.Single(arrivals.Observe(Db, tech)).Id);
    }

    [Fact]
    public void EveryLandmarkNpc_KeepsAShop_AndStandsInsideItsFootprint()
    {
        var landmarks = Db.Buildings.Values.Where(b => b.IsLandmark).ToList();
        Assert.NotEmpty(landmarks);
        foreach (var def in landmarks)
        {
            Assert.NotEqual(ShopKind.None, Townsfolk.ShopOf(def.Npc));
            var (x, y) = Townsfolk.Spot(def, 10, 20);
            Assert.InRange(x, 10, 10 + def.Footprint[0] - 1);
            Assert.InRange(y, 20, 20 + def.Footprint[1] - 1);
        }
        Assert.Equal("The Retired Blacksmith has moved into the Smithy.", Townsfolk.ArrivalLine(Db.Buildings["landmark_smithy"]));
    }
}
