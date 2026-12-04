using Farm.Sim;
using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Time;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>NPC arrivals and favors done: npc_settled and favor_done Ledger entries roll up into their own Morning Ledger sections.</summary>
public sealed class MorningLedgerNpcArrivedTests
{
    private static readonly ContentDatabase Db = Town_.Db;
    private const string Line = "The Retired Blacksmith has moved into the Smithy.";

    [Theory]
    [InlineData("retired_blacksmith", "The Retired Blacksmith")]
    [InlineData("traveling_merchant", "The Traveling Merchant")]
    [InlineData("eccentric_botanist", "The Eccentric Botanist")]
    [InlineData("merchant", "The Merchant")]
    public void NpcTitle_ReadableFromSnakeCaseId(string id, string expected) =>
        Assert.Equal(expected, MorningLedger.NpcTitle(id));

    [Theory]
    [InlineData("retired_blacksmith", "The Smithy", "The Retired Blacksmith has moved into the Smithy.")]
    [InlineData("traveling_merchant", "Market Square", "The Traveling Merchant has moved into Market Square.")]
    public void ArrivalLine_UsesTitleAndLowerCasesLeadingThe(string id, string place, string expected) =>
        Assert.Equal(expected, MorningLedger.ArrivalLine(id, place));

    [Fact]
    public void Build_NpcSettledEntry_CollectsOneArrivalLine()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, LedgerKinds.NpcSettled, Line, "retired_blacksmith"));

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line], ledger.NpcArrived);
        Assert.False(ledger.IsEmpty);
    }

    [Fact]
    public void Render_WithArrival_ShowsNpcArrivedSectionAfterBlockedBills()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, LedgerKinds.NpcSettled, Line, "retired_blacksmith"));

        var text = MorningLedger.Build(w).Render();

        Assert.EndsWith(
            "Blocked bills: none\n" +
            "NPC arrived:\n" +
            "  The Retired Blacksmith has moved into the Smithy.\n",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Render_WithoutArrivals_OmitsTheSectionEntirely()
    {
        var text = MorningLedger.Build(new World()).Render();

        Assert.DoesNotContain("NPC arrived", text, StringComparison.Ordinal);
        Assert.Equal(
            "Morning Town Ledger\n" +
            "Produced: none\n" +
            "Fuel burned: none\n" +
            "Lure arrivals: none\n" +
            "Blocked bills: none\n",
            text);
    }

    [Fact]
    public void Build_TwoArrivals_KeepLedgerOrder()
    {
        const string second = "The Eccentric Botanist has moved into Botanical Hall.";
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, LedgerKinds.NpcSettled, Line, "retired_blacksmith"));
        w.Ledger.Add(new LedgerEntry(5, LedgerKinds.NpcSettled, second, "eccentric_botanist"));

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line, second], ledger.NpcArrived);
    }

    [Fact]
    public void Take_ReportsArrivalOnce_ThenTheNextRecapIsEmpty()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, LedgerKinds.NpcSettled, Line, "retired_blacksmith"));

        Assert.Equal([Line], MorningLedger.Take(w).NpcArrived);
        Assert.Empty(MorningLedger.Take(w).NpcArrived);
    }

    [Fact]
    public void Build_LandmarkCompletion_RollsUpExactlyOneArrivalLine()
    {
        // Drives a real landmark completion (same steps as ConstructionTests.Landmark_Completion_FlipsTheTechFlag_AndFiresNpcSettled),
        // so the entry Construction writes is the one the roll-up counts as an arrival.
        var w = new World { Treasury = 1000 };
        var place = Con.Place(w, Db, "landmark_smithy", 40, 40);
        Assert.True(place.Ok, place.Status.ToString());
        var site = place.Entity!;
        Assert.True(Con.Start(w, Db, site).Ok);

        var bag = new Inventory(60);
        foreach (var (item, n) in Db.Buildings[site.Def!].Materials) bag.Add(Db, item, n);
        Assert.True(Con.Deliver(Db, site, bag).Ok);
        Assert.True(Con.AddWork(w, Db, site, 10_000).Completed);

        Assert.Equal([Line], MorningLedger.Build(w).NpcArrived);
    }

    [Fact]
    public void Build_FavorDone_RollsUpOneLineCreditingEveryDeliverer()
    {
        var w = new World();
        w.Spawn(Con.BuildingKind, Db.Buildings.Values.Single(b => b.Npc == "retired_blacksmith").Id, 20, 20);

        // Two townsfolk split favor_blacksmith_1 (20 stone + 4 mana_fuel) across two deliveries.
        Assert.True(Favors.Deliver(w, Db, "favor_blacksmith_1", Inv(("stone", 12)), "ada", false).Ok);
        Assert.True(Favors.Deliver(w, Db, "favor_blacksmith_1", Inv(("stone", 8), ("mana_fuel", 4)), "ben", false).Ok);

        var ledger = MorningLedger.Build(w);

        Assert.Equal(["Favor favor_blacksmith_1 done for 100g. Delivered by ada, ben."], ledger.FavorsDone);
        Assert.Contains("Favors done:\n  Favor favor_blacksmith_1 done for 100g. Delivered by ada, ben.\n", ledger.Render(), StringComparison.Ordinal);
    }

    private static Inventory Inv(params (string Item, int N)[] items)
    {
        var inv = new Inventory(60);
        foreach (var (item, n) in items) inv.Add(Db, item, n);
        return inv;
    }
}
