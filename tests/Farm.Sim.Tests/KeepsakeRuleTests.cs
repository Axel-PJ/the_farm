using Farm.Sim.Construction;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Xunit;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>M2.5 C2 (ADR-007 §5): the keepsake take rule. <see cref="Keepsakes.Demand"/> and <see cref="Keepsakes.CanTake"/> are read-only.</summary>
public sealed class KeepsakeRuleTests
{
    private static Snapshot Snap(Town_ t) => new(t.World, Town_.Db, t.Engine.Reservations);

    private static StockInfo Zone(Snapshot snap, Entity z) => snap.Zones.Single(s => s.Entity.Id == z.Id);

    /// <summary>A stockpile at (x, y) holding <paramref name="n"/> of <paramref name="item"/>.</summary>
    private static Entity Pile(Town_ t, int x, int y, string item, int n)
    {
        var z = t.Stock(x, y);
        var st = Stockpiles.GetState(z);
        Assert.Equal(n, st.Items.Add(Town_.Db, item, n));
        Stockpiles.SetState(z, st);
        return z;
    }

    private static void Buffer(Town_ t, Entity station, string item, int n)
    {
        var st = Workstations.GetState(station);
        Assert.Equal(n, st.Input.Add(Town_.Db, item, n));
        Workstations.SetState(station, st);
    }

    private static void Claim(Town_ t, string key, int n) =>
        Assert.True(t.Engine.Reservations.TryClaim(new JobState(), [(key, n, int.MaxValue)]));

    // ------------------------------------------------------------------ Demand: bills

    [Fact]
    public void Demand_is_zero_in_a_new_world()
    {
        var t = new Town_();
        var snap = Snap(t);
        Assert.Equal(0, Keepsakes.Demand(snap, "copper_ore"));
        Assert.Equal(0, Keepsakes.Demand(snap, "copper_bar"));
    }

