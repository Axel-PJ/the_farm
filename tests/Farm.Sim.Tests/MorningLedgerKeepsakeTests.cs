using Farm.Sim;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>Keepsakes: one line per keepsake entry, rendered after the four existing sections, the NPC arrivals and favors done sections and before Season Turned cards.</summary>
public sealed class MorningLedgerKeepsakeTests
{
    private const string Line = "Pip helped itself to a copper bar. It looks very pleased.";

    private static World WorldWith(params string[] lines)
    {
        var w = new World();
        foreach (var msg in lines)
            w.Ledger.Add(new LedgerEntry(0, LedgerKinds.Keepsake, msg, "copper_bar", 1));
        return w;
    }

    [Fact]
    public void Build_OneKeepsakeEntry_CollectsOneLineAndRendersItAfterFavorsDone()
    {
        var w = WorldWith(Line);
        w.Ledger.Add(new LedgerEntry(0, LedgerKinds.FavorDone, "Favor 1 of 3 for the Retired Blacksmith done: 100g. Delivered by ada, ben.", "favor_blacksmith_1", 100));

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line], ledger.Keepsakes);
        Assert.False(ledger.IsEmpty);

        var text = ledger.Render();
        Assert.Contains("Keepsakes:\n  " + Line + "\n", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("Favors done:", StringComparison.Ordinal) < text.IndexOf("Keepsakes:", StringComparison.Ordinal));
    }

    [Fact]
    public void Render_WithKeepsakeAndSeasonTurned_KeepsakesBeforeSeasonTurned()
    {
        var w = WorldWith(Line);
        w.Ledger.Add(new LedgerEntry(1, LedgerKinds.SeasonTurned, "Season Turned: Autumn -> Winter (Year 1)\nWithered: 0", "winter", 1));

        var text = MorningLedger.Build(w).Render();

        Assert.True(text.IndexOf("Keepsakes:", StringComparison.Ordinal) < text.IndexOf("Season Turned:", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_WithoutKeepsakeEntries_LeavesKeepsakesEmptyAndRenderUnchanged()
    {
        var text = MorningLedger.Build(new World()).Render();

        Assert.Empty(MorningLedger.Build(new World()).Keepsakes);
        Assert.DoesNotContain("Keepsakes", text, StringComparison.Ordinal);
        Assert.Equal(
            "Morning Town Ledger\n" +
            "Produced: none\n" +
            "Fuel burned: none\n" +
            "Lure arrivals: none\n" +
            "Blocked bills: none\n",
            text);
    }

    [Fact]
    public void Build_TwoKeepsakes_KeepLedgerOrder()
    {
        const string second = "Pip helped itself to a sunberry tart. It looks very pleased.";
        var ledger = MorningLedger.Build(WorldWith(Line, second));

        Assert.Equal([Line, second], ledger.Keepsakes);
    }

    [Fact]
    public void Take_ReportsKeepsakeOnce_ThenTheNextRecapIsEmpty()
    {
        var w = WorldWith(Line);

        Assert.Equal([Line], MorningLedger.Take(w).Keepsakes);
        Assert.Empty(MorningLedger.Take(w).Keepsakes);
    }

    [Fact]
    public void Build_KeepsakeEntriesBeforeLedgerCursor_AreSkipped()
    {
        var w = WorldWith("Pip helped itself to a copper bar. It looks very pleased.", Line);
        w.LedgerCursor = 1; // the first entry was already reported

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line], ledger.Keepsakes);
    }

    [Fact]
    public void IsEmpty_FalseWithOnlyAKeepsakeEntry()
    {
        var ledger = MorningLedger.Build(WorldWith(Line));

        Assert.False(ledger.IsEmpty);
    }
}
