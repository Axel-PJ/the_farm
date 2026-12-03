using Farm.Sim;
using Farm.Sim.Time;

namespace Farm.Sim.Tests;

/// <summary>Season Turned cards: rolled up from season_turned Ledger entries and rendered after the four existing sections.</summary>
public sealed class MorningLedgerSeasonTurnedTests
{
    private const string Card =
        "Season Turned: Autumn -> Winter (Year 1)\nWithered: 2\nIn season: frost_mint\nReady to evolve: 0";

    private static World WorldWith(params string[] seasonTurnedMessages)
    {
        var w = new World();
        foreach (var msg in seasonTurnedMessages)
            w.Ledger.Add(new LedgerEntry(0, LedgerKinds.SeasonTurned, msg, "winter", 1));
        return w;
    }

    [Fact]
    public void Build_OneSeasonTurnedEntry_CollectsOneCardAndRendersItAtTheEnd()
    {
        var ledger = MorningLedger.Build(WorldWith(Card));

        Assert.Equal([Card], ledger.SeasonTurned);
        Assert.False(ledger.IsEmpty);

        const string expectedTail =
            "Season Turned:\n" +
            "  Season Turned: Autumn -> Winter (Year 1)\n" +
            "  Withered: 2\n" +
            "  In season: frost_mint\n" +
            "  Ready to evolve: 0\n";
        var text = ledger.Render();
        Assert.EndsWith(expectedTail, text, StringComparison.Ordinal);
        Assert.Equal(EmptyRender() + expectedTail, text);
    }

    [Fact]
    public void Build_WithoutSeasonTurnedEntries_LeavesCardsEmptyAndRenderUnchanged()
    {
        var w = new World();
        w.Ledger.Add(new LedgerEntry(0, LedgerKinds.Lure, "treant lured to loam_patch #1.", "treant", 1));

        var ledger = MorningLedger.Build(w);

        Assert.Empty(ledger.SeasonTurned);
        Assert.False(ledger.IsEmpty);
        Assert.Equal(
            "Morning Town Ledger\n" +
            "Produced: none\n" +
            "Fuel burned: none\n" +
            "Lure arrivals:\n" +
            "  treant lured to loam_patch #1.\n" +
            "Blocked bills: none\n",
            ledger.Render());
    }

    [Fact]
    public void Build_EmptyLedger_IsEmptyAndRendersTheBaseline()
    {
        var ledger = MorningLedger.Build(new World());

        Assert.Empty(ledger.SeasonTurned);
        Assert.True(ledger.IsEmpty);
        Assert.Equal(EmptyRender(), ledger.Render());
    }

    [Fact]
    public void Build_TwoCards_RenderInLedgerOrder()
    {
        const string second = "Season Turned: Winter -> Spring (Year 2)\nWithered: 0\nIn season: thaw_root\nReady to evolve: 1";
        var ledger = MorningLedger.Build(WorldWith(Card, second));

        Assert.Equal([Card, second], ledger.SeasonTurned);
        var text = ledger.Render();
        var first = text.IndexOf("  Season Turned: Autumn -> Winter (Year 1)\n", StringComparison.Ordinal);
        var later = text.IndexOf("  Season Turned: Winter -> Spring (Year 2)\n", StringComparison.Ordinal);
        Assert.True(first > 0 && later > first);
        Assert.Equal(2, CountOccurrences(text, "Season Turned:\n"));
    }

    [Fact]
    public void Build_EntriesBeforeLedgerCursor_AreSkipped()
    {
        var w = WorldWith("Season Turned: Summer -> Autumn (Year 1)\nWithered: 0\nIn season: sunberry\nReady to evolve: 0", Card);
        w.LedgerCursor = 1; // the first card was already reported

        var ledger = MorningLedger.Build(w);

        Assert.Equal([Card], ledger.SeasonTurned);
    }

    private static string EmptyRender() => MorningLedger.Build(new World()).Render();

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
