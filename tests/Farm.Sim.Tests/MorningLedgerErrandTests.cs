using Farm.Sim;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>Night errands: one line per errand return entry, rendered after Keepsakes and before Season Turned cards.</summary>
public sealed class MorningLedgerErrandTests
{
    private const string Line = "Moss came back from the night with 2 x Wheat.";

    private static World WorldWith(params string[] lines)
    {
        var w = new World();
        foreach (var msg in lines)
            w.Ledger.Add(new LedgerEntry(0, LedgerKinds.Errand, msg, "wheat", 2));
        return w;
    }

    [Fact]
    public void Build_OneErrandEntry_CollectsOneLineAndRendersSection()
    {
        var w = WorldWith(Line);

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line], ledger.Errands);
        Assert.False(ledger.IsEmpty);

        var text = ledger.Render();
        Assert.Contains("Night errands:\n  " + Line + "\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_PositionedBetweenKeepsakesAndSeasonTurned()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(0, LedgerKinds.Keepsake, "Pip helped itself to a copper bar. It looks very pleased.", "copper_bar", 1));
        w.Ledger.Add(new LedgerEntry(1, LedgerKinds.Errand, Line, "wheat", 2));
        w.Ledger.Add(new LedgerEntry(2, LedgerKinds.SeasonTurned, "Season Turned: Autumn -> Winter (Year 1)\nWithered: 0", "winter", 1));

        var text = MorningLedger.Build(w).Render();

        var iKeepsakes = text.IndexOf("Keepsakes:", StringComparison.Ordinal);
        var iErrands = text.IndexOf("Night errands:", StringComparison.Ordinal);
        var iSeason = text.IndexOf("Season Turned:", StringComparison.Ordinal);
        Assert.True(iKeepsakes >= 0 && iErrands > iKeepsakes && iSeason > iErrands);
    }

    [Fact]
    public void Build_TwoErrands_KeepLedgerOrder()
    {
        const string second = "Fern came back from the night with 1 x Shiny Pebble.";
        var ledger = MorningLedger.Build(WorldWith(Line, second));

        Assert.Equal([Line, second], ledger.Errands);
    }

    [Fact]
    public void Build_WithoutErrandEntries_LeavesErrandsEmptyAndRenderUnchanged()
    {
        var w = new World();
        var ledger = MorningLedger.Build(w);
        var text = ledger.Render();

        Assert.Empty(ledger.Errands);
        Assert.True(ledger.IsEmpty);
        Assert.DoesNotContain("Night errands", text, StringComparison.Ordinal);
        Assert.Equal(
            "Morning Town Ledger\n" +
            "Produced: none\n" +
            "Fuel burned: none\n" +
            "Lure arrivals: none\n" +
            "Blocked bills: none\n",
            text);
    }

    [Fact]
    public void Build_ErrandEntriesBeforeLedgerCursor_AreSkipped()
    {
        var w = WorldWith("Old line.", Line);
        w.LedgerCursor = 1;

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Line], ledger.Errands);
    }
}
