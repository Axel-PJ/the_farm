using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class StationTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly World _world = new();
    private readonly StationInteraction _s = new(Db);

    private Entity Place(string def, int x, int y) =>
        Workstations.Place(_world, Db, def, x, y) ?? throw new InvalidOperationException("placement failed");

    private static Inventory Bag(params (string, int)[] items)
    {
        var inv = new Inventory(10);
        foreach (var (i, n) in items) Assert.Equal(n, inv.Add(Db, i, n));
        return inv;
    }

    [Fact]
    public void AllM1Stations_ArePlaceable_FromContent()
    {
        var x = 0;
        foreach (var id in new[] { "mill", "press", "hearth", "infuser", "well" })
        {
            var e = Place(id, x, 0);
            x += 2;
            Assert.Equal(id, e.Def);
            Assert.True(Workstations.IsStation(e));
        }
        Assert.Equal(5, Workstations.All(_world).Count());
    }

    [Fact]
    public void Placement_RejectsOverlapAndOutOfBounds()
    {
        Place("mill", 10, 10);
        Assert.Null(Workstations.Place(_world, Db, "press", 11, 11));
        Assert.Null(Workstations.Place(_world, Db, "press", 255, 255)); // 2x2 spills off the map
        Assert.NotNull(Workstations.Place(_world, Db, "press", 12, 10)); // adjacent is fine
        Assert.Throws<ArgumentException>(() => Workstations.Place(_world, Db, "nope", 0, 0));
    }

    [Fact]
    public void Mill_ProgressesByWorkUnits_ThenProducesFlour()
    {
        var mill = Place("mill", 0, 0);
        var bag = Bag(("wheat", 4));
        Assert.Equal(4, _s.LoadInput(mill, bag, "wheat", 4).Amount);
        Assert.True(_s.StartRecipe(mill, "flour_from_wheat").Ok);
        Assert.Equal(2, Workstations.GetState(mill).Input.Count("wheat")); // 2 consumed up front

        var r = _s.Work(mill, 39);
        Assert.Equal(0, r.Amount);
        Assert.Equal(39, Workstations.GetState(mill).Run!.Progress);
        Assert.Equal(0, Workstations.GetState(mill).Output.Total);

        Assert.Equal(1, _s.Work(mill, 1).Amount);
        var st = Workstations.GetState(mill);
        Assert.Null(st.Run);
        Assert.Equal(1, st.Output.Count("flour"));
    }

    [Fact]
    public void ConvergenceChain_WheatAndSunberry_ToTart()
    {
        var mill = Place("mill", 0, 0);
        var press = Place("press", 2, 0);
        var hearth = Place("hearth", 4, 0);
        var bag = Bag(("wheat", 2), ("sunberry", 2));

        _s.LoadInput(mill, bag, "wheat", 2);
        Assert.True(_s.Craft(mill, "flour_from_wheat").Ok);
        _s.LoadInput(press, bag, "sunberry", 2);
        Assert.True(_s.Craft(press, "jam_from_sunberry").Ok);

        Assert.Equal(1, _s.CollectOutput(mill, bag).Amount);
        Assert.Equal(1, _s.CollectOutput(press, bag).Amount);
        Assert.Equal(1, bag.Count("flour"));
        Assert.Equal(1, bag.Count("sunberry_jam"));

        _s.LoadInput(hearth, bag, "flour", 1);
        Assert.Equal(StationStatus.MissingInputs, _s.StartRecipe(hearth, "tart_from_flour_jam").Status);
        _s.LoadInput(hearth, bag, "sunberry_jam", 1);
        Assert.True(_s.Craft(hearth, "tart_from_flour_jam").Ok);
        _s.CollectOutput(hearth, bag);
        Assert.Equal(1, bag.Count("sunberry_tart"));
        Assert.Equal(0, bag.Count("flour"));
    }

    [Fact]
    public void Infuser_MakesTwoManaFuel_FromTwoBlooms()
    {
        var inf = Place("infuser", 0, 0);
        var bag = Bag(("mana_bloom", 2));
        _s.LoadInput(inf, bag, "mana_bloom", 2);
        Assert.True(_s.Craft(inf, "fuel_from_mana_bloom").Ok);
        Assert.Equal(2, _s.CollectOutput(inf, bag).Amount);
        Assert.Equal(2, bag.Count("mana_fuel"));
    }

    [Fact]
    public void InputBuffer_LimitsLoads_AndRejectsIrrelevantItems()
    {
        var mill = Place("mill", 0, 0);
        var bag = new Inventory();
        bag.Add(Db, "wheat", 30);
        Assert.Equal(20, _s.LoadInput(mill, bag, "wheat", 30).Amount); // input_buffer = 20
        Assert.Equal(10, bag.Count("wheat"));
        Assert.Equal(StationStatus.BufferFull, _s.LoadInput(mill, bag, "wheat", 1).Status);
        bag.Add(Db, "sunberry", 1);
        Assert.Equal(StationStatus.NotAccepted, _s.LoadInput(mill, bag, "sunberry", 1).Status);
        Assert.Equal(StationStatus.NothingToMove, _s.LoadInput(Place("press", 4, 0), new Inventory(), "sunberry", 1).Status);
    }

    [Fact]
    public void OutputBuffer_BlocksStart_WhenFull_AndResumesAfterCollect()
    {
        var mill = Place("mill", 0, 0);
        var st = Workstations.GetState(mill);
        st.Output.Add(Db, "flour", 20); // output_buffer = 20
        st.Input.Add(Db, "wheat", 2);
        Workstations.SetState(mill, st);
        Assert.Equal(StationStatus.OutputFull, _s.StartRecipe(mill, "flour_from_wheat").Status);

        var bag = new Inventory(1); // one slot: 20 flour fits (stack 99)
        Assert.Equal(20, _s.CollectOutput(mill, bag).Amount);
        Assert.True(_s.StartRecipe(mill, "flour_from_wheat").Ok);
    }

    [Fact]
    public void Collect_IntoFullInventory_MovesNothing()
    {
        var mill = Place("mill", 0, 0);
        var st = Workstations.GetState(mill);
        st.Output.Add(Db, "flour", 3);
        Workstations.SetState(mill, st);
        var bag = new Inventory(1);
        bag.Add(Db, "wheat", 1);
        Assert.Equal(StationStatus.InventoryFull, _s.CollectOutput(mill, bag).Status);
        Assert.Equal(3, Workstations.GetState(mill).Output.Total);
    }

    [Fact]
    public void Start_Errors()
    {
        var mill = Place("mill", 0, 0);
        Assert.Equal(StationStatus.UnknownRecipe, _s.StartRecipe(mill, "zzz").Status);
        Assert.Equal(StationStatus.RecipeNotAtStation, _s.StartRecipe(mill, "jam_from_sunberry").Status);
        Assert.Equal(StationStatus.MissingInputs, _s.StartRecipe(mill, "flour_from_wheat").Status);
        Assert.Equal(StationStatus.NoActiveRun, _s.Work(mill, 5).Status);
        var st = Workstations.GetState(mill);
        st.Input.Add(Db, "wheat", 4);
        Workstations.SetState(mill, st);
        Assert.True(_s.StartRecipe(mill, "flour_from_wheat").Ok);
        Assert.Equal(StationStatus.Busy, _s.StartRecipe(mill, "flour_from_wheat").Status);
        Assert.Equal(StationStatus.InvalidAmount, _s.Work(mill, 0).Status);
    }

    [Fact]
    public void WorkerSlots_AreBounded()
    {
        var mill = Place("mill", 0, 0);
        Assert.True(Workstations.AssignWorker(Db, mill, new EntityId(900)));
        Assert.False(Workstations.AssignWorker(Db, mill, new EntityId(901))); // worker_slots = 1
        Assert.False(Workstations.AssignWorker(Db, mill, new EntityId(900)));
        Assert.True(Workstations.UnassignWorker(mill, new EntityId(900)));
        Assert.True(Workstations.AssignWorker(Db, mill, new EntityId(901)));
    }

    [Fact]
    public void Well_FillsOneStackOfWater_AndTendingConsumes()
    {
        var well = Place("well", 0, 0);
        var bag = new Inventory(2);
        Assert.Equal(10, _s.FetchWater(well, bag).Amount);
        Assert.Equal(StationStatus.InventoryFull, _s.FetchWater(well, bag).Status);
        Assert.True(StationInteraction.ConsumeWater(bag));
        Assert.Equal(1, _s.FetchWater(well, bag).Amount);
        Assert.Equal(StationStatus.NotAWell, _s.FetchWater(Place("mill", 4, 0), bag).Status);
        Assert.False(StationInteraction.ConsumeWater(new Inventory()));
    }

    [Fact]
    public void StationState_SurvivesEntitySerialisationRoundTrip()
    {
        var mill = Place("mill", 0, 0);
        var bag = Bag(("wheat", 4));
        _s.LoadInput(mill, bag, "wheat", 4);
        _s.StartRecipe(mill, "flour_from_wheat");
        _s.Work(mill, 12.5);
        var json = mill.Data!.ToJsonString();
        mill.Data = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        var st = Workstations.GetState(mill);
        Assert.Equal(12.5, st.Run!.Progress);
        Assert.Equal(2, st.Input.Count("wheat"));
    }

    [Fact]
    public void PoweredStation_NeedsFuel_AndBurnsIt()
    {
        // Synthetic powered station: clone the mill def with a fuel tank.
        var mill = Db.Workstations["mill"];
        var powered = new WorkstationDef
        {
            Id = "mill", Name = mill.Name, Size = mill.Size, WorkType = mill.WorkType, WorkerSlots = 1,
            Environment = "outdoor", InputBuffer = 20, OutputBuffer = 20, Recipes = mill.Recipes,
            Power = new PowerDef { Kind = "fuel", Item = "mana_fuel", BurnPerHour = 5, Tank = 8 },
        };
        var db2 = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        ((Dictionary<string, WorkstationDef>)db2.Workstations)["mill"] = powered;
        var s = new StationInteraction(db2);
        var e = Workstations.Place(_world, db2, "mill", 0, 0)!;
        var bag = new Inventory();
        bag.Add(db2, "wheat", 2);
        bag.Add(db2, "mana_fuel", 3);
        s.LoadInput(e, bag, "wheat", 2);
        Assert.Equal(StationStatus.NoPower, s.StartRecipe(e, "flour_from_wheat").Status);
        Assert.Equal(3, s.Refuel(e, bag).Amount);
        Assert.True(s.StartRecipe(e, "flour_from_wheat").Ok);
        Assert.Equal(1, s.Work(e, 40).Amount);
        Assert.Equal(3 - 5.0 * 40 / StationInteraction.WorkUnitsPerHour, Workstations.GetState(e).Fuel, 6);
    }

    [Fact]
    public void Craft_WithFuelRemainder_TerminatesWithoutSpinning()
    {
        var db2 = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var mill = db2.Workstations["mill"];
        ((Dictionary<string, WorkstationDef>)db2.Workstations)["mill"] = new WorkstationDef
        {
            Id = "mill", Name = mill.Name, Size = mill.Size, WorkType = mill.WorkType, WorkerSlots = 1,
            Environment = "outdoor", InputBuffer = 20, OutputBuffer = 20, Recipes = mill.Recipes,
            Power = new PowerDef { Kind = "fuel", Item = "mana_fuel", BurnPerHour = 5, Tank = 8 },
        };
        var s = new StationInteraction(db2);
        var e = Workstations.Place(_world, db2, "mill", 0, 0)!;
        var st = Workstations.GetState(e);
        st.Input.Add(db2, "wheat", 2);
        st.Fuel = 1e-12; // dust left in the tank
        Workstations.SetState(e, st);
        var r = s.Craft(e, "flour_from_wheat");
        Assert.Equal(StationStatus.NoPower, r.Status);
        Assert.NotNull(Workstations.GetState(e).Run); // run stays active, resumable after refuel
    }

    [Fact]
    public void Placement_EnforcesIndoorFlagAgainstEnvironment()
    {
        _world.SetTile(40, 40, new Tile(1, 0).WithIndoor(true));
        Assert.Null(Workstations.Place(_world, Db, "mill", 40, 40)); // outdoor station on an indoor tile
        Assert.NotNull(Workstations.Place(_world, Db, "mill", 50, 50));
    }
}