    [Fact]
    public void Do_n_bill_asks_for_two_runs_worth_of_inputs()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5);
        var snap = Snap(t);
        Assert.Equal(6, Keepsakes.Demand(snap, "copper_ore"));
        Assert.Equal(2, Keepsakes.Demand(snap, "wood"));
    }

    [Fact]
    public void Do_n_bill_with_one_run_left_asks_for_one_run()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 1);
        Assert.Equal(3, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    [Fact]
    public void Forever_bill_asks_for_two_runs()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.Forever);
        Assert.Equal(6, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    [Fact]
    public void Buffer_contents_are_subtracted_from_the_station_demand()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5);
        Buffer(t, smelter, "copper_ore", 4);
        Assert.Equal(2, Keepsakes.Demand(Snap(t), "copper_ore"));

        Buffer(t, smelter, "copper_ore", 6);
        Assert.Equal(0, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    [Fact]
    public void Claimed_inbound_units_are_subtracted_from_the_station_demand()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5);
        Claim(t, Keys.In(smelter.Id, "copper_ore"), 2);
        Assert.Equal(4, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    [Fact]
    public void Two_bills_on_one_station_share_a_single_buffer_subtraction()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5);
        Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5);
        Buffer(t, smelter, "copper_ore", 4);
        Assert.Equal(8, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    [Fact]
    public void Paused_bill_asks_for_nothing()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        var bill = Bills.Add(t.World, Town_.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5)!;
        Bills.SetPaused(smelter, bill.Id, true);
        Assert.Equal(0, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    [Fact]
    public void Hands_on_only_recipe_asks_for_nothing()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        var st = Workstations.GetState(smelter);
        st.Bills.Add(new Bill { Id = t.World.Ids.Allocate(), Recipe = "part_brass_core", Mode = BillModes.DoN, Target = 5 });
        Workstations.SetState(smelter, st);
        Assert.Equal(0, Keepsakes.Demand(Snap(t), "copper_bar"));
    }

    [Fact]
    public void Unknown_recipe_asks_for_nothing()
    {
        var t = new Town_();
        var smelter = t.Station("smelter", 30, 30);
        var st = Workstations.GetState(smelter);
        st.Bills.Add(new Bill { Id = t.World.Ids.Allocate(), Recipe = "nope", Mode = BillModes.DoN, Target = 5 });
        Workstations.SetState(smelter, st);
        Assert.Equal(0, Keepsakes.Demand(Snap(t), "copper_bar"));
    }

    // ------------------------------------------------------------------ Demand: construction sites

    [Fact]
    public void Started_site_asks_for_its_missing_materials()
    {
        var t = new Town_();
        Assert.True(Con.Place(t.World, Town_.Db, "farmhouse_repair", 40, 40).Ok);
        Assert.Equal(20, Keepsakes.Demand(Snap(t), "wood"));
    }

    [Fact]
    public void Site_claims_reduce_the_site_demand()
    {
        var t = new Town_();
        Assert.True(Con.Place(t.World, Town_.Db, "farmhouse_repair", 40, 40).Ok);
        var site = t.World.Entities.Single(Con.IsSite);
        Claim(t, Keys.Site(site.Id, "wood"), 5);
        Assert.Equal(15, Keepsakes.Demand(Snap(t), "wood"));
    }

    [Fact]
    public void Unstarted_landmark_asks_for_nothing()
    {
        var t = new Town_();
        Assert.True(Con.Place(t.World, Town_.Db, "landmark_smithy", 60, 60).Ok);
        Assert.Equal(0, Keepsakes.Demand(Snap(t), "copper_ore"));
    }

    // ------------------------------------------------------------------ Demand: contracts and favors

    [Fact]
    public void Active_contracts_ask_for_their_wants()
    {
        var t = new Town_();
        var snap = Snap(t);
        Assert.Equal(5, Keepsakes.Demand(snap, "flour"));
        Assert.Equal(5, Keepsakes.Demand(snap, "sunberry_tart"));
        Assert.Equal(4, Keepsakes.Demand(snap, "sunberry_jam"));
    }

    [Fact]
    public void Completed_contract_asks_for_nothing()
    {
        var t = new Town_();
        t.World.Contracts.Completed.Add("contract_flour_starter");
        Assert.Equal(0, Keepsakes.Demand(Snap(t), "flour"));
    }

    [Fact]
    public void Open_favor_asks_for_its_wants()
    {
        var t = new Town_();
        t.World.Spawn(Con.BuildingKind, "landmark_smithy", 60, 60);
        var snap = Snap(t);
        Assert.Equal(20, Keepsakes.Demand(snap, "stone"));
        Assert.Equal(4, Keepsakes.Demand(snap, "mana_fuel"));
    }

    [Fact]
    public void Next_favor_in_the_chain_replaces_the_finished_one()
    {
        var t = new Town_();
        t.World.Spawn(Con.BuildingKind, "landmark_smithy", 60, 60);
        t.World.Contracts.Completed.Add("favor_blacksmith_1");
        Assert.Equal(5, Keepsakes.Demand(Snap(t), "copper_bar"));
    }

    [Fact]
    public void Demand_adds_up_across_sources()
    {
        var t = new Town_();
        t.World.Spawn(Con.BuildingKind, "landmark_smithy", 60, 60);
        Assert.True(Con.Place(t.World, Town_.Db, "farmhouse_repair", 40, 40).Ok);
        Assert.Equal(30, Keepsakes.Demand(Snap(t), "stone"));
    }

    // ------------------------------------------------------------------ CanTake

    [Fact]
    public void One_unit_cannot_be_taken()
    {
        var t = new Town_();
        var z = Pile(t, 0, 0, "copper_bar", 1);
        var snap = Snap(t);
        Assert.False(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 0));
    }

    [Fact]
    public void Two_piles_of_one_unit_cannot_be_taken_from_either()
    {
        var t = new Town_();
        var a = Pile(t, 0, 0, "copper_bar", 1);
        Pile(t, 10, 0, "copper_bar", 1);
        var snap = Snap(t);
        Assert.False(Keepsakes.CanTake(snap, Zone(snap, a), "copper_bar", 0));
    }

    [Fact]
    public void Two_units_in_one_pile_can_be_taken()
    {
        var t = new Town_();
        var z = Pile(t, 0, 0, "copper_bar", 2);
        var snap = Snap(t);
        Assert.True(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 0));
    }

    [Fact]
    public void Reserved_unit_blocks_the_take_unless_it_is_the_creatures_own_claim()
    {
        var t = new Town_();
        var z = Pile(t, 0, 0, "copper_bar", 2);
        Claim(t, Keys.Src(z.Id, "copper_bar"), 1);
        var snap = Snap(t);
        Assert.False(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 0));
        Assert.True(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 1));
    }

    [Fact]
    public void Own_claim_counts_when_three_units_have_two_reserved()
    {
        var t = new Town_();
        var z = Pile(t, 0, 0, "copper_bar", 3);
        Claim(t, Keys.Src(z.Id, "copper_bar"), 2);
        var snap = Snap(t);
        Assert.True(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 1));
    }

    [Fact]
    public void Demand_of_five_needs_seven_units_in_town()
    {
        var t = new Town_();
        t.World.Spawn(Con.BuildingKind, "landmark_smithy", 60, 60);
        t.World.Contracts.Completed.Add("favor_blacksmith_1");
        var z = Pile(t, 0, 0, "copper_bar", 6);
        var snap = Snap(t);
        Assert.False(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 0));

        Pile(t, 10, 0, "copper_bar", 1);
        snap = Snap(t);
        Assert.True(Keepsakes.CanTake(snap, Zone(snap, z), "copper_bar", 0));
    }

    [Fact]
    public void Demand_of_five_is_met_from_split_piles_when_each_keeps_two()
    {
        var t = new Town_();
        t.World.Spawn(Con.BuildingKind, "landmark_smithy", 60, 60);
        t.World.Contracts.Completed.Add("favor_blacksmith_1");
        var a = Pile(t, 0, 0, "copper_bar", 2);
        Pile(t, 10, 0, "copper_bar", 5);
        var snap = Snap(t);
        Assert.True(Keepsakes.CanTake(snap, Zone(snap, a), "copper_bar", 0));
    }
}
