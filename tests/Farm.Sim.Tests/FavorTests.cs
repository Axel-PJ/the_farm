using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>M2 Favors B (#85): sequencing, partial town-wide delivery, haul-claim safety and the v5 save.</summary>
public sealed class FavorTests : IDisposable
{
    private const string Smith = "retired_blacksmith";
    private const string First = "test_favor_smith_1";
    private const string Second = "test_favor_smith_2";
    private static readonly ContentDatabase Db = WithFavors();
    private readonly string _dir = TestPaths.NewTempDir();
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>Real content with this test's own two-step chain, independent of the authored roster.</summary>
    private static ContentDatabase WithFavors()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var contracts = (Dictionary<string, ContractDef>)db.Contracts;
        foreach (var id in contracts.Values.Where(c => c.Giver == Smith).Select(c => c.Id).ToList()) contracts.Remove(id);
        contracts[Second] = new ContractDef { Id = Second, Giver = Smith, Order = 2, RewardGold = 150, Wants = [new() { Item = "flour", N = 2 }] };
        contracts[First] = new ContractDef
        {
            Id = First, Giver = Smith, Order = 1, RewardGold = 100, ExpiresDay = 1,
            Wants = [new() { Item = "stone", N = 20 }, new() { Item = "mana_fuel", N = 4 }],
        };
        return db;
    }

    private static World NewWorld(bool smithBuilt = true)
    {
        var w = new World();
        if (smithBuilt) w.Spawn(Con.BuildingKind, Db.Buildings.Values.Single(b => b.Npc == Smith).Id, 20, 20);
        return w;
    }

    private static Inventory Inv(params (string, int)[] items)
    {
        var inv = new Inventory(24);
        foreach (var (i, n) in items) inv.Add(Db, i, n);
        return inv;
    }

    private static FavorResult Give(World w, Inventory inv, string who = "ada", string favor = First, bool stockpiles = false) =>
        Favors.Deliver(w, Db, favor, inv, who, stockpiles);

    [Fact]
    public void PartialDeliveries_AddUp_CompleteOnce_AndCreditEveryone()
    {
        var w = NewWorld();
        var ada = Inv(("stone", 12), ("flour", 3));
        var r = Give(w, ada);
        Assert.True(r.Ok);
        Assert.False(r.Completed);
        Assert.Equal(12, w.Favors.Delivered(First, "stone"));
        Assert.Equal((0, 3), (ada.Count("stone"), ada.Count("flour")));
        Assert.Equal(0, w.Treasury);

        var bob = Inv(("stone", 30), ("mana_fuel", 6));
        r = Give(w, bob, "bob");
        Assert.True(r.Completed);
        Assert.Equal((22, 2), (bob.Count("stone"), bob.Count("mana_fuel"))); // never more than needed
        Assert.Equal(100, w.Treasury);
        Assert.Contains(First, w.Contracts.Completed);
        Assert.Empty(w.Favors.Open);
        Assert.Equal(2, w.Ledger.Count(l => l.Kind == LedgerKinds.FavorDelivery));
        Assert.Contains("Delivered by ada, bob.", Assert.Single(w.Ledger, l => l.Kind == LedgerKinds.FavorDone).Message);

        Assert.Equal(FavorError.AlreadyDone, Give(w, bob).Error);
        Assert.Equal(100, w.Treasury);
    }

    [Fact]
    public void OneOpenFavorPerNpc_InOrder_OnlyOnceTheNpcHasArrived()
    {
        var absent = NewWorld(smithBuilt: false);
        var inv = Inv(("stone", 20), ("mana_fuel", 4), ("flour", 2));
        Assert.Equal(FavorError.NpcAbsent, Give(absent, inv).Error);
        Assert.DoesNotContain(Favors.Open(absent, Db), c => c.Giver == Smith);

        var w = NewWorld();
        Assert.Equal(First, Assert.Single(Favors.Open(w, Db), c => c.Giver == Smith).Id);
        Assert.Equal(FavorError.NotYetOpen, Give(w, inv, favor: Second).Error);
        Assert.Equal(2, inv.Count("flour"));
        Assert.True(Give(w, inv).Completed);
        Assert.Equal(Second, Assert.Single(Favors.Open(w, Db), c => c.Giver == Smith).Id);
        Assert.True(Give(w, inv, favor: Second).Completed);
        Assert.DoesNotContain(Favors.Open(w, Db), c => c.Giver == Smith);
    }

    [Fact]
    public void NothingUseful_OrUnknown_MutatesNothing()
    {
        var w = NewWorld();
        var inv = Inv(("flour", 5));
        Assert.Equal(FavorError.NothingToDeliver, Give(w, inv).Error);
        Assert.Equal(FavorError.UnknownFavor, Give(w, inv, favor: "bogus").Error);
        Assert.Equal(FavorError.UnknownFavor, Give(w, inv, favor: "contract_flour_starter").Error);
        Assert.Equal(5, inv.Count("flour"));
        Assert.Empty(w.Favors.Open);
        Assert.Empty(w.Ledger);
    }

    [Fact]
    public void Favors_NeverExpire_AndStayOffTheContractBoard()
    {
        var w = NewWorld();
        w.Clock.Restore(500, 0, 0);
        var favor = Db.Contracts[First]; // content says expires_day 1: ignored for favors
        Assert.Equal(ContractStatus.Active, Contracts.StatusOf(w, favor));
        Assert.DoesNotContain(Contracts.Active(w, Db), c => c.Giver is not null);
        var inv = Inv(("stone", 20), ("mana_fuel", 4));
        Assert.Equal(EconomyError.UnknownContract, Contracts.Fulfill(w, Db, First, inv, false).Error);
        Assert.Equal(20, inv.Count("stone"));
        Assert.True(Give(w, inv).Completed);
    }

    [Fact]
    public void FavorsAreNotReplicatedOnTheContractBoard()
    {
        using var h = new SoloHost(NewWorld(), Db, "client-secret-number-0002-abcdef", "tester", new ServerOptions());
        for (var i = 0; i < 10; i++) h.Step();
        Assert.Equal(ClientState.Connected, h.Client.State);
        Assert.NotEmpty(h.Client.Contracts);
        Assert.DoesNotContain(h.Client.Contracts, c => Db.Contracts[c.Id].Giver is not null);
    }

    [Fact]
    public void Stockpiles_AreUsedAfterThePlayer_AndOnlyWhenAsked()
    {
        var w = NewWorld();
        var zone = Stockpiles.Create(w, Db, 40, 40, 3, 3)!;
        Town.Store(w, Db, "stone", 18);
        var inv = Inv(("stone", 5));
        Assert.True(Give(w, inv).Ok);
        Assert.Equal(18, Town.Count(w, "stone"));
        Assert.True(Give(w, inv, stockpiles: true).Ok);
        Assert.Equal(20, w.Favors.Delivered(First, "stone"));
        Assert.Equal(3, Stockpiles.GetState(zone).Items.Count("stone"));
    }

    [Fact]
    public void ClaimedStock_IsLeftForTheInFlightHaul_EvenBeforeTheEnginesFirstTick()
    {
        var w = NewWorld();
        var zone = Stockpiles.Create(w, Db, 40, 40, 3, 3)!;
        Town.Store(w, Db, "stone", 10);
        var worker = Workers.Spawn(w, Db, "cobble_golem", 41, 45);
        var state = Workers.GetState(worker);
        state.Job = new JobState { Kind = JobKind.Haul, Claims = [new Claim { Key = $"src:{zone.Id}:stone", N = 7 }] };
        Workers.SetState(worker, state);

        var r = Give(w, Inv(), stockpiles: true);
        Assert.Equal(3, Assert.Single(r.Delivered).N);
        Assert.Equal(7, Town.Count(w, "stone"));
        Assert.Equal(FavorError.NothingToDeliver, Give(w, Inv(), stockpiles: true).Error);
        Assert.Equal(7, Town.Count(w, "stone"));
    }

    [Fact]
    public void LiveHaul_SurvivesAFavorDelivery()
    {
        var t = new Town_();
        t.World.Spawn(Con.BuildingKind, Db.Buildings.Values.Single(b => b.Npc == Smith).Id, 20, 20);
        var from = t.Stock(40, 40, priority: 1);
        t.Store("stone", 8);
        var to = t.Stock(50, 40, priority: 4);
        t.Worker("cobble_golem", 41, 45);
        Assert.True(t.RunUntil(() => t.Engine.Reservations.Held.Keys.Any(k => k.StartsWith($"src:{from.Id}:")), 200) >= 0);
        var claimed = t.Engine.Reservations.Held[$"src:{from.Id}:stone"];

        Give(t.World, Inv(), stockpiles: true);
        Assert.Equal(8 - claimed, t.World.Favors.Delivered(First, "stone"));
        Assert.True(t.RunUntil(() => Stockpiles.GetState(to).Items.Count("stone") == claimed, 2000) >= 0);
    }

    [Fact]
    public void PartialProgress_SurvivesSaveAndLoad()
    {
        var w = NewWorld();
        Give(w, Inv(("stone", 6)));
        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(w, "hash");

        var back = store.Load().World;
        Assert.Equal(6, back.Favors.Delivered(First, "stone"));
        Assert.True(Give(back, Inv(("stone", 14), ("mana_fuel", 4)), "bob").Completed);
        Assert.Contains("Delivered by ada, bob.", back.Ledger[^1].Message);
    }

    [Fact]
    public void V4Save_MigratesWithNoFavorProgress()
    {
        var path = Path.Combine(_dir, "v4");
        new SaveStore(path).Save(NewWorld(), "hash");
        foreach (var name in new[] { SaveFormat.WorldFile, SaveFormat.EntitiesFile })
            Rewrite(Path.Combine(path, name), json =>
            {
                json["schema_version"] = 4;
                if (name == SaveFormat.WorldFile) json["m2"] = new JsonObject(); // the v4 shape
            });

        var back = new SaveStore(path).Load().World;
        Assert.Empty(back.Favors.Open);
        Assert.True(Give(back, Inv(("stone", 1))).Ok);
    }

    private static void Rewrite(string file, Action<JsonObject> edit)
    {
        JsonObject json;
        using (var gz = new GZipStream(File.OpenRead(file), CompressionMode.Decompress)) json = JsonNode.Parse(gz)!.AsObject();
        edit(json);
        using var o = new GZipStream(File.Create(file), CompressionLevel.Fastest);
        o.Write(Encoding.UTF8.GetBytes(json.ToJsonString()));
    }
}
