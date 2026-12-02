using Farm.Sim;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class LogisticsWorkerTests
{
    private const int Night = 22_000;

    private static void RipeCrop(Town_ t, string crop, int x, int y)
    {
        Assert.True(t.Farming.Till(t.World, x, y).Ok);
        Assert.True(t.Farming.Plant(t.World, x, y, crop).Ok);
        var def = Town_.Db.Crops[crop];
        t.World.SetCrop(x, y, new CropState(crop, FarmingSystem.RequiredGrowthTicks(def), 10 * WorldClock.TicksPerDay));
    }

    private static void DryCrop(Town_ t, string crop, int x, int y)
    {
        Assert.True(t.Farming.Till(t.World, x, y).Ok);
        Assert.True(t.Farming.Plant(t.World, x, y, crop).Ok);
        t.World.SetCrop(x, y, new CropState(crop, 0, 0));
    }

    // ---------------- eligibility ----------------

    [Fact]
    public void DaySpecies_NeverTakesJobsAtNight_ButDoesByDay()
    {
        var night = new Town_(Night);
        night.Stock(2, 2);
        RipeCrop(night, "wheat", 10, 10);
        night.Worker("treant", 5, 5);
        night.Run(1500);
        Assert.True(night.World.TryGetCrop(10, 10, out _), "treant must not harvest at night");

        var day = new Town_();
        day.Stock(2, 2);
        RipeCrop(day, "wheat", 10, 10);
        day.Worker("treant", 5, 5);
        Assert.True(day.RunUntil(() => !day.World.TryGetCrop(10, 10, out _), 1500) >= 0);
        Assert.True(day.RunUntil(() => day.Count("wheat") > 0, 1500) >= 0);
        Assert.InRange(day.Count("wheat"), 2, 3);
    }

    [Fact]
    public void NightCrop_IsHarvestedByTheNightWorkerOnly()
    {
        var w = new World();
        w.Clock.Restore(57, Night, 0); // first day of autumn: mana_bloom's season
        var t = new Town_(w);
        t.Stock(2, 2);
        RipeCrop(t, "mana_bloom", 10, 10);
        t.Worker("cobble_golem", 5, 5); // no farm capability
        t.Run(1500);
        Assert.True(t.World.TryGetCrop(10, 10, out _));
        t.Worker("lantern_moth", 6, 6);
        Assert.True(t.RunUntil(() => t.Count("mana_bloom") > 0, 2500) >= 0);
    }

    [Fact]
    public void WorkerWithoutCapability_OrPriorityZero_NeverTakesTheJob()
    {
        var t = new Town_();
        t.Stock(2, 2);
        RipeCrop(t, "wheat", 10, 10);
        t.Worker("cobble_golem", 5, 5);
        t.Run(1500);
        Assert.True(t.World.TryGetCrop(10, 10, out _));

        var treant = t.Worker("treant", 6, 6);
        Workers.SetPriority(treant, "farm", 0);
        t.Run(1500);
        Assert.True(t.World.TryGetCrop(10, 10, out _), "priority 0 turns the work type off");

        Workers.SetPriority(treant, "farm", 4);
        Assert.True(t.RunUntil(() => !t.World.TryGetCrop(10, 10, out _), 1500) >= 0);
    }

    [Fact]
    public void EnvironmentIsAHardFilter()
    {
        var t = new Town_();
        for (var y = 40; y < 43; y++)
            for (var x = 40; x < 43; x++) t.World.SetTile(x, y, new Tile(0, Tile.IndoorFlag));
        var indoor = t.Stock(40, 40);
        var mill = t.Station("mill", 10, 2);
        var ms = Workstations.GetState(mill);
        ms.Output.Add(Town_.Db, "flour", 2);
        Workstations.SetState(mill, ms);
        Stockpiles.Configure(indoor, new StockpileFilter { AllowItems = ["flour"] }, 3);

        t.Worker("lantern_moth", 8, 8); // outdoor + indoor, night only -> wrong band at 06:00
        t.Worker("treant", 8, 9);       // outdoor only: can't deliver indoors
        t.Run(1500);
        Assert.Equal(2, Workstations.GetState(mill).Output.Count("flour"));

        t.Worker("cobble_golem", 9, 9); // indoor-capable
        Assert.True(t.RunUntil(() => Stockpiles.GetState(indoor).Items.Count("flour") == 2, 3000) >= 0);
    }

    [Fact]
    public void PinnedWorker_PrefersItsStation()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 6);
        t.Store("sunberry", 6);
        var mill = t.Station("mill", 10, 2);
        var press = t.Station("press", 10, 8);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 2, priority: 5); // mill would win on bill priority
        Bills.Add(t.World, Town_.Db, press, "jam_from_sunberry", BillModes.DoN, 2, priority: 1);
        var golem = t.Worker("cobble_golem", 4, 4);
        Workers.SetPinned(golem, press.Id);
        Assert.True(t.RunUntil(() => Workers.GetState(golem).Job is not null, 100) >= 0);
        Assert.Equal(press.Id, Workers.GetState(golem).Job!.Station);

        // Unpinned: the higher-priority bill wins.
        var t2 = new Town_();
        t2.Stock(2, 2); t2.Store("wheat", 6); t2.Store("sunberry", 6);
        var mill2 = t2.Station("mill", 10, 2);
        var press2 = t2.Station("press", 10, 8);
        Bills.Add(t2.World, Town_.Db, mill2, "flour_from_wheat", BillModes.DoN, 2, priority: 5);
        Bills.Add(t2.World, Town_.Db, press2, "jam_from_sunberry", BillModes.DoN, 2, priority: 1);
        var golem2 = t2.Worker("cobble_golem", 4, 4);
        Assert.True(t2.RunUntil(() => Workers.GetState(golem2).Job is not null, 100) >= 0);
        Assert.Equal(mill2.Id, Workers.GetState(golem2).Job!.Station);
    }

    // ---------------- needs & upkeep ----------------

    [Fact]
    public void Organic_EatsBetweenJobs_WhenHungry()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("sunberry", 3);
        var treant = t.Worker("treant", 8, 8);
        var s = t.State(treant); s.Need.Food = 0.25; Workers.SetState(treant, s);
        Assert.True(t.RunUntil(() => t.State(treant).Need.Food > 0.9, 400) >= 0);
        Assert.Equal(2, t.Count("sunberry"));
        Assert.False(t.State(treant).Napping);
    }

    [Fact]
    public void Hunger_DoesNotInterruptARunningJob_ButEatingFollowsIt()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 2);
        RipeCrop(t, "wheat", 14, 14);
        var treant = t.Worker("treant", 6, 6);
        Assert.True(t.RunUntil(() => t.State(treant).Job?.Kind == JobKind.Harvest, 100) >= 0);
        var s = t.State(treant); s.Need.Food = 0.1; Workers.SetState(treant, s); // hungry mid-job
        t.Run(3);
        Assert.Equal(JobKind.Harvest, t.State(treant).Job?.Kind); // still on the job
        Assert.True(t.RunUntil(() => !t.World.TryGetCrop(14, 14, out _), 1500) >= 0);
        Assert.True(t.RunUntil(() => t.State(treant).Need.Food > 0.9, 1500) >= 0, "eats right after delivering");
    }

    [Fact]
    public void Organic_NapsWhenNothingToEat_AndRecoversWhenFoodArrives()
    {
        var t = new Town_();
        t.Stock(2, 2);
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant); s.Need.Food = 0.2; Workers.SetState(treant, s);
        t.Run(60);
        Assert.Equal(Activities.Napping, t.State(treant).Activity);
        Assert.True(t.State(treant).Napping);

        t.Store("wheat", 2);
        Assert.True(t.RunUntil(() => t.State(treant).Need.Food > 0.9, 600) >= 0);
        Assert.False(t.State(treant).Napping);
        Assert.NotEqual(Activities.Napping, t.State(treant).Activity);
    }

    [Fact]
    public void NappingWorker_WorksAtHalfSpeed()
    {
        static int TicksToHarvest(bool napping)
        {
            var t = new Town_();
            t.Stock(2, 2);
            RipeCrop(t, "wheat", 40, 40);
            var treant = t.Worker("treant", 40, 38);
            var s = t.State(treant); s.Need.Food = napping ? 0.1 : 1.0; s.Napping = napping; Workers.SetState(treant, s);
            return t.RunUntil(() => t.Count("wheat") > 0, 3000);
        }
        var normal = TicksToHarvest(false);
        var slow = TicksToHarvest(true);
        Assert.True(normal > 0 && slow > normal * 1.7, $"normal={normal} napping={slow}");
    }

    [Fact]
    public void Golem_BurnsFuelOnlyWhileWorking()
    {
        var t = new Town_();
        t.Stock(2, 2);
        var golem = t.Worker("cobble_golem", 4, 4);
        t.Run(2000);
        Assert.Equal(8.0, t.State(golem).Fuel!.Value, 6); // idle: no burn

        t.Store("wheat", 20);
        var mill = t.Station("mill", 10, 2);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 6);
        t.Run(3000);
        Assert.True(t.State(golem).Fuel!.Value < 8.0);
    }

    [Fact]
    public void Golem_SelfRefuelsBelowTwentyFivePercent_BetweenJobs()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("mana_fuel", 5);
        var golem = t.Worker("cobble_golem", 6, 6);
        var s = t.State(golem); s.Fuel = 1.5; Workers.SetState(golem, s); // 18.75% of 8
        Assert.True(t.RunUntil(() => t.State(golem).Fuel > 6.0, 600) >= 0); // 1.5 + the 5 fuel in stock
        Assert.Equal(0, t.Count("mana_fuel"));

        var healthy = t.Worker("cobble_golem", 7, 7);
        var before = t.Count("mana_fuel");
        t.Run(300);
        Assert.Equal(before, t.Count("mana_fuel")); // a full tank never self-refuels
        Assert.Equal(8.0, t.State(healthy).Fuel!.Value, 6);
    }

    [Fact]
    public void EmptyTank_InterruptsTheJob_ReleasesClaims_AndDropsCarriedItems()
    {
        var t = new Town_();
        var zone = t.Stock(2, 2);
        var mill = t.Station("mill", 40, 40);
        var ms = Workstations.GetState(mill);
        ms.Output.Add(Town_.Db, "flour", 3);
        Workstations.SetState(mill, ms);
        var golem = t.Worker("cobble_golem", 41, 38);
        var s = t.State(golem); s.Fuel = 0.05; Workers.SetState(golem, s); // dies mid-walk
        Assert.True(t.RunUntil(() => t.State(golem).Carry is not null, 200) >= 0);
        Assert.NotEmpty(t.State(golem).Job!.Claims);

        Assert.True(t.RunUntil(() => t.State(golem).Activity == Activities.IdleUnpowered, 3000) >= 0);
        var after = t.State(golem);
        Assert.Null(after.Job);
        Assert.Null(after.Carry);
        Assert.Equal(0, t.Engine.Reservations.Count);
        // Nothing lost: the flour is in the zone (dropped into the nearest valid stockpile) or still at the mill.
        Assert.Equal(3, Stockpiles.GetState(zone).Items.Count("flour") + Workstations.GetState(mill).Output.Count("flour"));
    }

    [Fact]
    public void UnpoweredGolem_IsRefueledByAnotherGolem()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("mana_fuel", 6);
        var dead = t.Worker("cobble_golem", 20, 20);
        var s = t.State(dead); s.Fuel = 0; Workers.SetState(dead, s);
        t.Run(5);
        Assert.Equal(Activities.IdleUnpowered, t.State(dead).Activity);
        t.Run(500);
        Assert.Equal(Activities.IdleUnpowered, t.State(dead).Activity); // nobody can help yet

        t.Worker("cobble_golem", 6, 6);
        Assert.True(t.RunUntil(() => t.State(dead).Fuel > 0, 2000) >= 0);
        Assert.NotEqual(Activities.IdleUnpowered, t.State(dead).Activity);
    }

    [Fact]
    public void UnpoweredGolem_CanBeRefueledByHand()
    {
        var t = new Town_();
        var golem = t.Worker("cobble_golem", 20, 20);
        var s = t.State(golem); s.Fuel = 0; Workers.SetState(golem, s);
        t.Run(5);
        var inv = new Inventory();
        inv.Add(Town_.Db, "mana_fuel", 20);
        Assert.Equal(8, Workers.HandRefuel(Town_.Db, golem, inv));
        Assert.Equal(12, inv.Count("mana_fuel"));
        Assert.Equal(Activities.Idle, t.State(golem).Activity);
    }

    [Fact]
    public void HandFeeding_ClearsNapping()
    {
        var t = new Town_();
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant); s.Need.Food = 0.1; s.Napping = true; Workers.SetState(treant, s);
        var inv = new Inventory();
        inv.Add(Town_.Db, "sunberry", 1);
        Assert.True(Workers.HandFeed(Town_.Db, treant, inv));
        Assert.Equal(1.0, t.State(treant).Need.Food);
        Assert.False(Workers.HandFeed(Town_.Db, treant, new Inventory())); // nothing edible
    }

    [Fact]
    public void ShiftEnd_FinishesTheCurrentJob_ThenWalksHomeAndRests()
    {
        // A day worker is mid-haul when 20:00 arrives.
        var t = new Town_(WorldClock.NightBandStartTick - 30);
        t.Stock(2, 2);
        var home = t.Habitat("loam_patch", 20, 20);
        var mill = t.Station("mill", 10, 2);
        var press = t.Station("press", 10, 8);
        foreach (var (st, item) in new[] { (mill, "flour"), (press, "sunberry_jam") })
        {
            var state = Workstations.GetState(st);
            state.Output.Add(Town_.Db, item, 2);
            Workstations.SetState(st, state);
        }
        var treant = t.Worker("treant", 6, 6);
        var hs = Habitats.GetState(home); hs.Occupant = treant.Id; Habitats.SetState(home, hs);
        var s = t.State(treant); s.Home = home.Id; Workers.SetState(treant, s);

        Assert.True(t.RunUntil(() => t.State(treant).Job is not null, 30) >= 0);
        Assert.Equal(JobKind.Haul, t.State(treant).Job!.Kind);

        Assert.True(t.RunUntil(() => t.State(treant).Activity == Activities.Resting, 3000) >= 0);
        Assert.True(t.World.Clock.TickOfDay > WorldClock.NightBandStartTick);
        // It finished the haul it had (exactly one item type delivered) but did not start the other.
        var delivered = Stockpiles.All(t.World).Sum(z => Stockpiles.GetState(z).Items.Total);
        Assert.Equal(2, delivered);
        Assert.Equal(2, Workstations.All(t.World).Sum(x => Workstations.GetState(x).Output.Total));
        Assert.True(Math.Abs(treant.X - 20) + Math.Abs(treant.Y - 20) <= 1);
        t.Run(500);
        Assert.Equal(Activities.Resting, t.State(treant).Activity);
        Assert.Null(t.State(treant).Job);

        // Next morning it clocks back in and finishes the other haul.
        t.Run(WorldClock.TicksPerDay);
        Assert.NotEqual(Activities.Resting, t.State(treant).Activity);
        Assert.Equal(4, Stockpiles.All(t.World).Sum(z => Stockpiles.GetState(z).Items.Total));
    }

    [Fact]
    public void Aging_AdvancesWithTheCalendar_AndStageIsSaved()
    {
        var t = new Town_();
        var treant = t.Worker("treant", 5, 5);
        Assert.Equal(0, t.State(treant).AgeDays);
        Assert.Equal("sproutling", t.State(treant).StageId);
        t.Run(WorldClock.TicksPerDay * 3);
        Assert.Equal(3, t.State(treant).AgeDays);
        Assert.Equal("sproutling", t.State(treant).StageId); // M1 only defines stage 0
    }

    [Fact]
    public void Merchant_SellsAGolem_OnlyWhenAffordable()
    {
        var t = new Town_();
        Assert.Null(Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5)); // 0 gold
        Assert.Null(Workers.Purchase(t.World, Town_.Db, "treant", 5, 5)); // not for sale: lured
        t.World.Treasury = 520;
        var golem = Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5);
        Assert.NotNull(golem);
        Assert.Equal(20, t.World.Treasury);
        Assert.Equal(8.0, t.State(golem!).Fuel);
    }

    // ---------------- reservations ----------------

    [Fact]
    public void TwoWorkers_NeverDoubleClaimOneCrop()
    {
        var t = new Town_();
        t.Stock(2, 2);
        RipeCrop(t, "wheat", 14, 14);
        t.Worker("treant", 13, 13);
        t.Worker("treant", 15, 15);
        // Run() asserts the reservation invariants every tick.
        Assert.True(t.RunUntil(() => t.Count("wheat") > 0, 1500) >= 0);
        t.Run(300);
        Assert.InRange(t.Count("wheat"), 2, 3); // harvested once
    }

    [Fact]
    public void ManyWorkers_ShareManyTasks_WithoutCollisions()
    {
        var t = new Town_();
        t.Stock(2, 2, 4, 4);
        for (var i = 0; i < 12; i++) RipeCrop(t, "wheat", 20 + i, 20);
        for (var i = 0; i < 4; i++) t.Worker("treant", 10 + i, 10);
        Assert.True(t.RunUntil(() => Enumerable.Range(0, 12).All(i => !t.World.TryGetCrop(20 + i, 20, out _)), 6000) >= 0);
        t.Run(1500);
        Assert.InRange(t.Count("wheat"), 24, 36);
        Assert.Equal(0, t.Engine.Reservations.Count);
    }

    [Fact]
    public void VanishingTarget_FailsTheJob_AndTheWorkerRecovers()
    {
        var t = new Town_();
        t.Stock(2, 2);
        RipeCrop(t, "wheat", 30, 30);
        RipeCrop(t, "wheat", 5, 30);
        var treant = t.Worker("treant", 31, 28);
        Assert.True(t.RunUntil(() => t.State(treant).Job?.Kind == JobKind.Harvest, 100) >= 0);
        t.World.RemoveCrop(30, 30); // someone else got it first
        Assert.True(t.RunUntil(() => t.State(treant).Job is null || t.State(treant).Job!.Key != "harvest:30,30", 600) >= 0);
        Assert.True(t.RunUntil(() => !t.World.TryGetCrop(5, 30, out _), 4000) >= 0, "falls back to the other crop (no deadlock)");
        t.Run(400);
        Assert.Equal(0, t.Engine.Reservations.Count);
    }

    [Fact]
    public void Dry_Crops_AreWateredFromTheWell()
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Station("well", 20, 2);
        DryCrop(t, "wheat", 14, 14);
        t.Worker("treant", 10, 10);
        Assert.True(t.RunUntil(() => t.World.TryGetCrop(14, 14, out var c) && c.Moisture > 0, 2000) >= 0);
        Assert.Equal(0, t.Engine.Reservations.Count);
    }

    [Fact]
    public void UnreachableTarget_BacksOff_InsteadOfSpinning()
    {
        var t = new Town_();
        t.Stock(2, 2);
        foreach (var (x, y) in new[] { (28, 28), (30, 28), (32, 28), (28, 30), (32, 30), (28, 32), (30, 32), (32, 32) })
            t.Station("mill", x, y);
        RipeCrop(t, "wheat", 30, 30); // sealed inside the ring
        RipeCrop(t, "wheat", 10, 40);
        t.Worker("treant", 5, 5);
        Assert.True(t.RunUntil(() => !t.World.TryGetCrop(10, 40, out _), 4000) >= 0, "reachable work still gets done");
        Assert.True(t.World.TryGetCrop(30, 30, out _));
    }
}
