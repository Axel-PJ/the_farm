using Farm.Sim;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>NPC arrivals: npc_settled Ledger entries (written when a landmark finishes) roll up into an "NPC arrived" section.</summary>
public sealed class MorningLedgerNpcArrivedTests
{
    private const string Line = "retired_blacksmith has settled in at Smithy.";

    [Fact]
    public void Build_NpcSettledEntry_CollectsOneArrivalLine()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, MorningLedger.NpcArrivedKind, Line, "retired_blacksmith"));

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line], ledger.NpcArrived);
        Assert.False(ledger.IsEmpty);
    }

    [Fact]
    public void Render_WithArrival_ShowsNpcArrivedSectionAfterBlockedBills()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, MorningLedger.NpcArrivedKind, Line, "retired_blacksmith"));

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
        w.Ledger.Add(new LedgerEntry(3, MorningLedger.NpcArrivedKind, Line, "retired_blacksmith"));
        w.Ledger.Add(new LedgerEntry(5, MorningLedger.NpcArrivedKind, second, "eccentric_botanist"));

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line, second], ledger.NpcArrived);
    }

    [Fact]
    public void Take_ReportsArrivalOnce_ThenTheNextRecapIsEmpty()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(3, MorningLedger.NpcArrivedKind, Line, "retired_blacksmith"));

        Assert.Equal([Line], MorningLedger.Take(w).NpcArrived);
        Assert.Empty(MorningLedger.Take(w).NpcArrived);
    }

    [Fact]
    public void Build_LandmarkCompletionWritesTheKindTheRollUpReads()
    {
        // Mirrors Construction's finish path: the entry it writes must be the one the Morning Ledger counts as an arrival.
        var w = new World();
        w.Ledger.Add(new LedgerEntry(w.Clock.TickCount, "npc_settled", "traveling_merchant has settled in at Market.", "traveling_merchant"));

        Assert.Equal(["traveling_merchant has settled in at Market."], MorningLedger.Build(w).NpcArrived);
    }
}
