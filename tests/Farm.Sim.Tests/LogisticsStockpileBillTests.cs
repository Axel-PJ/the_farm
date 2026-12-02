using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class LogisticsStockpileBillTests
{
    private static StockpileState Filter(string[]? tags = null, string[]? items = null, string[]? deny = null) => new()
    {
        Filter = new StockpileFilter { AllowTags = [.. tags ?? []], AllowItems = [.. items ?? []], DenyItems = [.. deny ?? []] },
    };

    // ---------------- stockpiles ----------------

    [Fact]
    public void Filter_AllowsByTagOrItem_AndDenyWins()
    {
        var db = Town_.Db;
        Assert.True(Stockpiles.Accepts(db, Filter(), "flour")); // empty filter = everything
        Assert.True(Stockpiles.Accepts(db, Filter(tags: ["food_ingredient"]), "flour"));
        Assert.False(Stockpiles.Accepts(db, Filter(tags: ["food_ingredient"]), "mana_fuel"));
        Assert.True(Stockpiles.Accepts(db, Filter(items: ["mana_fuel"]), "mana_fuel"));
        Assert.False(Stockpiles.Accepts(db, Filter(tags: ["food_ingredient"], deny: ["flour"]), "flour"));
        Assert.True(Stockpiles.Accepts(db, Filter(tags: ["food_ingredient"], deny: ["flour"]), "wheat"));
    }

    [Fact]
    public void Zones_CannotOverlapEachOtherOrStations_AndRespectCapacity()
    {
        var t = new Town_();
        t.Stock(0, 0, 4, 4);
        Assert.Null(Stockpiles.Create(t.World, Town_.Db, 3, 3, 2, 2));
        var mill = t.Station("mill", 10, 10);
        Assert.Null(Stockpiles.Create(t.World, Town_.Db, 11, 11, 2, 2));
        Assert.NotNull(mill);
        var small = t.Stock(20, 20, 1, 1); // one slot: one stack of 99
        var inv = Stockpiles.GetState(small);
        Assert.Equal(99, Stockpiles.Room(Town_.Db, inv, "wheat"));
    }

    [Fact]
    public void ShareTown_CountsAcrossZones_OrWithinOne()
    {
        var t = new Town_();
        var a = t.Stock(0, 0, 1, 1, priority: 3);
        var b = t.Stock(5, 0, 1, 1, priority: 1);
        Assert.Equal(99, t.Store("wheat", 99));
        Assert.Equal(60, Logistics.Town.Store(t.World, Town_.Db, "wheat", 60)); // overflows into the second zone
        Assert.Equal(159, t.Count("wheat"));
        Assert.Equal(99, Logistics.Town.Count(t.World, "wheat", $"stockpile:{a.Id}"));
        Assert.Equal(60, Logistics.Town.Count(t.World, "wheat", $"stockpile:{b.Id}"));
        Assert.Equal(0, Logistics.Town.Count(t.World, "wheat", "stockpile:99999"));
    }

    [Fact]
    public void Output_GoesToHighestPriorityAcceptingZone()
    {
        var t = new Town_();
        var low = t.Stock(0, 0, priority: 1);
        var high = t.Stock(0, 6, priority: 3);
        var noFlour = t.Stock(0, 12, filter: new StockpileFilter { DenyItems = ["flour"] }, priority: 4);
        var mill = t.Station("mill", 10, 4);
        var ms = Workstations.GetState(mill);
        ms.Output.Add(Town_.Db, "flour", 3);
        Workstations.SetState(mill, ms);
        t.Worker("cobble_golem", 6, 6);

        Assert.True(t.RunUntil(() => Workstations.GetState(mill).Output.Total == 0 && t.Engine.Reservations.Count == 0, 3000) >= 0);
        Assert.Equal(3, Stockpiles.GetState(high).Items.Count("flour"));
        Assert.Equal(0, Stockpiles.GetState(low).Items.Count("flour"));
        Assert.Equal(0, Stockpiles.GetState(noFlour).Items.Count("flour"));
    }

    [Fact]
    public void ItemsRejectedByNewFilter_OrBelowBetterZone_AreRehauled()
    {
        var t = new Town_();
        var old = t.Stock(0, 0, priority: 2);
        var better = t.Stock(0, 6, priority: 3);
        t.Store("flour", 4); // lands in the highest-priority zone
        Assert.Equal(4, Stockpiles.GetState(better).Items.Count("flour"));
        // Re-prioritise: 'old' becomes the preferred home, and 'better' stops accepting flour.
        Stockpiles.Configure(better, new StockpileFilter { DenyItems = ["flour"] });
        t.Worker("cobble_golem", 3, 3);
        Assert.True(t.RunUntil(() => Stockpiles.GetState(old).Items.Count("flour") == 4, 3000) >= 0);
        Assert.Equal(0, Stockpiles.GetState(better).Items.Count("flour"));

        // Strictly higher priority attracts items, but equal priority never ping-pongs.
        Stockpiles.Configure(better, new StockpileFilter(), 5);
        Assert.True(t.RunUntil(() => Stockpiles.GetState(better).Items.Count("flour") == 4, 3000) >= 0);
        t.Run(600);
        Assert.Equal(4, Stockpiles.GetState(better).Items.Count("flour"));
    }

    // ---------------- bills ----------------

    private static (Town_ T, Entity Mill, Bill Bill) MillTown(string mode = BillModes.DoN, int target = 2)
    {
        var t = new Town_();
        t.Stock(2, 2);
        var mill = t.Station("mill", 10, 2);
        var bill = Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", mode, target)!;
        return (t, mill, bill);
    }

    private static BlockReason Reason(Town_ t, Entity station) => t.Engine.BillReport(t.World, station)[0].Reason;

    [Fact]
    public void Bills_RejectInvalidRecipeModeAndCountIn()
    {
        var t = new Town_();
        var mill = t.Station("mill", 10, 2);
        Assert.Null(Bills.Add(t.World, Town_.Db, mill, "jam_from_sunberry", BillModes.Forever));
        Assert.Null(Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", "sometimes"));
        Assert.Null(Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.Forever, countIn: "pantry"));
        Assert.NotNull(Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.UntilStock, 5, countIn: "stockpile:12"));
    }

    [Fact]
    public void BlockReasons_AreRecorded()
    {
        var (t, mill, bill) = MillTown();
        Assert.Equal(BlockReason.NoInputs, Reason(t, mill));

        t.Store("wheat", 4);
        Assert.Equal(BlockReason.None, Reason(t, mill));

        Bills.SetPaused(mill, bill.Id, true);
        Assert.Equal(BlockReason.Paused, Reason(t, mill));
        Bills.SetPaused(mill, bill.Id, false);

        var st = Workstations.GetState(mill);
        st.Output.Add(Town_.Db, "flour", 20);
        Workstations.SetState(mill, st);
        Assert.Equal(BlockReason.OutputFull, Reason(t, mill));

        st.Output.Remove("flour", 20);
        st.Bills[0].Done = 2;
        Workstations.SetState(mill, st);
        Assert.Equal(BlockReason.TargetMet, Reason(t, mill));

        st.Bills[0].Done = 0;
        st.Run = new ActiveRun { Recipe = "flour_from_wheat", Bill = bill.Id };
        Workstations.SetState(mill, st);
        Assert.Equal(BlockReason.InProgress, Reason(t, mill));
        st.Run.Bill = new EntityId(9999);
        Workstations.SetState(mill, st);
        Assert.Equal(BlockReason.StationBusy, Reason(t, mill));
    }

    [Fact]
    public void BlockReason_IsPersistedOnTheBill_AndSurvivesIntoTheLedger()
    {
        var (t, mill, _) = MillTown();
        t.Run(100);
        Assert.Equal(BlockReason.NoInputs, Workstations.GetState(mill).Bills[0].Block);
        Assert.Contains(t.World.Ledger, l => l.Kind == "bill_blocked" && l.Message.Contains("NoInputs"));
    }

    [Fact]
    public void UntilStock_CountsStockpiles_Buffers_AndItemsInTransit()
    {
        var (t, mill, bill) = MillTown(BillModes.UntilStock, 3);
        t.Store("wheat", 10);
        t.Store("flour", 1);
        Assert.Equal(BlockReason.None, Reason(t, mill)); // 1 of 3

        var hearth = t.Station("hearth", 20, 2);
        var hs = Workstations.GetState(hearth);
        hs.Input.Add(Town_.Db, "flour", 1); // buffers count too
        Workstations.SetState(hearth, hs);
        Assert.Equal(BlockReason.None, Reason(t, mill)); // 2 of 3

        var carrier = t.Worker("cobble_golem", 30, 30);
        var ws = Workers.GetState(carrier);
        ws.Carry = new ItemStack("flour", 1); // in transit
        ws.Job = new JobState { Kind = JobKind.Haul, Stops = [new Stop { Action = StopAction.DropOff, Entity = hearth.Id, Item = "flour", N = 1 }] };
        Workers.SetState(carrier, ws);
        Assert.Equal(BlockReason.TargetMet, Reason(t, mill)); // 3 of 3
        Assert.NotNull(bill);
    }

    [Fact]
    public void UntilStock_CountsOnlyTheChosenZone()
    {
        var t = new Town_();
        var a = t.Stock(2, 2, priority: 3);
        t.Stock(8, 2, priority: 1);
        var mill = t.Station("mill", 20, 2);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.UntilStock, 2, countIn: $"stockpile:{a.Id}");
        t.Store("wheat", 4);
        var other = Stockpiles.All(t.World).Last();
        var s = Stockpiles.GetState(other);
        s.Items.Add(Town_.Db, "flour", 5); // plenty of flour, but not in the counted zone
        Stockpiles.SetState(other, s);
        Assert.Equal(BlockReason.None, Reason(t, mill));
    }

    [Fact]
    public void DoN_RunsExactlyNTimes()
    {
        var (t, mill, _) = MillTown(BillModes.DoN, 3);
        t.Store("wheat", 20);
        t.Worker("cobble_golem", 4, 4);
        t.Run(6000);
        Assert.Equal(3, Workstations.GetState(mill).Bills[0].Done);
        Assert.Equal(3, t.Count("flour"));
        Assert.Equal(14, t.Count("wheat") + Workstations.GetState(mill).Input.Count("wheat")); // 20 - 6 consumed
    }

    [Fact]
    public void UntilStock_DoesNotOverproduce()
    {
        var (t, mill, _) = MillTown(BillModes.UntilStock, 3);
        t.Store("wheat", 40);
        t.Worker("cobble_golem", 4, 4);
        t.Run(8000);
        Assert.Equal(3, t.Count("flour"));
        var st = Workstations.GetState(mill);
        Assert.Equal(3, st.Bills[0].Done);
        Assert.Equal(0, st.Output.Total);
        Assert.Equal(BlockReason.TargetMet, st.Bills[0].Block);

        // Consume some flour: the bill wakes up and tops back up.
        Logistics.Town.Take(t.World, "flour", 2);
        t.Run(6000);
        Assert.Equal(3, t.Count("flour"));
    }

    [Fact]
    public void Forever_RunsUntilInputsRunOut()
    {
        var (t, mill, _) = MillTown(BillModes.Forever, 0);
        t.Store("wheat", 7);
        t.Worker("cobble_golem", 4, 4);
        t.Run(8000);
        Assert.Equal(3, t.Count("flour")); // 7 wheat -> 3 runs, 1 left over
        Assert.Equal(1, t.Count("wheat") + Workstations.GetState(mill).Input.Count("wheat"));
        Assert.Equal(BlockReason.NoInputs, Workstations.GetState(mill).Bills[0].Block);
    }

    [Fact]
    public void HigherPriorityBill_WinsTheStation()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 10);
        var mill = t.Station("mill", 10, 2);
        var lowBill = Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 1, priority: 1)!;
        var highBill = Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 1, priority: 5)!;
        t.Worker("cobble_golem", 4, 4);
        Assert.True(t.RunUntil(() => Workstations.GetState(mill).Bills.Any(b => b.Done > 0), 4000) >= 0);
        var bills = Workstations.GetState(mill).Bills;
        Assert.Equal(1, bills.Single(b => b.Id == highBill.Id).Done);
        Assert.Equal(0, bills.Single(b => b.Id == lowBill.Id).Done);
    }
}
