using Farm.Sim;
using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Time;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>NPC arrivals: npc_settled Ledger entries (written when a landmark finishes) roll up into an "NPC arrived" section.</summary>
public sealed class MorningLedgerNpcArrivedTests
{
    private static readonly ContentDatabase Db = Town_.Db;
    private const string Line = "retired_blacksmith has settled in at Smithy.";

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
            "  retired_blacksmith has settled in at Smithy.\n",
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
        const string second = "eccentric_botanist has settled in at Greenhouse.";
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
    public void Build_LandmarkCompletionWritesTheKindTheRollUpReads()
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

        var arrival = Assert.Single(MorningLedger.Build(w).NpcArrived);
        Assert.Contains("retired_blacksmith", arrival, StringComparison.Ordinal);
        Assert.Contains("Smithy", arrival, StringComparison.Ordinal);
    }
}
