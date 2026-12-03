using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>M1 Step 9: treasury, merchant, contracts and the Town Ledger tech gate (sim level + over the wire).</summary>
public sealed class EconomyTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly string _dir = TestPaths.NewTempDir();
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static Inventory Inv(params (string, int)[] items)
    {
        var inv = new Inventory(24);
        foreach (var (i, n) in items) inv.Add(Db, i, n);
        return inv;
    }

    // ---------------------------------------------------------------- treasury / merchant

    [Fact]
    public void BuyItem_ChargesTreasuryAndFillsInventory()
    {
        var w = new World { Treasury = 20 };
        var inv = Inv();
        Assert.True(Merchant.BuyItem(w, Db, inv, "wheat_seed", 5).Ok);
        Assert.Equal(5, inv.Count("wheat_seed"));
        Assert.Equal(5, w.Treasury);
    }

    [Fact]
    public void BuyItem_RejectsUnaffordableUnsoldAndBadQuantity_WithoutMutation()
    {
        var w = new World { Treasury = 10 };
        var inv = Inv();
        Assert.Equal(EconomyError.InsufficientFunds, Merchant.BuyItem(w, Db, inv, "mana_bloom_seed", 2).Error);
        Assert.Equal(EconomyError.NotForSale, Merchant.BuyItem(w, Db, inv, "flour", 1).Error);
        Assert.Equal(EconomyError.BadQuantity, Merchant.BuyItem(w, Db, inv, "wheat_seed", 0).Error);
        Assert.Equal(EconomyError.BadQuantity, Merchant.BuyItem(w, Db, inv, "wheat_seed", -3).Error);
        Assert.Equal(10, w.Treasury);
        Assert.Equal(0, inv.Total);
    }

    [Fact]
    public void BuyItem_FullInventory_IsAtomic()
    {
        var w = new World { Treasury = 1000 };
        var inv = new Inventory(1);
        inv.Add(Db, "wheat_seed", 1);
        var stack = Db.Items["sunberry_seed"].Stack;
        Assert.Equal(EconomyError.InventoryFull, Merchant.BuyItem(w, Db, inv, "sunberry_seed", stack).Error);
        Assert.Equal(1000, w.Treasury);
    }

    [Fact]
    public void BuyGolem_SpawnsConstructWorker_AndChargesPrice()
    {
        var w = new World { Treasury = 600 };
        Assert.True(Merchant.BuySpecies(w, Db, "cobble_golem", 10, 10, out var e).Ok);
        Assert.NotNull(e);
        Assert.True(Workers.IsWorker(e!));
        Assert.Equal("construct", Db.Species[Workers.GetState(e!).Species].Kind);
        Assert.Equal(100, w.Treasury);
        Assert.Equal(EconomyError.InsufficientFunds, Merchant.BuySpecies(w, Db, "cobble_golem", 10, 10, out var none).Error);
        Assert.Null(none);
        Assert.Equal(EconomyError.NotForSale, Merchant.BuySpecies(w, Db, "wild_thing", 10, 10, out _).Error);
        Assert.Equal(100, w.Treasury);
        Assert.Single(Workers.All(w));
    }

    // ---------------------------------------------------------------- contracts

    [Fact]
    public void Contract_FromInventory_PaysTreasuryOnce()
    {
        var w = new World();
        var inv = Inv(("flour", 6));
        Assert.True(Contracts.Fulfill(w, Db, "contract_flour_starter", inv, useStockpiles: false).Ok);
        Assert.Equal(1, inv.Count("flour"));
        Assert.Equal(80, w.Treasury);
        Assert.Contains("contract_flour_starter", w.Contracts.Completed);
        Assert.Equal(EconomyError.ContractDone, Contracts.Fulfill(w, Db, "contract_flour_starter", inv, false).Error);
        Assert.Equal(80, w.Treasury);
        Assert.DoesNotContain(Contracts.Active(w, Db), c => c.Id == "contract_flour_starter");
    }

    [Fact]
    public void Contract_MissingItems_LeavesEverythingUntouched()
    {
        var w = new World();
        var inv = Inv(("flour", 4));
        Assert.Equal(EconomyError.MissingItems, Contracts.Fulfill(w, Db, "contract_flour_starter", inv, true).Error);
        Assert.Equal(4, inv.Count("flour"));
        Assert.Equal(0, w.Treasury);
        Assert.Empty(w.Contracts.Completed);
        Assert.Equal(EconomyError.UnknownContract, Contracts.Fulfill(w, Db, "nope", inv, true).Error);
    }

    [Fact]
    public void Contract_DrawsTheRemainderFromStockpiles_OnlyWhenAllowed()
    {
        var w = new World();
        var zone = Stockpiles.Create(w, Db, 5, 5, 3, 3)!;
        var zs = Stockpiles.GetState(zone);
        zs.Items.Add(Db, "sunberry_jam", 3);
        Stockpiles.SetState(zone, zs);
        var inv = Inv(("sunberry_jam", 1));

        Assert.Equal(EconomyError.MissingItems, Contracts.Fulfill(w, Db, "contract_jam_order", inv, useStockpiles: false).Error);
        Assert.True(Contracts.Fulfill(w, Db, "contract_jam_order", inv, useStockpiles: true).Ok);
        Assert.Equal(0, inv.Count("sunberry_jam"));
        Assert.Equal(0, Town.Count(w, "sunberry_jam"));
        Assert.Equal(100, w.Treasury);
    }

    [Fact]
    public void Contract_Expires_AfterItsDay()
    {
        var w = new World();
        var def = new ContractDef { Id = "contract_flour_starter", Wants = [new ItemStackDef { Item = "flour", N = 1 }], RewardGold = 5, ExpiresDay = 2 };
        w.Clock.Restore(2, 0, 0);
        Assert.Equal(ContractStatus.Active, Contracts.StatusOf(w, def));
        w.Clock.Restore(3, 0, 0);
        Assert.Equal(ContractStatus.Expired, Contracts.StatusOf(w, def));
    }

    [Fact]
    public void Contract_Expired_CannotBeFulfilled()
    {
        var expiring = new ContractDef { Id = "c_exp", Wants = [new ItemStackDef { Item = "flour", N = 1 }], RewardGold = 5, ExpiresDay = 1 };
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var contracts = new Dictionary<string, ContractDef>(db.Contracts) { [expiring.Id] = expiring };
        var patched = new ContentDatabase
        {
            Items = db.Items, Crops = db.Crops, Workstations = db.Workstations, Recipes = db.Recipes, Species = db.Species,
            Habitats = db.Habitats, LureRules = db.LureRules, Contracts = contracts, Merchant = db.Merchant, Config = db.Config, Hash = db.Hash, Warnings = db.Warnings,
        };
        var w = new World();
        w.Clock.Restore(2, 0, 0);
        w.Tech.Add(Tech.MarketBuilt); // merchant present on day 2
        var inv = Inv(("flour", 1));
        Assert.Equal(EconomyError.ContractExpired, Contracts.Fulfill(w, patched, "c_exp", inv, true).Error);
        Assert.Equal(1, inv.Count("flour"));
    }

    [Fact]
    public void Contract_TakingStockAHaulJobHasClaimed_FailsTheJobCleanly()
    {
        var t = new Town_();
        var from = t.Stock(2, 2, 3, 3, priority: 1);
        var to = t.Stock(40, 40, 3, 3, priority: 3);
        t.Store("flour", 5); // lands in the highest-priority zone; move it to the low-priority one so a re-haul is wanted
        var moved = Stockpiles.GetState(to); var low = Stockpiles.GetState(from);
        low.Items.Add(Town_.Db, "flour", moved.Items.Count("flour")); moved.Items.Remove("flour", moved.Items.Count("flour"));
        Stockpiles.SetState(from, low); Stockpiles.SetState(to, moved);
        var worker = t.Worker("treant", 20, 20);

        // Wait for a haul job that holds claims and has not picked anything up yet.
        Assert.True(t.RunUntil(() => t.State(worker).Job is { Kind: JobKind.Haul, Claims.Count: > 0 } && t.State(worker).Carry is null, 200) >= 0);
        var job = t.State(worker).Job!;
        var claimedSrc = job.Claims.Select(c => c.Key).ToList();
        Assert.NotEmpty(claimedSrc);

        // A contract takes the very stock the job reserved.
        Assert.True(Contracts.Fulfill(t.World, Town_.Db, "contract_flour_starter", new Inventory(24), useStockpiles: true).Ok);
        Assert.Equal(0, t.Count("flour"));

        t.Run(400); // Run() asserts CheckInvariants every tick and would throw
        var after = t.State(worker);
        Assert.Null(after.Job); // the invalidated job was dropped and its claims released; nothing else to haul
        Assert.Null(after.Carry);
        Assert.Equal(0, t.Count("flour"));
        Assert.Equal(80, t.World.Treasury);
        Assert.Empty(t.Engine.CheckInvariants(t.World));
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == "item_lost");
    }

    // ---------------------------------------------------------------- tech + persistence

    [Fact]
    public void BuyTech_UnlocksTownLedger_OncePerWorld()
    {
        var w = new World { Treasury = 200 };
        Assert.True(Merchant.BuyTech(w, Db, Tech.TownLedger).Ok);
        Assert.Contains(Tech.TownLedger, w.Tech);
        Assert.Equal(50, w.Treasury);
        Assert.Equal(EconomyError.AlreadyOwned, Merchant.BuyTech(w, Db, Tech.TownLedger).Error);
        Assert.Equal(EconomyError.NotForSale, Merchant.BuyTech(w, Db, "time_travel").Error);
        Assert.Equal(50, w.Treasury);
    }

    [Fact]
    public void BuyTech_Unaffordable_Rejected()
    {
        var w = new World { Treasury = 149 };
        Assert.Equal(EconomyError.InsufficientFunds, Merchant.BuyTech(w, Db, Tech.TownLedger).Error);
        Assert.Empty(w.Tech);
    }

    [Fact]
    public void TreasuryTechAndContracts_SurviveSaveAndLoad()
    {
        var w = new World { Treasury = 777 };
        w.Tech.Add(Tech.TownLedger);
        w.Contracts.Completed.Add("contract_jam_order");
        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(w, Db.Hash);
        var back = store.Load().World;
        Assert.Equal(777, back.Treasury);
        Assert.Contains(Tech.TownLedger, back.Tech);
        Assert.Equal(["contract_jam_order"], back.Contracts.Completed);
    }

    [Fact]
    public void V2Save_MigratesToV3_WithEmptyContracts()
    {
        var w = new World { Treasury = 42 };
        w.Tech.Add(Tech.TownLedger);
        new SaveStore(Path.Combine(_dir, "old"), new SaveMigrator(2)).Save(w, Db.Hash); // a v2-era save
        Assert.True(SaveFormat.CurrentVersion >= 3);
        var back = new SaveStore(Path.Combine(_dir, "old")).Load().World; // current build runs the v2 -> v3 step
        Assert.Equal(42, back.Treasury);
        Assert.Contains(Tech.TownLedger, back.Tech);
        Assert.Empty(back.Contracts.Completed);
    }

    // ---------------------------------------------------------------- over the wire (server-authoritative)

    private static SoloHost NewHost(long treasury)
    {
        var opt = new ServerOptions { StartingTreasury = treasury, StartingItems = [new ItemStack("flour", 5)] };
        var h = new SoloHost(new World(Db.Config.DaysPerSeason), Db, "client-secret-number-0002-abcdef", "tester", opt);
        for (var i = 0; i < 10 && h.Client.State != ClientState.Connected; i++) h.Step();
        return h;
    }

    private static CommandStatus Send(SoloHost h, Intent i)
    {
        var seq = h.Client.Send(i);
        for (var n = 0; n < 6 && !h.Client.Acks.ContainsKey(seq); n++) h.Step();
        for (var n = 0; n < 3; n++) h.Step();
        return h.Client.Acks[seq].Status;
    }

    [Fact]
    public void M1Loop_OverTheWire_ContractThenGolemThenLedger()
    {
        using var h = NewHost(0);
        Assert.False(h.Client.HasTech(Tech.TownLedger));
        Assert.Equal(CommandStatus.Rejected, Send(h, new BuyTechIntent { Tech = Tech.TownLedger }));

        Assert.Equal(CommandStatus.Ok, Send(h, new FulfillContractIntent { ContractId = "contract_flour_starter" }));
        Assert.Equal(80, h.Client.Treasury);
        Assert.Equal(0, h.Client.Inventory.GetValueOrDefault("flour"));
        Assert.Equal(1, h.Client.Contracts.Count(c => c.Status == (int)ContractStatus.Completed));
        Assert.Equal(CommandStatus.Rejected, Send(h, new FulfillContractIntent { ContractId = "contract_flour_starter" }));
        Assert.Equal(CommandStatus.Invalid, Send(h, new FulfillContractIntent { ContractId = "bogus" }));

        h.Server.World.Treasury += 1000; // later contracts' payout, shortcut
        Assert.Equal(CommandStatus.Ok, Send(h, new HireWorkerIntent { Species = "cobble_golem" }));
        Assert.Contains(h.Server.World.Entities, e => Workers.IsWorker(e) && e.Def == "cobble_golem");
        Assert.Equal(CommandStatus.Ok, Send(h, new BuyTechIntent { Tech = Tech.TownLedger }));
        Assert.True(h.Client.HasTech(Tech.TownLedger));
        Assert.Equal(1080 - 500 - 150, h.Client.Treasury);
        Assert.Equal(CommandStatus.Rejected, Send(h, new BuyTechIntent { Tech = Tech.TownLedger }));
    }

    [Fact]
    public void BuyItemIntent_AddsToInventory_AndRejectsUnaffordable()
    {
        using var h = NewHost(20);
        Assert.Equal(CommandStatus.Ok, Send(h, new BuyItemIntent { Item = "wheat_seed", N = 4 }));
        Assert.Equal(4, h.Client.Inventory["wheat_seed"]);
        Assert.Equal(8, h.Client.Treasury);
        Assert.Equal(CommandStatus.Rejected, Send(h, new BuyItemIntent { Item = "mana_bloom_seed", N = 1 }));
        Assert.Equal(CommandStatus.Invalid, Send(h, new BuyItemIntent { Item = "wheat_seed", N = -1 }));
        Assert.Equal(8, h.Client.Treasury);
    }

    [Fact]
    public void LedgerIntents_WorkWithoutTheUnlock_AndReplicatePriorities()
    {
        using var h = NewHost(500);
        Assert.Equal(CommandStatus.Ok, Send(h, new HireWorkerIntent { Species = "cobble_golem" }));
        var worker = h.Server.World.Entities.First(Workers.IsWorker);
        Assert.Equal(CommandStatus.Ok, Send(h, new SetWorkerPriorityIntent { WorkerId = worker.Id.Value, WorkType = "mill", Priority = 4 }));
        Assert.Equal(CommandStatus.Invalid, Send(h, new SetWorkerPriorityIntent { WorkerId = worker.Id.Value, WorkType = "mill", Priority = 9 }));
        Assert.Equal(CommandStatus.Invalid, Send(h, new SetWorkerPriorityIntent { WorkerId = worker.Id.Value, WorkType = "juggle", Priority = 1 }));
        Assert.Equal(4, Workers.GetState(worker).Priorities["mill"]);
        for (var i = 0; i < 12; i++) h.Step();
        var snap = Assert.Single(h.Client.Workers);
        Assert.Equal(4, snap.Priorities.Single(p => p.Item == "mill").N);

        Assert.Equal(CommandStatus.Ok, Send(h, new PlaceStockpileIntent { X = 129, Y = 129, W = 2, H = 2 }));
        var zone = Stockpiles.All(h.Server.World).Single();
        Assert.Equal(CommandStatus.Ok, Send(h, new SetStockpilePriorityIntent { StockpileId = zone.Id.Value, Priority = 4 }));
        Assert.Equal(4, Stockpiles.GetState(zone).Priority);
        Assert.Equal(CommandStatus.Invalid, Send(h, new SetStockpilePriorityIntent { StockpileId = zone.Id.Value, Priority = 5 }));

        Assert.Equal(CommandStatus.Ok, Send(h, new PlaceStationIntent { Def = "mill", X = 126, Y = 128 }));
        var mill = Workstations.All(h.Server.World).First();
        Assert.Equal(CommandStatus.Ok, Send(h, new AddBillIntent { StationId = mill.Id.Value, Recipe = "flour_from_wheat", Mode = "do_n", Target = 3 }));
        var bill = Workstations.GetState(mill).Bills.Single();
        Assert.Equal(CommandStatus.Invalid, Send(h, new AddBillIntent { StationId = mill.Id.Value, Recipe = "tart_from_flour_jam", Mode = "do_n", Target = 1 }));
        Assert.Equal(CommandStatus.Ok, Send(h, new BillControlIntent { StationId = mill.Id.Value, BillId = bill.Id.Value, Paused = true }));
        Assert.True(Workstations.GetState(mill).Bills.Single().Paused);
        Assert.Equal(CommandStatus.Ok, Send(h, new BillControlIntent { StationId = mill.Id.Value, BillId = bill.Id.Value, Remove = true }));
        Assert.Empty(Workstations.GetState(mill).Bills);
    }
}