public class StationCommandTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly World _world = new();
    private readonly StationInteraction _s = new(Db);

    private Entity Mill() => Workstations.Place(_world, Db, "mill", 0, 0)!;

    private static Inventory Bag(params (string, int)[] items)
    {
        var inv = new Inventory(10);
        foreach (var (i, n) in items) inv.Add(Db, i, n);
        return inv;
    }

    [Fact]
    public void TwoStartCrafts_SameTick_OneBatchOfInputs_OnlyOneSucceeds()
    {
        var mill = Mill();
        var bag = Bag(("wheat", 2)); // exactly one run's worth
        var loop = new TickLoop(_world);
        var results = new List<StationStatus>();
        loop.Enqueue(new StartCraftCommand(_s, mill.Id, bag, "flour_from_wheat", r => results.Add(r.Status)));
        loop.Enqueue(new StartCraftCommand(_s, mill.Id, bag, "flour_from_wheat", r => results.Add(r.Status)));
        loop.Step();
        Assert.Equal(new[] { StationStatus.Ok, StationStatus.MissingInputs }, results);
        Assert.Equal(0, bag.Count("wheat")); // consumed once, not twice
    }

    [Fact]
    public void StartCraft_MissingInputs_LeavesInventoryAndStationUntouched()
    {
        var mill = Mill();
        var bag = Bag(("wheat", 1));
        var r = _s.StartFromInventory(mill, bag, "flour_from_wheat");
        Assert.Equal(StationStatus.MissingInputs, r.Status);
        Assert.Equal(1, bag.Count("wheat"));
        Assert.Equal(0, Workstations.GetState(mill).Input.Total);
    }

    [Fact]
    public void StartCraft_RollsBack_WhenStartFails()
    {
        var mill = Mill();
        var bag = Bag(("wheat", 2));
        Assert.Equal(StationStatus.UnknownRecipe, _s.StartFromInventory(mill, bag, "nope").Status);
        Assert.Equal(StationStatus.RecipeNotAtStation, _s.StartFromInventory(mill, bag, "jam_from_sunberry").Status);
        Assert.Equal(2, bag.Count("wheat"));
    }

    [Fact]
    public void Collect_FullInventory_ReportsInventoryFull_AndKeepsOutput()
    {
        var mill = Mill();
        var bag = Bag(("wheat", 2));
        Assert.True(_s.StartFromInventory(mill, bag, "flour_from_wheat").Ok);
        Assert.True(_s.Work(mill, 10_000).Ok);
        var full = new Inventory(1);
        full.Add(Db, "wheat", 1);
        StationResult? res = null;
        var loop = new TickLoop(_world);
        loop.Enqueue(new CollectOutputCommand(_s, mill.Id, full, r => res = r));
        loop.Step();
        Assert.Equal(StationStatus.InventoryFull, res!.Value.Status);
        Assert.True(Workstations.GetState(mill).Output.Total > 0);
    }

    [Fact]
    public void Command_OnMissingStation_ReportsNotAStation()
    {
        StationResult? res = null;
        var loop = new TickLoop(_world);
        loop.Enqueue(new LoadInputCommand(_s, new EntityId(999), Bag(("wheat", 1)), "wheat", 1, r => res = r));
        loop.Step();
        Assert.Equal(StationStatus.NotAStation, res!.Value.Status);
    }
}
